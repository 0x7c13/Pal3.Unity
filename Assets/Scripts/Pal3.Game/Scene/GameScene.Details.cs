// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Details;
    using Rendering.Water;
    using UnityEngine;

    public sealed partial class GameScene
    {
        private ScenePackStore _packs;
        private SnowSurface _snowSurface;
        private bool _detailsSuspended;
        private bool _showDetails;
        private List<string> _appliedRevisions;

        public SceneDetailLayer DetailLayer
        {
            get; private set;
        }

        public ScenePackTarget DetailTarget
        {
            get
            {
                if (!_usesToonRendering || ScnFile == null)
                {
                    return null;
                }
                var info = ScnFile.SceneInfo;
                return ScenePackTarget.FromDirectory((info.CityName + "-" + info.SceneName).ToLowerInvariant());
            }
        }

        private void AttachScenePacks()
        {
            if (_usesToonRendering && ScnFile != null)
            {
                _packs = ScenePackStore.Current;
                _packs.Changed += PackChanged;
                if (!_isIndoors)
                {
                    var info = ScnFile.SceneInfo;
                    _snowSurface = SnowCatalog.Find(info.CityName, info.SceneName);
                }
                // Packs and their order can change indoors. Re-evaluate the plan
                // before showing a retained layer, including any change in snow.
                if (DetailLayer != null)
                    RefreshDetailsForSettings();
                ShowDetails(_lightingSettings.ToonSceneDetails || ActiveSnow != null);
            }
        }

        private SnowSurface ActiveSnow => _lightingSettings.ToonSnow ? _snowSurface : null;

        private void DetachScenePacks()
        {
            _snowSurface = null;
#if UNITY_EDITOR
            IsDetailPreview = false;
#endif
            if (_packs != null)
            {
                _packs.Changed -= PackChanged;
                _packs = null;
            }
            ClearDetails();
        }

        private void ClearDetails()
        {
            _appliedRevisions = null;
            if (DetailLayer != null)
            {
                DetailLayer.Retire();
                DetailLayer = null;
                NotifyWaterSceneGeometryChanged();
            }
        }

        internal void TrimHiddenDetails()
        {
            // Battle suspension hides an enabled layer that must resume without a rebuild.
            if (!_showDetails)
            {
                ClearDetails();
            }
        }

        private void PackChanged()
        {
            if (!_lightingSettings.ToonSceneDetails && ActiveSnow == null)
            {
#if UNITY_EDITOR
                IsDetailPreview = false;
#endif
                ClearDetails();
                return;
            }
            RebuildDetails();
        }

        // Renderer.enabled does not affect draws submitted through SRP callbacks.
        // Deactivate the layer so it also unsubscribes its procedural renderers.
        internal void SuspendDetails(bool suspended)
        {
            _detailsSuspended = suspended;
            if (DetailLayer != null)
            {
                DetailLayer.gameObject.SetActive(_showDetails && !suspended);
            }
        }

        public void ShowDetails(bool visible)
        {
#if UNITY_EDITOR
            if (IsDetailPreview)
            {
                IsDetailPreview = false;
                ClearDetails();
            }
#endif
            if (DetailLayer != null)
            {
                if (!visible)
                {
                    DetailLayer.Snow?.Clear();
                }
                _showDetails = visible;
                bool active = visible && !_detailsSuspended;
                if (DetailLayer.gameObject.activeSelf != active)
                {
                    DetailLayer.gameObject.SetActive(active);
                    NotifyWaterSceneGeometryChanged();
                }
                return;
            }
            if (!visible || _packs == null)
            {
                return;
            }
            RefreshDetailsForSettings();
        }

        // A settings notification cannot roll back an already saved preference.
        // PackChanged still propagates failures to the pack store's transaction.
        private void RefreshDetailsForSettings()
        {
            try
            {
                PackChanged();
            }
            catch (Exception error)
            {
                Debug.LogWarning($"场景增强包加载失败 {error.Message}");
                if (ActiveSnow != null && _lightingSettings.ToonSceneDetails)
                {
                    try
                    {
                        // Keep existing footprints if the previous layer already contained only snow.
                        RebuildDetails(includePacks: false);
                        return;
                    }
                    catch (Exception snowError)
                    {
                        Debug.LogWarning($"雪地加载失败 {snowError.Message}");
                    }
                }
                ClearDetails();
            }
        }

#if UNITY_EDITOR
        public bool IsDetailPreview
        {
            get; private set;
        }

        public void EndDetailPreview()
        {
            if (!IsDetailPreview)
            {
                return;
            }
            IsDetailPreview = false;
            ClearDetails();
            if (_packs != null)
            {
                ShowDetails(_lightingSettings.ToonSceneDetails || ActiveSnow != null);
            }
        }

        public ScenePackScope CurrentScope(int layer) => new()
        {
            game = Constants.GameConstants.AppName,
            city = ScnFile.SceneInfo.CityName.ToLowerInvariant(),
            scene = ScnFile.SceneInfo.SceneName.ToLowerInvariant(),
            model = ScnFile.SceneInfo.Model.ToLowerInvariant(),
            type = ScnFile.SceneInfo.SceneType.ToString(),
            layer = layer.ToString()
        };

#endif

        private ScenePackPlan RebuildDetails(ScenePack preview = null, bool includePacks = true)
        {
            // Native snow shares material copies with enhancements. Only include
            // pack winners when enabled, even if snow keeps the layer alive.
            var packs = preview != null || includePacks && _lightingSettings.ToonSceneDetails && _packs.HasCapabilities
                ? _packs.Active(preview) : Enumerable.Empty<ScenePack>();
            var plan = new ScenePackPlan(ScnFile.SceneInfo, Tilemap.GetLayerCount(), packs);
            var snow = ActiveSnow;
            if (plan.HasEffects || snow != null)
            {
                if (preview == null && _appliedRevisions != null && DetailLayer != null &&
                    (DetailLayer.Snow != null) == (snow != null) && _appliedRevisions.SequenceEqual(plan.MatchedRevisions))
                {
                    return plan;
                }
                BuildDetails(plan, snow);
                _showDetails = true;
                _appliedRevisions = preview == null ? plan.MatchedRevisions : null;
                NotifyWaterSceneGeometryChanged();
            }
            else
            {
                ClearDetails();
            }
#if UNITY_EDITOR
            IsDetailPreview = preview != null;
#endif
            return plan;
        }

        private void NotifyWaterSceneGeometryChanged()
        {
            if (_lightingCamera != null && _lightingCamera.TryGetComponent(out WaterReflectionController water))
            {
                water.NotifySceneGeometryChanged();
            }
        }

        partial void BuildDetails(ScenePackPlan plan, SnowSurface snow);
    }
}

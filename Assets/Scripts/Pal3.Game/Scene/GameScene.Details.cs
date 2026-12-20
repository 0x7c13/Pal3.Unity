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
            if (_usesToonRendering && ScnFile != null && ScenePackStore.Current.HasCapabilities)
            {
                _packs = ScenePackStore.Current;
                _packs.Changed += PackChanged;
                ShowDetails(_lightingSettings.ToonSceneDetails);
            }
        }

        private void DetachScenePacks()
        {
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
            if (!_lightingSettings.ToonSceneDetails)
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
            try
            {
                RebuildDetails();
            }
            catch (Exception error)
            {
                Debug.LogWarning($"场景增强包加载失败 {error.Message}");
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
                ShowDetails(_lightingSettings.ToonSceneDetails);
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

        private ScenePackPlan RebuildDetails(ScenePack preview = null)
        {
            var plan = new ScenePackPlan(ScnFile.SceneInfo, Tilemap.GetLayerCount(), _packs.Active(preview));
            if (plan.HasEffects)
            {
                if (preview == null && _appliedRevisions != null && DetailLayer != null &&
                    _appliedRevisions.SequenceEqual(plan.MatchedRevisions))
                {
                    return plan;
                }
                BuildDetails(plan);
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

        partial void BuildDetails(ScenePackPlan plan);
    }
}

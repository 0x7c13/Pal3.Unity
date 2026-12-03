// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Engine.Extensions;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class AppraisalModels : IDisposable
    {
        private static readonly GameBoxVector3[] StudyPositions =
        {
            new(-380, 136, 0), new(380, 136, 0), new(-620, -520, 0), new(0, -520, 0), new(620, -520, 0),
        };

        private readonly ResourceModelPreview _preview;
        private readonly LoadedModel[,] _models = new LoadedModel[2, 5];
        private float _studyYaw;
        private float _comparisonYaw;
        private Vector2 _drop;
        private float _zoom = 1;
        private RawImage _boundImage;
        private bool _disposed;

        internal AppraisalModels(MiniGameScreen screen, IReadOnlyList<int> originals, IReadOnlyList<int> imitations)
        {
            _preview = new ResourceModelPreview(screen.Resources.Catalog, false);
            try
            {
                var items = screen.Resources.GetGameItemInfos();
                for (int identity = 0; identity < 2; identity++)
                {
                    for (int item = 0; item < 5; item++)
                    {
                        int id = (identity == 0 ? originals : imitations)[item];
                        string path = @"SubGame\Appraise\Exhibit\Data\" + items[id].ModelName + ".POL";
                        string resourcePath = "basedata.cpk\\" + path;
                        GameObject target = _preview.CreateObject(path);
                        _preview.AddPolyModel(target, resourcePath, screen.Resources.GetGameResourceFile<PolFile>(resourcePath));
                        _models[identity, item] = new LoadedModel(target, path);
                        _models[identity, item].SetVisible(false);
                    }
                }
                _preview.HideFromRuntimeCameras();
            }
            catch
            {
                _preview.Dispose();
                throw;
            }
        }

        internal void ResetView()
        {
            if (_disposed)
                return;
            _drop = Vector2.zero;
            _zoom = 1;
        }

        internal void AdjustZoom(int direction)
        {
            if (!_disposed && direction != 0)
                _zoom = Mathf.Clamp(_zoom * (direction > 0 ? .85f : 1 / .85f), .4f, 2);
        }

        internal void Drag(Vector2 screenDelta)
        {
            if (!_disposed)
                _drop += new Vector2(screenDelta.y, screenDelta.x);
        }

        internal void Rotate(Vector2 direction, float delta)
        {
            if (!_disposed)
                _drop += new Vector2(-direction.y, direction.x) * (80 * delta);
        }

        internal void Render(AppraisalPresentation view, AppraisalState state, float delta)
        {
            if (_disposed)
                return;
            _boundImage = view.ModelsImage;
            if (state.Mode == AppraisalMode.Result)
            {
                HideAll();
                _boundImage.texture = null;
                return;
            }
            if (state.Mode == AppraisalMode.Study)
                AdvanceYaw(ref _studyYaw, delta);
            else
                AdvanceYaw(ref _comparisonYaw, delta);

            HideAll();
            float halfWidth;
            float originY;
            Quaternion dropRotation = Quaternion.AngleAxis(_drop.x, Vector3.right) *
                Quaternion.AngleAxis(-_drop.y, Vector3.up);
            if (state.Mode == AppraisalMode.Study && !state.StudyZoomed)
            {
                halfWidth = 1180;
                originY = 300;
                Quaternion spin = Quaternion.AngleAxis(-_studyYaw, Vector3.up);
                for (int item = 0; item < 5; item++)
                    Show(0, item, StudyPositions[item], spin);
            }
            else if (state.Mode == AppraisalMode.Study)
            {
                halfWidth = 560 * _zoom;
                originY = 360;
                Show(0, state.StudyItem, GameBoxVector3.Zero, dropRotation);
            }
            else if (state.Mode == AppraisalMode.Magnified)
            {
                halfWidth = 580 * _zoom;
                originY = 346;
                // The native ZoomOut flag identifies true/fake, not the screen side.
                int identity = state.ZoomedSide == state.CorrectSide ? 0 : 1;
                Show(identity, state.CurrentItem, GameBoxVector3.Zero, dropRotation);
            }
            else
            {
                halfWidth = 600;
                originY = 320;
                Quaternion spin = Quaternion.AngleAxis(-_comparisonYaw, Vector3.up);
                Show(0, state.CurrentItem, new GameBoxVector3(state.CorrectSide == 0 ? -220 : 220, -80, 0), spin);
                Show(1, state.CurrentItem, new GameBoxVector3(state.CorrectSide == 0 ? 220 : -220, -80, 0), spin);
            }

            // UI3DCtrl renders the full original viewport. A single transparent model layer
            // preserves shared projection and raw pivots without per-item fitting or clipping.
            float translationY = (1 - 2 * originY / 600) * halfWidth;
            Vector3 eye = new GameBoxVector3(0, -translationY, 1600).ToUnityPosition();
            Vector3 target = new GameBoxVector3(0, -translationY, 0).ToUnityPosition();
            _preview.SetFixedOrthographicCamera(eye, target, Vector3.up,
                halfWidth * .75f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit, 4f / 3, 2.5f, 300);
            _boundImage.uvRect = new Rect(0, 0, 1, 1);
            _boundImage.texture = _preview.RenderIsolated(800, 600, UnityEngine.Color.clear);
        }

        private static void AdvanceYaw(ref float yaw, float delta)
        {
            yaw += 58 * delta;
            if (yaw >= 359)
                yaw = 0;
        }

        private void Show(int identity, int item, GameBoxVector3 position, Quaternion rotation)
        {
            LoadedModel model = _models[identity, item];
            model.Object.transform.localPosition = position.ToUnityPosition();
            model.Object.transform.localRotation = rotation;
            model.Object.transform.localScale = Vector3.one;
            model.SetVisible(true);
        }

        private void HideAll()
        {
            foreach (LoadedModel model in _models)
                model.SetVisible(false);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_boundImage != null)
                _boundImage.texture = null;
            _preview.Dispose();
        }

        private sealed class LoadedModel
        {
            internal readonly GameObject Object;
            internal readonly string Path;
            private readonly Renderer[] _renderers;
            private readonly bool[] _enabled;
            private bool _visible = true;

            internal LoadedModel(GameObject target, string path)
            {
                Object = target;
                Path = path;
                _renderers = target.GetComponentsInChildren<Renderer>(true);
                _enabled = new bool[_renderers.Length];
                for (int index = 0; index < _renderers.Length; index++)
                    _enabled[index] = _renderers[index].enabled;
            }

            internal void SetVisible(bool visible)
            {
                if (_visible == visible)
                    return;
                _visible = visible;
                // Disabling the GameObject would dispose its PolyModelRenderer resources.
                // Keep the loaded owner alive and suppress only its actual mesh renderers.
                for (int index = 0; index < _renderers.Length; index++)
                    _renderers[index].enabled = visible && _enabled[index];
            }
        }
    }
}
#endif

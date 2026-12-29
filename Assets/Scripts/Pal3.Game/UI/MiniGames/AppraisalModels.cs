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
    using UnityEngine.UIElements;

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
        private float _minimumZoom = .4f;
        private float _maximumZoom = 2;
        private Image _boundImage;
        private (Vector2 Rotation, float Zoom, Vector2Int Size)? _renderedPose;
        private bool _disposed;

        internal AppraisalModels(MiniGameScreen screen, IReadOnlyList<int> originals, IReadOnlyList<int> imitations)
        {
            _preview = ResourceModelPreview.CreateUnscaledPreview(screen.Resources.Catalog);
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
            _renderedPose = null;
            _drop = Vector2.zero;
            _zoom = 1;
            _minimumZoom = .4f;
            _maximumZoom = 2;
        }

        internal void AdjustZoom(float factor)
        {
            if (!_disposed && factor > 0)
                _zoom /= factor;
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
                ApplyVisibility();
                _boundImage.image = null;
                return;
            }
            if (state.Mode == AppraisalMode.Study)
                AdvanceYaw(ref _studyYaw, delta);
            else
                AdvanceYaw(ref _comparisonYaw, delta);

            // Apply both fingers' deltas before clamping so a pan at the limit doesn't zoom.
            _zoom = Mathf.Clamp(_zoom, _minimumZoom, _maximumZoom);

            // A magnified exhibit has no idle motion. ResetView invalidates the pose on item changes.
            Vector2Int size = view.ModelTargetSize;
            if (state.CanManipulateModel && _renderedPose == (_drop, _zoom, size) &&
                _boundImage.image is RenderTexture targetTexture && targetTexture.IsCreated())
                return;

            float halfWidth;
            float originY;
            LoadedModel focusedModel = null;
            Quaternion dropRotation = Quaternion.AngleAxis(_drop.x, Vector3.right) *
                Quaternion.AngleAxis(-_drop.y, Vector3.up);
            if (state.Mode == AppraisalMode.Study && !state.StudyZoomed)
            {
                halfWidth = 1180;
                originY = 280;
                Quaternion spin = Quaternion.AngleAxis(-_studyYaw, Vector3.up);
                for (int item = 0; item < 5; item++)
                    Show(0, item, StudyPositions[item], spin);
            }
            else if (state.Mode == AppraisalMode.Study)
            {
                halfWidth = 560 * _zoom;
                originY = 360;
                focusedModel = Show(0, state.StudyItem, GameBoxVector3.Zero, dropRotation);
            }
            else if (state.Mode == AppraisalMode.Magnified)
            {
                halfWidth = 580 * _zoom;
                originY = 346;
                // The native ZoomOut flag identifies true/fake, not the screen side.
                int identity = state.ZoomedSide == state.CorrectSide ? 0 : 1;
                focusedModel = Show(identity, state.CurrentItem, GameBoxVector3.Zero, dropRotation);
            }
            else
            {
                halfWidth = 600;
                // Project the pair at y = 303, the centre of the two comparison frames.
                originY = 262;
                Quaternion spin = Quaternion.AngleAxis(-_comparisonYaw, Vector3.up);
                Show(0, state.CurrentItem, new GameBoxVector3(state.CorrectSide == 0 ? -220 : 220, -80, 0), spin);
                Show(1, state.CurrentItem, new GameBoxVector3(state.CorrectSide == 0 ? 220 : -220, -80, 0), spin);
            }

            ApplyVisibility();
            if (focusedModel != null && focusedModel.TryGetBounds(out Bounds bounds))
            {
                float nativeHalfWidth = state.Mode == AppraisalMode.Study ? 560 : 580;
                _minimumZoom = Math.Max(.4f, ConstrainFocusedHalfWidth(0, bounds, originY) / nativeHalfWidth);
                // Keep twofold zoom-out headroom relative to the geometry's fit limit,
                // even when a large or tilted exhibit requires a factor above two.
                _maximumZoom = Math.Max(2, _minimumZoom * 2);
                // Keep the requested view at the actual limit, so the next zoom-out
                // responds immediately after continuing to zoom in at the boundary.
                _zoom = Mathf.Clamp(_zoom, _minimumZoom, _maximumZoom);
                halfWidth = nativeHalfWidth * _zoom;
            }
            view.SetModelViewport(focusedModel != null);

            // Keep native raw pivots and the shared overview/comparison projection.
            // A focused exhibit alone is limited by its current projected bounds.
            float translationY = (1 - 2 * originY / 600) * halfWidth;
            Vector3 eye = new GameBoxVector3(0, -translationY, 1600).ToUnityPosition();
            Vector3 target = new GameBoxVector3(0, -translationY, 0).ToUnityPosition();
            _preview.SetFixedOrthographicCamera(eye, target, Vector3.up,
                halfWidth * .75f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit, 4f / 3, 2.5f, 300);
            _boundImage.image = _preview.RenderIsolated(size.x, size.y, UnityEngine.Color.clear);
            _renderedPose = focusedModel == null ? null : (_drop, _zoom, size);
        }

        internal static float ConstrainFocusedHalfWidth(float requested, Bounds bounds, float originY)
        {
            Rect aperture = AppraisalPresentation.FocusedModelViewport;
            // Leave room for filtering at the aperture edge. These margins are in
            // native logical pixels and remain consistent on all screen sizes.
            aperture = Rect.MinMaxRect(aperture.xMin + 4, aperture.yMin + 4,
                aperture.xMax - 4, aperture.yMax - 4);
            // The released camera uses halfWidth * .75 for its vertical extent,
            // but translates by halfWidth. Its raw origin therefore projects here.
            Vector2 pivot = new(400, 300 - (1 - 2 * originY / 600) * 400);
            float pixelsPerHalfWidth = 400 * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            float limit = Math.Max(
                Math.Max(Math.Max(0, bounds.max.x) / (pivot.x - aperture.xMin),
                    Math.Max(0, -bounds.min.x) / (aperture.xMax - pivot.x)),
                Math.Max(Math.Max(0, bounds.max.y) / (pivot.y - aperture.yMin),
                    Math.Max(0, -bounds.min.y) / (aperture.yMax - pivot.y)));
            return Math.Max(requested, limit * pixelsPerHalfWidth);
        }

        private static void AdvanceYaw(ref float yaw, float delta)
        {
            yaw += 58 * delta;
            if (yaw >= 359)
                yaw = 0;
        }

        private LoadedModel Show(int identity, int item, GameBoxVector3 position, Quaternion rotation)
        {
            LoadedModel model = _models[identity, item];
            model.Object.transform.localPosition = position.ToUnityPosition();
            model.Object.transform.localRotation = rotation;
            model.Object.transform.localScale = Vector3.one;
            model.VisibleThisFrame = true;
            return model;
        }

        private void ApplyVisibility()
        {
            foreach (LoadedModel model in _models)
            {
                model.SetVisible(model.VisibleThisFrame);
                model.VisibleThisFrame = false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_boundImage != null)
                _boundImage.image = null;
            _preview.Dispose();
        }

        private sealed class LoadedModel
        {
            internal readonly GameObject Object;
            internal readonly string Path;
            private readonly Renderer[] _renderers;
            private readonly bool[] _enabled;
            private bool _visible = true;
            internal bool VisibleThisFrame;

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

            internal bool TryGetBounds(out Bounds bounds)
            {
                bounds = default;
                bool found = false;
                for (int index = 0; index < _renderers.Length; index++)
                {
                    if (!_enabled[index] || _renderers[index] == null)
                        continue;
                    Bounds current = _renderers[index].bounds;
                    if (found)
                        bounds.Encapsulate(current);
                    else
                        bounds = current;
                    found = true;
                }
                return found;
            }
        }
    }
}
#endif

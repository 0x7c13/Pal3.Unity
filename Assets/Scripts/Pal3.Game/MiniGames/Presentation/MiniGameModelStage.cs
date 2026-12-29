// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Mv3;
    using Core.DataReader.Cvd;
    using Core.DataReader.Pol;
    using Rendering.Renderer;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.Pool;
    using UnityEngine.UIElements;

    internal sealed partial class MiniGameModelStage : IDisposable
    {
        private readonly MiniGameData _resources;
        private readonly ResourceCatalog _catalog;
        private readonly ResourceModelPreview _preview;
        private readonly Image _image;
        private Vector2 _viewSize, _offset;
        private readonly bool _fullViewport;
        private readonly MiniGameScreen _resolutionSource;

        internal MiniGameModelStage(MiniGameScreen screen, bool fullViewport = false, bool matchScreenResolution = false)
        {
            _resources = screen.Resources;
            _catalog = _resources.Catalog;
            _fullViewport = fullViewport;
            _resolutionSource = matchScreenResolution ? screen : null;
            try
            {
                _preview = ResourceModelPreview.CreateUnscaledPreview(_catalog);
                _image = UI.Toolkit.MenuPage.Add(fullViewport ? screen.Root : screen.Board,
                    new Image { scaleMode = ScaleMode.StretchToFill }, default);
                _image.SendToBack();
                ResizeView(fullViewport ? new Vector2(800, 600) : screen.BoardSize);
            }
            catch
            {
                _preview?.Dispose();
                throw;
            }
        }

        internal void MountScene(string archive) => _resources.MountScene(archive);

        internal void ResizeView(Vector2 size, Vector2 offset = default)
        {
            if (_viewSize == size && _offset == offset)
                return;
            _viewSize = size;
            _offset = offset;
            MiniGameScreen.Center(_image, offset, size);
        }

        internal bool GroundPoint(Vector2 point, out Vector3 world, float height = 0)
        {
            return _preview.GroundPoint(point / _viewSize + Vector2.one * .5f, out world, height);
        }

        internal Vector2 ProjectionNdc(Vector2 boardLocalPoint)
        {
            return (boardLocalPoint - _offset) * 2 / _viewSize;
        }

        internal void ProjectionRay(Vector2 ndc, out Vector3 eye, out Vector3 origin, out Vector3 direction)
        {
            _preview.ProjectionRay(ndc, out eye, out origin, out direction);
        }

        internal Vector3 PointScrToWorld(Vector2 ndc) => _preview.PointScrToWorld(ndc);

        internal void Remove(GameObject model) => _preview.ReleaseCompositeObject(model);

        internal bool Project(Vector3 world, out Vector2 point) => _preview.Project(world, out point);

        internal bool ProjectInsideDepth(Vector3 world, out Vector2 point) => _preview.ProjectInsideDepth(world, out point);

        internal GameObject AddCvd(string path)
        {
            GameObject model = _preview.CreateObject(path);
            _preview.SetHierarchicalModel(model, path, _resources.GetGameResourceFile<CvdFile>(path));
            _preview.HideFromRuntimeCameras();
            return model;
        }

        internal GameObject AddPol(string path)
        {
            ResourceEntry entry = _catalog.Find(path) ?? throw new FileNotFoundException(path);
            GameObject model = _preview.CreateObject(entry.Name);
            _preview.AddPolyModel(model, path, _resources.GetGameResourceFile<PolFile>(path));
            _preview.HideFromRuntimeCameras();
            return model;
        }

        internal static void SetVisible(GameObject model, bool visible)
        {
            // POL owns its meshes until disposal; disabling its GameObject releases those meshes.
            using var lease = ListPool<Renderer>.Get(out var renderers);
            model.GetComponentsInChildren(false, renderers);
            foreach (Renderer renderer in renderers)
                renderer.enabled = visible;
        }

        internal static Bounds Bounds(GameObject model)
        {
            using var lease = ListPool<Renderer>.Get(out var renderers);
            model.GetComponentsInChildren(false, renderers);
            if (renderers.Count == 0)
                return new Bounds(model.transform.position, Vector3.zero);

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Count; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        internal Character AddCharacter(string name, string action, string weapon) => new(this, name, action, weapon);

        private void RenderImage(Vector2Int size, Color? background = null)
        {
            _image.image = _preview.RenderIsolated(size.x, size.y, background);
            _image.visible = _image.image != null;
        }

        internal void Render(Vector3 position, Vector3 target, float fov)
        {
            _preview.SetCamera(position, target, fov);
            Vector2Int size = _resolutionSource?.ViewportPixels ??
                (_fullViewport ? new Vector2Int(800, 600) : new Vector2Int(960, 540));
            RenderImage(size);
#if PAL3A
            _preview.CaptureNativeRenderFrustum();
#endif
        }

#if PAL3
        internal void RenderSki(Vector3 position, Vector3 target)
        {
            if (!_fullViewport || _resolutionSource == null)
                throw new InvalidOperationException("Ski requires a screen-sized viewport.");
            Vector2Int size = _resolutionSource.ViewportPixels;
            // Keep the native 4:3 course visible. Widescreen adds horizontal coverage
            // without moving the skier or changing the distance visible ahead.
            float framingAspect = Mathf.Min(4f / 3, size.x / (float)size.y);
            _preview.SetCamera(position, target, Camera.HorizontalToVerticalFieldOfView(26, framingAspect));
            _preview.SetClipPlanes(2.5f, 300);
            RenderImage(size);
        }
#endif

#if PAL3A
        // Raw VIP model bounds are supplied in already-converted Unity units.
        // This plane/corner test is bounded P/Unity-compatible culling, not an
        // independent reconstruction of the unavailable A engine Attach body.
        internal bool BoxInsideLastNativeRender(Vector3 localCenter, Vector3 localSize, Matrix4x4 modelToWorld)
            => _preview.BoxInsideLastNativeRender(localCenter, localSize, modelToWorld);
#endif

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            DisposeNativeEffects();
#if PAL3A
            ClearNativeFrameShadow();
#endif
            _preview.Dispose();
            _image.RemoveFromHierarchy();
        }

        internal sealed class Character
        {
            private readonly MiniGameModelStage _stage;
            private readonly string _actor;
            private readonly string _weapon;
            private Mv3ModelRenderer _renderer;
            private string _action;
            private float _duration;
            private float _time;
            private float _opacity = 1;
            private Mv3File _model;
            private Mv3AnimationEvent[] _events;
            private readonly HashSet<string> _messages = new(StringComparer.OrdinalIgnoreCase);
            private int _nextEvent;
            private bool _loop = true;
            private bool? _visible;

            internal float Duration => _duration;

            internal Mv3File Model => _model;

            internal string Action => _action;

            internal bool Completed => !_loop && _time >= _duration;

            internal float PlaybackTime => _time;

            internal bool ConsumeEvent(string name) => _messages.Remove(name);

            internal float EventTime(string name) => _model.AnimationEvents.Where(evt =>
                string.Equals(evt.Name, name, StringComparison.OrdinalIgnoreCase)).Select(evt => evt.GameBoxTick / 4800f).DefaultIfEmpty(_duration).First();

            internal readonly GameObject Root;

            internal Character(MiniGameModelStage stage, string name, string action, string weapon)
            {
                _stage = stage;
                _actor = name;
                _weapon = weapon;
                Root = stage._preview.CreateObject(name);
                SetAction(action);
            }

            internal void SetAction(string action, bool restart = false, bool loop = true)
            {
                if (_action == action)
                {
                    _loop = loop;
                    if (restart)
                    {
                        _time = 0;
                        _nextEvent = 0;
                        _messages.Clear();
                    }
                    return;
                }
                string path = _stage._resources.ActionPath(_actor, action);
                Mv3File model = _stage._resources.GetGameResourceFile<Mv3File>(path);
                _renderer = _stage._preview.SetVertexModel(Root, path, model, _weapon,
                    _weapon == null ? null : _stage._resources.GetGameResourceFile<PolFile>(_weapon));
                _visible = null; // The new action owns different renderers.
                _renderer.SetOpacity(_opacity);
                _model = model;
                _events = model.AnimationEvents.OrderBy(evt => evt.GameBoxTick).ToArray();
                _duration = Math.Max(.001f, model.TotalGameBoxTicks / 4800f);
                _time = 0;
                _nextEvent = 0;
                _messages.Clear();
                _loop = loop;
                _action = action;
                _stage._preview.HideFromRuntimeCameras();
            }

            internal void SetVisible(bool visible)
            {
                if (_visible == visible)
                    return;
                MiniGameModelStage.SetVisible(Root, visible);
                _visible = visible;
            }

            internal void SetOpacity(float opacity)
            {
                _opacity = opacity;
                _renderer.SetOpacity(opacity);
            }

            internal bool TrySetAction(string action, bool restart = false, bool loop = true)
            {
                try
                {
                    _stage._resources.ActionPath(_actor, action);
                }
                catch (KeyNotFoundException)
                {
                    return false;
                }
                SetAction(action, restart, loop);
                return true;
            }

#if PAL3A
            private readonly HashSet<string> _missingNativeActions = new(StringComparer.OrdinalIgnoreCase);

            // Native MyMdl rejects absent action names without changing the
            // current model. Cache only those absent names for this actor, so
            // the Boss's legal genericz1/z3 attempts do not throw each frame.
            internal bool TrySetNativeAction(string action)
            {
                if (_missingNativeActions.Contains(action))
                    return false;
                if (TrySetAction(action))
                    return true;
                _missingNativeActions.Add(action);
                return false;
            }

            internal void SampleNative(float delta, float modelRate)
            {
                Sample((float)((double)delta * modelRate));
            }
#endif

#if PAL3
            internal void SampleNativeLoop(float delta)
            {
                // gbMVAction synthesizes OVER when a looping update crosses its
                // duration, even if the MV3 has no explicit animation events.
                if (delta > 0 && _time + delta >= _duration)
                    _messages.Add("over");
                Sample(delta);
            }

            internal void SetWeaponVisible(bool visible) => _renderer.SetWeaponVisibility(visible, visible);
#endif

            internal void Sample(float delta)
            {
                float next = _time + delta;
                while (_nextEvent < _events.Length && _events[_nextEvent].GameBoxTick / 4800f <= next)
                    _messages.Add(_events[_nextEvent++].Name);
                _time = _loop ? Mathf.Repeat(next, _duration) : Math.Min(next, _duration);
                if (_loop && next >= _duration)
                    _nextEvent = 0;
                _renderer.SampleAnimation(_time);
            }
        }
    }

}

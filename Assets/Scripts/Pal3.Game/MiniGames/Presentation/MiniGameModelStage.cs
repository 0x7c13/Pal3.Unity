// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Mv3;
    using Core.DataReader.Cvd;
    using Core.DataReader.Pol;
    using Rendering.Renderer;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class MiniGameModelStage : IDisposable
    {
        private readonly MiniGameData _resources;
        private readonly ResourceCatalog _catalog;
        private readonly ResourceModelPreview _preview;
        private readonly RawImage _image;

        internal MiniGameModelStage(MiniGameScreen screen)
        {
            _resources = screen.Resources;
            _catalog = _resources.Catalog;
            try
            {
                _preview = new ResourceModelPreview(_catalog, false);
                _image = MiniGameScreen.Rect("Game view", screen.Board, screen.Board.sizeDelta, Vector2.zero).gameObject.AddComponent<RawImage>();
                _image.raycastTarget = false;
            }
            catch
            {
                _preview?.Dispose();
                throw;
            }
        }

        internal void MountScene(string archive) => _resources.MountScene(archive);

        internal bool GroundPoint(Vector2 point, out Vector3 world, float height = 0)
        {
            return _preview.GroundPoint(point / _image.rectTransform.sizeDelta + Vector2.one * .5f, out world, height);
        }

        internal void Remove(GameObject model) => _preview.ReleaseCompositeObject(model);

        internal bool Project(Vector3 world, out Vector2 point) => _preview.Project(world, out point);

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
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
                renderer.enabled = visible;
        }

        internal static Bounds Bounds(GameObject model)
        {
            var renderers = model.GetComponentsInChildren<Renderer>();
            var bounds = new Bounds(model.transform.position, Vector3.zero);
            if (renderers.Length > 0)
            {
                bounds = renderers[0].bounds;
                foreach (Renderer renderer in renderers.Skip(1))
                    bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        internal Character AddCharacter(string name, string action, string weapon) => new(this, name, action, weapon);

        internal void Render(Vector3 position, Vector3 target, float fov)
        {
            _preview.SetCamera(position, target, fov);
            _image.texture = _preview.RenderIsolated(960, 540);
        }

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _preview.Dispose();
            MiniGameScreen.DestroyOwned(_image.gameObject);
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
            private Mv3File _model;

            internal float Duration => _duration;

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

            internal void SetAction(string action, bool restart = false)
            {
                if (_action == action)
                {
                    if (restart)
                        _time = 0;
                    return;
                }
                string path = _stage._resources.ActionPath(_actor, action);
                Mv3File model = _stage._resources.GetGameResourceFile<Mv3File>(path);
                _renderer = _stage._preview.SetVertexModel(Root, path, model, _weapon,
                    _weapon == null ? null : _stage._resources.GetGameResourceFile<PolFile>(_weapon));
                _model = model;
                _duration = Math.Max(.001f, model.TotalGameBoxTicks / 4800f);
                _time = 0;
                _action = action;
            }

            internal void SetOpacity(float opacity) => _renderer.SetOpacity(opacity);

            internal void Sample(float delta)
            {
                _time = Mathf.Repeat(_time + delta, _duration);
                _renderer.SampleAnimation(_time);
            }
        }
    }

}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
    using System.Collections.Generic;
    using BattleEditor;
    using Core.DataReader.Pol;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Game.Rendering.Material;
    using UnityEngine.SceneManagement;
    using Game.Effect.Runtime;
    using Game.Rendering.Renderer;
    using UnityEngine;
    using Object = UnityEngine.Object;

    public sealed partial class ResourceModelPreview
    {
        private GameObject _environment;
        private BattleWater _water;
        private BattleField _field;

        // One static Toon field per maze. Its own material pool and textures
        // must survive the preview camera, actors and effects that use it.
        internal sealed class BattleField : IDisposable
        {
            internal readonly PolFile Model;
            internal readonly PolyModelRenderer Renderer;
            internal readonly BattleSceneAppearance Appearance;
            internal readonly Dictionary<string, bool> Dependencies = new(StringComparer.OrdinalIgnoreCase);
            internal readonly GameMaterialManager Materials = new(new UnityMaterialFactory(), true, null);
            internal readonly Dictionary<string, (ITexture2D texture, bool alpha)> Textures = new(StringComparer.OrdinalIgnoreCase);

            internal BattleField(PolFile model, PolyModelRenderer renderer, BattleSceneAppearance appearance)
            {
                Appearance = appearance;
                Model = model;
                Renderer = renderer;
            }

            internal bool FitsBudget()
            {
                long remaining = 16 * 1024 * 1024;
                foreach (var entry in Textures.Values)
                {
                    var texture = (Texture2D)entry.texture.NativeObject;
                    remaining -= 4L * texture.width * texture.height;
                    if (remaining < 0)
                        return false;
                }
                return true;
            }

            public void Dispose() => Release(null);

            internal void Release(PreparedEnvironment prepared)
            {
                if (Renderer != null)
                {
                    Renderer.Dispose();
                    Object.DestroyImmediate(Renderer.gameObject);
                }
                Materials.Dispose();
                foreach (var pair in Textures)
                {
                    var texture = pair.Value.texture;
                    if (texture.NativeObject is Texture2D native && native != null && native != Texture2D.whiteTexture &&
                        prepared?.ReturnTexture(pair.Key, texture) != true)
                        Object.DestroyImmediate(native);
                }
                Textures.Clear();
            }
        }

        private void ReleaseField(bool keep)
        {
            var field = _field;
            if (field == null)
                return;
            _field = null;
            _environment = null;
            // Animated water and its camera bindings belong to the current battle.
            if (keep && PreparedEnvironment != null && field.Renderer != null &&
                field.Renderer.isActiveAndEnabled && field.FitsBudget())
            {
                field.Renderer.SuspendSceneModel();
                SceneManager.MoveGameObjectToScene(field.Renderer.gameObject, SceneManager.GetActiveScene());
                if (PreparedEnvironment.ReturnField(field))
                    return;
            }
            // Oversized fields still return their prepared textures.
            field.Release(PreparedEnvironment);
        }

        internal void SampleEnvironment(double seconds) => _water?.Sample(seconds);

        public PolyModelRenderer AddPolyModel(GameObject target, string resourcePath, PolFile model, string texture = null)
        {
            if (target == null || !target.transform.IsChildOf(Root.transform))
                throw new ArgumentException("The model must belong to this preview.", nameof(target));
            var renderer = target.AddComponent<PolyModelRenderer>();
            try
            {
                renderer.Render(model, new ModelTextures(this, DirectoryOf(resourcePath), texture), _materials,
                    isStaticObject: false, textureFactory: new UnityTextureFactory(), animateWater: false);
                _renderers.Add(renderer);
                return renderer;
            }
            catch
            {
                renderer.Dispose();
                Object.DestroyImmediate(renderer);
                throw;
            }
        }

        public void ReplaceEnvironment(ResourceEntry geometry, PolFile model, Func<int, int, PolSurfaceAppearance?> surfaceAppearance = null) =>
            ReplaceEnvironment(geometry, model, surfaceAppearance, null);

        internal void ReplaceBattleEnvironment(ResourceEntry geometry, PolFile model, BattleSceneAppearance appearance) =>
            ReplaceEnvironment(geometry, model, null, appearance);

        private void ReplaceEnvironment(ResourceEntry geometry, PolFile model,
            Func<int, int, PolSurfaceAppearance?> surfaceAppearance, BattleSceneAppearance appearance)
        {
            if (geometry == null || model == null)
                throw new ArgumentException("A preview environment requires its original geometry and resource paths.");
            bool cacheable = appearance != null && Application.isPlaying && UsesToonRendering && NativeLighting == null &&
                _environment == null && ReferenceEquals(PreparedEnvironment?.FindModel(geometry.Path), model);
            if (cacheable && PreparedEnvironment.TakeField(model) is { } saved)
            {
                // The editor replaces immutable profiles when the lighting asset changes.
                if (saved.Renderer != null && ReferenceEquals(saved.Appearance, appearance))
                {
                    foreach (var dependency in saved.Dependencies)
                        Dependencies[dependency.Key] = dependency.Value;
                    _field = saved;
                    _environment = saved.Renderer.gameObject;
                    SceneManager.MoveGameObjectToScene(_environment, _scene);
                    saved.Renderer.ResumeSceneModel(new GameEntity(Root));
                    _water = BattleWater.Bind(saved.Renderer, model, new ModelTextures(this, DirectoryOf(geometry.Path)), _catalog, geometry.Name);
                    return;
                }
                saved.Dispose();
            }

            surfaceAppearance ??= appearance?.ResolveSurfaces(model);
            BattleField field = null;
            GameObject candidate = NewObject("Battle environment " + geometry.Name, Root.transform);
            BattleWater water;
            var renderers = new List<IDisposable>();
            try
            {
                var poly = candidate.AddComponent<PolyModelRenderer>();
                if (cacheable)
                    field = new BattleField(model, poly, appearance);
                else
                    renderers.Add(poly);
                var textures = new ModelTextures(this, DirectoryOf(geometry.Path), field: field);
                poly.Render(model, textures, field?.Materials ?? _materials,
                    isStaticObject: true, textureFactory: new UnityTextureFactory(), animateWater: false, surfaceAppearance: surfaceAppearance);
                // Keep animated frames, material overrides and reflection targets local to this battle.
                var frames = field == null ? textures : new ModelTextures(this, DirectoryOf(geometry.Path));
                water = BattleWater.Bind(poly, model, frames, _catalog, geometry.Name);
            }
            catch
            {
                foreach (IDisposable renderer in renderers)
                    renderer.Dispose();
                if (field != null)
                    field.Dispose();
                else
                    Object.DestroyImmediate(candidate);
                throw;
            }
            if (_environment != null)
            {
                _water?.Dispose();
                if (_field != null)
                    ReleaseField(keep: false);
                else
                    ReleaseCompositeObject(_environment);
            }
            _field = field;
            _environment = candidate;
            _water = water;
            _renderers.AddRange(renderers);
        }

        public void SetEnvironmentRenderOrder(int order)
        {
            if (_environment == null)
                return;
            foreach (Renderer renderer in _environment.GetComponentsInChildren<Renderer>(true))
                renderer.sortingOrder = order;
        }

        // Composite objects have no entries in the stand-alone resource sampler.
        // Their renderers return materials to the shared owner and release meshes.
        public void ReleaseCompositeObject(GameObject target)
        {
            if (target == null || !target.transform.IsChildOf(Root.transform))
                throw new ArgumentException("The object must belong to this composite preview.", nameof(target));
            DisposeEffects(target);
            foreach (MonoBehaviour component in target.GetComponentsInChildren<MonoBehaviour>(true))
                if (component is IDisposable renderer && _renderers.Remove(renderer))
                    renderer.Dispose();
            Object.DestroyImmediate(target);
        }

        private static void DisposeEffects(GameObject root)
        {
            foreach (EffectPlayer player in root.GetComponentsInChildren<EffectPlayer>(true))
                player.Dispose();
            foreach (PortalEffectPlayer portal in root.GetComponentsInChildren<PortalEffectPlayer>(true))
                portal.Dispose();
        }
    }
}

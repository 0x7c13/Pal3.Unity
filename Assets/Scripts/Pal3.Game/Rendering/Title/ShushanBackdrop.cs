// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Title
{
    using System;
    using Core.Contract.Constants;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Renderer;
    using Renderer;
    using Scene;
    using Scene.Details;
    using Settings;
    using Toon;
    using Water;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using Object = UnityEngine.Object;

    // Only load scenery. Never install a room in SceneManager or activate any SCN script.
    internal sealed class ShushanBackdrop : IDisposable
    {
        private const int PreviewLayer = 30;
        private readonly GameObject _root = new("Title landscape");
        private UnityEngine.Camera _camera;
        private RenderTexture _target;

        private UnityEngine.Camera _fieldCamera;
        private bool _restoreLayer;

        internal void Load(GameResourceProvider resources, GameSettings settings)
        {
#if PAL3
            const string city = "q08";
            const string scene = "q08";
            Vector3 focus = new(-104.917f, 20f, -79.093f);
            Quaternion rotation = Quaternion.Euler(6, 85, 0);
            const float distance = 119;
#elif PAL3A
            const string city = "q02";
            const string scene = "q";
            Vector3 focus = new(-122.1f, 3.44f, 10.05f);
            Quaternion rotation = Quaternion.Euler(29, 134, 0);
            const float distance = 22.2f;
#endif
            var room = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(city, scene));
            var info = room.SceneInfo;
            string prefix = SceneBase.GetModelPrefix(info);
            var textures = resources.CreateTextureResourceProvider(CoreUtility.GetDirectoryName(prefix, CpkConstants.DirectorySeparatorChar));
            var materials = resources.GetMaterialManager();
            var model = GameEntityFactory.Create("Terrain", new GameEntity(_root));
            var terrain = model.AddComponent<PolyModelRenderer>();
            terrain.WaterRegistry = new WaterSurfaceRegistry();
            var pol = resources.GetGameResourceFile<PolFile>(prefix + ".pol");
            terrain.Render(pol, textures, materials, isStaticObject: true);
            terrain.BatchSceneShadows();
            if (resources.FileExists(prefix + ".cvd"))
            {
                var animated = model.AddComponent<CvdModelRenderer>();
                animated.Init(resources.GetGameResourceFile<CvdFile>(prefix + ".cvd"), textures, materials);
                animated.LoopAnimation(.2f);
            }
            // Placement data and wildlife use authored world coordinates. Only the title camera
            // should see the presentation layer, including when a script opens the title.
            _fieldCamera = Pal3.WorldCamera;
            _restoreLayer = _fieldCamera != null && (_fieldCamera.cullingMask & (1 << PreviewLayer)) != 0;
            if (_restoreLayer)
                _fieldCamera.cullingMask &= ~(1 << PreviewLayer);
            var cameraEntity = GameEntityFactory.Create("Title camera", new GameEntity(_root));
            _camera = cameraEntity.AddComponent<UnityEngine.Camera>();
            _camera.enabled = false;
            _camera.cullingMask = 1 << PreviewLayer;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.nearClipPlane = .3f;
            _camera.farClipPlane = 600f;
            _camera.backgroundColor = new Color(.54f, .8f, .92f);
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.transform.SetLocalPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
            if (info.SkyBox != 0)
            {
                var sky = resources.GetSkyBoxTextures((int)info.SkyBox);
                var material = materials.CreateSkyboxMaterial(sky[0], sky[1], sky[2], sky[3], sky[4], sky[5]);
#if PAL3
                var skybox = (Material)material.NativeObject;
                skybox.SetFloat("_Exposure", .81f);
                skybox.SetColor("_Tint", new Color(.50f, .49f, .505f));
#endif
                cameraEntity.AddComponent<SkyBoxRenderer>().Render(cameraEntity, material);
                _camera.clearFlags = CameraClearFlags.Skybox;
            }

            if (materials.UsesToonRendering)
            {
                var (lightRotation, tint, intensity) = ToonSceneLighting.Resolve((city, scene), info, false, false);
#if PAL3
                lightRotation = Quaternion.Euler(33, 55, 0);
#endif
                var key = ToonLighting.CreateKey(_root.transform, lightRotation, tint.ToUnityColor(), intensity,
                    settings.ToonRealtimeShadows ? settings.ToonShadowStrength : 0f);
                key.cullingMask = _camera.cullingMask;
#if PAL3
                var profile = new ToonLightingProfile(lightRotation, key.color, key.intensity, key.shadowStrength,
                    characterFill: .9f, contrast: .25f, bakedStrength: .48f, contactStrength: 1.25f, night: false, indoors: false);
                ToonCameraLighting.AttachPreview(_camera, profile, settings);
#elif PAL3A
                ToonCameraLighting.Attach(_camera, settings).SetScene(_root, false, false);
#endif
                SceneDetailLayer details = settings.ToonSceneDetails ? AttachDetails(resources, room, pol, terrain) : null;
                if (settings.ToonWaterQuality != WaterQuality.Off && terrain.WaterRegistry.Count > 0)
                {
                    var water = WaterSceneStyle.Resolve((city, scene), tint.ToUnityColor(), false, false);
                    model.GetComponent<CvdModelRenderer>()?.SetWaterfalls(
                        water.ForSurface(WaterMaterialStyle.DefaultPalette, 0), terrain.WaterRegistry);
                    var preview = new WaterPreviewScene(_root.transform, terrain.transform, details, water);
                    _camera.GetUniversalAdditionalCameraData();
                    _camera.gameObject.AddComponent<WaterReflectionController>().Bind(settings, terrain.WaterRegistry, preview);
                }
            }
            foreach (var child in _root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = PreviewLayer;
        }

        private SceneDetailLayer AttachDetails(GameResourceProvider resources, ScnFile room, PolFile pol, PolyModelRenderer terrain)
        {
            var packs = ScenePackStore.Current;
            if (!packs.HasCapabilities)
                return null;
            try
            {
                var info = room.SceneInfo;
                var nav = resources.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath(info.CityName, info.Model));
                var plan = new ScenePackPlan(info, nav.Layers.Length, packs.Active());
                if (!plan.HasEffects)
                    return null;

                var builder = new SceneDetailBuilder(terrain, room, nav, pol);
                var layer = builder.Build(_root.transform, plan, null, _camera, indoors: false, night: false, preview: true);
                layer.gameObject.SetActive(true);
                return layer;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Title scene details unavailable: {error.Message}");
                return null;
            }
        }

        internal RenderTexture Resize(int width, int height)
        {
            float aspect = (float)width / height;
            int limit = SystemInfo.maxTextureSize;
            float scale = Mathf.Min(1f, Mathf.Min(limit, 3840) / (float)width, Mathf.Min(limit, 1440) / (float)height);
            int w = Mathf.Max(1, Mathf.RoundToInt(width * scale));
            int h = Mathf.Max(1, Mathf.RoundToInt(height * scale));
            if (_target != null && _target.width == w && _target.height == h && _target.IsCreated())
                return _target;
            var next = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "Shushan title" };
            if (!next.Create())
            {
                Object.Destroy(next);
                if (_target != null && _target.IsCreated())
                    return _target;
                throw new InvalidOperationException("Unable to allocate the title render texture.");
            }

            ReleaseTarget();
            _target = next;
            _camera.targetTexture = _target;
#if PAL3
            // Keep the tower and both chains in frame on narrower screens.
            float widthScale = Mathf.Max(1f, (16f / 9f) / aspect);
            _camera.fieldOfView = Mathf.Min(68f, 2f * Mathf.Atan(Mathf.Tan(17f * Mathf.Deg2Rad) * widthScale) * Mathf.Rad2Deg);
#elif PAL3A
            const float fov = 41f;
            _camera.fieldOfView = Mathf.Clamp(fov * Mathf.Max(1f, 1.05f / aspect), fov, 68f);
#endif
            _camera.enabled = true;
            return _target;
        }

        private void ReleaseTarget()
        {
            if (_target == null)
                return;
            if (_camera != null)
                _camera.targetTexture = null;
            _target.Release();
            Object.Destroy(_target);
            _target = null;
        }

        public void Dispose()
        {
            if (_root != null)
                _root.SetActive(false);
            if (_restoreLayer && _fieldCamera != null)
                _fieldCamera.cullingMask |= 1 << PreviewLayer;
            _restoreLayer = false;
            ReleaseTarget();
            Object.Destroy(_root);
        }
    }
}

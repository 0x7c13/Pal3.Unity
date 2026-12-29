// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Toon
{
    using Engine.Services;
    using Scene;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Camera = UnityEngine.Camera;

    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ToonCameraLighting : MonoBehaviour
    {
        private static readonly int CharacterLightingId = Shader.PropertyToID("_Pal3ToonCharacterLighting");

        private static readonly int NightFireBoostId = Shader.PropertyToID("_Pal3ToonNightFireBoost");

        private static readonly int SceneLightingId = Shader.PropertyToID("_Pal3ToonSceneLighting");
        private static readonly int EffectStrengthsId = Shader.PropertyToID("_Pal3ToonEffectStrengths");

        private Camera _camera;
        private GameSettings _settings;
        private Object _scene;
        private bool _night;
        private bool _indoors;
        private ToonLightingProfile? _preview;

        private float ContactStrength
        {
            get
            {
                if (_settings?.ToonContactShadows == false)
                {
                    return 0f;
                }

                // Standalone previews have their own lighting profile and no game settings.
                return _preview?.ContactStrength ?? (_settings != null ? 1.25f : 0f);
            }
        }

        internal bool ContactShadowsEnabled => ContactStrength > 0f;

        public static ToonCameraLighting Attach(Camera camera, GameSettings settings)
        {
            if (!camera.TryGetComponent(out ToonCameraLighting lighting))
            {
                lighting = camera.gameObject.AddComponent<ToonCameraLighting>();
            }

            lighting._settings = settings;
            lighting._preview = null;
            lighting.enabled = true;
            return lighting;
        }

        public static ToonCameraLighting AttachPreview(Camera camera) => AttachPreview(camera, ToonLightingProfile.Default);

        public static ToonCameraLighting AttachPreview(Camera camera, ToonLightingProfile profile, GameSettings settings = null)
        {
            profile.Validate();
            // An editor preview owns its lighting independently of saved game
            // preferences and of other cameras rendered by the Editor.
            ToonCameraLighting lighting = Attach(camera, settings);
            lighting._preview = profile;
            lighting.SetScene(camera, profile.Night, profile.Indoors);
            return lighting;
        }

        internal void SetScene(Object scene, bool night, bool indoors)
        {
            _scene = scene;
            _night = night;
            _indoors = indoors;
        }

        internal void ClearScene(Object scene)
        {
            if (_scene == scene)
                _scene = null;
        }

        public void Detach()
        {
            _settings = null;
            _scene = null;
            _preview = null;
            enabled = false;
        }

        private void OnEnable()
        {
            _camera = GetComponent<Camera>();
            RenderPipelineManager.beginCameraRendering += ApplyLightingSettings;
            RenderPipelineManager.endCameraRendering += ClearLightingSettings;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= ApplyLightingSettings;
            RenderPipelineManager.endCameraRendering -= ClearLightingSettings;
        }

        private void ClearLightingSettings(ScriptableRenderContext context, Camera camera)
        {
            if (WorldSnapshotRenderer.SceneCamera(camera) != _camera)
                return;
            Shader.SetGlobalFloat(CharacterLightingId, 0f);
            Shader.SetGlobalFloat(NightFireBoostId, 0f);
            Shader.SetGlobalVector(SceneLightingId, Vector4.zero);
            Shader.SetGlobalVector(EffectStrengthsId, Vector4.zero);
        }

        private static float? PreviewStrength(float? authored, bool? enabled, float? strength, float baseline, float maximum)
        {
            if (!authored.HasValue || !enabled.HasValue)
                return authored;
            // Retain scene calibration at default preferences, while honoring runtime controls.
            return enabled.Value ? Mathf.Clamp(authored.Value * strength.Value / baseline, 0f, maximum) : 0f;
        }

        private void ApplyLightingSettings(ScriptableRenderContext context, Camera camera)
        {
            if (WorldSnapshotRenderer.SceneCamera(camera) == _camera)
            {
                float character = _settings == null
                    ? _preview?.CharacterFill ?? 0f
                    : PreviewStrength(_preview?.CharacterFill, true, _settings.ToonCharacterLightingStrength, .9f, 1f) ?? _settings.ToonCharacterLightingStrength;
                float contrast = PreviewStrength(_preview?.Contrast, _settings?.ToonEnvironmentContrast, _settings?.ToonEnvironmentContrastStrength, 1f, 1f) ?? (_settings?.ToonEnvironmentContrast == true ? _settings.ToonEnvironmentContrastStrength : 0f);
                float baked = PreviewStrength(_preview?.BakedStrength, _settings?.ToonBakedShadows, _settings?.ToonBakedShadowStrength, .65f, 1f) ?? (_settings?.ToonBakedShadows == true ? _settings.ToonBakedShadowStrength : 0f);
                Shader.SetGlobalFloat(CharacterLightingId, character);
                Shader.SetGlobalFloat(NightFireBoostId,
                    _scene != null && _night && _settings != null ? 1f : 0f);
                Shader.SetGlobalVector(SceneLightingId, new Vector4(
                    _scene != null && _night ? 1f : 0f,
                    _scene != null && _indoors ? 1f : 0f,
                    _scene != null ? contrast : 0f,
                    _scene is GameScene ? (float)GameTimeProvider.Instance.TimeSinceStartup : 0f));
                Shader.SetGlobalVector(EffectStrengthsId, new Vector4(
                    ContactStrength, baked, 0f, 0f));
            }
        }
    }
}

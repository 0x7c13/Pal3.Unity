// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Pol;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Material;
    using Rendering.Renderer;
    using Runtime;
    using UnityEngine;

    [DefaultExecutionOrder(WorldEffectStrokes.AfterCamera)]
    public sealed class FireEffect : GameEntityScript, IEffect
    {
        public IGameEntity EffectGameEntity { get; private set; }

        public FireEffectType FireEffectType { get; private set; }

        private NativeWorldFireRenderer _renderer;
        private PolyModelRenderer _sceneObjectRenderer;

        private ModernCanvas _strokes;
        private Scene.SceneManager _scenes;
        private NativeWorldFireProfile _profile;
        private float _time, _nextDraw;

        protected override void OnDisableGameEntity() => Dispose();

        public void Init(GameResourceProvider resourceProvider, uint effectParameter)
        {
            // Replacing this Unity effect creates a new owner generation. This
            // does not claim arbitrary native Clear/Init preserves no clock debt.
            Dispose();
            NativeWorldFireProfile profile = NativeWorldFireProfile.From(effectParameter);
            FireEffectType = (FireEffectType)effectParameter;
            try
            {
                if (!string.IsNullOrEmpty(profile.ModelPath))
                {
                    PolFile model = resourceProvider.GetGameResourceFile<PolFile>(profile.ModelPath);
                    ITextureResourceProvider textures = resourceProvider.CreateTextureResourceProvider(
                        CoreUtility.GetDirectoryName(profile.ModelPath, CpkConstants.DirectorySeparatorChar));
                    IMaterialManager materials = resourceProvider.GetMaterialManager();
                    _sceneObjectRenderer = GameEntity.AddComponent<PolyModelRenderer>();
                    _sceneObjectRenderer.Render(model, textures, materials, isStaticObject: false);
                }
                EffectGameEntity = GameEntityFactory.Create(
                    $"Effect_{GraphicsEffectType.Fire}_{FireEffectType}", GameEntity, worldPositionStays: false);
                EffectGameEntity.Transform.LocalPosition = profile.Anchor.ToUnityPosition();
                EffectGameEntity.Transform.LocalScale = Vector3.one;
                _renderer = EffectGameEntity.AddComponent<NativeWorldFireRenderer>();
                _renderer.Init(resourceProvider, profile);
                _strokes = WorldEffectStrokes.Create(gameObject, resourceProvider.EffectResources);
                if (_strokes != null)
                {
                    _profile = profile;
                    _scenes = ServiceLocator.GetExisting<Scene.SceneManager>();
                    Vector3 position = transform.position;
                    _time = Mathf.Repeat(position.x * .67f + position.z * .31f, 12f);
                    _nextDraw = _time;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void LateUpdate()
        {
            if (_strokes == null || _scenes?.IsOverworldSuspendedForBattle == true || GameTimeProvider.Instance.IsPaused)
                return;

            float delta = GameTimeProvider.Instance.DeltaTime;
            if (delta > 0 && Time.deltaTime > 0)
                AdvanceStrokes(delta);
        }

        internal void AdvanceStrokes(float delta)
        {
            if (_strokes == null)
                return;

            _time += delta;
            if (_time < _nextDraw)
                return;

            Camera camera = Camera.main;
            if (!camera)
                return;

            // Scene rotation changes the view matrix, and lamps can offset the flame from their base.
            float distance = camera.worldToCameraMatrix.MultiplyPoint3x4(_renderer.transform.position).magnitude;
            float range = _profile.IsLampOrCandle ? 31f : 62f;
            float visibility = Mathf.Clamp01((range - distance) / (range * .27f));
            if (visibility > 0 || _strokes.Count != 0)
                WorldEffectStrokes.Flame(_strokes, camera, _profile, _time, visibility);
            _nextDraw = _time + (visibility > 0 ? 1f / 30f : .2f);
        }

        public void Dispose()
        {
            try
            {
                _strokes?.Dispose();
                _strokes = null;
                if (_renderer != null)
                {
                    _renderer.Dispose();
                    _renderer.Destroy();
                    _renderer = null;
                }
            }
            finally
            {
                try
                {
                    if (_sceneObjectRenderer != null)
                    {
                        _sceneObjectRenderer.Dispose();
                        _sceneObjectRenderer.Destroy();
                        _sceneObjectRenderer = null;
                    }
                }
                finally
                {
                    if (EffectGameEntity != null)
                    {
                        EffectGameEntity.Destroy();
                        EffectGameEntity = null;
                    }
                }
            }
        }
    }
}

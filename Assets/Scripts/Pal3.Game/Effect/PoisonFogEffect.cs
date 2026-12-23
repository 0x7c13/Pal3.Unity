// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;
    using System.Collections;
    using Core.DataReader.Data;
    using Data;
    using Engine.Core.Implementation;
    using Engine.Services;
    using Runtime;
    using UnityEngine;

    [DefaultExecutionOrder(WorldEffectStrokes.AfterCamera)]
    public sealed class PoisonFogEffect : GameEntityScript, IEffect
    {
        private Scene.SceneManager _scenes;

        internal static Bounds CollisionBounds => new(new Vector3(0, 2, 0), new Vector3(3, 2.4f, 2.4f));

        private ParticleNode _particles;
        private ModernCanvas _strokes;
        private int _dissipatingCount;
        private float _time, _accumulator;

        public void Init(GameResourceProvider resourceProvider, uint effectParameter)
        {
            Dispose();
            _time = _accumulator = 0;
            resourceProvider.Effects.TrackSceneEffect(GameEntity);
            _scenes = ServiceLocator.Instance.Get<Scene.SceneManager>();
            var definition = new EffectDefinition
            {
                ParticleFileName = @"effect\gbParticle\poisonfog.par",
                InitSize = 32,
                InitColor = uint.MaxValue,
            };
            var root = new GameObject("Poison fog particles") { hideFlags = HideFlags.DontSave };
            root.transform.SetParent((UnityEngine.Transform)Transform.NativeObject, false);
            _particles = new ParticleNode(root, definition, Array.Empty<EffectTask>(),
                Vector3.zero, 0, resourceProvider.EffectResources, 1, null, continuous: true, sceneEffect: true);
            _strokes = WorldEffectStrokes.Create(gameObject, resourceProvider.EffectResources);
            _dissipatingCount = 0;
        }

        private void Update()
        {
            if (_scenes.IsOverworldSuspendedForBattle || GameTimeProvider.Instance.IsPaused)
                return;
            AdvanceParticles(GameTimeProvider.Instance.DeltaTime);
        }

        private void LateUpdate()
        {
            if (_strokes != null && !_scenes.IsOverworldSuspendedForBattle && !GameTimeProvider.Instance.IsPaused)
                DrawStrokes();
        }

        internal void Advance(float delta)
        {
            AdvanceParticles(delta);
            DrawStrokes();
        }

        private void AdvanceParticles(float delta)
        {
            if (_particles == null)
                return;

            _accumulator += delta;
            while (_accumulator >= .02f)
            {
                _time += .02f;
                _particles.Step(_time, .02f);
                _accumulator -= .02f;
            }
            _particles.Render(Camera.main);
        }

        private void DrawStrokes()
        {
            if (_strokes != null && _particles != null)
            {
                float density = _dissipatingCount > 0 ? Mathf.Clamp01((float)_particles.QuadCount / _dissipatingCount)
                    : Mathf.Clamp01(_time * 2f);
                WorldEffectStrokes.Fog(_strokes, Camera.main, _time, density);
            }
        }

        internal IEnumerator DissipateAsync()
        {
            _dissipatingCount = Mathf.Max(1, _particles?.QuadCount ?? 0);
            _particles?.StopEmission();
            while (_particles != null && _particles.QuadCount != 0)
                yield return null;
        }

        public void Dispose()
        {
            _strokes?.Dispose();
            _strokes = null;
            _particles?.Dispose();
            _particles = null;
        }

        protected override void OnDisableGameEntity() => Dispose();
    }
}

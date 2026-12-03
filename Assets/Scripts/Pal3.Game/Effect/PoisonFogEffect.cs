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

    public sealed class PoisonFogEffect : GameEntityScript, IEffect
    {
        private Scene.SceneManager _scenes;

        internal static Bounds CollisionBounds => new(new Vector3(0, 2, 0), new Vector3(3, 2.4f, 2.4f));

        private ParticleNode _particles;
        private float _time, _accumulator;

        public void Init(GameResourceProvider resourceProvider, uint effectParameter)
        {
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
        }

        private void Update()
        {
            if (_scenes.IsOverworldSuspendedForBattle)
                return;
            _accumulator += GameTimeProvider.Instance.DeltaTime;
            while (_particles != null && _accumulator >= .02f)
            {
                _time += .02f;
                _particles.Step(_time, .02f);
                _accumulator -= .02f;
            }
            _particles?.Render(Camera.main);
        }

        internal IEnumerator DissipateAsync()
        {
            _particles?.StopEmission();
            while (_particles != null && _particles.QuadCount != 0)
                yield return null;
        }

        public void Dispose()
        {
            _particles?.Dispose();
            _particles = null;
        }

        protected override void OnDisableGameEntity() => Dispose();
    }
}

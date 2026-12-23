// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using Core.DataReader.Pol;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
    using Runtime;
    using UnityEngine;

    [DefaultExecutionOrder(WorldEffectStrokes.AfterCamera)]
    public sealed class SavingPointEffect : GameEntityScript, IEffect
    {
        private Scene.SceneManager _scenes;

        internal static Bounds CollisionBounds => new(Vector3.zero, new Vector3(2.4f, 3f, 2.4f));

        private IGameEntity _stone, _discEntity, _coneEntity;
        private PolyModelRenderer _stoneRenderer;
        private EffectMeshBuffer _disc, _cone;
        private ModernCanvas _strokes;
        private float _time;

        public void Init(GameResourceProvider resourceProvider, uint effectParameter)
        {
            Dispose();
            resourceProvider.Effects.TrackSceneEffect(GameEntity);
            _scenes = ServiceLocator.Instance.Get<Scene.SceneManager>();
            EffectResources resources = resourceProvider.EffectResources;
            _discEntity = GameEntityFactory.Create("Save point disc", GameEntity, worldPositionStays: false);
            _coneEntity = GameEntityFactory.Create("Save point cone", GameEntity, worldPositionStays: false);
            _disc = new EffectMeshBuffer((GameObject)_discEntity.NativeObject, resources.Material(@"effect\save.tga", true, false, 2));
            _cone = new EffectMeshBuffer((GameObject)_coneEntity.NativeObject, resources.Material(@"effect\ray.tga", true, false, 2));
            _stone = GameEntityFactory.Create("Save point stone", GameEntity, worldPositionStays: false);
            _stoneRenderer = _stone.AddComponent<PolyModelRenderer>();
            _stoneRenderer.Render(resourceProvider.GetGameResourceFile<PolFile>(@"basedata.cpk\effect\stone.pol"),
                resources.ModelTextureProvider(@"effect\stone.pol"), resourceProvider.GetMaterialManager(), isStaticObject: false);
            _strokes = WorldEffectStrokes.Create(gameObject, resources);
            Sample(0f);
        }

        internal void Sample(float time)
        {
            if (_disc == null)
                return;
            _time = time;
            Quaternion rotation = Quaternion.AngleAxis(-time * Mathf.Rad2Deg, Vector3.up);
            Vector3 P(float x, float y, float z) => EffectNode.UnityPosition(rotation * new Vector3(x, y, z));
            _disc.Clear();
            _disc.Quad(P(-30, 3, -30), P(-30, 3, 30), P(30, 3, 30), P(30, 3, -30), Vector2.zero, Vector2.one, Color.white);
            _disc.Upload();
            _cone.Clear();
            const int sides = 12;
            Vector3 C(int index, float radius, float y)
            {
                float angle = index * Mathf.PI * 2f / sides;
                return P(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
            }
            for (int i = 0; i < sides; i++)
                _cone.Quad(C(i, 24, 1), C(i + 1, 24, 1), C(i + 1, 40, 51), C(i, 40, 51),
                    new Vector2(i / 3f, 0), new Vector2((i + 1) / 3f, .94f), new Color32(245, 188, 28, 255));
            _cone.Upload();
            _stone.Transform.LocalPosition = Vector3.up * ((25f + 8f * Mathf.Sin(time * 3f)) / 20f);
            _stone.Transform.LocalRotation = Quaternion.AngleAxis(time * 3f, Vector3.up);
            if (_strokes != null)
                WorldEffectStrokes.SavePoint(_strokes, Camera.main, time, _stone.Transform.LocalPosition);
        }

        private void LateUpdate()
        {
            if (!_scenes.IsOverworldSuspendedForBattle && !GameTimeProvider.Instance.IsPaused)
                Sample(_time + GameTimeProvider.Instance.DeltaTime);
        }

        public void Dispose()
        {
            _strokes?.Dispose();
            _strokes = null;
            _disc?.Dispose();
            _cone?.Dispose();
            _disc = _cone = null;
            if (_stoneRenderer != null)
            {
                _stoneRenderer.Dispose();
                _stoneRenderer.Destroy();
                _stoneRenderer = null;
            }
            _stone?.Destroy();
            _discEntity?.Destroy();
            _coneEntity?.Destroy();
            _stone = _discEntity = _coneEntity = null;
        }

        protected override void OnDisableGameEntity() => Dispose();
    }
}

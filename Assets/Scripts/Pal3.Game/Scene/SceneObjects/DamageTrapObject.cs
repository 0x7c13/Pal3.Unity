// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.DataReader.Pol;
    using Rendering.Renderer;
    using Engine.Core.Implementation;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.Arrow)]
    [ScnSceneObject(SceneObjectType.FallableWeapon)]
    [ScnSceneObject(SceneObjectType.ColdWeapon)]
    public sealed class DamageTrapObject : SceneObject
    {
        private TilemapTriggerController _trigger;
        private SceneDamageTrapController _motion;
        private IGameEntity _projectile;
        private PolyModelRenderer _projectileRenderer;

        public DamageTrapObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity entity = base.Activate(resourceProvider, tintColor);
            _motion = entity.AddComponent<SceneDamageTrapController>();
            if (ObjectInfo.Type == SceneObjectType.Arrow)
            {
                string path = ModelFileVirtualPath[..^4] + "A.pol";
                _projectile = GameEntityFactory.Create("Trap arrow", entity, worldPositionStays: false);
                _projectileRenderer = _projectile.AddComponent<PolyModelRenderer>();
                _projectileRenderer.Render(resourceProvider.GetGameResourceFile<PolFile>(path),
                    resourceProvider.CreateTextureResourceProvider(Core.Utilities.CoreUtility.GetDirectoryName(path,
                        Core.DataReader.Cpk.CpkConstants.DirectorySeparatorChar)), resourceProvider.GetMaterialManager(),
                    isStaticObject: false, tintColor);
                _motion.Initialize(this, _projectile, _projectileRenderer.GetMeshBounds());
            }
            else
                _motion.Initialize(this, entity, GetMeshBounds());
            if (ObjectInfo.Type != SceneObjectType.ColdWeapon)
            {
                _trigger = entity.AddComponent<TilemapTriggerController>();
                _trigger.Init(ObjectInfo.TileMapTriggerRect, ObjectInfo.LayerIndex);
                _trigger.OnPlayerActorEntered += OnEntered;
            }
            return entity;
        }

        private void OnEntered(object sender, (int x, int y) tile) => _motion.TryStart();

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (ObjectInfo.Type == SceneObjectType.ColdWeapon)
            {
                if ((ctx.InitObjectId != ObjectInfo.Id || !ctx.StartedByPlayer) && ObjectInfo.Parameters[0] == 1)
                {
                    FlipAndSaveSwitchState();
                    _motion.RefreshBlocking();
                }
            }
            else
                _motion.TryStart();
            yield break;
        }

        public override void Deactivate()
        {
            if (_trigger != null)
            {
                _trigger.OnPlayerActorEntered -= OnEntered;
                _trigger.Destroy();
                _trigger = null;
            }
            if (_motion != null)
            {
                _motion.Dispose();
                _motion.Destroy();
                _motion = null;
            }
            if (_projectileRenderer != null)
            {
                _projectileRenderer.Dispose();
                _projectileRenderer.Destroy();
                _projectileRenderer = null;
            }
            _projectile?.Destroy();
            _projectile = null;
            base.Deactivate();
        }
    }
}
#endif

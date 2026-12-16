// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Actor.Controllers;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.Impulsive)]
    public sealed class ImpulsiveObject : SceneObject
    {
        private const float HIT_ANIMATION_DURATION = 0.5f;

        private IGameEntity _subObjectGameEntity;
        private ImpulsiveMechanismSubObjectController _subObjectController;

        private bool _isDuringInteraction;

        public ImpulsiveObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            Color subObjectTintColor = tintColor;

            #if PAL3
            // Fix the color(texture) issue of impulsive mechanism in M11-2 which uses _r.pol as the main model
            if (string.Equals(ModelFileVirtualPath, @"M11.cpk\2\_r.pol", StringComparison.OrdinalIgnoreCase))
            {
                tintColor = new Color(0.9f, 0.45f, 0f, 0.1f);
            }
            #endif

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Native type 13 renders both pieces with yaw only, unlike ordinary objects.
            if (!IsActivatingForDisplay)
                sceneObjectGameEntity.Transform.Rotation = new GameBoxVector3(0f,
                    ObjectInfo.GameBoxYRotation, 0f).ToUnityQuaternion();

            _subObjectGameEntity = GameEntityFactory.Create($"Object_{ObjectInfo.Id}_{ObjectInfo.Type}_SubObject",
                sceneObjectGameEntity, worldPositionStays: false);

            string subObjectModelPath = ModelFileVirtualPath.Insert(ModelFileVirtualPath.LastIndexOf('.'), "a");
            PolFile polFile = resourceProvider.GetGameResourceFile<PolFile>(subObjectModelPath);
            ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(subObjectModelPath, CpkConstants.DirectorySeparatorChar));
            PolyModelRenderer subObjectModelRenderer = _subObjectGameEntity.AddComponent<PolyModelRenderer>();
            subObjectModelRenderer.Render(polFile,
                textureProvider,
                resourceProvider.GetMaterialManager(),
                isStaticObject: false,
                subObjectTintColor);

            _subObjectController = _subObjectGameEntity.AddComponent<ImpulsiveMechanismSubObjectController>();
            _subObjectController.Init(subObjectModelRenderer.GetMeshBounds());
            _subObjectController.OnPlayerActorHit += OnPlayerActorHit;
            return sceneObjectGameEntity;
        }

        private void OnPlayerActorHit(object sender, IGameEntity playerActorGameEntity)
        {
            if (_isDuringInteraction || ServiceLocator.Instance.Get<GameStateManager>().GetCurrentState() != GameState.Gameplay)
                return;

            // Native type 13 shares the party damage timer with arrows. Its own
            // interaction already handles the hit animation and displacement.
            if (ServiceLocator.Instance.Get<SceneManager>().IsOverworldSuspendedForBattle ||
                !SceneDamageTrapController.TryDamageParty(_subObjectController.Clock,
                    playerActorGameEntity, 5, react: false))
                return;

            _isDuringInteraction = true;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            PlaySfx("wb002");

            ctx.PlayerActorGameEntity.GetComponent<ActorActionController>()
                .PerformAction(ActorActionType.BeAttack, true, 1);

            Vector3 targetPosition = ctx.PlayerActorGameEntity.Transform.Position +
                                     (_subObjectGameEntity.Transform.Forward * 6f) + Vector3.up * 2f;

            yield return ctx.PlayerActorGameEntity.Transform.MoveAsync(targetPosition,
                HIT_ANIMATION_DURATION);

            ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>().SetNavLayer(ObjectInfo.Parameters[2]);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(ActorConstants.PlayerActorVirtualID,
                    ObjectInfo.Parameters[0],
                    ObjectInfo.Parameters[1]));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(1));

            _isDuringInteraction = false;
        }

        public override void Deactivate()
        {
            if (_subObjectController != null)
            {
                _subObjectController.OnPlayerActorHit -= OnPlayerActorHit;
                _subObjectController.Destroy();
                _subObjectController = null;
            }

            if (_subObjectGameEntity != null)
            {
                _subObjectGameEntity.Destroy();
                _subObjectGameEntity = null;
            }

            base.Deactivate();
        }
    }

    internal sealed class ImpulsiveMechanismSubObjectController : GameEntityScript
    {
        public event EventHandler<IGameEntity> OnPlayerActorHit;

        private BoundsTriggerController _triggerController;
        private UnityEngine.BoxCollider _collider;
        private SceneManager _sceneManager;
        private GameStateManager _states;
        private float _phase;

        internal SceneTrapDamageClock Clock
        {
            get; private set;
        }

        public void Init(Bounds bounds)
        {
            _sceneManager = ServiceLocator.Instance.Get<SceneManager>();
            _states = ServiceLocator.Instance.Get<GameStateManager>();
            Clock = SceneTrapDamageClock.ForScene(_sceneManager);
            _triggerController = GameEntity.AddComponent<BoundsTriggerController>();
            _triggerController.SetBounds(bounds, true);
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;
            _collider = GameEntity.GetComponent<UnityEngine.BoxCollider>();
            _phase = RandomGenerator.Range(0, 300) / 100f;
            UpdatePose();
        }

        private void Update()
        {
            if (_triggerController == null)
                return;
            float deltaTime = GameTimeProvider.Instance.DeltaTime;
            if (_sceneManager.IsOverworldSuspendedForBattle || deltaTime <= 0f)
            {
                _collider.enabled = false;
                return;
            }
            _phase += deltaTime * 1.4f;
            UpdatePose();
        }

        private void UpdatePose()
        {
            // SceneObj type 13: pos - (clamp(200*sin(t), -60, 60) - 30) * forward.
            // Keep the complete displacement local to the authored pedestal. A world-Z
            // assignment here turns its world position into a permanent lateral offset.
            float stroke = 200f * MathF.Sin(_phase);
            float displacement = (30f - Math.Clamp(stroke, -60f, 60f)) /
                UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            Transform.LocalPosition = Vector3.forward * displacement;
            // Native collision is disabled while fully withdrawn on the positive half-cycle.
            // A character can stay inside the next ram during the shared cooldown.
            // Re-enable contact when damage becomes available so Enter is delivered again.
            _collider.enabled = stroke <= 60f && Clock.Ready && _states.GetCurrentState() == GameState.Gameplay;
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            // Physics can report Enter before Update sees the menu or battle.
            // Re-arm on resume even if the player never leaves the trigger.
            if (_sceneManager.IsOverworldSuspendedForBattle || _states.GetCurrentState() != GameState.Gameplay ||
                GameTimeProvider.Instance.IsPaused)
            {
                _collider.enabled = false;
                return;
            }
            OnPlayerActorHit?.Invoke(sender, playerActorGameEntity);
        }

        protected override void OnDisableGameEntity()
        {
            if (_triggerController != null)
            {
                _triggerController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _triggerController.Destroy();
                _triggerController = null;
            }
            _collider = null;
        }
    }
}

#endif

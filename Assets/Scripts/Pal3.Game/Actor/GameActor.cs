// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor
{
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Extensions;
    using GameSystems.Team;

    public sealed class GameActor : ActorBase
    {
        private const float DEFAULT_ROTATION_SPEED = 20f;

        public ScnNpcInfo Info { get; }

        private int? _noTurnOverride;
        public int NoTurn => _noTurnOverride ?? (int)Info.NoTurn;
        public bool IsNoTurnChanged => _noTurnOverride.HasValue;
        public void SetNoTurn(int noTurn) => _noTurnOverride = noTurn;

#if PAL3
        internal (float CenterZ, float Radius)? ColliderOverride
        {
            get; set;
        }

        internal bool TurnsForInteraction => NoTurn == 0 && !Scene.ScenePatch.KeepsFacing(Name);
#elif PAL3A
        internal bool TurnsForInteraction => NoTurn == 0;
#endif

        private uint? _overwrittenScriptId;
        private uint? _overwrittenMoveSpeed;

        private readonly PlayerProgressManager _progress;

        internal int WeaponActorId
        {
            get;
        }

        public GameActor(GameResourceProvider resourceProvider, ScnNpcInfo npcInfo, PlayerProgressManager progress = null,
            PlayerActorId? weaponOwner = null) :
            base(resourceProvider, npcInfo.Id, npcInfo.Name)
        {
            Info = npcInfo;
            if (npcInfo.Type == ActorType.CombatNpc && npcInfo.MonsterIds != null)
            {
                FieldMonsterId = (int)System.Array.Find(npcInfo.MonsterIds, id => id != 0);
                if (FieldMonsterId != 0 && resourceProvider.GetCombatActorInfos().TryGetValue(FieldMonsterId, out var monster))
                {
                    float freeSpeed = MonsterFreeSpeed(monster.MoveSpeedLevel);
                    CanReturnFromPursuit = freeSpeed > 0f;
                    PatrolSpeed = monster.MoveRangeLevel == 0 ? 0f : freeSpeed.ToUnityDistance();
                }
            }
            _progress = progress;
            WeaponActorId = weaponOwner.HasValue ? (int)weaponOwner.Value : npcInfo.Id;
        }

        public override (string Model, string Texture) GetWeaponPresentation()
        {
#if PAL3A
            if (string.Equals(Name, ActorConstants.NanGongHuangWolfModeActorName, System.StringComparison.OrdinalIgnoreCase))
                return base.GetWeaponPresentation();
#endif

            if (_progress == null || !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)WeaponActorId))
                return base.GetWeaponPresentation();

            return _progress.GetWeaponPresentation(WeaponActorId);
        }

        internal (bool Left, bool Right) GetSceneWeaponSockets(ActorActionType action)
        {
#if PAL3A
            // Scripted Z actions share the native combat indices from Attack1 to Win.
            // The two tags on a model are possible attachment points, not a count.
            if (action is >= ActorActionType.Attack1 and <= ActorActionType.Win &&
                _progress != null && ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)WeaponActorId) &&
                _progress.TryGetWeapon(WeaponActorId, out var item))
            {
                var sockets = Battle.BattleWeaponPresentationRules.Visible(Constants.GameConstants.AppName,
                    WeaponActorId, (int)action, (int)item.WeaponType);
                return (sockets.Left, sockets.Right);
            }
#endif
            return (true, true);
        }

        public uint GetScriptId()
        {
            return _overwrittenScriptId ?? Info.ScriptId;
        }

        public void ChangeScriptId(uint scriptId)
        {
            _overwrittenScriptId = scriptId;
        }

        public bool IsScriptIdChanged()
        {
            return _overwrittenScriptId != null;
        }

        // DataScript/scene.txt uses GameBox units per second. Only Wander
        // halves these speeds. A scripted walk and an authored path do not.
        internal static float MonsterFreeSpeed(byte level) => level switch
        {
            0 => 0f,
            1 => 30f,
            2 => 50f,
            _ => 100f
        };

        internal int FieldMonsterId
        {
            get;
        }

        // Range zero disables roaming, but does not disable walking home.
        internal bool CanReturnFromPursuit
        {
            get;
        }

        internal bool HasFixedPatrol => Info.InitBehaviour == ActorBehaviourType.PathFollow && Info.Path.NumberOfWaypoints > 0;

        internal bool CanWander => FieldMonsterId != 0 && PatrolSpeed > 0f && !HasFixedPatrol &&
            Info.InitBehaviour is ActorBehaviourType.None or ActorBehaviourType.Wander or ActorBehaviourType.PathFollow;

        internal float? PatrolSpeed
        {
            get;
        }

        public float GetMovementSpeed(MovementMode movementMode)
        {
            if (_overwrittenMoveSpeed != null)
            {
                return _overwrittenMoveSpeed.Value;
            }

            if (movementMode == MovementMode.Run)
            {
                return Info.Type == ActorType.MainActor
                    ? ActorConstants.PlayerActorRunSpeed
                    : ActorConstants.NpcActorRunSpeed;
            }

            if (Info.Type == ActorType.MainActor)
            {
                return ActorConstants.PlayerActorWalkSpeed;
            }

            if (Info.GameBoxMoveSpeed > 0)
            {
                return Info.GameBoxMoveSpeed / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            }

            return ActorConstants.NpcActorWalkSpeed;
        }

        public float GetRotationSpeed()
        {
            return DEFAULT_ROTATION_SPEED;
        }

        public void ChangeMoveSpeed(uint moveSpeed)
        {
            _overwrittenMoveSpeed = moveSpeed;
        }

        public void ResetMoveSpeed()
        {
            _overwrittenMoveSpeed = null;
        }

        public string GetInitAction()
        {
            return !string.IsNullOrEmpty(Info.InitAction) && HasAction(Info.InitAction) ?
                Info.InitAction :
                GetIdleAction();
        }

        public float GetInteractionMaxDistance()
        {
            return Info.Type switch
            {
                ActorType.Soldier => 4f,
                ActorType.MainActor => 4f,
                ActorType.StoryNpc => 4f,
                ActorType.HotelManager => 6f,
                ActorType.Dealer => 6f,
                _ => 4f
            };
        }

        public bool HasColliderAndRigidBody()
        {
            #if PAL3
            return (PlayerActorId) Id != PlayerActorId.HuaYing;
            #elif PAL3A
            return (PlayerActorId) Id != PlayerActorId.TaoZi;
            #endif
        }
    }
}
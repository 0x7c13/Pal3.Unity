// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Actor.Controllers
{
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using System.Collections.Generic;
    using Core.Command.SceCommands;
    using Engine.Core.Implementation;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Special;
    using Scene;
    using Script.Waiter;
    using State;
    using UnityEngine;

    internal sealed class StarForestController : TickableGameEntityScript
    {
        private GameScene _scene;
        private GameActor _actor;
        private int _index;
        private ActorActionController _action;
        private ActorMovementController _movement;
        private Vector3 _origin;
        private Vector3 _target;
        private Vector3 _escapeVelocity;
        private int _phase;
        private float _elapsed;
        private float _delay;
        private WaitUntilCanceled _falling;
        private int? _pendingCatchPlayer;
        private readonly HashSet<int> _contactActors = new();

        internal bool IsEscaping => _actor.IsActive && _phase == 3;

        protected override void OnDisableGameEntity()
        {
            _contactActors.Clear();
            _pendingCatchPlayer = null;
        }

        protected override void OnCollisionEnterGameEntity(IGameEntity other)
        {
            if (other.GetComponent<ActorController>() is { } actor)
                _contactActors.Add(actor.GetActor().Id);
        }

        protected override void OnCollisionExitGameEntity(IGameEntity other)
        {
            if (other.GetComponent<ActorController>() is { } actor)
                _contactActors.Remove(actor.GetActor().Id);
        }

        internal void Init(GameScene scene, GameActor actor, int index)
        {
            _scene = scene;
            _actor = actor;
            _index = index;
            _origin = Transform.Position;
            _target = _origin;
            _action = GetComponent<ActorActionController>();
            _movement = GetComponent<ActorMovementController>();
            if (ServiceLocator.Instance.Get<CraftingManager>().IsStarCompleted(index))
                GetComponent<ActorController>().IsActive = false;
        }

        protected override void OnUpdateGameEntity(float deltaTime)
        {
            if (_actor == null || !_actor.IsActive)
            {
                _pendingCatchPlayer = null;
                return;
            }
            var dialogue = ServiceLocator.Instance.Get<DialogueManager>();
            GameState state = ServiceLocator.Instance.Get<GameStateManager>().GetCurrentState();
            bool reading = state == GameState.Cutscene && dialogue.HasStarForestDialogue;
            if (state != GameState.Gameplay && !reading)
                return;
            var players = ServiceLocator.Instance.Get<PlayerActorManager>();
            int playerId = players.GetPlayerActorId();
            var player = _scene.GetActorGameEntity(playerId);
            if (player == null || (!reading && !players.IsPlayerActorControlEnabled()))
                return;
            Vector3 position = Transform.Position;
            Vector3 separation = position - player.Transform.Position;
            separation.y = 0;
            float distance = separation.magnitude;
            var crafting = ServiceLocator.Instance.Get<CraftingManager>();
            switch (_phase)
            {
                case 0:
                    if (distance < 4.8f)
                    {
                        if (!dialogue.TryQueueStarForestDialogue(crafting.StarDialogue(_index, false)))
                            return;
                        if (_action is VertexAnimationActorActionController vertex)
                            vertex.Execute(new ActorAutoStandCommand(_actor.Id, 0));
                        _falling = new WaitUntilCanceled();
                        _action.PerformAction("b", overwrite: true, loopCount: 1, waiter: _falling);
                        _phase = 1;
                        return;
                    }
                    if (Vector3.Distance(position, _target) < .2f)
                    {
                        Vector2 direction = Random.insideUnitCircle * 8f;
                        _target = _origin + new Vector3(direction.x, 0, direction.y);
                    }
                    _action.PerformAction(_actor.GetMovementAction(MovementMode.Walk));
                    if (_movement.MoveTowardsOnCurrentLayer(_target, MovementMode.Walk,
                        _actor.GetMovementSpeed(MovementMode.Walk) * deltaTime, 8f * deltaTime) == MovementResult.Blocked)
                        _target = position;
                    break;
                case 1:
                    if (_falling.ShouldWait())
                        return;
                    _action.PauseAnimation();
                    var model = GetComponent<Rendering.Renderer.Mv3ModelRenderer>();
                    if (model != null && model.IsInitialized && model.AnimationDurationTicks > 0)
                        model.SampleAnimation(System.Math.Min(11197u, model.AnimationDurationTicks - 1) / 4800f);
                    _elapsed = 0;
                    _delay = 10f + Random.Range(0, 100) * .1f;
                    _phase = 2;
                    break;
                case 2:
                    _elapsed = distance < 4.8f ? 0 : _elapsed + deltaTime;
                    if (_elapsed < _delay)
                        return;
                    _phase = 3;
                    _contactActors.Clear();
                    _elapsed = 0;
                    _action.PerformActionWithTimeScale(_actor.GetMovementAction(MovementMode.Run),
                        _actor.GetMovementAnimationTimeScale(MovementMode.Run), overwrite: true);
                    float heading = Random.Range(0, 360) * Mathf.Deg2Rad;
                    _escapeVelocity = new Vector3(-Mathf.Sin(heading), 0, Mathf.Cos(heading)) *
                        (ActorConstants.PlayerActorRunSpeed * .4f);
                    SceneChallengeManager.MoveEscape(_movement, _escapeVelocity, deltaTime);
                    break;
                case 3:
                    // Another star can own the dialogue when contact occurs. Keep
                    // that catch even if the cutscene releases the physics contact.
                    bool pending = _pendingCatchPlayer == playerId;
                    if (!pending)
                        _elapsed += deltaTime;
                    if (_elapsed > 30f)
                    {
                        GetComponent<ActorController>().IsActive = false;
                        return;
                    }
                    float radius = GetComponent<CapsuleCollider>()?.radius ?? .6f;
                    float playerRadius = player.GetComponent<CapsuleCollider>()?.radius ?? .6f;
                    bool caught = pending || distance < radius + playerRadius || _contactActors.Contains(playerId);
                    if (reading && caught)
                    {
                        _pendingCatchPlayer = playerId;
                        return;
                    }
                    // A failed grant (e.g. a full bag) resumes normal evasion.
                    _pendingCatchPlayer = null;
                    if (caught &&
                        dialogue.TryQueueStarForestDialogue(crafting.StarDialogue(_index, true),
                            () => crafting.CatchStar(_index, playerId)))
                    {
                        GetComponent<ActorController>().IsActive = false;
                        return;
                    }
                    SceneChallengeManager.EvadePlayer(_scene, _movement, player.Transform.Position,
                        ref _escapeVelocity, deltaTime, star: true);
                    break;
            }
        }
    }
}
#endif

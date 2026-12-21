// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using Inventory;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using TMPro;
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class SceneChallengeState
    {
        public int Kind;
        public float Elapsed;
        public uint WolfWins;

        internal bool IsValid() => Kind is >= 0 and <= 2 && float.IsFinite(Elapsed) &&
            Elapsed is >= 0 and <= 180;

        internal SceneChallengeState Copy() => (SceneChallengeState)MemberwiseClone();
    }

    internal sealed class SceneChallengeManager : IDisposable, ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>
    {
        private readonly SceneManager _scenes;
        private readonly ScriptManager _scripts;
        private readonly GameStateManager _states;
        private readonly PlayerActorManager _player;
        private readonly InventoryManager _inventory;
        private SceneChallengeState _state = new();
        private readonly Guid _callbackLock = Guid.NewGuid();
        private PalScriptRunner _callback;
        private readonly Dictionary<int, Vector3> _wolfRunners = new();
        private readonly TextMeshProUGUI _hud;
        private readonly Color _hudColor;
        private int _hudKind, _hudSeconds = -1;
        private readonly GlobalProgress _progress;
        private readonly StealthGuardViewOverlay _stealthViews = new();
        private Action _replayCompleted;

        internal bool IsActive => _state.Kind != 0;

        internal StealthGuardViewOverlay StealthViews => _stealthViews;

        internal static bool ShouldDisplayStealthViews(int challengeKind, GameState gameState) =>
            challengeKind == 1 && gameState == GameState.Gameplay;

        internal SceneChallengeManager(SceneManager scenes, ScriptManager scripts, GameStateManager states,
            PlayerActorManager player, InventoryManager inventory, TextMeshProUGUI hud = null, GlobalProgress progress = null)
        {
            _progress = progress;
            _scenes = scenes;
            _scripts = scripts;
            _states = states;
            _player = player;
            _inventory = inventory;
            _hud = hud;
            if (_hud != null)
            {
                _hudColor = _hud.color;
                _hud.enabled = false;
                _hud.text = string.Empty;
            }
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            ClearCallback();
            _stealthViews.Dispose();
            if (_hud != null)
            {
                _hud.text = string.Empty;
                _hud.enabled = false;
                _hud.color = _hudColor;
            }
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal SceneChallengeState Capture() => _state.Copy();

        internal void Restore(SceneChallengeState state)
        {
            _state = state?.Copy() ?? new SceneChallengeState();
            _wolfRunners.Clear();
            _stealthViews.Release();
            RefreshHud();
            RefreshStealthViews();
        }

        public void Execute(ResetGameStateCommand command)
        {
            _replayCompleted = null;
            ClearCallback();
            Restore(null);
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            ClearCallback();
            _wolfRunners.Clear();
            _stealthViews.Release();
        }

        private void ClearCallback()
        {
            _callback = null;
            _states.RemoveGamePlayStateLocker(_callbackLock);
        }

        internal void StartStealth()
        {
            _state.Kind = 1;
            _state.Elapsed = 0;
            RefreshHud();
            RefreshStealthViews();
            Pal3.Instance.Execute(new UIDisplayNoteCommand("夜间潜行：在天亮前完成目标，避开守卫视线。"));
        }

        internal void StartWolf(Action replayCompleted = null)
        {
            _replayCompleted = replayCompleted;
            _progress?.UnlockMiniGame(TitleMiniGame.Wolf);
            _state.Kind = 2;
            _state.Elapsed = 0;
            _wolfRunners.Clear();
            _stealthViews.Release();
            RefreshHud();
            _scripts.AddScript(99);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new UIDisplayNoteCommand("山洞初体验：在六十秒内追上同伴。"));
        }

        private void RefreshHud()
        {
            if (_hud == null)
                return;
            _hud.enabled = _state.Kind != 0 && _states.GetCurrentState() == GameState.Gameplay;
            int seconds = Mathf.CeilToInt(Math.Max(0, (_state.Kind == 2 ? 60 : 180) - _state.Elapsed));
            if (_hudKind != _state.Kind || _hudSeconds != seconds)
            {
                _hudKind = _state.Kind;
                _hudSeconds = seconds;
                _hud.text = _state.Kind == 0 ? string.Empty : $"{(_state.Kind == 2 ? "山洞初体验" : "夜间潜行")} · 剩余 {seconds} 秒";
            }
            _hud.color = seconds <= 10 && (int)(_state.Elapsed * 4) % 2 == 0 ? Color.red : _hudColor;
        }

        internal void Update(float deltaTime)
        {
            RefreshHud();
            if (_callback != null && !_scripts.IsRunnerActive(_callback) &&
                (_replayCompleted == null || _scripts.GetNumberOfRunningScripts() == 0))
            {
                ClearCallback();
                if (_replayCompleted != null)
                {
                    Action completed = _replayCompleted;
                    _replayCompleted = null;
                    HideOrReleaseStealthViews();
                    completed();
                    return;
                }
                if (_states.GetCurrentState() == GameState.Cutscene)
                    _states.TryGoToState(GameState.Gameplay);
            }
            if (_state.Kind == 0 || _states.GetCurrentState() != GameState.Gameplay)
            {
                HideOrReleaseStealthViews();
                return;
            }
            GameScene scene = _scenes.GetCurrentScene();
            IGameEntity player = scene?.GetActorGameEntity(_player.GetPlayerActorId());
            if (player.IsNullOrDisposed())
            {
                HideOrReleaseStealthViews();
                return;
            }
            _state.Elapsed += Math.Max(0, deltaTime);
            if (_state.Kind == 1)
                UpdateStealth(scene, player);
            else
                UpdateWolf(scene, player, deltaTime);
            RefreshHud();
        }

        internal void LateUpdate()
        {
            RefreshStealthViews();
        }

        private void HideOrReleaseStealthViews()
        {
            if (_state.Kind != 1)
            {
                _stealthViews.Release();
            }
            else
            {
                _stealthViews.Hide();
            }
        }

        private void RefreshStealthViews()
        {
            if (_state.Kind != 1)
            {
                _stealthViews.Release();
                return;
            }

            if (!ShouldDisplayStealthViews(_state.Kind, _states.GetCurrentState()))
            {
                _stealthViews.Hide();
                return;
            }

            GameScene scene = _scenes.GetCurrentScene();
            if (scene == null)
            {
                _stealthViews.Hide();
                return;
            }

            _stealthViews.Render(scene);
        }

        private void UpdateStealth(GameScene scene, IGameEntity player)
        {
            Vector2Int tile = player.GetComponent<ActorMovementController>().GetTilePosition();
            bool succeeded = scene.GetSceneInfo().IsCity("q01")
                ? _inventory.HaveItem(6308) || _inventory.HaveItem(6309) || _inventory.HaveItem(6310)
                : tile.x is >= 23 and < 30 && tile.y is >= 93 and < 96;
            if (succeeded)
            {
                Finish(1701);
                return;
            }
            if (_state.Elapsed >= 180)
            {
                Finish(1702);
                return;
            }
            foreach (var actor in scene.GetAllActors().Values)
            {
                if ((int)actor.Info.Type != 4)
                    continue;
                IGameEntity guard = scene.GetActorGameEntity(actor.Id);
                if (guard.IsNullOrDisposed() || !guard.GetComponent<ActorController>().IsActive)
                    continue;
                Vector3 offset = player.Transform.Position - guard.Transform.Position;
                float distance = offset.magnitude;
                if (distance > 435f.ToUnityDistance())
                    continue;
                if (distance < 24f.ToUnityDistance() || Vector3.Dot(offset.normalized, guard.Transform.Forward) > 0.87f &&
                    HasClearSight(scene.GetTilemap(), guard.GetComponent<ActorMovementController>(), player.Transform.Position))
                {
                    Finish(1702);
                    return;
                }
            }
        }

        internal static bool HasClearSight(Tilemap map, ActorMovementController guard, Vector3 destination)
        {
            int layer = guard.GetCurrentLayerIndex();
            Vector2Int first = guard.GetTilePosition(), last = map.GetTilePosition(destination, layer);
            return map.HasClearSight(layer, first, last, monster: false);
        }

        private void UpdateWolf(GameScene scene, IGameEntity player, float deltaTime)
        {
            if (_state.Elapsed >= 60)
            {
                Finish(_replayCompleted == null ? 97u : 95u);
                return;
            }
            foreach (var actor in scene.GetAllActors().Values)
            {
                if (actor.Id is < 1 or > 4)
                    continue;
                IGameEntity entity = scene.GetActorGameEntity(actor.Id);
                if (entity.IsNullOrDisposed() || !entity.GetComponent<ActorController>().IsActive)
                    continue;
                Vector3 away = entity.Transform.Position - player.Transform.Position;
                away.y = 0;
                if (away.magnitude < 24f.ToUnityDistance())
                {
                    if (_replayCompleted == null)
                    {
                        int[] rewards = { 80015, 83012, 8153, 8154 };
                        if (_state.WolfWins < rewards.Length && _inventory.TryAdd(rewards[_state.WolfWins], 1))
                            _inventory.NotifyItemGranted(rewards[_state.WolfWins], 1);
                        _state.WolfWins = unchecked(_state.WolfWins + 1u);
                    }
                    Finish(_replayCompleted == null ? 98u : 96u);
                    return;
                }
                var movement = entity.GetComponent<ActorMovementController>();
                var animation = entity.GetComponent<ActorActionController>();
                movement.CancelMovement();
                bool running = _wolfRunners.TryGetValue(actor.Id, out Vector3 velocity);
                if (!ShouldWolfRun(away.magnitude, running))
                {
                    _wolfRunners.Remove(actor.Id);
                    if (animation.GetCurrentAction() != actor.GetIdleAction())
                        animation.PerformAction(actor.GetIdleAction());
                    continue;
                }
                string run = actor.GetMovementAction(MovementMode.Run);
                float runTimeScale = actor.GetMovementAnimationTimeScale(MovementMode.Run);
                if (animation.GetCurrentAction() != run ||
                    !Mathf.Approximately(animation.CurrentActionTimeScale, runTimeScale))
                    animation.PerformActionWithTimeScale(run, runTimeScale);

                // UpdateWolf switches to ACT_RUN first. EvasionPlayer begins on
                // the next update, with the zero velocity established by standing.
                if (running)
                    EvadePlayer(scene, movement, player.Transform.Position, ref velocity, deltaTime);
                _wolfRunners[actor.Id] = velocity;
            }
        }

        private static readonly float WolfEvasionDistance = (12f * 12).ToUnityDistance();
        private static readonly float RunForce = 1200f.ToUnityDistance(); // datascript/scene.txt

        internal static Vector3 SteerEscape(Vector3 velocity, Vector3 direction, float deltaTime)
        {
            // Role::UpdateSeek -> Velocity2Steer -> EvasionPlayer. 1.4 is a cap,
            // while the desired velocity is the ordinary player run speed.
            const float speed = ActorConstants.PlayerActorRunSpeed;
            direction.y = 0;
            Vector3 force = Vector3.ClampMagnitude(direction.normalized * speed - velocity, RunForce);
            return Vector3.ClampMagnitude(velocity + force * (deltaTime * 4f), speed * 1.4f);
        }

        internal static Vector3 SteerStarEscape(Vector3 velocity, Vector3 direction, float distance, float deltaTime)
        {
            float factor = Mathf.Clamp01(2f - distance / WolfEvasionDistance);
            if (factor == 0)
                return Vector3.zero;
            if (factor == 1)
                return SteerEscape(velocity, direction, deltaTime);

            // UpdateStar scales the velocity itself after steering. Integrate the
            // same recurrence at a 60 Hz reference rate so a 120 Hz display does
            // not apply the slowdown twice for the same travel time.
            const float rate = 60f;
            Vector3 next = SteerEscape(velocity, direction, 1f / rate) * factor;
            float retained = (1f - 4f / rate) * factor;
            float steps = (1f - Mathf.Pow(retained, deltaTime * rate)) / (1f - retained);
            return velocity + (next - velocity) * steps;
        }

        internal static void EvadePlayer(GameScene scene, ActorMovementController movement,
            Vector3 player, ref Vector3 velocity, float deltaTime, bool star = false)
        {
            Vector3 position = movement.Transform.Position;
            Vector3? destination = FindWolfEscape(position, player, movement.Transform.Forward,
                point => HasClearSight(scene.GetTilemap(), movement, point));
            Vector3 offset = player - position;
            offset.y = 0;
            if (!destination.HasValue)
                velocity = Vector3.zero;
            else if (star)
                velocity = SteerStarEscape(velocity, destination.Value - position, offset.magnitude, deltaTime);
            else
                velocity = SteerEscape(velocity, destination.Value - position, deltaTime);
            if (star && offset.magnitude >= 2 * WolfEvasionDistance)
                movement.Transform.Forward = offset.normalized;
            MoveEscape(movement, velocity, deltaTime);
        }

        internal static void MoveEscape(ActorMovementController movement, Vector3 velocity, float deltaTime)
        {
            float step = Mathf.Min(velocity.magnitude * deltaTime, ActorMovementController.MaxGroundStep);
            if (step > 0)
                movement.MoveTowardsOnCurrentLayer(movement.Transform.Position + velocity,
                    MovementMode.Run, step, float.MaxValue);
        }

        internal static bool ShouldWolfRun(float distance, bool running) =>
            running ? distance <= WolfEvasionDistance * 1.4f : distance < WolfEvasionDistance;

        internal static Vector3? FindWolfEscape(Vector3 position, Vector3 player, Vector3 forward, Func<Vector3, bool> reachable)
        {
            Vector3? destination = null;
            float farthest = -1;
            forward.y = 0;
            if (forward.sqrMagnitude < .001f)
                forward = Vector3.forward;
            for (int angle = 0; angle < 360; angle += 30)
            {
                // GlobalizePosition starts at the side axis, then turns toward forward.
                Vector3 point = position + Quaternion.AngleAxis(90 - angle, Vector3.up) * forward.normalized * WolfEvasionDistance;
                float distance = (point - player).sqrMagnitude;
                if (distance > farthest && reachable(point))
                {
                    farthest = distance;
                    destination = point;
                }
            }
            return destination;
        }

        private void Finish(uint script)
        {
            int kind = _state.Kind;
            _state.Kind = 0;
            _state.Elapsed = 0;
            _wolfRunners.Clear();
            _stealthViews.Release();
            RefreshHud();
            GameScene scene = _scenes.GetCurrentScene();
            foreach (var pair in scene.GetAllActorGameEntities())
            {
                if (pair.Key != _player.GetPlayerActorId() && (kind != 2 || pair.Key is < 1 or > 4))
                    continue;
                pair.Value.GetComponent<ActorMovementController>().CancelMovement();
                pair.Value.GetComponent<ActorActionController>().PerformAction(scene.GetActor(pair.Key).GetIdleAction(), overwrite: true);
            }
            if (_scripts.TryAddScript(script, false, out _callback))
            {
                _states.AddGamePlayStateLocker(_callbackLock);
                _states.TryGoToState(GameState.Cutscene);
            }
            else if (_replayCompleted != null)
            {
                Action completed = _replayCompleted;
                _replayCompleted = null;
                completed();
            }
        }
    }
}
#endif

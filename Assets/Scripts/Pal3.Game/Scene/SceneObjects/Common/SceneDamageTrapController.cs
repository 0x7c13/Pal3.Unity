// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Team;
    using State;
    using UnityEngine;

    // One clock per loaded scene, shared by projectiles, wall rams and sword tomb weapons.
    public sealed class SceneTrapDamageClock : MonoBehaviour
    {
        private double _readyAt;
        private RaycastHit[] _sweepHits;

        // Sweeps run sequentially on the main thread and only need to find the player.
        internal bool SweepHitsBody(Vector3 center, Vector3 halfSize, Vector3 offset, Quaternion rotation, Collider body)
        {
            _sweepHits ??= new RaycastHit[16];
            float distance = offset.magnitude;
            Vector3 direction = offset / distance;
            int layerMask = 1 << body.gameObject.layer;
            while (true)
            {
                int count = Physics.BoxCastNonAlloc(center, halfSize, direction, _sweepHits,
                    rotation, distance, layerMask, QueryTriggerInteraction.Collide);
                for (int i = 0; i < count; i++)
                {
                    if (_sweepHits[i].collider == body)
                        return true;
                }
                if (count < _sweepHits.Length)
                    return false;
                // A full buffer is unordered and can omit the player. Retry without dropping hits.
                Array.Resize(ref _sweepHits, _sweepHits.Length * 2);
            }
        }

        internal bool Ready => GameTimeProvider.Instance.TimeSinceStartup >= _readyAt;

        internal static SceneTrapDamageClock ForScene(SceneManager scenes)
        {
            IGameEntity root = scenes.GetSceneRootGameEntity();
            return root.GetComponent<SceneTrapDamageClock>() ?? root.AddComponent<SceneTrapDamageClock>();
        }

        internal void Consume() => _readyAt = GameTimeProvider.Instance.TimeSinceStartup + 1.2;
    }

    public sealed class SceneDamageTrapController : GameEntityScript, IDisposable
    {
        private DamageTrapObject _owner;
        private SceneManager _scenes;
        private PlayerActorManager _players;
        private GameStateManager _states;
        private SceneTrapDamageClock _clock;
        private BoxCollider _box;
        private ITransform _pose;
        private Renderer[] _projectileRenderers;
        private bool _snowball;
        private Vector3 _origin, _velocity;
        private Quaternion _rotation;
        private float _elapsed, _flightTime, _ground;
        private bool _moving, _finishing;

        internal static int RemainingHp(int current, int maximum, int percent) =>
            Math.Max(1, (int)(current - maximum * (percent * .01f)));

        internal void Initialize(DamageTrapObject owner, IGameEntity body, Bounds bounds)
        {
            _owner = owner;
            _pose = body.Transform;
            if (owner.ObjectInfo.Type is SceneObjectType.Arrow or SceneObjectType.FallableWeapon)
                _projectileRenderers = body.GetComponentsInChildren<Renderer>();
            _snowball = owner.ObjectInfo.Type == SceneObjectType.FallableWeapon && owner.SceneInfo.IsCity("m22");
            _scenes = ServiceLocator.Instance.Get<SceneManager>();
            _players = ServiceLocator.Instance.Get<PlayerActorManager>();
            _states = ServiceLocator.Instance.Get<GameStateManager>();
            _clock = SceneTrapDamageClock.ForScene(_scenes);
            _origin = _pose.Position;
            _rotation = _pose.Rotation;
            _box = body.AddComponent<BoxCollider>();
            _box.center = bounds.center;
            _box.size = bounds.size;
            if (owner.ObjectInfo.Type == SceneObjectType.FallableWeapon)
                _box.size *= .5f;
            RefreshBlocking();
            SetProjectileVisible(false);
        }

        private void SetProjectileVisible(bool visible)
        {
            if (_projectileRenderers == null)
                return;
            foreach (Renderer renderer in _projectileRenderers)
            {
                if (renderer != null)
                    renderer.enabled = visible;
            }
            _box.enabled = visible;
        }

        internal void RefreshBlocking()
        {
            bool stoppedHammer = _owner.ObjectInfo.Type == SceneObjectType.ColdWeapon &&
                _owner.ObjectInfo.Parameters[0] == 1 && _owner.ObjectInfo.SwitchState == 0;
            if (stoppedHammer)
                _pose.Position = AtGroundHeight(_pose.Position, clampOnly: false);
            if (_box != null)
                _box.isTrigger = !stoppedHammer;
        }

        private Vector3 AtGroundHeight(Vector3 position, bool clampOnly)
        {
            // The original anchors a stopped hammer to NAV height, and clamps moving
            // hammers there without changing their authored oscillation origin.
            if (_scenes.GetCurrentScene().GetTilemap().TryGetTile(position, _owner.ObjectInfo.LayerIndex, out var tile))
            {
                float ground = tile.GameBoxYPosition.ToUnityYPosition();
                position.y = clampOnly ? Mathf.Max(position.y, ground) : ground;
            }
            return position;
        }

        internal void TryStart()
        {
            if (_moving || _finishing || !_clock.Ready || _scenes.IsOverworldSuspendedForBattle ||
                _states.GetCurrentState() != GameState.Gameplay ||
                !_owner.IsInteractableBasedOnTimesCount())
                return;
            _pose.Position = _origin;
            _flightTime = 0f;
            _moving = true;
            if (_owner.ObjectInfo.Type == SceneObjectType.FallableWeapon)
            {
                // Consume a one-shot trap atomically. Keep this instance visible for its animation,
                // but an interrupted fall must not respawn as an active trap with zero uses.
                Pal3.Instance.Execute(new SceneSaveGlobalObjectActivationStateCommand(
                    _owner.SceneInfo.CityName, _owner.SceneInfo.SceneName, _owner.ObjectInfo.Id, false));
                _owner.ExecuteScriptIfAny();
            }
            if (!string.IsNullOrEmpty(_owner.ObjectInfo.SfxName))
                _owner.PlaySfxIfAny();
            else
                _owner.PlaySfx(_owner.ObjectInfo.Type == SceneObjectType.Arrow ||
                    _owner.ModelType == SceneObjectModelType.CvdModel ? "wg006" : "wg009");
            SetProjectileVisible(true);
            if (_owner.ObjectInfo.Type == SceneObjectType.Arrow)
                _velocity = _pose.Forward * 14f; // 280 original units/s, 20 units/metre.
            else
            {
                _velocity = Vector3.up * 14f;
                _ground = _origin.y;
                if (_scenes.GetCurrentScene().GetTilemap().TryGetTile(_origin, _owner.ObjectInfo.LayerIndex, out var tile))
                    _ground = tile.GameBoxYPosition.ToUnityYPosition() - .5f;
            }
        }

        private void Update()
        {
            if (_owner == null || _scenes.IsOverworldSuspendedForBattle || _states.GetCurrentState() != GameState.Gameplay)
                return;
            float dt = GameTimeProvider.Instance.DeltaTime;
            if (dt <= 0f)
                return;
            _elapsed += dt;
            Vector3 previous = _pose.Position;
            if (_owner.ObjectInfo.Type == SceneObjectType.ColdWeapon)
            {
                if (_owner.ObjectInfo.Parameters[0] == 0)
                    _pose.Rotation = _rotation * Quaternion.AngleAxis(-24f * Mathf.Sin(_elapsed), Vector3.forward);
                else if (_owner.ObjectInfo.SwitchState != 0)
                {
                    float height = _owner.ObjectInfo.Parameters[1] / 20f;
                    _pose.Position = AtGroundHeight(_origin + Vector3.up * (height * .5f * (1f + Mathf.Sin(_elapsed))), clampOnly: true);
                }
                else
                    return;
                TryHurt(previous, _owner.ObjectInfo.Parameters[0] == 1 ? 15 : 10, react: false);
                return;
            }
            if (!_moving && !_finishing && _owner.ObjectInfo.TriggerType == 1)
            {
                var actor = _scenes.GetCurrentScene().GetActorGameEntity(_players.GetPlayerActorId());
                var movement = actor?.GetComponent<ActorMovementController>();
                if (movement != null && movement.GetCurrentLayerIndex() == _owner.ObjectInfo.LayerIndex)
                {
                    Vector2Int tile = movement.GetTilePosition();
                    if (_owner.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y))
                        TryStart();
                }
            }
            if (!_moving)
                return;
            if (_snowball)
            {
                // Sample the complete elapsed flight, even on a long frame.
                // TryHurt sweeps the intervening vertical segment once.
                AdvanceSnowball(dt);
            }
            else
            {
                _flightTime += dt;
                _pose.Position += _velocity * dt;
                if (_owner.ObjectInfo.Type == SceneObjectType.FallableWeapon)
                    _velocity.y -= 49f * dt; // ROLE_GFORCE=490, doubled by the original falling weapon.
            }
            bool hit = TryHurt(previous, _owner.ObjectInfo.Type == SceneObjectType.Arrow ||
                _owner.ModelType == SceneObjectModelType.CvdModel ? 5 : 10, react: true);
            if (_owner.ObjectInfo.Type == SceneObjectType.Arrow)
            {
                if (hit)
                    _box.enabled = false;
                if (hit || _flightTime >= 5f)
                {
                    _moving = false;
                    SetProjectileVisible(false);
                    Pal3.Instance.StartCoroutine(ResetArrow());
                }
            }
            else if (hit || _pose.Position.y <= _ground)
            {
                _moving = false;
                _finishing = true;
                if (!hit)
                    _pose.Position = new Vector3(_pose.Position.x, _ground, _pose.Position.z);
                Pal3.Instance.StartCoroutine(FinishFalling());
            }
        }

        private void AdvanceSnowball(float dt)
        {
            _flightTime += dt;
            float height = _origin.y + _flightTime * (_velocity.y - .5f * 49f * _flightTime);
            _pose.Position = new Vector3(_origin.x, Mathf.Max(height, _ground), _origin.z);
        }

        private System.Collections.IEnumerator ResetArrow()
        {
            _finishing = true;
            float remaining = Mathf.Max(0f, 5f - _flightTime);
            while (_owner != null && remaining > 0f)
            {
                yield return null;
                if (!_scenes.IsOverworldSuspendedForBattle && _states.GetCurrentState() == GameState.Gameplay)
                    remaining -= GameTimeProvider.Instance.DeltaTime;
            }
            if (_box != null)
                _pose.Position = _origin;
            _finishing = false;
        }

        private System.Collections.IEnumerator FinishFalling()
        {
            DamageTrapObject owner = _owner;
            if (_snowball)
            {
                // POL snowballs have no impact clip. Let the visible body settle
                // after the single hit before deactivating the scene object.
                _box.enabled = false;
                float remaining = .18f;
                while (_owner != null && remaining > 0f)
                {
                    yield return null;
                    if (_owner == null || _scenes.IsOverworldSuspendedForBattle || _states.GetCurrentState() != GameState.Gameplay)
                        continue;
                    float step = GameTimeProvider.Instance.DeltaTime;
                    remaining -= step;
                    AdvanceSnowball(step);
                }
            }
            else if (owner.GetCvdModelRenderer() is { } model)
            {
                model.StopCurrentAnimation();
                float duration = model.GetDefaultAnimationDuration();
                float elapsed = 0f;
                while (_owner != null && elapsed < duration)
                {
                    if (!_scenes.IsOverworldSuspendedForBattle && _states.GetCurrentState() == GameState.Gameplay)
                    {
                        elapsed = Mathf.Min(duration, elapsed + GameTimeProvider.Instance.DeltaTime);
                        model.SetCurrentTime(elapsed);
                    }
                    yield return null;
                }
            }
            while (_owner != null && _scenes.IsOverworldSuspendedForBattle)
                yield return null;
            if (_owner != null && owner.IsActivated)
                owner.ChangeAndSaveActivationState(false);
        }

        private bool TryHurt(Vector3 previous, int percent, bool react)
        {
            if (!_clock.Ready)
                return false;
            var actor = _scenes.GetCurrentScene().GetActorGameEntity(_players.GetPlayerActorId());
            if (actor.IsNullOrDisposed() || actor.GetComponent<ActorMovementController>().GetCurrentLayerIndex() != _owner.ObjectInfo.LayerIndex)
                return false;
            Collider body = actor.GetComponent<Collider>();
            if (body == null)
                return false;
            UnityEngine.Transform pose = (UnityEngine.Transform)_pose.NativeObject;
            // A vertical sweep high above the party cannot touch its collider.
            // Avoid querying every collider in the scene on each airborne frame.
            Vector3 center = pose.TransformVector(_box.center);
            Vector3 halfSize = Vector3.Scale(_box.size, pose.lossyScale) * .5f;
            if (_snowball && Mathf.Min(previous.y, pose.position.y) + center.y - halfSize.magnitude > body.bounds.max.y)
                return false;
            bool collision = Physics.ComputePenetration(_box, pose.position, pose.rotation, body,
                body.transform.position, body.transform.rotation, out _, out _);
            Vector3 offset = pose.position - previous;
            if (!collision && offset.sqrMagnitude > .000001f)
            {
                var extents = new Vector3(Mathf.Abs(halfSize.x), Mathf.Abs(halfSize.y), Mathf.Abs(halfSize.z));
                collision = _clock.SweepHitsBody(previous + center, extents, offset, pose.rotation, body);
            }
            return collision && TryDamageParty(_clock, actor, percent, react);
        }

        internal static bool TryDamageParty(SceneTrapDamageClock clock, IGameEntity actor,
            int percent, bool react)
        {
            if (!clock.Ready)
                return false;
            clock.Consume();
            var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
            int leader = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            int lost = 0;
            foreach (PlayerActorId id in ServiceLocator.Instance.Get<TeamManager>().GetActorsInTeam())
            {
                var (current, maximum) = progress.GetHp((int)id);
                if (current <= 0)
                    continue;
                int remaining = RemainingHp(current, maximum, percent);
                progress.Execute(new ActorSetAttributeValueCommand((int)id, 0, remaining));
                if ((int)id == leader)
                    lost = current - remaining;
            }
            if (react)
                Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.BeAttack], 1));
            // PlayerMgr::Obj_Hurt only announces the controlled actor's actual loss.
            if (lost > 0)
                Pal3.Instance.PlayFieldHurtVoice(leader);
            Pal3.Instance.ShowFieldDamage(actor, lost);
            return true;
        }

        public void Dispose()
        {
            if (_box != null)
            {
                _box.Destroy();
                _box = null;
            }
            _projectileRenderers = null;
            _owner = null;
        }
    }
}
#endif

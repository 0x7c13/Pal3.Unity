// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;
    using Core.DataReader.Nav;
    using Engine.Extensions;
    using GamePlay;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using V = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        private readonly float _nativePlayerAiRadius;
        private readonly List<GhostHuntAiScratch> _nativeAiSlots = new List<GhostHuntAiScratch>();
        private GhostHuntAiNavigation _nativeAiNavigation;
        private GhostHuntAiDriver _nativeAiDriver;
        private GhostHuntAiState _nativeAiFsm;
        private readonly AiWorld _nativeAiWorld = new AiWorld();
        private int _nativeAiGeneration;

        private Ghost NativeAiGhost(AiActor actor)
        {
            foreach (Ghost ghost in _ghosts)
                if (ReferenceEquals(ghost.Ai, actor) && ghost.AiGeneration == _nativeAiGeneration)
                    return ghost;
            throw new InvalidOperationException("The native AI allocation belongs to an old Scene bank.");
        }

        private bool NativeAiOwner(Ghost ghost) => AcceptsCallbacks && ghost != null && ghost.Ai != null &&
            ghost.AiGeneration == _nativeAiGeneration && _ghosts.Contains(ghost);

        private void EnsureNativeAiDriver()
        {
            if (_nativeAiDriver != null)
                return;
            var layer = _map.GetLayer(0);
            _nativeAiNavigation = new GhostHuntAiNavigation(layer.Width, layer.Height, layer.GameBoxMinWorldPosition,
                (x, y) => layer.Tiles[x + y * layer.Width].DistanceToNearestObstacle,
                (x, y) => layer.Tiles[x + y * layer.Width].GameBoxYPosition,
                (x, y) =>
                {
                    bool active = NativeOwnerState(new Vector2Int(x, y), out bool cango);
                    return new GhostHuntAiOwner(active, cango);
                });
            _nativeAiDriver = new GhostHuntAiDriver(new GhostHuntAiServices
            {
                NextRandom = NativeType17Random.Next,
                ControlEnabled = () => !_fixedControls,
                FindPath = FindNativeGhostPath,
                CanDirectGo = NativeGhostCanDirectGo,
                MouseRayHitsRole = NativeGhostMouseRayHitsRole,
                CanGoto = NativeGhostCanGoto,
                AutoPosition = NativeGhostAutoPosition,
                PublishRender = PublishNativeAiRender,
                Rotate = RotateNativeAi,
                ModelAction = (actor, action) => NativeAiGhost(actor).Actor.TrySetNativeAction(action),
                ModelRate = (actor, rate) => actor.ModelPlaybackRate = rate,
                Opacity = (actor, alpha) => NativeAiGhost(actor).Actor.SetOpacity(alpha),
                BearTrap = actor => CheckNativeBearTrap(NativeAiGhost(actor)),
                ContactGate = NativeGhostContactGate,
                NeutralContact = actor => _recovery.Neutral(actor.Recovery),
                PlayerContact = actor => TryGhostPlayerContact(NativeAiGhost(actor))
            });
            _nativeAiFsm = new GhostHuntAiState(_nativeAiDriver);
        }

        private float NativeAiScalar(string text, string key)
        {
            Match line = Regex.Match(text, @"(?m)^[ \t]*" + Regex.Escape(key) + @"[ \t]+\$([^&\r\n]+)&");
            if (!line.Success || !float.TryParse(line.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException("The actual scene.txt scalar is missing or invalid: " + key);
            return value;
        }

        private GhostHuntAiConfig ReadNativeAiConfig(int type)
        {
            var db = _screen.Resources.GetCombatActorInfos()[type == 0 ? 7817 : 7813 + type];
            string text = _screen.Resources.ReadBaseDataText(@"datascript\scene.txt");
            return GhostHuntAiConfig.Read(key => NativeAiScalar(text, key), db.MoveSpeedLevel, db.ChaseSpeedLevel, db.MoveRangeLevel);
        }

        private void BindNativeAi(Ghost ghost)
        {
            EnsureNativeAiDriver();
            int index = _ghosts.IndexOf(ghost);
            while (_nativeAiSlots.Count <= index)
                _nativeAiSlots.Add(new GhostHuntAiScratch());
            GhostHuntAiConfig config = ReadNativeAiConfig(ghost.Type);
            // Live Init sees marker0; Add sets CG1 only after these fields.
            float range = config.CreatedHomeRange;
            GhostHuntGeometry.Box standing = GhostHuntGeometry.ReadActor(ghost.Actor.Model);
            ghost.Ai = new AiActor(ghost.Recovery, ghost.Pose, _nativeAiSlots[index])
            {
                Type = ghost.Type,
                Config = config,
                Clearance = GhostHuntAiMath.StandingClearance(standing.NativeSize.x, standing.NativeSize.z),
                Radius = GhostHuntAiMath.StandingRadius(standing.NativeSize.x, standing.NativeSize.z),
                HomeX = ghost.Pose.Logical.X,
                HomeZ = ghost.Pose.Logical.Z,
                HomeRange = range,
                ChaseRange = (float)((double)config.AttackRange * range),
                Layer = 0
            };
            ghost.AiGeneration = _nativeAiGeneration;
            AiActor binding = ghost.Ai;
            binding.OwnerAdmission = () => NativeAiOwner(ghost) && ReferenceEquals(ghost.Ai, binding);
            _nativeAiWorld.FreeSpeedL = config.FreeSpeedL;
            _nativeAiWorld.AttackSpeedL = config.AttackSpeedL;
            _nativeAiFsm.Patrol(ghost.Ai, _nativeAiWorld);
        }

        private void AdvanceNativeGhost(Ghost ghost, float delta)
        {
            if (!NativeAiOwner(ghost))
                return;
            AiActor actor = ghost.Ai;
            // Role.Update410110 gates precede both model sampling and AI.
            if (!actor.Recovery.ActorEnabled || actor.Recovery.Busy || actor.Recovery.FixedStopped)
                return;
            if (actor.Recovery.InfoActive)
                ghost.Actor.SampleNative(delta, actor.ModelPlaybackRate);
            _nativeAiWorld.ControlEnabled = !_fixedControls;
            _nativeAiWorld.GameState = 4;
            _nativeAiWorld.Baits = _nativePropStates;
            AiPlayer player = _nativeAiWorld.Player;
            player.Present = _recovery.Player.Present;
            player.Position = _playerPose.Logical;
            player.RenderY = _playerPose.Render.Y;
            player.Radius = _nativePlayerAiRadius;
            player.Layer = 0;
            player.MirrorRemaining = _mirror;
            player.HurtRemaining = _recovery.Player.HurtRemaining;
            player.Protected = _recovery.Player.Protected;
            _nativeAiFsm.Advance(actor, _nativeAiWorld, delta);
            if (NativeAiOwner(ghost))
                _nativeAiDriver.AdvanceMovement(actor, delta);
            ghost.Position = ghost.Pose.Logical.ToUnityPosition();
            ghost.Actor.Root.transform.position = ghost.Pose.Render.ToUnityPosition();
        }

        private bool NativeOwnerState(Vector2Int tile, out bool nonBlocking)
        {
            byte owner = _owners.GetOwner(tile);
            if (owner < _fixed.Count)
            {
                nonBlocking = _fixed[owner].Info.IsNonBlocking != 0;
                return _fixed[owner].Info.InitActive != 0;
            }
            int index = owner - _fixed.Count;
            if (index >= 0 && index < _traps.Count)
            {
                Trap trap = _traps[index];
                nonBlocking = trap.NativeNonBlocking;
                return trap.Active;
            }
            nonBlocking = false;
            return false;
        }

        private bool NativeGhostPlannerTile(AiActor actor, int x, int y) => _nativeAiNavigation.Planner(x, y, actor.Clearance);

        private bool NativeGhostOrdinaryTile(int x, int y) => _nativeAiNavigation.Ordinary(x, y);

        private V[] FindNativeGhostPath(AiActor actor, V target)
        {
            var planner = new GhostHuntAiPlanner((x, y) => NativeGhostPlannerTile(actor, x, y), NativeGhostOrdinaryTile,
                (x, y) => _map.TryGetTile(new Vector2Int(x, y), 0, out NavTile tile) ? tile.DistanceToNearestObstacle : (byte)0,
                NativeSpawnTileCenter);
            Vector2Int start = NativeTilePosition(actor.Position), end = NativeTilePosition(target);
            return planner.Find(new GhostHuntAiTile(start.x, start.y), new GhostHuntAiTile(end.x, end.y));
        }

        private bool NativeGhostCanDirectGo(AiActor actor, V target) => _nativeAiNavigation.CanDirectGo(actor.Position, target);

        private bool NativeGhostCanGoto(AiActor actor, V candidate) => _nativeAiNavigation.CanGoto(actor, candidate);

        private bool NativeGhostAutoPosition(AiActor actor, V candidate)
        {
            if (_nativeAiNavigation.TryAutoPosition(actor, candidate))
                return true;
            _nativeAiDriver.FinishBehavior(actor);
            return false;
        }

        // A detached editor has no original world interaction registrations.
        // The formal Pal3 owner always supplies the guarded registered-array provider.
        private bool NativeGhostContactGate() => _screen.Context.GhostPlayerContactAllowed?.Invoke(_screen) ?? true;

        private void PublishNativeAiRender(AiActor actor)
        {
            Ghost ghost = NativeAiGhost(actor);
            actor.Pose.SyncGroundAndRender();
            ghost.Position = actor.Position.ToUnityPosition();
            ghost.Actor.Root.transform.position = actor.Pose.Render.ToUnityPosition();
        }

        private void RotateNativeAi(AiActor actor)
        {
            if (actor.Behavior == 8)
                return;
            actor.Forward = GhostHuntAiMath.Normalize(actor.Velocity);
            actor.Side = GhostHuntAiMath.Normalize(GhostHuntAiMath.Cross(actor.Forward, actor.Up));
            float angle = (float)Math.Acos(actor.Forward.Z);
            if (actor.Forward.X < 0f)
                angle = (float)(-angle + Math.PI * 2d);
            actor.NativeYaw = (float)(angle * (180d / Math.PI));
            NativeAiGhost(actor).Actor.Root.transform.rotation = Quaternion.Euler(0f, -actor.NativeYaw, 0f);
        }

        private void CaptureNativeGhostVisibility()
        {
            foreach (Ghost ghost in _ghosts)
            {
                if (!ghost.Recovery.ActorEnabled)
                    continue;
                GhostHuntGeometry.Box box = GhostHuntGeometry.ReadActor(ghost.Actor.Model);
                // ActorBox.x*.6 is a collision-only rule. Render culling uses
                // full current-action raw bounds and the actual model matrix.
                ghost.Recovery.InfoActive = _stage.BoxInsideLastNativeRender(box.Center, box.Size,
                    ghost.Actor.Root.transform.localToWorldMatrix);
            }
        }

        private bool NativeGhostMouseRayHitsRole(AiActor actor)
        {
            if (!actor.OwnsCurrentAllocation || !actor.Recovery.ActorEnabled || _screen.IsInputBlocked)
                return false;
            Vector2 pointer = _screen.Input.DeviceSample ? Mouse.current?.position.ReadValue() ?? Vector2.zero :
                _screen.Input.PointerPosition ?? Mouse.current?.position.ReadValue() ?? Vector2.zero;
            Vector2 ndc = PointerPropNdc(pointer); // Raw pointer, no UI/virtual-target clipping.
            _stage.ProjectionRay(ndc, out _, out Vector3 origin, out Vector3 direction);
            V eye = origin.ToGameBoxPosition();
            Vector3 nativeDirection = new Vector3(-direction.x, direction.y, direction.z);
            Ghost ghost = NativeAiGhost(actor);
            GhostHuntGeometry.Box raw = GhostHuntGeometry.ReadActor(ghost.Actor.Model);
            Matrix4x4 transform = raw.NativeTransform;
            transform.m03 += actor.Pose.Render.X;
            transform.m13 += actor.Pose.Render.Y;
            transform.m23 += actor.Pose.Render.Z;
            // Real Start selects role0 and clears its special-form flag; the
            // closed original CG session ray scale is therefore1.5.
            return NativeRayIntersection.HitObb(new Ray(new Vector3(eye.X, eye.Y, eye.Z), nativeDirection), raw.NativeSize * 1.5f, transform);
        }
    }
}
#endif

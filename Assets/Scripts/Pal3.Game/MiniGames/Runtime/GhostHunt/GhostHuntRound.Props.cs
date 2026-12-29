// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Engine.Extensions;
    using Scene.SceneObjects;
    using UnityEngine;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        private readonly List<GhostHuntPropState> _nativePropStates = new();
        private readonly Dictionary<GhostHuntPropState, Bait> _nativePropModels = new();
        private PropCallbacks _nativePropCallbacks;
        private int _nativePropGeneration;
        private int _lastNativeThrowSlot;
        private GameBoxVector3 _pendingNativeThrowPoint;
        private float _nativePlayerYaw;
        private int _lastNativePropUseFrame = int.MinValue;

        //51D016→51D849 uses the current screen cursor at use time. Owner must
        // reproduce514DBA projection/plane fallback; do not substitute cached
        // clicks, a valid-bool gate or an invented forward target distance.
        private Func<GameBoxVector3> _nativePropUsePoint;
        private Action<Ghost> _nativeBossEmote;
        private Action<float> _nativeMirrorStart;

        private void SetNativePlayerYaw(float nativeDegrees, bool compatibleHeading)
        {
            _nativePlayerYaw = nativeDegrees;
            _nativePlayerYawKnown = true;
            // Qualification belongs to this writer, not the entry heading.
            // Managed angle math remains compatible; raw SCE23 is discrete.
            _nativeEntryHeadingCompatible = compatibleHeading;
        }

        private void UseNativePropFromOwner()
        {
            if (!AcceptsCallbacks || !CanControlPlayer || _pendingProp >= 0 ||
                _lastNativePropUseFrame == _screen.InputFrame)
                return;
            if (_prop < 0 || _prop > 4)
                throw new ArgumentOutOfRangeException(nameof(_prop));
            //51D8DB consumes stock BEFORE current-cursor projection51D93A/
            //51D950. The CG518569 dispatch below must not consume twice.
            if (_prop != 0 && !_inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6701 + _prop] = -1 }))
            {
                _hint.text = "道具不足，请在下一档的布置阶段购买。";
                return;
            }
            if (IsThrowable)
                _screen.Context.PlaySound?.Invoke("wd049");
            else if (_prop == 4)
                _screen.Context.PlaySound?.Invoke("wd048");
            _lastNativePropUseFrame = _screen.InputFrame;
            GameBoxVector3 clickedPoint = _nativePropUsePoint();
            DispatchNativePropAfterUi(_prop, clickedPoint);
            if (_aimOnly && _touchControls)
                SetAiming(false);
        }

        // This is518569 AFTER UI stock/point delivery. The mirror/static
        // branches do not consume the target, although the UI provided one.
        private void DispatchNativePropAfterUi(int slot, GameBoxVector3 clickedPoint)
        {
            if (slot == 0)
            {
                if (_hp <= 1)
                    return;
                CreateNativeProp(slot, clickedPoint);
                _hp--; //51858D create precedes local-HP deduction.
                return;
            }
            if (slot == 3)
            {
                CreateNativeProp(slot, clickedPoint);
                return;
            }
            if (slot == 4)
            {
                _mirror = 2.5f;
                _nativeMirrorStart?.Invoke(_mirror); //41CFFF; never create DJ05 or draw prop life.
                return;
            }
            ClearDestination();
            _player.SetAction("z10", restart: true, loop: false);
            _throwRemaining = _player.Duration; // Animation ownership, NOT UI/work-release timeout.
            GameBoxVector3 render = _playerPose.Render;
            float dx = clickedPoint.X - render.X;
            float dz = clickedPoint.Z - render.Z;
            if (dx != 0 || dz != 0)
            {
                SetNativePlayerYaw(Mathf.Atan2(dx, dz) * Mathf.Rad2Deg, compatibleHeading: true);
                _aim = new Vector3(-dx, 0, dz).normalized;
            }
            _pendingProp = slot;
            _pendingNativeThrowPoint = clickedPoint;
            _lastNativeThrowSlot = slot; //518628, ONLY the throw branch writes the global selector.
        }

        // F occurs after outcome checks, before G, also while a result owns the
        // live session. Do not clear pending merely because Finish occurred.
        private void AdvanceNativePropPhaseF(float delta)
        {
            if (_editing)
                return;
            if (_mirror > 0)
            {
                _frameShadow.Tick(delta);
                double next = (double)_mirror - delta;
                _mirror = next < 0 ? 0 : (float)next;
                // 51800E advances the renderer before subtracting the timer.
                // An exact zero retains active; only a negative result disables.
                if (next < 0)
                    _frameShadow.Disable();
            }
            if (_recovery.Player.HurtRemaining > 0)
            {
                double next = (double)_recovery.Player.HurtRemaining - delta;
                _recovery.Player.HurtRemaining = next < 0 ? 0 : (float)next;
            }
            if (_pendingProp < 0)
                return;
            bool work = _player.ConsumeEvent("work");
            if (!work && _player.Action == "z10")
                return; // Completed alone is NOT the original work/action-exit predicate.
            int slot = _pendingProp;
            GameBoxVector3 target = _pendingNativeThrowPoint;
            _pendingProp = -1; // Clear once before creating; new-level old messages cannot create twice.
            CreateNativeProp(slot, target);
        }

        private void CreateNativeProp(int slot, GameBoxVector3 clickedPoint)
        {
            int generation = _nativePropGeneration;
            float life = NativeType17Random.Next() % 10 + 5; // EXE CRT540F34, NOT the battle/fixed stream.
            GameBoxVector3 render = _playerPose.Render;
            var state = GhostHuntPropState.Create(slot, life, new PropCreateContext
            {
                PlayerRenderGB = new PropVectorGB(render.X, render.Y, render.Z),
                ClickedGB = new PropVectorGB(clickedPoint.X, clickedPoint.Y, clickedPoint.Z),
                PlayerYaw = _nativePlayerYaw,
                WorldToTileLayer0 = value =>
                {
                    Vector2Int tile = NativeTilePosition(new GameBoxVector3(value.X, value.Y, value.Z));
                    return (tile.x, tile.y);
                },
                GroundHeightLayer0GB = value => NativeGroundHeight(new GameBoxVector3(value.X, value.Y, value.Z)),
            });
            string name = _screen.Resources.GetGameItemInfos()[6701 + slot].ModelName;
            string path = $@"basedata.cpk\object\zg\{name}.pol";
            GameObject model = _stage.AddPol(path); // InstalledDJ01..04, real resource owner.
            var record = new Bait(state, model, generation);
            _nativePropStates.Add(state);
            _nativePropModels.Add(state, record);
            _bait.Add(record);
            PublishNativeProp(record);
        }

        private void PublishNativeProp(Bait prop)
        {
            GhostHuntPropState state = prop.Native;
            prop.Model.transform.position = state.Position.ToUnityPosition();
            //518D01 render translates, then native Y/X/Z rotations. Unity's X
            // reflection preserves X rotation and reverses Y/Z rotation axes.
            prop.Model.transform.rotation = Quaternion.Euler(0, -state.RotationY, 0) *
                Quaternion.Euler(state.RotationX, 0, 0) * Quaternion.Euler(0, 0, -state.RotationZ);
        }

        private PropCallbacks NativePropCallbacks => _nativePropCallbacks ??= new PropCallbacks
        {
            CurrentGlobalSlot = () => _lastNativeThrowSlot,
            TryWall = TryNativePropWall,
            FireLanding = OnNativeFireLanding,
            Removed = RemoveNativeProp,
        };

        private bool TryNativePropWall(PropVectorGB from, PropVectorGB to, out PropVectorGB impact)
        {
            bool blocked = GhostHuntGeometry.TryHitWalls(_walls, from.ToUnityPosition(), to.ToUnityPosition(), out Vector3 hit);
            GameBoxVector3 native = hit.ToGameBoxPosition();
            impact = new PropVectorGB(native.X, native.Y, native.Z);
            return blocked;
            // Deliberate public Unity wall-interface precision boundary: see report.
        }

        private void OnNativeFireLanding(GhostHuntPropState prop)
        {
            if (!AcceptsCallbacks || !_nativePropModels.TryGetValue(prop, out Bait owner) || owner.Generation != _nativePropGeneration)
                return;
            foreach (Trap trap in _traps)
            {
                if (!trap.Active || trap.Type is not (5 or 6))
                    continue;
                GameBoxVector3 target = trap.Position.ToGameBoxPosition();
                //406402 stores each coordinate difference as Single before
                // handing the vector to Length. Keep the managed length backend
                // explicit; the unavailable A engine precision is not inferred.
                float dx = prop.Position.X - target.X;
                float dy = prop.Position.Y - target.Y;
                float dz = prop.Position.Z - target.Z;
                if (Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz) > 60)
                    continue;
                // For both actual target definitions5/6,516306 accepts and
                // supplies.5. Do NOT pre-rejectBusy:518E99 writesAge=Life after
                // calling handler even if its substate gate rejects this call.
                QueueTrap(trap, null, true, .5f);
                prop.MarkIgnited();
                if (trap.Type == 5)
                    _screen.Context.PlaySound?.Invoke("wd045");
            }
        }

        private void AdvanceNativeProps(float delta)
        {
            GhostHuntPropStep.Advance(_nativePropStates, delta, NativePropCallbacks);
            foreach (Bait prop in _bait)
                PublishNativeProp(prop);
        }

        private void RemoveNativeProp(GhostHuntPropState state)
        {
            if (!_nativePropModels.Remove(state, out Bait prop))
                return;
            _bait.Remove(prop);
            _stage.Remove(prop.Model);
            foreach (Ghost ghost in _ghosts)
                if (ghost.Ai != null && ReferenceEquals(ghost.Ai.Bait, state))
                    ghost.Ai.Bait = null;
        }

        private void ClearNativeProps()
        {
            _nativePropGeneration++;
            _pendingProp = -1;
            foreach (Bait prop in _bait)
                _stage.Remove(prop.Model);
            foreach (Ghost ghost in _ghosts)
                if (ghost.Ai != null)
                    ghost.Ai.Bait = null;
            _bait.Clear();
            _nativePropStates.Clear();
            _nativePropModels.Clear();
            // Do not globally clear stage FX here; existing effects can tail
            // naturally acrossBegin, unlike Reset/Stage.Dispose.
            // Preserve _lastNativeThrowSlot; next real throw overwrites it.
        }

        private void CheckNativeBearTrap(Ghost ghost)
        {
            Vector2Int tile = NativeTilePosition(ghost.Pose.Render);
            foreach (Bait prop in _bait)
            {
                GhostHuntPropState state = prop.Native;
                if (state.ItemType != 3 || state.InFlight || state.State == 2 || !state.Rect.HalfOpenContains(tile.x, tile.y))
                    continue;
                StopGhost(ghost);
                ghost.Snared = 5;
                if (ghost.Type == 0 && _hp > 0)
                    _nativeBossEmote?.Invoke(ghost); // Native EM_YUN11; this route checks playerHP.
                GameBoxVector3 render = ghost.Pose.Render;
                var effect = new GameBoxVector3(render.X, render.Y + 20f, render.Z);
                _stage.AddNativeEffect(426, effect.ToUnityPosition(), NextEffectSeed(), _screen.Context.PlaySound);
                _screen.Context.PlaySound?.Invoke("wd047"); //5190E9 ->5F4410, independently read rawstring.
                state.MarkConsumed();
                return; // Original linked-list first matching trap wins.
            }
        }

        private sealed class Bait
        {
            internal readonly GhostHuntPropState Native;
            internal readonly GameObject Model;
            internal readonly int Generation;

            internal int Type => Native.ItemType;

            internal Vector3 Position => Native.Position.ToUnityPosition();

            internal Bait(GhostHuntPropState native, GameObject model, int generation)
            {
                Native = native;
                Model = model;
                Generation = generation;
            }
        }
    }

    internal static class GhostHuntPropCoordinates
    {
        internal static Vector3 ToUnityPosition(this PropVectorGB point) => new(-point.X / 20f, point.Y / 20f, point.Z / 20f);
    }
}
#endif

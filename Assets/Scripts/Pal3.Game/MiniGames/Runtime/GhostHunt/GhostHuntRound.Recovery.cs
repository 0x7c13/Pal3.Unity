// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed partial class GhostHuntRound
    {
        private GhostHuntRecovery _recovery;
        private readonly List<GhostRecoveryState> _recoveryActors = new();

        private void BeginRecovery()
        {
            if (_recovery != null)
                _recovery.Emit = null;
            var source = new GhostHuntRecovery();
            source.Emit = notification =>
            {
                if (ReferenceEquals(_recovery, source))
                    OnRecoveryEvent(notification);
            };
            _recovery = source;
            _recoveryActors.Clear();
            for (int i = 0; i < _ghosts.Count; i++)
            {
                Ghost ghost = _ghosts[i];
                ghost.Recovery.AllocationIndex = i;
                ghost.Recovery.Type = ghost.Type;
                _recoveryActors.Add(ghost.Recovery);
            }
            _player.SetOpacity(1);
        }

        private void OnRecoveryEvent(RecoveryEvent notification)
        {
            if (!AcceptsCallbacks)
                return;
            Ghost ghost = notification.Actor >= 0 && notification.Actor < _ghosts.Count
                ? _ghosts[notification.Actor] : null;
            switch (notification.Kind)
            {
                case RecoveryEventKind.Stop:
                    if (ghost != null)
                        StopGhost(ghost);
                    break;
                case RecoveryEventKind.Patrol:
                    if (ghost != null)
                    {
                        if (NativeAiOwner(ghost))
                            _nativeAiFsm.Patrol(ghost.Ai, _nativeAiWorld);
                    }
                    break;
                case RecoveryEventKind.RespawnNormal:
                    if (ghost != null)
                    {
                        RespawnNativeGhost(ghost);
                        SyncGhostVisibility(ghost);
                    }
                    break;
                case RecoveryEventKind.Opacity:
                    if (ghost == null)
                        _player.SetOpacity(notification.Value);
                    else
                    {
                        ghost.Actor.SetOpacity(notification.Value);
                        SyncGhostVisibility(ghost);
                    }
                    break;
                case RecoveryEventKind.HurtAction:
                    // GH04 has no z05 entry in the installed original INI.
                    // Native action selection may reject that action; it must
                    // not turn a legitimate range hit into a missing-key error.
                    ghost?.Actor.TrySetAction("z05", restart: true, loop: false);
                    break;
                case RecoveryEventKind.NormalRecovered:
                    _screen.Context.PlaySound?.Invoke("wd037");
                    break;
                case RecoveryEventKind.PlayerHurtApplied:
                    break;
            }
        }

        private void StopGhost(Ghost ghost)
        {
            if (NativeAiOwner(ghost))
                _nativeAiFsm.Stop(ghost.Ai);
        }

        private void SyncGhostVisibility(Ghost ghost) => MiniGameModelStage.SetVisible(ghost.Actor.Root,
            !_editing && ghost.Recovery.ActorEnabled);

        private float StartPlayerHurt(int damage)
        {
            _hp = Math.Max(0, _hp - damage);
            _player.SetAction("z05", restart: true, loop: false);
            _throwRemaining = 0;
            return _player.Duration;
        }

        private bool TryGhostPlayerContact(Ghost ghost)
        {
            bool admitted = _recovery.Contact(ghost.Recovery,
                () => StartPlayerHurt(ghost.Type == 0 ? 12 : ghost.Type == 1 ? 3 : ghost.Type == 2 ? 5 : 7));
            //517325 follows player damage AND the Boss bank/Stop/Busy/player
            //protection writes. Its HP gate is independent of direct traps.
            if (admitted && ghost.Type == 0 && _hp > 0)
                _nativeBossEmote?.Invoke(ghost);
            return admitted;
        }

        private void AdvanceRecovery(float delta)
        {
            _recovery.Advance(delta, _editing, _recoveryActors);
        }

        private void ApplyRecoveryOutcome(bool won)
        {
            _recovery.ApplyOutcome(won, _recoveryActors);
            foreach (Ghost ghost in _ghosts)
            {
                SyncGhostVisibility(ghost);
            }
        }

        private void PreparePlayerModel()
        {
            if (_finished && _won)
                _player.SetAction("z15");
            else if (_player.Action == "z05" && !_player.Completed)
                return;
            else if (_throwRemaining > 0)
                _player.SetAction("z10", loop: false);
            else
            {
                bool walking = !_finished && !_confirmEditingExit && !_fixedControls && _nativePlayerActorEnabled &&
                    (_screen.Direction.sqrMagnitude > .01f || _destination.HasValue);
                _player.SetAction(walking ? "c03" : "c01");
            }
        }
    }
}
#endif

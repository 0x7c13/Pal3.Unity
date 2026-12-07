// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;

    internal enum RecoveryEventKind
    {
        Stop,
        Patrol,
        RespawnNormal,
        Opacity,
        HurtAction,
        PlayerHurtApplied,
        NormalRecovered,
    }

    internal readonly struct RecoveryEvent
    {
        internal RecoveryEvent(RecoveryEventKind kind, int actor, float value = 0f)
        {
            Kind = kind;
            Actor = actor;
            Value = value;
        }

        internal RecoveryEventKind Kind
        {
            get;
        }

        // -1 denotes current player. Nonnegative indices are scene allocations.
        internal int Actor
        {
            get;
        }

        internal float Value
        {
            get;
        }
    }

    internal sealed class GhostRecoveryState
    {
        internal int AllocationIndex;
        internal int Type;
        internal bool CgMarker = true;
        internal bool Busy;
        internal bool DirectTrapFlag;
        internal bool FixedStopped; // Deliberately NOT used by recovery C phase.
        internal bool ActorEnabled = true; // role+278
        internal bool InfoActive = true; // role+90
        internal float Alpha = 1f;
        internal float WaitElapsed;
        internal int WaitSeconds = 1; // fresh fade table 5167D6, not hit duration3
        internal int Phase;
    }

    internal sealed class PlayerRecoveryState
    {
        internal bool Present = true;
        internal bool Protected;
        internal float HurtRemaining;
        internal float LastOpacity = 1f;
    }

    internal sealed class RecoveryBank
    {
        internal float Alpha = 1f;
        internal bool Down;
        internal bool FlashActive;
        internal float Elapsed;
        internal int Duration;
        internal int State;
    }

    internal sealed class GhostHuntRecovery
    {
        internal readonly RecoveryBank Boss = new RecoveryBank();
        internal readonly RecoveryBank Range = new RecoveryBank();
        internal readonly PlayerRecoveryState Player = new PlayerRecoveryState();
        internal bool GameOver;
        internal Action<RecoveryEvent> Emit;

        // Common ordinary-ghost tail of all five native setters. WaitElapsed
        // is intentionally retained, including when a hit interrupts phase2.
        private void BeginNormal(GhostRecoveryState actor)
        {
            Event(RecoveryEventKind.Stop, actor);
            actor.Busy = true;
            actor.Alpha = 1f;
            actor.Phase = 1;
            actor.WaitSeconds = 3;
        }

        // Constant-duration overload is for controlled pure vectors. A live
        // adapter uses the callback overload to read +548 AFTER actual action.
        internal bool Contact(GhostRecoveryState actor, float resultingHurtActionDuration)
            => Contact(actor, () => resultingHurtActionDuration);

        internal bool Contact(GhostRecoveryState actor, Func<float> startPlayerHurtAndReadDuration)
        {
            if (Player.Protected || actor == null)
            {
                return false;
            }
            float resultingHurtActionDuration = startPlayerHurtAndReadDuration();
            Event(RecoveryEventKind.PlayerHurtApplied, null);
            Player.HurtRemaining = (float)((double)resultingHurtActionDuration * 1.5f);
            if (actor.Type == 0)
            {
                Boss.Alpha = 1f;
                Boss.Down = true;
                Boss.FlashActive = true;
                ResetBossTimer();
                Event(RecoveryEventKind.Stop, actor);
                actor.Busy = true;
                Player.Protected = true;
            }
            else
            {
                BeginNormal(actor);
            }
            return true;
        }

        internal bool RangePlayer(float resultingHurtActionDuration)
            => RangePlayer(() => resultingHurtActionDuration);

        internal bool RangePlayer(Func<float> startPlayerHurtAndReadDuration)
        {
            if (Player.Protected)
            {
                return false;
            }
            float resultingHurtActionDuration = startPlayerHurtAndReadDuration();
            Event(RecoveryEventKind.PlayerHurtApplied, null);
            Player.HurtRemaining = (float)((double)resultingHurtActionDuration * .5f);
            Range.Alpha = 1f;
            Range.Down = true;
            Range.FlashActive = true;
            Range.Elapsed = 0f;
            Range.Duration = 5;
            Range.State = 1;
            Player.Protected = true;
            return true;
        }

        internal void Neutral(GhostRecoveryState actor)
        {
            if (actor == null)
            {
                return;
            }
            if (actor.Type == 0)
            {
                Boss.FlashActive = false;
                Boss.Down = false;
                Boss.Alpha = 1f;
                ResetBossTimer();
                Event(RecoveryEventKind.Stop, actor);
                actor.Busy = true;
                // player289 is not cleared here.
            }
            else
            {
                BeginNormal(actor);
            }
        }

        internal bool DirectTrap(GhostRecoveryState actor)
        {
            if (GameOver)
            {
                return false;
            }
            if (actor == null)
            {
                // FX/publication tail belongs to the owner.
                return true;
            }
            if (actor.Type == 0)
            {
                ResetBossTimer(); // Does not reset flash alpha/direction/active.
                Event(RecoveryEventKind.Stop, actor);
                actor.Busy = true;
            }
            else
            {
                BeginNormal(actor);
            }
            actor.DirectTrapFlag = true;
            return true;
        }

        internal void AreaActor(GhostRecoveryState actor)
        {
            // Area admission/count/radius belongs to caller 51765E/517790.
            // Neither of those adds DirectTrap's game-over guard.
            if (actor.Type == 0)
            {
                ResetBossTimer();
                Event(RecoveryEventKind.Stop, actor);
                Event(RecoveryEventKind.HurtAction, actor);
                actor.Busy = true;
            }
            else
            {
                BeginNormal(actor);
            }
        }

        internal void ApplyOutcome(bool victory, IReadOnlyList<GhostRecoveryState> sceneActors)
        {
            if (GameOver)
            {
                return;
            }
            GameOver = true;
            foreach (GhostRecoveryState actor in sceneActors)
            {
                Event(RecoveryEventKind.Stop, actor);
                if (victory)
                {
                    actor.ActorEnabled = false;
                }
                actor.Busy = true;
                actor.FixedStopped = true;
                if (actor.Type > 0)
                {
                    actor.Phase = 0;
                }
            }
            if (victory)
            {
                Player.Protected = false;
                Boss.State = 0;
                Range.State = 0;
                // Flags/other bank fields intentionally retained by this tail.
                Opacity(1f);
            }
            // Losing tail does NOT clear bank states/protection/opacity.
        }

        internal void Advance(float delta, bool editing, IReadOnlyList<GhostRecoveryState> sceneActors)
        {
            if (float.IsNaN(delta) || float.IsInfinity(delta) || delta < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(delta));
            }
            if (sceneActors == null)
            {
                throw new ArgumentNullException(nameof(sceneActors));
            }
            if (editing)
            {
                return;
            }
            // CG phase C precedes player controls, scene actor AI and objects.
            foreach (GhostRecoveryState actor in sceneActors)
            {
                if (actor.Type > 0)
                {
                    AdvanceNormal(delta, actor);
                }
            }
            if (sceneActors.Count > 0)
            {
                GhostRecoveryState first = sceneActors[0];
                if (first.CgMarker && first.Type == 0 && Boss.State == 1)
                {
                    AdvanceBoss(delta, first);
                }
            }
            if (Player.Present && Range.State == 1)
            {
                AdvanceRange(delta);
            }
        }

        private void AdvanceNormal(float delta, GhostRecoveryState actor)
        {
            switch (actor.Phase)
            {
                case 1:
                    actor.Alpha = (float)((double)actor.Alpha - (double)delta * 3f);
                    if (actor.Alpha < 0f)
                    {
                        actor.Alpha = 0f;
                        actor.Phase = 2;
                        actor.ActorEnabled = false;
                    }
                    Event(RecoveryEventKind.Opacity, actor, actor.Alpha);
                    break;
                case 2:
                    actor.WaitElapsed = (float)((double)actor.WaitElapsed + delta);
                    if (actor.WaitSeconds > actor.WaitElapsed)
                    {
                        break;
                    }
                    actor.WaitElapsed = 0f;
                    actor.Phase = 3;
                    actor.ActorEnabled = true;
                    actor.InfoActive = true;
                    Event(RecoveryEventKind.RespawnNormal, actor);
                    // Owner obtains the native spawn, applies logical position
                    // and replaces homeXYZ, then resumes patrol in this order.
                    Event(RecoveryEventKind.Patrol, actor);
                    break;
                case 3:
                    actor.Alpha = (float)((double)actor.Alpha + (double)delta * 3f);
                    if (actor.Alpha > 1f)
                    {
                        actor.Alpha = 1f;
                        actor.Phase = 0;
                        actor.Busy = false;
                        actor.DirectTrapFlag = false;
                        // The owner maps this notification to native sound wd037.
                        Event(RecoveryEventKind.NormalRecovered, actor);
                    }
                    Event(RecoveryEventKind.Opacity, actor, actor.Alpha);
                    break;
            }
        }

        private void AdvanceBoss(float delta, GhostRecoveryState actor)
        {
            AdvanceFlash(Boss, delta);
            double elapsed = (double)Boss.Elapsed + delta;
            Boss.Elapsed = (float)elapsed;
            if (elapsed >= Boss.Duration)
            {
                ClearBank(Boss);
                Opacity(1f);
                if (GameOver)
                {
                    Event(RecoveryEventKind.Stop, actor);
                    actor.Busy = true;
                }
                else
                {
                    Event(RecoveryEventKind.Patrol, actor);
                    actor.Busy = false;
                }
                actor.DirectTrapFlag = false;
                if (!Boss.FlashActive && !Range.FlashActive)
                {
                    Player.Protected = false;
                }
            }
            if (Boss.FlashActive)
            {
                Opacity(Boss.Alpha);
            }
        }

        private void AdvanceRange(float delta)
        {
            AdvanceFlash(Range, delta);
            double elapsed = (double)Range.Elapsed + delta;
            Range.Elapsed = (float)elapsed;
            if (elapsed >= Range.Duration)
            {
                ClearBank(Range);
                // 51851A reads BOSS73910, not just-reset RANGE73924.
                Opacity(Boss.Alpha);
                if (!Range.FlashActive && !Boss.FlashActive)
                {
                    Player.Protected = false;
                }
            }
            if (Range.FlashActive)
            {
                Opacity(Range.Alpha);
            }
        }

        private static void AdvanceFlash(RecoveryBank bank, float delta)
        {
            if (!bank.FlashActive)
            {
                return;
            }
            double alpha = bank.Down ? (double)bank.Alpha - (double)delta * 16f
                : (double)bank.Alpha + (double)delta * 16f;
            bank.Alpha = (float)alpha;
            if (bank.Down && alpha <= 0d)
            {
                bank.Alpha = 0f;
                bank.Down = false;
            }
            else if (!bank.Down && alpha >= 1d)
            {
                bank.Alpha = 1f;
                bank.Down = true;
            }
        }

        private static void ClearBank(RecoveryBank bank)
        {
            bank.Alpha = 1f;
            bank.Down = false;
            bank.FlashActive = false;
            bank.Elapsed = 0f;
            bank.Duration = 0;
            bank.State = 0;
        }

        private void ResetBossTimer()
        {
            Boss.Elapsed = 0f;
            Boss.Duration = 5;
            Boss.State = 1;
        }

        private void Opacity(float alpha)
        {
            Player.LastOpacity = alpha;
            Event(RecoveryEventKind.Opacity, null, alpha);
        }

        private void Event(RecoveryEventKind kind, GhostRecoveryState actor, float value = 0f)
            => Emit?.Invoke(new RecoveryEvent(kind, actor?.AllocationIndex ?? -1, value));
    }
}
#endif

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Linq;

    internal sealed class EncampBarState
    {
        internal const float Length = 70;
        private readonly float _valuePerPixel;
        private readonly float _target;

        internal float Pixels
        {
            get; private set;
        }

        internal float Value => Pixels * _valuePerPixel;

        internal bool Reached
        {
            get; private set;
        }

        internal EncampBarState(int maximum, int current)
        {
            if (maximum < 0)
                throw new ArgumentOutOfRangeException(nameof(maximum));
            _valuePerPixel = maximum / Length;
            // A zero maximum is an explicit defensive compatibility case; it
            // is not used to derive the native positive-maximum bar vectors.
            _target = maximum == 0 ? 0 : Math.Clamp(current, 0, maximum) * (Length / maximum);
        }

        internal void Advance(float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            if (Pixels == _target)
            {
                Reached = true;
                return;
            }
            Pixels = Math.Min(_target, Pixels + delta * 36);
            // Native UIProgressBar does not mark equality until the next
            // child callback, even when this update just clamped to target.
            Reached = false;
        }
    }

    internal readonly struct EncampMemberValues
    {
        internal readonly int ActorId, Jing, MaxJing, Shen, MaxShen;

        internal EncampMemberValues(int actorId, int jing, int maxJing, int shen, int maxShen)
        {
            ActorId = actorId;
            Jing = jing;
            MaxJing = maxJing;
            Shen = shen;
            MaxShen = maxShen;
        }
    }

    internal sealed class EncampMemberProgress
    {
        internal EncampMemberValues Values
        {
            get;
        }

        internal EncampBarState Jing
        {
            get;
        }

        internal EncampBarState Shen
        {
            get;
        }

        internal int DisplayedJing
        {
            get; private set;
        }

        internal int DisplayedShen
        {
            get; private set;
        }

        internal EncampMemberProgress(EncampMemberValues values)
        {
            Values = values;
            Jing = new EncampBarState(values.MaxJing, values.Jing);
            Shen = new EncampBarState(values.MaxShen, values.Shen);
        }

        internal void ReadParentValues()
        {
            // Explicit modern rounding policy. The original fistp depends on
            // the process FCW; arbitrary half-integer bit parity is unproven.
            DisplayedJing = (int)MathF.Round(Jing.Value, MidpointRounding.ToEven);
            DisplayedShen = (int)MathF.Round(Shen.Value, MidpointRounding.ToEven);
        }
    }

    internal sealed class EncampRoundState
    {
        private readonly Func<int[]> _members;
        private readonly Func<uint> _uiMilliseconds;
        private readonly Func<uint> _seedMilliseconds;
        private readonly Action<uint> _seed;
        private readonly Func<int> _next;
        private readonly Action _startTurning;
        private readonly Action _stopTurning;
        private readonly Action<int, int[]> _settle;
        private readonly Func<EncampMemberValues[]> _captureStatistics;
        private readonly float _wheelScale;
        private bool _instructionsPending;
        private bool _messagePending;
        private bool _stopPending;
        private bool _exitPending;
        private bool _stopping;
        private bool _dialogArmed;
        private uint _dialogStarted;
        private float _expansionSeconds;

        internal EncampPhase Phase { get; private set; } = EncampPhase.Instructions;

        internal int[] Portraits { get; } = new[] { -1, -1, -1, -1 };

        internal EncampMemberProgress[] Statistics { get; private set; } = Array.Empty<EncampMemberProgress>();

        internal float Speed
        {
            get; private set;
        }

        internal float PointerAngle
        {
            get; private set;
        }

        internal float MessageExpansion => Math.Clamp(_expansionSeconds / .5f, 0, 1);

        internal bool DialogAdmitted
        {
            get; private set;
        }

        internal bool CanExitStatistics
        {
            get; private set;
        }

        internal int DispatchCount
        {
            get; private set;
        }

        internal int SettlementCount
        {
            get; private set;
        }

        internal bool IsStopping => _stopping || _stopPending;

        internal EncampRoundState(Func<int[]> members, Func<uint> uiMilliseconds,
            Func<uint> seedMilliseconds, Action<uint> seed, Func<int> next,
            Action startTurning, Action stopTurning, Action<int, int[]> settle,
            Func<EncampMemberValues[]> captureStatistics, float wheelScale = 1)
        {
            _members = members ?? throw new ArgumentNullException(nameof(members));
            _uiMilliseconds = uiMilliseconds ?? throw new ArgumentNullException(nameof(uiMilliseconds));
            _seedMilliseconds = seedMilliseconds ?? throw new ArgumentNullException(nameof(seedMilliseconds));
            _seed = seed ?? throw new ArgumentNullException(nameof(seed));
            _next = next ?? throw new ArgumentNullException(nameof(next));
            _startTurning = startTurning ?? throw new ArgumentNullException(nameof(startTurning));
            _stopTurning = stopTurning ?? throw new ArgumentNullException(nameof(stopTurning));
            _settle = settle ?? throw new ArgumentNullException(nameof(settle));
            _captureStatistics = captureStatistics ?? throw new ArgumentNullException(nameof(captureStatistics));
            if (!float.IsFinite(wheelScale) || wheelScale <= 0)
                throw new ArgumentOutOfRangeException(nameof(wheelScale));
            _wheelScale = wheelScale;
            CurrentMembers();
        }

        internal static int RecoveryPercent(float angle) => angle <= 180 ? 0 : angle <= 270 ? 30 :
            angle <= 318.6f ? 50 : angle <= 354.2f ? 75 : angle <= 359 ? 100 : 0;

        internal void Instructions()
        {
            if (Phase == EncampPhase.Instructions)
                _instructionsPending = true;
        }

        internal void AcknowledgeMessage()
        {
            if ((Phase is EncampPhase.Prompt or EncampPhase.Result) && DialogAdmitted)
                _messagePending = true;
        }

        internal void Stop()
        {
            if (Phase == EncampPhase.Wheel)
                _stopPending = true;
        }

        internal void Continue()
        {
            if (Phase == EncampPhase.Statistics && CanExitStatistics)
                _exitPending = true;
        }

        // This is the parent's work, before the original children consume
        // this callback's pointer/key edges and before their visual updates.
        internal void BeginParent(float delta)
        {
            ValidateDelta(delta);
            if (Phase == EncampPhase.Closed)
                return;
            if (_messagePending && Phase == EncampPhase.Prompt)
            {
                _messagePending = false;
                Phase = EncampPhase.Wheel;
                _startTurning();
                if (Phase == EncampPhase.Closed)
                    return;
            }
            if (Phase == EncampPhase.Wheel)
            {
                Speed = Math.Clamp(Speed + (_stopping ? -1 : 1) * .08f * (delta * _wheelScale * 36.6f), 0, 5);
                bool stopped = _stopping && Speed <= 0;
                int percent = stopped ? RecoveryPercent(360 - PointerAngle) : 0;
                DispatchPortraits();
                if (stopped)
                {
                    // StopSnd lies between the two native dispatch calls. A
                    // real uptime source may change before the second seed.
                    _stopTurning();
                    if (Phase == EncampPhase.Closed)
                        return;
                    DispatchPortraits();
                    BeginDialog(EncampPhase.Result);
                    SettlementCount++;
                    _settle(percent, (int[])Portraits.Clone());
                }
            }
            if (_messagePending && Phase == EncampPhase.Result)
            {
                _messagePending = false;
                Statistics = _captureStatistics().OrderBy(value => value.ActorId)
                    .Select(value => new EncampMemberProgress(value)).ToArray();
                if (Statistics.Length == 0)
                    throw new InvalidOperationException("Encampment statistics require a party member.");
                Phase = EncampPhase.Statistics;
            }
            if (Phase == EncampPhase.Statistics)
            {
                foreach (EncampMemberProgress member in Statistics)
                {
                    member.ReadParentValues();
                    if (member.Jing.Reached)
                        CanExitStatistics = true;
                }
            }
            if (_exitPending)
                Phase = EncampPhase.Closed;
        }

        internal void AdvanceChildren(float delta)
        {
            ValidateDelta(delta);
            if (Phase == EncampPhase.Closed)
                return;
            if (Phase is EncampPhase.Prompt or EncampPhase.Result)
            {
                uint now = _uiMilliseconds();
                if (!_dialogArmed)
                {
                    _dialogArmed = true;
                    _dialogStarted = now;
                }
                else if (unchecked(now - _dialogStarted) > 600)
                {
                    DialogAdmitted = true;
                }
                if (Phase == EncampPhase.Prompt)
                    _expansionSeconds = Math.Min(.5f, _expansionSeconds + delta);
            }
            if (Phase is EncampPhase.Wheel or EncampPhase.Result or EncampPhase.Statistics)
            {
                PointerAngle -= Speed * _wheelScale;
                if (PointerAngle < 0)
                    PointerAngle = 359;
            }
            foreach (EncampMemberProgress member in Statistics)
            {
                member.Shen.Advance(delta);
                member.Jing.Advance(delta);
            }
            // The pointer child precedes the wheel child; a stop click only
            // changes the acceleration used by the next parent callback.
            if (_stopPending)
            {
                _stopPending = false;
                _stopping = true;
            }
            // The early-created remark child is reached after both dialogs.
            // A newly opened prompt does not receive its first update here.
            if (_instructionsPending)
            {
                _instructionsPending = false;
                BeginDialog(EncampPhase.Prompt);
            }
        }

        internal void Retire()
        {
            Phase = EncampPhase.Closed;
            _instructionsPending = _messagePending = _stopPending = _exitPending = false;
        }

        private void BeginDialog(EncampPhase phase)
        {
            Phase = phase;
            DialogAdmitted = false;
            _dialogArmed = false;
            _expansionSeconds = 0;
        }

        private int[] CurrentMembers()
        {
            int[] members = _members();
            if (members == null || members.Length == 0 || members.Any(member => member is < 0 or > 4))
                throw new InvalidOperationException("Encampment requires a valid nonempty PAL3 party.");
            return members;
        }

        private void DispatchPortraits()
        {
            int[] members = CurrentMembers();
            _seed(_seedMilliseconds());
            for (int slot = 0; slot < Portraits.Length; slot++)
            {
                int actor;
                do
                {
                    int value = _next();
                    if (value is < 0 or > 32767)
                        throw new InvalidOperationException("Encampment requires a 15-bit CRT rand value.");
                    actor = value % 5;
                }
                while (!members.Contains(actor));
                Portraits[slot] = actor;
            }
            DispatchCount++;
        }

        private static void ValidateDelta(float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
        }
    }
}
#endif

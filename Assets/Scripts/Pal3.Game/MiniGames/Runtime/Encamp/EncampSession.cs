// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using global::Pal3.MiniGames;
    using UnityEngine;

    internal sealed class EncampSession
    {
        private readonly MiniGameScreen _screen;
        private readonly EncampRoundState _state;
        private readonly EncampDisplay _display = new();
        private readonly EncampStage _stage;
        private readonly EncampPresentation _view;
        private readonly Func<int, string> _text;
        private IDisposable _turning;
        private uint _sandboxCrt;
        private double _manualMilliseconds;
        private int _acceptedInputFrame = int.MinValue;
        private bool _directionHeld;
        private bool _retired;

        internal EncampRoundState State => _state;

        internal EncampDisplay Display => _display;

        internal static void Open(MiniGameRuntimeHost host, int direction) =>
            host.Open(host.Resources.Codepage == 950 ? "宿營" : "宿营", screen => _ = new EncampSession(screen, direction));

        private EncampSession(MiniGameScreen screen, int direction)
        {
            _screen = screen;
            if (direction is < 0 or > 3)
                throw new ArgumentOutOfRangeException(nameof(direction));
            MiniGameContext context = screen.Context;
            bool productionRandom = context.EncampSeed != null && context.EncampNext != null;
            if ((context.EncampSeed != null) != (context.EncampNext != null))
                throw new InvalidOperationException("Encampment seed and rand must share one owner.");
            uint UiMilliseconds() => context.EncampUiMilliseconds?.Invoke() ??
                (screen.IsManual ? unchecked((uint)_manualMilliseconds) : unchecked((uint)Environment.TickCount));
            uint SeedMilliseconds() => context.EncampSeedMilliseconds?.Invoke() ??
                (screen.Options.UseFixedSeed
                    ? unchecked((uint)screen.Options.Seed + (uint)_manualMilliseconds)
                    : unchecked((uint)Environment.TickCount));
            void Seed(uint value)
            {
                if (productionRandom)
                    context.EncampSeed(value);
                else
                    _sandboxCrt = value;
            }
            int Next()
            {
                if (productionRandom)
                    return context.EncampNext();
                _sandboxCrt = unchecked(_sandboxCrt * 214013u + 2531011u);
                return (int)((_sandboxCrt >> 16) & 32767u);
            }
            _state = new EncampRoundState(() => context.Party.Members, UiMilliseconds, SeedMilliseconds, Seed, Next,
                StartTurning, StopTurning, Settle, CaptureStatistics, screen.Options.EncampSpeedScale);
            string language = screen.Resources.ReadBaseDataText("AssisLang.lang");
            _text = id =>
            {
                Match match = Regex.Match(language, $@"(?m)^\s*Lang{id:000}\s+\$([^&]+)&");
                if (!match.Success)
                    throw new InvalidDataException("Missing native Encampment text: " + id);
                return match.Groups[1].Value.Replace("\\n", "\n");
            };
            float emissive = context.EncampActorEmissiveFactor?.Invoke() ?? .7f;
            _stage = screen.Own(new EncampStage(screen, direction, context.Party.Members, emissive));
            screen.PlayMusic(string.Empty);
            var actions = new EncampActions
            {
                Instructions = () => Accept(EncampPhase.Instructions, _state.Instructions),
                Prompt = () => Accept(EncampPhase.Prompt, _state.AcknowledgeMessage),
                Stop = () => Accept(EncampPhase.Wheel, _state.Stop),
                Result = () => Accept(EncampPhase.Result, () =>
                {
                    _state.AcknowledgeMessage();
                    context.PlaySound?.Invoke("wa001");
                }),
                Continue = () => Accept(EncampPhase.Statistics, _state.Continue)
            };
            _view = screen.Own(new EncampPresentation(screen, _display, actions,
                ReadRemarks(screen.Resources.ReadBaseDataText(@"SubGame\Encampment\Encamp.rmk"))));
            screen.PrepareInput = Prepare;
            screen.Tick = Tick;
            screen.Primary = Primary;
            screen.Cancel = Cancel;
            screen.IgnorePointerPress = () => _retired || _acceptedInputFrame == screen.InputFrame;
            screen.Closing += _ => Retire();
            Project();
            _stage.Advance(0);
            _stage.Render();
            _view.Render();
            context.PlaySound?.Invoke("wa032");
        }

        private void Accept(EncampPhase phase, Action action)
        {
            if (_retired || !_screen.IsOpen || !_screen.IsReady || _state.Phase != phase ||
                _acceptedInputFrame == _screen.InputFrame)
                return;
            if ((phase is EncampPhase.Prompt or EncampPhase.Result) && !_state.DialogAdmitted)
                return;
            if (phase == EncampPhase.Statistics && !_state.CanExitStatistics)
                return;
            _acceptedInputFrame = _screen.InputFrame;
            action();
            Project();
        }

        private void Primary()
        {
            switch (_state.Phase)
            {
                case EncampPhase.Instructions:
                    Accept(EncampPhase.Instructions, _state.Instructions);
                    break;
                case EncampPhase.Prompt:
                    Accept(EncampPhase.Prompt, _state.AcknowledgeMessage);
                    break;
                case EncampPhase.Wheel:
                    Accept(EncampPhase.Wheel, _state.Stop);
                    break;
                case EncampPhase.Result:
                    Accept(EncampPhase.Result, () =>
                    {
                        _state.AcknowledgeMessage();
                        _screen.Context.PlaySound?.Invoke("wa001");
                    });
                    break;
                case EncampPhase.Statistics:
                    Accept(EncampPhase.Statistics, _state.Continue);
                    break;
            }
        }

        private void Cancel()
        {
            // Native Escape acknowledges the admitted information message;
            // it is not a cancellation of the whole camping game.
            if (_state.Phase == EncampPhase.Prompt)
                Accept(EncampPhase.Prompt, _state.AcknowledgeMessage);
        }

        private void Prepare(float delta)
        {
            if (_retired)
                return;
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            _manualMilliseconds += delta * 1000.0;
            _state.BeginParent(delta);
            if (_state.Phase == EncampPhase.Closed)
            {
                _screen.Close();
                return;
            }
            bool direction = _screen.Input.Direction.sqrMagnitude > .16f;
            bool tab = _screen.Input.Alternate;
            if (_state.Phase == EncampPhase.Prompt && (direction && !_directionHeld || tab))
                Accept(EncampPhase.Prompt, _state.AcknowledgeMessage);
            _directionHeld = direction;
            Project();
        }

        private void Tick(float delta)
        {
            if (_retired)
                return;
            _state.AdvanceChildren(delta);
            _stage.Advance(delta);
            _stage.Render();
            Project();
            _view.Render();
        }

        private void StartTurning() => _turning = _screen.PlayLoop("wa033");

        private void StopTurning()
        {
            _turning?.Dispose();
            _turning = null;
        }

        private void Settle(int percent, int[] portraits)
        {
            if (_retired || !_screen.IsOpen)
                return;
            int[] members = _screen.Context.Party.Members;
            int same = portraits.All(actor => actor == portraits[0]) && members.Contains(portraits[0]) ? portraits[0] : -1;
            ApplyResult(_screen.Context.Party, portraits, percent, name =>
            {
                if (!_retired && _screen.IsOpen)
                    _screen.Context.PlaySound?.Invoke(name);
            });
            string ordinary = _text(185) + _text(156) + _text(14) + percent + "%";
            _display.ResultText = ordinary;
            _display.BonusText = same is 0 or 4 ? _text(64 + same) + _text(154) :
                same >= 0 ? _text(64 + same) + _text(155) + "+10" : string.Empty;
        }

        private EncampMemberValues[] CaptureStatistics() => _screen.Context.Party.Members.Distinct().OrderBy(actor => actor)
            .Select(actor =>
            {
                int[] current = _screen.Context.Party.GetCurrentAttributes(actor);
                int[] maximum = _screen.Context.Party.GetMaximumAttributes(actor);
                return new EncampMemberValues(actor, current[0], maximum[0], current[2], maximum[2]);
            }).ToArray();

        private void Project()
        {
            _display.Phase = _state.Phase;
            _display.PointerAngle = _state.PointerAngle;
            _display.Portraits = _state.Portraits;
            _display.MessageExpansion = _state.MessageExpansion;
            _display.DialogAdmitted = _state.DialogAdmitted;
            _display.CanExitStatistics = _state.CanExitStatistics;
            _display.IsStopping = _state.IsStopping;
            if (_display.Members.Length != _state.Statistics.Length)
                _display.Members = _state.Statistics.Select(member => new EncampMemberDisplay
                {
                    ActorId = member.Values.ActorId,
                    Name = _screen.Context.Party.GetName(member.Values.ActorId),
                    MaxJing = member.Values.MaxJing,
                    MaxShen = member.Values.MaxShen
                }).ToArray();
            for (int index = 0; index < _state.Statistics.Length; index++)
            {
                EncampMemberProgress member = _state.Statistics[index];
                EncampMemberDisplay display = _display.Members[index];
                display.DisplayedJing = member.DisplayedJing;
                display.DisplayedShen = member.DisplayedShen;
                display.JingPixels = member.Jing.Pixels;
                display.ShenPixels = member.Shen.Pixels;
            }
            _screen.PointerPressConfirms = _state.Phase == EncampPhase.Prompt;
        }

        private void Retire()
        {
            if (_retired)
                return;
            _retired = true;
            _state.Retire();
            StopTurning();
        }

        internal static int RecoveryPercent(float angle) => EncampRoundState.RecoveryPercent(Mathf.Repeat(angle, 360));

        internal static string ReadRemarks(string source)
        {
            Match section = Regex.Match(source ?? string.Empty,
                @"(?ims)^\s*Begin\s*,\s*sec1\s*$\s*(.*?)^\s*end\s*$");
            Match remark = Regex.Match(section.Groups[1].Value,
                @"(?ms)^\s*EncampRemark\s+\$([^&]*)&");
            if (!section.Success || !remark.Success || string.IsNullOrWhiteSpace(remark.Groups[1].Value))
                throw new InvalidDataException("Missing native Encampment remarks.");
            return remark.Groups[1].Value.Replace("\\n", "\n");
        }

        internal static string ApplyResult(IMiniGameParty party, int[] portraits, int percent, Action<string> sound = null)
        {
            if (percent is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(percent));
            int[] members = party.Members;
            int same = portraits.Length == 4 && portraits.All(actor => actor == portraits[0]) && members.Contains(portraits[0]) ? portraits[0] : -1;
            if (same is 0 or 4)
            {
                int[] maximum = party.GetMaximumAttributes(same);
                for (int attribute = 0; attribute < 3; attribute++)
                    party.SetAttribute(same, attribute, maximum[attribute]);
                sound?.Invoke("wd003");
            }
            else if (same is >= 1 and <= 3)
            {
                Heal(same);
                party.AddFavor(same, 10);
                sound?.Invoke("wa009");
            }
            for (int actor = 0; actor < 5; actor++)
            {
                if (members.Contains(actor))
                    Heal(actor);
                sound?.Invoke("wd001");
            }
            return $"全队恢复精 {percent}%" + (same is 0 or 4 ? $"\n{party.GetName(same)}的精、气、神全部恢复" :
                same >= 0 ? $"\n{party.GetName(same)}额外恢复精，好感 +10" : "");

            void Heal(int actor)
            {
                int maximum = party.GetMaximumAttributes(actor)[0];
                int current = party.GetCurrentAttributes(actor)[0];
                int healing = (int)((long)maximum * percent / 100);
                party.SetAttribute(actor, 0, (int)Math.Min(maximum, (long)current + healing));
            }
        }
    }
}
#endif

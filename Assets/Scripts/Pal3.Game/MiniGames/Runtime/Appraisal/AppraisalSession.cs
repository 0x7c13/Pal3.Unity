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
    using UnityEngine;

    internal sealed class AppraisalSession
    {
        private static readonly int[] TrueItems = { 6025, 6021, 6023, 6010, 6001 };
        private static readonly int[] Rewards = { 6301, 6302, 6303, 6304, 6305 };
        private readonly MiniGameScreen _screen;
        private readonly AppraisalState _state;
        private readonly AppraisalModels _models;
        private readonly AppraisalPresentation _view;
        private bool _settled;
        private bool _overflow;
        private bool _suppressPrimary;
        private int _previousChoiceAxis;
        private int _previousVerticalAxis;
        private double _uiMilliseconds;
        private double _acknowledgementStarted;
        private bool _acknowledgementTimerArmed;
        private bool _acknowledgementReady;
        private bool _exitRequested;
        private bool _exitSelected;
        private int _modalFrame = -1;

        internal AppraisalState State => _state;

        internal static void Open(MiniGameRuntimeHost host) => host.Open(host.Resources.Codepage == 950 ? "古董鑑定" : "古董鉴定", screen => _ = new AppraisalSession(screen));

        private AppraisalSession(MiniGameScreen screen)
        {
            _screen = screen;
            screen.PlayMusic(string.Empty);
            screen.Context.AppraisalResult?.Invoke(0);
            _state = new AppraisalState(screen.Options.AppraisalSeconds, () => screen.Random.Range(0, 2));
            var items = screen.Resources.GetGameItemInfos();
            string text = screen.Resources.ReadBaseDataText(@"SubGame\Appraise\Exhibit\Appraise.dft");
            string[] hints = Enumerable.Range(0, 5).Select(index =>
            {
                Match match = Regex.Match(text, $@"Diffent{index}\s*\$([^&]+)&");
                if (!match.Success)
                    throw new InvalidDataException("Missing appraisal difference description: " + index);
                return match.Groups[1].Value;
            }).ToArray();
            _models = screen.Own(new AppraisalModels(screen, TrueItems, Rewards));
            _view = screen.Own(new AppraisalPresentation(screen, _state,
                TrueItems.Select(id => items[id].Name).ToArray(),
                TrueItems.Select(id => items[id].Description).ToArray(), hints,
                Rewards.Select(id => items[id].Name).ToArray(), screen.Context.AppraisalRewardsAllowed,
                new AppraisalActions
                {
                    SelectStudy = SelectStudy,
                    Start = Begin,
                    StudyOverview = StudyOverview,
                    SelectQueue = SelectQueue,
                    SelectSide = SelectSide,
                    Confirm = Confirm,
                    ArmMagnifier = ArmMagnifier,
                    Magnify = Magnify,
                    Recover = Recover,
                    Acknowledge = Acknowledge,
                    CanAcknowledge = () => _acknowledgementReady,
                    Claim = Claim,
                    AbandonRewards = AbandonRewards,
                    Cancel = Cancel,
                    ExitDecision = ExitDecision,
                    AdjustZoom = AdjustZoom,
                    Drag = Drag,
                }));
            screen.PrepareInput = PrepareInput;
            screen.Primary = Primary;
            screen.Cancel = Cancel;
            screen.Tick = Tick;
            _view.Refresh();
        }

        private bool AcceptsActions => _screen.CanAcceptInput && _modalFrame != _screen.InputFrame;

        private void Sound(string name) => _screen.Context.PlaySound?.Invoke(name);

        private void SelectStudy(int index)
        {
            if (!AcceptsActions || !_state.SelectStudy(index))
                return;
            _models.ResetView();
            Sound("wa001");
            _view.Refresh();
        }

        private void StudyOverview()
        {
            if (!AcceptsActions || !_state.CloseStudyZoom())
                return;
            _models.ResetView();
            Sound("wa001");
            _view.Refresh();
        }

        private void Begin()
        {
            if (!AcceptsActions || !_state.Begin())
                return;
            _models.ResetView();
            _screen.Context.AppraisalStarted?.Invoke();
            _screen.PlayMusic("PI23");
            Sound("wa001");
            _view.Refresh();
        }

        private void SelectQueue(int index)
        {
            if (!AcceptsActions)
                return;
            if (_state.SelectQueue(index))
            {
                _models.ResetView();
                Sound("wa001");
                _view.Refresh();
            }
            else if (_state.Mode is AppraisalMode.Comparing or AppraisalMode.Magnified)
                Sound("wa004");
        }

        private void SelectSide(int side)
        {
            if (!AcceptsActions || !_state.SelectSide(side))
                return;
            Sound("wa001");
            _view.Refresh();
        }

        private void Confirm()
        {
            if (!AcceptsActions || !_state.Confirm())
                return;
            _acknowledgementReady = _acknowledgementTimerArmed = false;
            if (_state.Mode == AppraisalMode.FailedAcknowledgement)
                Sound("wa034");
            Sound("wa001");
            _view.Refresh();
        }

        private void Acknowledge()
        {
            if (!AcceptsActions || !_acknowledgementReady || !_state.Acknowledge())
                return;
            _modalFrame = _screen.InputFrame;
            _acknowledgementReady = _acknowledgementTimerArmed = false;
            _models.ResetView();
            if (_state.Success)
                Sound("wa036");
            _view.Refresh();
        }

        private void ArmMagnifier(int index)
        {
            if (!AcceptsActions || !_state.ArmMagnifier(index))
                return;
            Sound("wa001");
            _view.Refresh();
        }

        private void Magnify(int side)
        {
            if (!AcceptsActions || !_state.Magnify(side))
                return;
            _models.ResetView();
            _view.Refresh();
        }

        private void Recover()
        {
            if (!AcceptsActions || !_state.Recover())
                return;
            _models.ResetView();
            _view.Refresh();
        }

        private void AdjustZoom(float factor)
        {
            if (AcceptsActions && _state.CanManipulateModel)
                _models.AdjustZoom(factor);
        }

        private void Drag(Vector2 delta)
        {
            if (AcceptsActions && _state.CanManipulateModel)
                _models.Drag(delta);
        }

        private void Claim()
        {
            if (AcceptsActions && Settle(discard: false))
                _screen.Close();
        }

        private void AbandonRewards()
        {
            if (AcceptsActions && _overflow && Settle(discard: true))
                _screen.Close();
        }

        private bool Settle(bool discard)
        {
            if (_settled || _state.Mode != AppraisalMode.Result)
                return false;
            var changes = Enumerable.Range(0, 5)
                .Where(index => !discard && _screen.Context.AppraisalRewardsAllowed && (_state.SuccessfulMask & (1 << index)) != 0)
                .ToDictionary(index => Rewards[index], _ => 1L);
            if (!_screen.Context.Economy.TryApplyInventoryChanges(changes))
            {
                _modalFrame = _screen.InputFrame;
                _overflow = true;
                _view.Refresh(overflow: true);
                return false;
            }
            _settled = true;
            _screen.Context.AppraisalResult?.Invoke(_state.Success ? 1 : -1);
            foreach (int id in changes.Keys)
                _screen.Context.Economy.NotifyItemGranted(id, 1);
            return true;
        }

        private void Cancel()
        {
            if (!AcceptsActions)
                return;
            if (_exitRequested)
            {
                ExitDecision(false);
                return;
            }
            switch (_state.Mode)
            {
                case AppraisalMode.MagnifierArmed:
                case AppraisalMode.Magnified:
                    Recover();
                    break;
                case AppraisalMode.Study when _state.StudyZoomed:
                    StudyOverview();
                    break;
                case AppraisalMode.Study:
                    if (_screen.Context.AppraisalRewardsAllowed && !_screen.IsManual)
                        RequestExit();
                    else
                        _screen.Close();
                    break;
                case AppraisalMode.CorrectAcknowledgement:
                case AppraisalMode.FailedAcknowledgement:
                    Acknowledge();
                    break;
                case AppraisalMode.Result:
                    if (_overflow)
                        AbandonRewards();
                    else
                        Claim();
                    break;
                case AppraisalMode.Comparing:
                    RequestExit();
                    break;
            }
        }

        private void RequestExit()
        {
            _exitRequested = true;
            _exitSelected = false;
            _modalFrame = _screen.InputFrame;
            _view.Refresh(_overflow, confirmExit: true);
        }

        private void ExitDecision(bool exit)
        {
            if (!AcceptsActions || !_exitRequested)
                return;
            _exitRequested = false;
            _modalFrame = _screen.InputFrame;
            if (exit && _state.Mode == AppraisalMode.Study)
            {
                _screen.Close();
                return;
            }
            if (exit)
                _state.CancelRound();
            _view.Refresh(_overflow);
        }

        private void PrepareInput(float delta)
        {
            MiniGameInput input = _screen.Input;
            _suppressPrimary = input.Cancel || input.Secondary;
            int axis = input.Direction.x < -.5f ? -1 : input.Direction.x > .5f ? 1 : 0;
            int vertical = input.Direction.y < -.5f ? -1 : input.Direction.y > .5f ? 1 : 0;
            if (_exitRequested)
            {
                if (AcceptsActions && axis != 0 && axis != _previousChoiceAxis)
                    _exitSelected = axis > 0;
                _previousChoiceAxis = axis;
                _previousVerticalAxis = vertical;
                return;
            }
            if (input.Secondary)
            {
                if (_state.Mode == AppraisalMode.Study && _state.StudyZoomed)
                    StudyOverview();
                else if (_state.Mode is AppraisalMode.MagnifierArmed or AppraisalMode.Magnified)
                    Recover();
            }
            if (_suppressPrimary)
            {
                _previousChoiceAxis = axis;
                _previousVerticalAxis = vertical;
                return;
            }
            if (_state.Mode == AppraisalMode.Study)
            {
                if (input.Previous || input.Next || input.Alternate)
                    SelectStudy((_state.StudyItem + (input.Previous ? 4 : 1)) % 5);
            }
            else if (_state.Mode == AppraisalMode.Comparing)
            {
                if (input.Previous)
                    SelectSide(0);
                else if (input.Next)
                    SelectSide(1);
                else if (axis != 0 && axis != _previousChoiceAxis)
                    SelectSide(axis < 0 ? 0 : 1);
                if (input.Primary && (input.LeftHeld || input.RightHeld))
                {
                    int side = input.RightHeld ? 1 : 0;
                    if (_state.SelectedSide != side)
                        SelectSide(side);
                }
                if (input.Alternate)
                {
                    int next = (_state.CurrentItem + 1) % 5;
                    while (_state.IsCompleted(next))
                        next = (next + 1) % 5;
                    SelectQueue(next);
                }
                if (input.Buy)
                {
                    for (int index = 0; index < 3; index++)
                    {
                        if ((_state.UsedMagnifierMask & (1 << index)) == 0)
                        {
                            ArmMagnifier(index);
                            break;
                        }
                    }
                }
            }
            else if (_state.Mode is AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement)
            {
                if (input.Previous || input.Next || input.Alternate ||
                    axis != 0 && axis != _previousChoiceAxis || vertical != 0 && vertical != _previousVerticalAxis)
                    Acknowledge();
            }
            _previousChoiceAxis = axis;
            _previousVerticalAxis = vertical;
        }

        private void Primary()
        {
            if (!AcceptsActions || _suppressPrimary)
                return;
            if (_exitRequested)
            {
                ExitDecision(_exitSelected);
                return;
            }
            switch (_state.Mode)
            {
                case AppraisalMode.Study:
                    if (_state.StudyZoomed)
                        Begin();
                    else
                        SelectStudy(_state.StudyItem);
                    break;
                case AppraisalMode.Comparing:
                    if (_state.SelectedSide >= 0)
                        Confirm();
                    else
                        SelectSide(0);
                    break;
                case AppraisalMode.MagnifierArmed:
                    Magnify(_screen.Input.RightHeld ? 1 : 0);
                    break;
                case AppraisalMode.Magnified:
                    Recover();
                    break;
                case AppraisalMode.CorrectAcknowledgement:
                case AppraisalMode.FailedAcknowledgement:
                    Acknowledge();
                    break;
                case AppraisalMode.Result:
                    Claim();
                    break;
            }
        }

        private void Tick(float delta)
        {
            // The exit decision freezes both clocks, including the fractional second in progress.
            if (_exitRequested)
            {
                _view.Refresh(_overflow, confirmExit: true, exitSelected: _exitSelected);
                return;
            }
            _state.Tick(delta);
            _uiMilliseconds += delta * 1000d;
            if (_state.Mode is AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement)
            {
                // The native MUIDialog has a separate, unscaled strict600ms input gate.
                // Devices are processed before Tick, so only a later fresh edge can accept it.
                double now = Math.Floor(_uiMilliseconds);
                if (!_acknowledgementTimerArmed)
                {
                    _acknowledgementStarted = now;
                    _acknowledgementTimerArmed = true;
                }
                else if (now - _acknowledgementStarted > 600)
                    _acknowledgementReady = true;
            }
            if (_state.CanManipulateModel)
            {
                _models.Rotate(_screen.Direction + _screen.Input.Aim, delta);
                float zoom = _screen.Input.Zoom;
                if (Mathf.Abs(zoom) > .05f)
                    AdjustZoom(Mathf.Exp(zoom * delta));
            }
            _models.Render(_view, _state, delta);
            _view.Refresh(_overflow);
            _view.Animate(delta);
        }
    }
}
#endif

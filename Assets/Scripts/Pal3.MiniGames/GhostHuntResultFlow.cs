// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGames
{
    using System;
    using System.Collections.Generic;

    public enum GhostHuntResultStage
    {
        Playing,
        VictoryCamera,
        AwaitConfirmation,
        CashOverflow,
        ResultInformation,
        ContinueChoice,
        RetryChoice,
        AllClearInformation,
        Finished,
    }

    // Native CG_UI separates cash, the next-level choice and the final title.
    // The five-second wait is the victory camera interpolation, not particle lifetime.
    public sealed class GhostHuntResultFlow
    {
        public const float VictoryCameraSeconds = 5f;
        private static readonly IReadOnlyDictionary<int, long> NoItems = new Dictionary<int, long>();
        private readonly IMiniGameEconomy _economy;
        private readonly Action<int> _recordWin;
        private readonly Action _allClear;
        private float _cameraElapsed;

        public GhostHuntResultStage Stage
        {
            get; private set;
        }

        public int Level
        {
            get; private set;
        }

        public bool Won
        {
            get; private set;
        }

        public int Reward
        {
            get; private set;
        }

        public int CashReceived
        {
            get; private set;
        }

        public int? NextLevel
        {
            get; private set;
        }

        public float CameraFraction => Math.Min(1f, _cameraElapsed / VictoryCameraSeconds);

        public GhostHuntResultFlow(IMiniGameEconomy economy, Action<int> recordWin = null, Action allClear = null)
        {
            _economy = economy ?? throw new ArgumentNullException(nameof(economy));
            _recordWin = recordWin;
            _allClear = allClear;
        }

        public void Begin(int level)
        {
            if (level is < 0 or > 4)
                throw new ArgumentOutOfRangeException(nameof(level));
            Level = level;
            Won = false;
            Reward = CashReceived = 0;
            NextLevel = null;
            _cameraElapsed = 0;
            Stage = GhostHuntResultStage.Playing;
        }

        public void Complete(bool won, int reward)
        {
            if (reward < 0)
                throw new ArgumentOutOfRangeException(nameof(reward));
            if (Stage != GhostHuntResultStage.Playing)
                return;
            Won = won;
            Reward = won ? reward : 0;
            Stage = won ? GhostHuntResultStage.VictoryCamera : GhostHuntResultStage.RetryChoice;
            if (won)
                _recordWin?.Invoke(Level);
        }

        public void Advance(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (Stage != GhostHuntResultStage.VictoryCamera)
                return;
            _cameraElapsed = Math.Min(VictoryCameraSeconds, _cameraElapsed + seconds);
            if (_cameraElapsed >= VictoryCameraSeconds)
                Stage = GhostHuntResultStage.AwaitConfirmation;
        }

        public void Confirm()
        {
            switch (Stage)
            {
                case GhostHuntResultStage.AwaitConfirmation:
                    PayCash();
                    break;
                case GhostHuntResultStage.CashOverflow:
                    PayCash();
                    break;
                case GhostHuntResultStage.ResultInformation:
                    Stage = Level == 4 ? GhostHuntResultStage.AllClearInformation : GhostHuntResultStage.ContinueChoice;
                    break;
                case GhostHuntResultStage.AllClearInformation:
                    Stage = GhostHuntResultStage.Finished;
                    _allClear?.Invoke();
                    break;
            }
        }

        private void PayCash()
        {
            if (_economy.TryApplyInventoryChanges(NoItems, Reward))
            {
                CashReceived = Reward;
                Stage = GhostHuntResultStage.ResultInformation;
            }
            else
                Stage = GhostHuntResultStage.CashOverflow;
        }

        // Modern integer-cap protection only discards cash. It cannot discard a
        // native all-clear title or skip the subsequent information confirmations.
        public void DiscardOverflowCash()
        {
            if (Stage == GhostHuntResultStage.CashOverflow)
                Stage = GhostHuntResultStage.ResultInformation;
        }

        public void Choose(bool continuePlaying)
        {
            if (Stage is not (GhostHuntResultStage.ContinueChoice or GhostHuntResultStage.RetryChoice))
                return;
            if (continuePlaying)
                NextLevel = Stage == GhostHuntResultStage.RetryChoice ? Level : Level + 1;
            Stage = GhostHuntResultStage.Finished;
        }
    }
}

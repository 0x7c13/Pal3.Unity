// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Favor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Logging;

    public sealed class FavorManager : IDisposable,
        ICommandExecutor<FavorAddCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private const int BASE_FAVOR_AMOUNT = 20;

        private readonly Dictionary<int, int> _actorFavor = new();

        public FavorManager()
        {
            Init();
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private void Init()
        {
            // Keep native legacy slots too: PAL3A extrema query 1, 3, 4, and 5.
#if PAL3
            _actorFavor[(int)PlayerActorId.JingTian] = 0;
            _actorFavor[(int)PlayerActorId.XueJian] = 0;
            _actorFavor[(int)PlayerActorId.LongKui] = 0;
            _actorFavor[(int)PlayerActorId.ZiXuan] = 0;
            _actorFavor[(int)PlayerActorId.ChangQing] = 0;
            _actorFavor[(int)PlayerActorId.HuaYing] = 0;
#elif PAL3A
            _actorFavor[(int)PlayerActorId.NanGongHuang] = -BASE_FAVOR_AMOUNT;
            _actorFavor[(int)PlayerActorId.WenHui] = 0;
            _actorFavor[(int)PlayerActorId.WangPengXu] = 0;
            _actorFavor[3] = -BASE_FAVOR_AMOUNT;
            _actorFavor[4] = -BASE_FAVOR_AMOUNT;
            _actorFavor[5] = -BASE_FAVOR_AMOUNT;
#endif
        }

        public Dictionary<int, int> GetAllActorFavorInfo()
        {
            return _actorFavor;
        }

        internal void RestoreFavor(Dictionary<int, int> values)
        {
            Init();
            foreach ((int actor, int favor) in values)
                _actorFavor[actor] = favor;
        }

        public int GetFavorByActor(int actorId)
        {
            return _actorFavor.TryGetValue(actorId, out var favor) ?
                unchecked(favor + BASE_FAVOR_AMOUNT) :
                BASE_FAVOR_AMOUNT;
        }

        internal void ApplyBattleFavor(int actorId, int start, int finish)
        {
            if (!_actorFavor.ContainsKey(actorId))
                return;

            // The stored offset can wrap at the bottom of the native signed range.
            // Apply the battle delta to the actual value before converting it back.
            long adjusted = (long)GetFavorByActor(actorId) + finish - start;
            int value = (int)Math.Clamp(adjusted, int.MinValue, int.MaxValue);
            _actorFavor[actorId] = unchecked(value - BASE_FAVOR_AMOUNT);
        }

        public void Execute(FavorAddCommand command)
        {
            if (_actorFavor.ContainsKey(command.ActorId))
            {
                _actorFavor[command.ActorId] += command.ChangeAmount;
                string sound = FavorSound(command.ChangeAmount);
                if (sound != null)
                {
                    var request = new PlaySfxCommand(sound, 1);
                    foreach (var executor in CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<PlaySfxCommand>().ToArray())
                        executor.Execute(request);
                }
            }
            else
            {
                EngineLogger.LogError($"Actor ID {command.ActorId} is not supported for favor system. " +
                               $"Valid IDs are: {string.Join(", ", _actorFavor.Keys)}");
            }
        }

        internal static string FavorSound(int change) => change switch
        {
            < 0 => "wa048",
            0 => null,
            <= 3 => "wa008",
            <= 5 => "wa009",
            _ => "wa010"
        };

        public void Execute(ResetGameStateCommand command)
        {
            _actorFavor.Clear();
            Init(); // Re-init the favor values.
        }

        public int GetMostFavorableActorId() => FindExtremeFavor(most: true);

        public int GetLeastFavorableActorId() => FindExtremeFavor(most: false);

        private int FindExtremeFavor(bool most)
        {
#if PAL3
            int[] candidates = { 1, 2, 3, 5 };
#elif PAL3A
            // The released EXE retains the original index loop but skips slot 2.
            int[] candidates = { 1, 3, 4, 5 };
#endif
            int result = most ? 1 : 0;
            int best = most ? -10000 : 10000;
            foreach (int actor in candidates)
            {
                int value = GetFavorByActor(actor);
                if (most ? value > best : value < best)
                {
                    best = value;
                    result = actor;
                }
            }
            return result;
        }
    }
}

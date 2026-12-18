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
        internal const int SlotCount = 6;
        private const int BaseFavor = 20;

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

        // ARC and script values are absolute. Remake slots store signed
        // offsets, including values that wrap at the native integer limits.
        internal static int ToOffset(int value) => unchecked(value - BaseFavor);

        internal static int FromOffset(int offset) => unchecked(offset + BaseFavor);

        internal static int InitialOffset(int actor)
        {
#if PAL3
            return 0;
#elif PAL3A
            // Native extrema queries also inspect the legacy slots 3, 4 and 5.
            return (PlayerActorId)actor is PlayerActorId.WenHui or PlayerActorId.WangPengXu ? 0 : -BaseFavor;
#endif
        }

        private void Init()
        {
            for (int actor = 0; actor < SlotCount; actor++)
                _actorFavor[actor] = InitialOffset(actor);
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
            return _actorFavor.TryGetValue(actorId, out var favor) ? FromOffset(favor) : BaseFavor;
        }

        internal void ApplyBattleFavor(int actorId, int start, int finish)
        {
            if (!_actorFavor.ContainsKey(actorId))
                return;

            // The stored offset can wrap at the bottom of the native signed range.
            // Apply the battle delta to the actual value before converting it back.
            long adjusted = (long)GetFavorByActor(actorId) + finish - start;
            int value = (int)Math.Clamp(adjusted, int.MinValue, int.MaxValue);
            _actorFavor[actorId] = ToOffset(value);
        }

        internal bool AddFavor(int actor, int change)
        {
            if (!_actorFavor.ContainsKey(actor))
            {
                EngineLogger.LogError($"Actor ID {actor} is not supported for favor system. " +
                               $"Valid IDs are: {string.Join(", ", _actorFavor.Keys)}");
                return false;
            }
            _actorFavor[actor] += change;
            return true;
        }

        public void Execute(FavorAddCommand command)
        {
            if (AddFavor(command.ActorId, command.ChangeAmount))
            {
                string sound = FavorSound(command.ChangeAmount);
                if (sound != null)
                {
                    var request = new PlaySfxCommand(sound, 1);
                    foreach (var executor in CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<PlaySfxCommand>().ToArray())
                        executor.Execute(request);
                }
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

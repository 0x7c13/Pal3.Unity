// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Scn;
    using State;

    internal sealed partial class GhostHuntRound
    {
        private readonly ScnSceneInfo _nativeQuerySceneInfo;

        internal ScnSceneInfo NativeQuerySceneInfo => _nativeQuerySceneInfo;

        internal bool TryGetNativeObjectSwitch(int scriptObjectId, out byte value)
        {
            value = 0;
            if (_disposed || !_screen.IsOpen)
                return false;

            // Only current-scene126 takes the low WORD. Scene.GetObjByID
            // then compares it with each zero-extended Info.id byte.
            ushort requested = unchecked((ushort)scriptObjectId);
            foreach (FixedTrap fixedTrap in _fixed)
            {
                if (fixedTrap.Info.Id != requested)
                    continue;
                value = fixedTrap.Info.SwitchState;
                return true;
            }

            // CG purchases are numbered from0, independently of allocation
            // fixedCount+index. Stable deletion decrements every later ID.
            // Fixed140..147 win any later purchased duplicate, even inactive.
            if (requested >= _traps.Count)
                return false;
            value = _traps[requested].NativeSwitchState;
            return true;
        }

        internal List<NativeArchiveQueryRecord> CaptureNativeObjectQueryRecords()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(GhostHuntRound));

            // Screen.Closing runs after IsOpen becomes false, before Dispose.
            // This endpoint reads owned scalar data only, never model/UI state,
            // so a closing owner can prepare its archive before destruction.
            var records = new List<NativeArchiveQueryRecord>(_fixed.Count + _traps.Count);
            foreach (FixedTrap fixedTrap in _fixed)
                records.Add(new NativeArchiveQueryRecord
                {
                    Id = fixedTrap.Info.Id,
                    Type = (byte)fixedTrap.Info.Type,
                    Switch = fixedTrap.Info.SwitchState,
                    ObjectInfo = NativeObjectInfo.Copy(fixedTrap.Info),
                });

            for (int index = 0; index < _traps.Count; index++)
            {
                Trap trap = _traps[index];
                records.Add(new NativeArchiveQueryRecord
                {
                    Id = checked((byte)index),
                    Type = checked((byte)(60 + trap.Type)),
                    Switch = trap.NativeSwitchState,
                });
            }

            return records;
        }
    }
}
#endif

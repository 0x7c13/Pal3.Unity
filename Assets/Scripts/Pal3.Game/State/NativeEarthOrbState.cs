// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using Core.DataReader.Scn;

    // NativeSceneData contains ten or twelve (city[4], room[2], flag)
    // records followed by the same 58 opaque bytes in both layouts.
    internal sealed class NativeEarthOrbState
    {
        private const int RowSize = 7;
        private const int TailSize = 58;
        internal const int ShortSize = 10 * RowSize + TailSize;
        internal const int FullSize = 12 * RowSize + TailSize;
        private byte[] _data;

        private int TableSize => _data == null ? 0 : _data.Length - TailSize;

        internal byte[] Capture() => (byte[])_data?.Clone();

        internal void Restore(byte[] data) => _data = (byte[])data?.Clone();

        internal void Schedule(ScnSceneInfo scene)
        {
            // Slot numbers follow the 12-row writer, whose last three
            // entries are M12/3, M14/4 and M14/3 in that order. M09 resets
            // both rooms together. Other routes reset the rooms on the way out.
            string city = scene.CityName;
            string room = scene.SceneName;
            switch (city.ToUpperInvariant())
            {
                case "M07" when room is "2" or "3":
                    Mark(city, '2', 0);
                    if (room == "3")
                        Mark(city, '3', 1);
                    break;
                case "M09" when room is "1" or "2":
                    Mark(city, '1', 2);
                    Mark(city, '2', 3);
                    break;
                case "M12" when room is "2" or "3":
                    Mark(city, '2', 4);
                    if (room == "3")
                        Mark(city, '3', 9);
                    break;
                case "M13" when room is "5" or "6":
                    Mark(city, '5', 5);
                    if (room == "6")
                        Mark(city, '6', 6);
                    break;
                case "M14" when room is "1" or "2" or "3" or "4":
                    Mark(city, '1', 7);
                    if (room[0] >= '2')
                        Mark(city, '2', 8);
                    if (room[0] >= '3')
                        Mark(city, '3', 11);
                    if (room == "4")
                        Mark(city, '4', 10);
                    break;
            }
        }

        private void Mark(string city, char room, int slot)
        {
            int offset = slot * RowSize;
            int free = -1;
            for (int i = 0; i < TableSize; i += RowSize)
            {
                if (Matches(i, city, room))
                {
                    _data[i + 6] = 1;
                    return;
                }
                if (_data[i] is 0 or (byte)'0')
                    free = i;
            }

            // Old layouts can assign a different room to the same slot.
            // Never overwrite another pending reset when adding a new one.
            if (offset < TableSize && _data[offset] != 0 && _data[offset] != '0')
                offset = free >= 0 ? free : TableSize;
            if (offset >= TableSize)
            {
                if (_data?.Length == FullSize)
                    return;

                // The extra rows belong before the 58-byte suffix. Reading or
                // consuming an old save alone must never change its length.
                var expanded = new byte[FullSize];
                if (_data != null)
                {
                    Array.Copy(_data, expanded, TableSize);
                    Array.Copy(_data, TableSize, expanded, expanded.Length - TailSize, TailSize);
                }
                for (int i = TableSize; i < expanded.Length - TailSize; i += RowSize)
                    expanded[i] = expanded[i + 4] = (byte)'0';
                _data = expanded;
            }
            _data[offset] = (byte)city[0];
            _data[offset + 1] = (byte)city[1];
            _data[offset + 2] = (byte)city[2];
            _data[offset + 3] = 0;
            _data[offset + 4] = (byte)room;
            _data[offset + 5] = 0;
            _data[offset + 6] = 1;
        }

        internal bool Consume(ScnSceneInfo scene)
        {
            if (scene.CityName?.Length != 3 || scene.SceneName?.Length != 1)
                return false;

            bool found = false;
            for (int i = 0; i < TableSize; i += RowSize)
            {
                if (!Matches(i, scene.CityName, scene.SceneName[0]))
                    continue;

                // Both strings decide the match even when the flag is zero.
                // Native consumption writes ASCII '0' into the first character
                // of each string. Residual city digits and other rows survive.
                _data[i] = _data[i + 4] = (byte)'0';
                _data[i + 6] = 0;
                found = true;
            }
            return found;
        }

        private bool Matches(int i, string city, char room) =>
            SameCharacter(_data[i], city[0]) && SameCharacter(_data[i + 1], city[1]) &&
            SameCharacter(_data[i + 2], city[2]) && _data[i + 3] == 0 &&
            SameCharacter(_data[i + 4], room) && _data[i + 5] == 0;

        private static bool SameCharacter(byte stored, char current) =>
            stored < 128 && current < 128 && char.ToUpperInvariant((char)stored) == char.ToUpperInvariant(current);
    }
}
#endif

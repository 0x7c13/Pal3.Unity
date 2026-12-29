// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using UnityEngine;

    internal static class BattleNumberAtlas
    {
        internal const string Path = "UI/BattleFloatingText";
        internal const int Width = 1024;
        internal const int Height = 512;
        internal const int Em = 80;
        internal const int BrushEm = 60;
        internal const int BrushWidth = 74;
        internal const int BlueRow = 1;
        internal const int SilverRow = 2;
        internal const int CriticalRow = 4;
        internal const int RowHeight = 96;
        internal const int DigitWidth = 64;
        internal const int SparkGrid = 4;
        internal const int SparkAngles = SparkGrid * SparkGrid;
        internal const int SparkCell = 48;
        internal const string Digits = "0123456789-";
        internal const string Captions = "蛊蠱文钱錢";

        // The lettering and detached feather occupy the former M, I and S cells.
        internal static RectInt MissStrip => new(0, 3 * RowHeight, 3 * RowHeight, RowHeight);

        internal static RectInt Miss => new(MissStrip.x, MissStrip.y, 232, RowHeight);

        internal static RectInt Feather => new(MissStrip.x + 236, MissStrip.y + 24, 48, 48);

        internal static RectInt Glyph(char character, int row)
        {
            int index = Digits.IndexOf(character);
            if (index >= 0)
            {
                int width = row == 0 ? DigitWidth : BrushWidth;
                return new RectInt(index * width, row * RowHeight, width, RowHeight);
            }
            return new RectInt(MissStrip.xMax + Captions.IndexOf(character) * RowHeight, 3 * RowHeight, RowHeight, RowHeight);
        }

        internal static RectInt Spark(int index) => new(Width - SparkCell * SparkGrid + index % SparkGrid * SparkCell,
            index / SparkGrid * SparkCell, SparkCell, SparkCell);

        internal static RectInt HealingCross => new(MissStrip.xMax + Captions.Length * RowHeight + 8, 3 * RowHeight + 24, SparkCell, SparkCell);

        internal static RectInt Slash => new(Width - 192, SparkGrid * SparkCell, 192, 128);

        internal static Rect Uv(RectInt cell) => new((float)cell.x / Width, (float)cell.y / Height,
            (float)cell.width / Width, (float)cell.height / Height);
    }
}

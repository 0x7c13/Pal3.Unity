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
        internal const int RowHeight = 96;
        internal const int DigitWidth = 64;
        internal const int SparkGrid = 4;
        internal const int SparkAngles = SparkGrid * SparkGrid;
        internal const int SparkCell = 48;
        internal const string Digits = "0123456789-";
        internal const string Captions = "MIS蛊蠱文钱錢";

        internal static RectInt Glyph(char character, int row)
        {
            int index = Digits.IndexOf(character);
            if (index >= 0)
                return new RectInt(index * DigitWidth, row * RowHeight, DigitWidth, RowHeight);
            return new RectInt(Captions.IndexOf(character) * RowHeight, 3 * RowHeight, RowHeight, RowHeight);
        }

        internal static RectInt Spark(int index) => new(Width - SparkCell * SparkGrid + index % SparkGrid * SparkCell,
            index / SparkGrid * SparkCell, SparkCell, SparkCell);

        internal static Rect Uv(RectInt cell) => new((float)cell.x / Width, (float)cell.y / Height,
            (float)cell.width / Width, (float)cell.height / Height);
    }
}

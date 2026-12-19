// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.WorldMap
{
    using System;
    using Core.DataReader.Scn;
    using UnityEngine;

    internal readonly struct WorldMapRegion
    {
        internal readonly int Id;
        internal readonly string City;
        internal readonly string Texture;
        internal readonly Rect Bounds;
        internal readonly Color Highlight;

        internal Vector2 Point => new(Mathf.Ceil(Bounds.center.x), Mathf.Ceil(Bounds.center.y));

        internal WorldMapRegion(int id, string city, string texture, float x, float y, float width, float height, Color highlight)
        {
            Id = id;
            City = city;
            Texture = texture;
            Bounds = new Rect(x, y, width, height);
            Highlight = highlight;
        }
    }

    // PAL3 UIBigMap::Create; PAL3A CreateSmallMap (0x44d543), original 800x600 layout.
    // Textures are padded to powers of two. The native art occupies the bottom-left rectangle.
    internal static class WorldMapDefinition
    {
        internal static readonly Vector2 ViewSize = new(800, 600);
#if PAL3
        internal static readonly Vector2 MapSize = new(1536, 1024);
#elif PAL3A
        internal static readonly Vector2 MapSize = ViewSize;
#endif
        internal static readonly WorldMapRegion[] Regions =
        {
#if PAL3
            new(0, "Q07", "anningchun.tga", 122, 472, 116, 73, new Color(115/255f, 81/255f, 53/255f)),
            new(1, "Q16", "anxi.tga", 1230, 566, 128, 113, new Color(52/255f, 97/255f, 69/255f)),
            new(2, "Q02", "binhua.tga", 852, 569, 174, 126, new Color(144/255f, 90/255f, 47/255f)),
            new(3, "M01", "bishan.tga", 671, 419, 142, 106, new Color(74/255f, 99/255f, 53/255f)),
            new(4, "M22", "bingfenggu.tga", 6, 214, 112, 113, new Color(52/255f, 87/255f, 102/255f)),
            new(5, "M18", "chaohai.tga", 440, 675, 110, 103, new Color(52/255f, 97/255f, 65/255f)),
            new(6, "M04", "chuanchangjiang.tga", 1113, 195, 97, 85, new Color(48/255f, 94/255f, 95/255f)),
            new(7, "M05", "chuanhai.tga", 1405, 138, 113, 83, new Color(48/255f, 72/255f, 94/255f)),
            new(8, "M03", "dadukou.tga", 923, 417, 214, 149, new Color(47/255f, 73/255f, 44/255f)),
            new(9, "Q06", "deyang.tga", 204, 173, 104, 80, new Color(113/255f, 80/255f, 58/255f)),
            new(10, "Q13", "fengdu.tga", 1006, 155, 139, 101, new Color(55/255f, 91/255f, 50/255f)),
            new(11, "Q12", "guchengzhen.tga", 81, 832, 134, 108, new Color(52/255f, 52/255f, 91/255f)),
            new(12, "M10", "gutenglin.tga", 94, 590, 182, 136, new Color(62/255f, 87/255f, 50/255f)),
            new(13, "Q14", "guijiewaiwei.tga", 1089, 18, 112, 107, new Color(50/255f, 78/255f, 101/255f)),
            new(14, "M23", "haidicheng.tga", 1386, 625, 85, 155, new Color(52/255f, 101/255f, 74/255f)),
            new(15, "M21", "huangquanlu.tga", 1007, 100, 209, 61, new Color(154/255f, 79/255f, 61/255f)),
            new(16, "M24", "jianzhong.tga", 1121, 329, 90, 140, new Color(53/255f, 78/255f, 130/255f)),
            new(17, "M08", "jiudingshan.tga", 357, 47, 143, 117, new Color(60/255f, 93/255f, 51/255f)),
            new(18, "M02", "jiulongpo.tga", 728, 555, 120, 111, new Color(75/255f, 87/255f, 45/255f)),
            new(19, "Q09", "leizhou.tga", 907, 784, 155, 139, new Color(113/255f, 85/255f, 51/255f)),
            new(20, "Q11", "manzhou.tga", 311, 778, 174, 132, new Color(76/255f, 95/255f, 46/255f)),
            new(21, "M15", "mohuankongjian.tga", 226, 880, 141, 145, new Color(119/255f, 108/255f, 55/255f)),
            new(22, "Q04", "penglai.tga", 1336, 20, 100, 94, new Color(56/255f, 116/255f, 106/255f)),
            new(23, "M06", "penglaimigong.tga", 1426, 40, 65, 112, new Color(57/255f, 128/255f, 105/255f)),
            new(24, "M09", "pilitang.tga", 170, 243, 75, 69, new Color(49/255f, 83/255f, 97/255f)),
            new(25, "M20", "rongyandiyu.tga", 903, 0, 120, 110, new Color(133/255f, 90/255f, 61/255f)),
            new(26, "Q10", "shenjietianmen.tga", 438, 858, 232, 166, new Color(87/255f, 77/255f, 44/255f)),
            new(27, "M16", "shenshu.tga", 748, 918, 100, 96, new Color(80/255f, 93/255f, 46/255f)),
            new(28, "Q08", "shushan.tga", 406, 170, 142, 189, new Color(93/255f, 76/255f, 40/255f)),
            new(29, "M11", "shushangudao.tga", 304, 273, 204, 256, new Color(92/255f, 70/255f, 45/255f)),
            new(30, "M17", "suoyaota.tga", 518, 151, 135, 176, new Color(100/255f, 79/255f, 46/255f)),
            new(31, "Q05", "tangjiabao.tga", 588, 504, 124, 96, new Color(100/255f, 81/255f, 55/255f)),
            new(32, "M19", "xianrendong.tga", 164, 716, 161, 92, new Color(73/255f, 88/255f, 48/255f)),
            new(33, "M25", "xinxianjie.tga", 656, 46, 141, 144, new Color(49/255f, 95/255f, 90/255f)),
            new(34, "M26", "xingsen.tga", 585, 409, 41, 35, new Color(81/255f, 110/255f, 58/255f)),
            new(35, "Q15", "xuelingzhen.tga", 18, 125, 146, 105, new Color(51/255f, 71/255f, 95/255f)),
            new(36, "Q01", "yuzhou.tga", 771, 298, 188, 120, new Color(48/255f, 85/255f, 91/255f)),
            new(37, "Q03", "zhenjiang.tga", 1248, 200, 138, 113, new Color(51/255f, 97/255f, 82/255f)),
#elif PAL3A
            new(0, "Q01", "tangjiabao-x.tga", 292, 394, 70, 55, new Color(95/255f, 71/255f, 51/255f)),
            new(1, "M01", "dengyunlu-x.tga", 211, 312, 52, 80, new Color(95/255f, 71/255f, 51/255f)),
            new(2, "Q02", "shushan-x.tga", 210, 144, 77, 112, new Color(95/255f, 71/255f, 51/255f)),
            new(3, "M02", null, 195, 75, 65, 67, new Color(95/255f, 71/255f, 51/255f)),
            new(4, "M03", "lvluozhang-x.tga", 485, 302, 64, 39, new Color(95/255f, 71/255f, 51/255f)),
            new(5, "Q03", "lvluoshan-x.tga", 563, 276, 63, 96, new Color(95/255f, 71/255f, 51/255f)),
            new(6, "Q04", "lishushan-x.tga", 284, 247, 42, 42, new Color(95/255f, 71/255f, 51/255f)),
            new(7, "Q05", "shengzhou-x.tga", 479, 43, 53, 49, new Color(95/255f, 71/255f, 51/255f)),
            new(8, "M06", "nalingheyuan-x.tga", 413, 59, 70, 56, new Color(95/255f, 71/255f, 51/255f)),
            new(9, "Q06", "jingcheng-x.tga", 470, 126, 93, 63, new Color(95/255f, 71/255f, 51/255f)),
            new(10, "Q07", "shicun-x.tga", 556, 86, 56, 51, new Color(95/255f, 71/255f, 51/255f)),
            new(11, "M10", "shushangudao-x.tga", 141, 173, 118, 152, new Color(95/255f, 71/255f, 51/255f)),
            new(12, "M11", "suoyaota-x.tga", 280, 134, 66, 82, new Color(95/255f, 71/255f, 51/255f)),
            new(13, "Q09", "yuzhou-x.tga", 380, 257, 68, 56, new Color(95/255f, 71/255f, 51/255f)),
            new(14, "Q10", "shidong-x.tga", 442, 499, 67, 54, new Color(95/255f, 71/255f, 51/255f)),
            new(15, "M15", "yuguangcheng-x.tga", 369, 464, 50, 55, new Color(95/255f, 71/255f, 51/255f)),
#endif
        };

        internal static int FindCity(string city) => Array.FindIndex(Regions,
            region => string.Equals(region.City, city, StringComparison.OrdinalIgnoreCase));

        // BigMap.sce 100 + region. Only destinations enabled for travel by
        // story scripts have a return point. Keep the authored room and NAV
        // layer so the same coordinates on another floor cannot bypass a maze.
        internal static bool IsMazeLanding(int region, ScnSceneInfo scene, int layer, Vector2Int tile)
        {
            (string room, int floor, int x, int y) = region switch
            {
#if PAL3
                3 => ("1", 0, 246, 37),
                4 => ("5", 0, 28, 6),
                5 => ("1", 0, 325, 269),
                8 => ("1", 0, 12, 35),
                12 => ("1", 0, 33, 58),
                14 => ("1", 0, 27, 49),
                16 => ("1", 0, 53, 305),
                17 => ("1b", 1, 112, 20),
                18 => ("1", 0, 400, 47),
                23 => ("1", 0, 19, 104),
                24 => ("1", 1, 18, 222),
                29 => ("1", 1, 268, 401),
                30 => ("1", 0, 7, 36),
                32 => ("1", 0, 44, 18),
                33 => ("1", 0, 13, 106),
#elif PAL3A
                1 => ("1", 0, 204, 189),
                4 => ("1", 0, 153, 151),
                8 => ("1", 0, 237, 332),
#endif
                _ => (null, 0, 0, 0)
            };
            // Allow a few steps around the landing, including restored saves.
            const int radius = 3;
            return room != null && scene.IsScene(room) && layer == floor &&
                (tile - new Vector2Int(x, y)).sqrMagnitude <= radius * radius;
        }

        internal static Vector2 ClampOffset(Vector2 offset) => new(
            Mathf.Clamp(offset.x, 0, MapSize.x - ViewSize.x),
            Mathf.Clamp(offset.y, 0, MapSize.y - ViewSize.y));

        internal static Vector2 Reveal(Vector2 offset, Rect region)
        {
            // Native AdjustElementShow brings the region's lower/right edges into the viewport.
            offset.x = Mathf.Clamp(offset.x, region.xMax - ViewSize.x, region.xMin);
            offset.y = Mathf.Clamp(offset.y, region.yMax - ViewSize.y, region.yMin);
            return ClampOffset(offset);
        }

        internal static int Neighbor(int from, Vector2 direction, Func<int, bool> visible)
        {
            Vector2 origin = Regions[from].Bounds.center;
            float best = float.PositiveInfinity;
            int result = -1;
            foreach (WorldMapRegion region in Regions)
            {
                Vector2 delta = region.Bounds.center - origin;
                float forward = Vector2.Dot(delta, direction);
                if (region.Id == from || !visible(region.Id) || forward <= 0)
                    continue;
                float score = delta.sqrMagnitude / forward;
                if (score < best)
                {
                    best = score;
                    result = region.Id;
                }
            }
            return result;
        }
    }
}

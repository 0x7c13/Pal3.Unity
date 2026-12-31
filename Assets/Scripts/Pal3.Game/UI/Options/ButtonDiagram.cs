// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using System.Collections.Generic;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    // Coordinates for the device, legends and leader lines share one drawing space.
    internal sealed class ButtonDiagram
    {
        private static readonly Color Paper = new Color32(240, 246, 250, 255);
        private static readonly Color Silver = new Color32(196, 218, 230, 154);
        private static readonly Color Gold = new Color32(255, 222, 157, 255);
        private static readonly Color Glass = new Color(1, 1, 1, .048f);
        private readonly List<(Vector2 Point, int Row, string Key, string Action, Vector2[] Bends)> _pins = new();
        private readonly ButtonLayout _layout;
        private readonly GuidePage _page;
        private readonly bool _traditional;
        private readonly bool _preview;
        private readonly bool _secondButton;
        private readonly bool _stack;
        private readonly float _scale;
        private readonly Vector2 _offset;
        private readonly VisualElement _art;
        private Painter2D _pen;

        internal static void Build(VisualElement parent, Rect bounds, ButtonLayout layout, GuidePage page,
            bool traditional, bool secondButton, bool preview = false) =>
            _ = new ButtonDiagram(parent, bounds, layout, page, traditional, secondButton, preview);

        private ButtonDiagram(VisualElement parent, Rect r, ButtonLayout layout, GuidePage page, bool traditional, bool secondButton, bool preview)
        {
            _layout = layout;
            _secondButton = secondButton;
            _page = page;
            _traditional = traditional;
            _preview = preview;
            _stack = !preview && r.width < r.height * 1.36f;
            float h = _stack ? r.height * .48f : r.height;
            _scale = Mathf.Min(r.width / (preview || _stack ? 700 : 1200), h / 480);
            _offset = new Vector2(r.width / 2, h / 2) - new Vector2(600, 240) * _scale;
            _art = MenuPage.Box(parent, r);
            _art.generateVisualContent += Draw;
            switch (layout)
            {
                case ButtonLayout.Keyboard:
                    Keyboard();
                    break;
                case ButtonLayout.Touch:
                    Touch();
                    break;
                case ButtonLayout.Joystick:
                    Pin(453, 203, -2, T("摇杆", "搖桿"), page == GuidePage.Field ? T("移动", "移動") : T("选择", "選擇"));
                    Pin(660, 234, 2, "1", page == GuidePage.Field ? T("交互 / 对话", "互動 / 對話") : T("确认", "確認"));
                    Mark("1", 660, 258);
                    if (secondButton)
                    {
                        Pin(764, 234, 3, "2", page == GuidePage.Field ? T("主菜单", "主選單") : "返回");
                        Mark("2", 764, 258);
                    }
                    break;
                default:
                    Controller();
                    break;
            }
            if (preview)
                return;
            int left = 0, right = 0;
            foreach (var pin in _pins)
            {
                bool l = pin.Row < 0;
                float line = (r.height - h) / 5;
                float font = _stack ? Mathf.Min(r.width / 22, line * .39f) : _scale * 23;
                Vector2 pos = _stack
                    ? new Vector2(r.width * (l ? .25f : .75f), h + line * (.5f + (l ? left++ : right++)))
                    : P(l ? 110 : 1090, Row(pin.Row));
                Label(pin.Key, pos - Vector2.up * font * .65f, font * .76f, Gold);
                Label(pin.Action, pos + Vector2.up * font * .58f, font, Paper);
            }
        }

        private string T(string zh, string tw) => _traditional ? tw : zh;

        private void Label(string text, Vector2 point, float size, Color tint)
        {
            var label = MenuPage.Add(_art, new GameLabel(text) { enableRichText = false },
                new Rect(point.x - 5 * size, point.y - size * .7f, 10 * size, 1.4f * size));
            label.style.fontSize = size;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.color = tint;
        }

        private Vector2 P(float x, float y) => _offset + new Vector2(x, y) * _scale;

        private static int Row(int index) => 240 + (Mathf.Abs(index) - 3) * 92;

        private void Pin(int x, int y, int row, string key, string action, params Vector2[] bends) =>
            _pins.Add((new Vector2(x, y), row, key, action, bends));

        private void Controller()
        {
            bool ps = _layout == ButtonLayout.PlayStation;
            bool ns = _layout == ButtonLayout.Switch;
            string left = ps ? "L1" : ns ? "L" : "LB";
            string right = ps ? "R1" : ns ? "R" : "RB";
            string leftTrigger = ps ? "L2" : ns ? "ZL" : "LT";
            string rightTrigger = ps ? "R2" : ns ? "ZR" : "RT";
            string south = ps ? "×" : ns ? "B" : "A";
            string east = ps ? "○" : ns ? "A" : "B";
            string west = ps ? "□" : ns ? "Y" : "X";
            string north = ps ? "△" : ns ? "X" : "Y";
            string stick = T("左摇杆", "左搖桿");
            string pad = T("十字键", "方向鍵");
            int sx = ps ? 496 : 416, sy = ps ? 258 : 175;
            int dx = ps ? 416 : 496;
            int select = ps ? 486 : 542;
            string menu = ps ? "Options" : ns ? "+" : "Menu";
            if (_page == GuidePage.Field)
            {
                Pin(413, 27, -1, leftTrigger, T("上一位领队", "上一位領隊"), new(323, 56), new(352, 27));
                Pin(393, 59, -2, left, T("视角左转", "視角左轉"));
                Pin(select, 122, -3, ps ? T("分享 / 创建", "分享 / 建立") : ns ? "−" : "View", T("全景 / 长按小地图", "全景 / 長按小地圖"),
                    new(253, 240), new(390, 103), new(select - 19, 103));
                Pin(sx, sy + 18, -4, stick, T("移动", "移動"));
                Pin(704, 289, -5, ps ? "R3" : T("按下右摇杆", "按下右搖桿"), T("御剑地图", "御劍地圖"));
                Pin(787, 27, 1, rightTrigger, T("下一位领队", "下一位領隊"), new(877, 56), new(848, 27));
                Pin(807, 59, 2, right, T("视角右转", "視角右轉"));
                Pin(1200 - select, 122, 3, menu, T("主菜单", "主選單"),
                    new(947, 240), new(810, 103), new(1219 - select, 103));
                Pin(784, 236, 4, south, T("交互 / 对话", "互動 / 對話"));
                Pin(724, 268, 5, T("右摇杆", "右搖桿"), T("旋转视角", "旋轉視角"));
            }
            else
            {
                bool battle = _page == GuidePage.Battle;
                if (!battle)
                {
                    Pin(413, 27, -1, leftTrigger, T("上一分类", "上個分類"),
                        new(323, 56), new(352, 27));
                    Pin(787, 27, 1, rightTrigger, T("下一分类", "下個分類"),
                        new(877, 56), new(848, 27));
                }
                else
                {
#if PAL3
                    string action = T("魔剑技", "魔劍技");
#elif PAL3A
                    string action = T("展开五灵轮", "展開五靈輪");
#endif
                    Pin(413, 27, -1, leftTrigger, action, new(323, 56), new(352, 27));
                }
                Pin(393, 59, -2, left, battle ? "上一指令" : T("上一页签", "上個頁籤"));
                Pin(ps ? dx : sx, 175, -3, ps ? pad : stick, battle ? T("选择指令", "選擇指令") : T("移动焦点", "移動焦點"));
                Pin(ps ? sx : dx, 258, -4, ps ? stick : pad, battle ? T("选择指令", "選擇指令") : T("移动焦点", "移動焦點"));
                if (battle)
                {
                    Pin(1200 - select, 146, -5, menu, T("取消自动战斗", "取消自動戰鬥"),
                        new(455, 424), new(600, 279), new(600, 226), new(1200 - select, 195));
                    Pin(784, 112, 2, north, T("重复行动", "重複行動"));
                    Pin(742, 198, 5, west, "回到普攻");
                }
                else
                    Pin(742, 198, 5, west, T("设置效果对比", "設定效果比較"));
                Pin(807, 59, battle ? 1 : 2, right, battle ? "下一指令" : T("下一页签", "下個頁籤"));
                Pin(846, 175, 3, east, "返回");
                Pin(784, 236, 4, south, T("确认", "確認"));
            }

            Mark(left, 436, 61, 16);
            Mark(right, 764, 61, 16);
            Mark(leftTrigger, 439, 28, 15);
            Mark(rightTrigger, 761, 28, 15);
            Mark(ns ? "−" : ps ? "Ⅰ" : "□", select, 134, 17);
            Mark(ns ? "+" : "≡", 1200 - select, 134, 18);
            Mark(north, 784, 133);
            Mark(west, 742, 175);
            Mark(east, 826, 175);
            Mark(south, 784, 217);
        }

        private void Mark(string text, float x, float y, float size = 23) => Label(text, P(x, y), size * _scale, Paper);

        private void Keyboard()
        {
            Mark("Esc", 330, 126, 13);
            Mark("F5", 528, 126, 14);
            Mark("Tab", 341, 199, 14);
            Mark("Enter", 748, 236, 13);
            Mark("Space", 512, 334, 15);
            Mark("↑", 719, 317, 18);
            Mark("←", 686, 349, 18);
            Mark("↓", 719, 349, 18);
            Mark("→", 752, 349, 18);
            Keys("QWERTYUIOP", 384, 199);
            Keys("ASDFGHJKL", 393, 236);
            Keys("ZXCVBNM", 409, 273);
            void Keys(string row, int x, int y)
            {
                for (int i = 0; i < row.Length; i++)
                    Mark(row[i].ToString(), x + 33 * i, y, 16);
            }

            bool field = _page == GuidePage.Field;
            bool battle = _page == GuidePage.Battle;
            Pin(316, 126, -1, field ? "Esc / U" : "Esc", field ? T("主菜单", "主選單") : "返回");
            if (field || battle)
                Pin(316, 199, -2, "Tab", field ? T("切换领队", "切換領隊") : "下一指令");
            if (battle)
            {
                Pin(528, 112, 1, "F5", T("取消自动战斗", "取消自動戰鬥"));
                Pin(483, 214, -3, "R", T("重复行动", "重複行動"),
                    new(253, 240), new(276, 217), new(480, 217));
                Pin(442, 287, -4, "X", "回到普攻",
                    new(253, 332), new(289, 296), new(433, 296));
            }
            else
            {
                if (!field)
                    Pin(370, 199, -2, "Q / E", T("切换页签", "切換頁籤"));
                Pin(378, 236, -3, "A / D", field ? T("旋转视角", "旋轉視角") : T("切换分类", "切換分類"));
            }
            if (field)
            {
                Pin(574, 287, -4, "N", T("御剑地图", "御劍地圖"),
                    new(253, 332), new(289, 296), new(565, 296));
                Pin(607, 287, 4, "M", T("全景 / 长按小地图", "全景 / 長按小地圖"),
                    new(954, 332), new(942, 344), new(854, 344), new(806, 296), new(616, 296));
            }
            else
                Pin(775, 241, 4, "Enter", T("确认", "確認"),
                    new(944, 332), new(932, 344), new(840, 344), new(806, 310), new(806, 272));
            Pin(475, 350, -5, "Space", field ? T("交互 / 对话", "互動 / 對話") :
                battle ? T("确认指令", "確認指令") : T("设置效果对比", "設定效果比較"));
            Pin(767, 349, 5, battle ? T("WASD / 方向键", "WASD / 方向鍵") : "↑ ↓ ← →",
                field ? T("移动", "移動") : battle ? T("选择指令", "選擇指令") : T("移动焦点", "移動焦點"));
            Pin(849, 166, battle ? 2 : 1, T("鼠标左键", "滑鼠左鍵"), field ? T("移动 / 交互", "移動 / 互動") : T("选择 / 确认", "選擇 / 確認"));
            Pin(903, 183, 3, T("鼠标右键", "滑鼠右鍵"), field ? T("快捷移动", "快速移動") : "返回");
            if (!battle)
                Pin(876, 184, 2, T("滚轮", "滾輪"), field ? T("旋转视角", "旋轉視角") : T("滚动列表", "捲動清單"));
        }

        private void Touch()
        {
            if (_page == GuidePage.Field)
            {
                Pin(414, 305, -4, T("左侧拖动", "左側拖曳"), T("移动", "移動"));
                Pin(392, 151, -2, T("点罗盘 / 点地图", "點羅盤 / 點地圖"), T("小地图 / 全景", "小地圖 / 全景"));
                Pin(811, 151, 2, T("点按 / 长按头像", "點按 / 長按頭像"), T("菜单 / 换领队", "選單 / 換領隊"));
                Pin(770, 278, 3, T("右侧点按", "右側點按"), T("交互", "互動"));
                Pin(730, 324, 4, T("右侧拖动", "右側拖曳"), T("旋转视角", "旋轉視角"));
            }
            else if (_page == GuidePage.Battle)
            {
                Pin(396, 144, -2, T("点按左上角", "點按左上角"), T("取消自动战斗", "取消自動戰鬥"));
                Pin(414, 305, -4, T("点按轮盘", "點按輪盤"), T("选择指令", "選擇指令"));
                Pin(773, 207, 2, T("点按目标", "點按目標"), T("确认行动", "確認行動"));
                Pin(686, 288, 4, T("滑过技能列表", "滑過技能清單"), T("预览技能", "預覽技能"));
            }
            else
            {
                Pin(381, 144, -2, T("点按左上角", "點按左上角"), "返回");
                Pin(449, 271, -4, T("上下滑动", "上下滑動"), T("滚动列表", "捲動清單"));
                Pin(750, 144, 2, T("点按页签", "點按頁籤"), T("切换页面", "切換頁面"));
                Pin(676, 268, 4, T("点按条目", "點按項目"), T("选择 / 确认", "選擇 / 確認"));
            }
        }

        private void Draw(MeshGenerationContext context)
        {
            _pen = context.painter2D;
            _pen.lineCap = LineCap.Round;
            _pen.lineJoin = LineJoin.Round;
            if (_layout == ButtonLayout.Keyboard)
                DrawKeys();
            else if (_layout == ButtonLayout.Touch)
                DrawPhone();
            else if (_layout == ButtonLayout.Joystick)
            {
                Plate(390, 273, 420, 74, 35);
                Plate(433, 203, 40, 100, 16);
                Ring(453, 190, 51);
                Ring(660, 255, 38);
                if (_secondButton)
                    Ring(764, 255, 38);
            }
            else
                DrawPad();

            if (!_preview)
            {
                foreach (var (point, row, _, _, bends) in _pins)
                {
                    float x = point.x, y = point.y;
                    if (!_stack)
                    {
                        float end = row < 0 ? 217 : 983;
                        float ty = Row(row);
                        _pen.BeginPath();
                        _pen.MoveTo(P(end, ty));
                        if (bends.Length == 0)
                        {
                            float bend = Mathf.Min(Mathf.Abs(x - end) * .65f, Mathf.Abs(y - ty));
                            _pen.LineTo(P(x + (row < 0 ? -bend : bend), ty));
                        }
                        else
                        {
                            foreach (var bend in bends)
                                _pen.LineTo(P(bend.x, bend.y));
                        }
                        _pen.LineTo(P(x, y));
                        Stroke(Paper, 1.25f);
                        Ring(end, ty, 3, Paper, Paper);
                    }
                    Ring(x, y, 10, new Color(1, .86f, .54f, .14f), new Color(1, .88f, .66f, .4f));
                    Ring(x, y, 4, Gold, Gold);
                }
            }
            _pen = null;
        }

        private void Stroke(Color tint, float size = 1.8f)
        {
            _pen.strokeColor = tint;
            _pen.lineWidth = Mathf.Max(.8f, _scale * size);
            _pen.Stroke();
        }

        private void Shape(Color fill, Color edge, float width = 1.8f)
        {
            _pen.ClosePath();
            _pen.fillColor = fill;
            _pen.Fill();
            Stroke(edge, width);
        }

        private void Ring(float x, float y, float r, Color? fill = null, Color? edge = null)
        {
            _pen.BeginPath();
            _pen.Arc(P(x, y), r * _scale, 0, 360);
            Shape(fill ?? Glass, edge ?? Paper);
        }

        private void Plate(float x, float y, float w, float h, float radius, Color? edge = null)
        {
            _pen.BeginPath();
            _pen.MoveTo(P(x + radius, y));
            _pen.ArcTo(P(x + w, y), P(x + w, y + h), radius * _scale);
            _pen.ArcTo(P(x + w, y + h), P(x, y + h), radius * _scale);
            _pen.ArcTo(P(x, y + h), P(x, y), radius * _scale);
            _pen.ArcTo(P(x, y), P(x + w, y), radius * _scale);
            Shape(Glass, edge ?? Paper);
        }

        private void DrawPad()
        {
            bool ps = _layout == ButtonLayout.PlayStation;
            bool ns = _layout == ButtonLayout.Switch;
            var p = _pen;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float x = 600 + sign * 164;
                Plate(x - 25, 14, 50, 30, 11, Silver);
                Plate(x - 48, 44, 96, 32, 15);
            }
            p.BeginPath();
            p.MoveTo(P(600, 84));
            float grip = ps ? 302 : ns ? 280 : 295;
            p.BezierCurveTo(P(695, 84), P(740, 66), P(797, 80));
            p.BezierCurveTo(P(855, 95), P(600 + grip, 268), P(600 + grip, 373));
            p.BezierCurveTo(P(600 + grip, 436), P(848, 453), P(814, 412));
            p.BezierCurveTo(P(774, 366), P(765, 317), P(717, 315));
            p.LineTo(P(483, 315));
            p.BezierCurveTo(P(435, 317), P(426, 366), P(386, 412));
            p.BezierCurveTo(P(352, 453), P(600 - grip, 436), P(600 - grip, 373));
            p.BezierCurveTo(P(600 - grip, 268), P(345, 95), P(403, 80));
            p.BezierCurveTo(P(460, 66), P(505, 84), P(600, 84));
            Shape(Glass, Paper, 3);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 V(float x, float y) => P(600 + sign * x, y);
                p.BeginPath();
                p.MoveTo(V(202, 82));
                p.BezierCurveTo(V(275, 116), V(280, 230), V(205, 264));
                p.BezierCurveTo(V(169, 280), V(173, 328), V(114, 315));
                Stroke(Silver);
                if (ns)
                {
                    p.BeginPath();
                    p.MoveTo(V(204, 264));
                    p.LineTo(V(169, 336));
                    Stroke(Silver);
                }
                float cx = 600 + sign * (sign == -1 && !ps ? 184 : 104);
                float cy = sign == -1 && !ps ? 175 : 258;
                Ring(cx, cy, 46);
                Ring(cx, cy, 35, Glass, Silver);
                Ring(cx, cy, 29);
                float key = 600 + sign * (ps ? 114 : 58);
                Plate(key - 14, 122, 28, 24, 11, Silver);
            }
            if (ps)
            {
                Plate(510, 97, 180, 96, 22);
                Plate(551, 204, 98, 5, 2, Silver);
            }
            else
            {
                Ring(600, 143, ns ? 10 : 24);
                Ring(600, 143, ns ? 4 : 16, Glass, Silver);
            }
            if (ns)
            {
                Ring(554, 186, 13, Glass, Silver);
                Ring(646, 186, 13, Glass, Silver);
            }
            float dx = ps ? 416 : 496, dy = ps ? 175 : 258;
            for (int i = 0; i < 4; i++)
            {
                float cos = Mathf.Cos(i * Mathf.PI / 2), sin = Mathf.Sin(i * Mathf.PI / 2);
                Ring(784 + 42 * cos, 175 + 42 * sin, 18);
                Vector2 V(float x, float y) => P(dx + x * cos - y * sin, dy + x * sin + y * cos);
                p.BeginPath();
                p.MoveTo(V(12, 12));
                p.LineTo(V(40, 12));
                p.LineTo(V(40, -12));
                p.LineTo(V(12, -12));
                if (ps)
                {
                    p.LineTo(V(4, 0));
                    Shape(Glass, Paper);
                }
                else
                    Stroke(Paper);
            }
        }

        private void DrawPhone()
        {
            Plate(316, 88, 568, 304, 34);
            Plate(330, 102, 540, 276, 24, Silver);
            Plate(538, 361, 124, 4, 2, Silver);
            if (_page == GuidePage.Menu)
            {
                for (int i = 0; i < 4; i++)
                {
                    Plate(422, 208 + 38 * i, 297, 29, 5, Silver);
                    Plate(541 + 73 * i, 131, 63, 26, 5, Silver);
                }
            }
            else
            {
                Ring(414, 305, 48);
                Ring(414, 305, 23);
            }
            foreach (var pin in _pins)
                Ring(pin.Point.x, pin.Point.y, 19, Glass, Paper);
        }

        private void DrawKeys()
        {
            Plate(301, 94, 495, 284, 15);
            Plate(822, 142, 108, 190, 50);
            Plate(868, 166, 16, 44, 8);
            _pen.BeginPath();
            _pen.MoveTo(P(822, 228));
            _pen.LineTo(P(930, 228));
            Stroke(Silver);
            for (int row = 0; row < 5; row++)
            {
                float x = row switch
                {
                    2 => 384,
                    3 => 393,
                    4 => 409,
                    _ => 330
                };
                float y = row == 0 ? 126 : 125 + row * 37;
                if (row > 1)
                    Plate(316, y - 14, x - 334, 28, 4, Silver);
                if (row == 3)
                    Plate(719, y - 14, 56, 28, 4, Silver);
                for (int i = 0; i < 14 && x < (row == 3 ? 716 : 765); i++, x += 33)
                    Plate(x - 14, y - 14, 28, 28, 4, Silver);
            }
            Plate(407, 317, 211, 33, 5, Silver);
            for (int i = 0; i < 3; i++)
                Plate(672 + 33 * i, 335, 28, 28, 4, Silver);
            Plate(705, 303, 28, 28, 4, Silver);
        }
    }
}

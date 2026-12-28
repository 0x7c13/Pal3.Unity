// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using System;
    using System.Linq;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SwordScreen
    {
        private VisualElement _body;
        private VisualElement _leftPanel;
        private VisualElement _rightPanel;
        private VisualElement _list;
        private VisualElement _filters;
        private VisualElement _modal;
        private float _u;

        private string Element(int index) => T("水火雷风土", "水火雷風土")[index].ToString();

        private string Side(int face) => face % 2 == 0 ? T("阴面", "陰面") : T("阳面", "陽面");

        private string FaceName => Element(_face / 2) + " · " + Side(_face);

        protected override void BuildContent(bool entering)
        {
            _body = Box(_page, _bounds);
            ShowBody(entering);
        }

        private void ShowPage()
        {
            ResetInput();
            DismissNotice();
            ShowBody(true);
            Navigation();
        }

        private void ShowBody(bool entering)
        {
            _body.Clear();
            _offeringNames.Clear();
            _modal = null;
            float w = _bounds.width;
            float available = _bounds.height - 180 * U;
            _u = Mathf.Min(U, w / (_portrait ? 670 : 1270), available / (_portrait ? 1230 : 650));
            float u = _u;
            float y = _bounds.height / 2 - (_portrait ? 615 : 325) * u;
            float right = _portrait ? w : w * (Offering ? .396f : .32f);
            float left = _portrait ? w : w * (Offering ? .56f : .29f);

            if (Offering)
            {
                float top = _portrait ? y + 674 * u : y + 48 * u;
                Stage(w - right / 2, top + 268 * u, 540 * u);
                _leftPanel = Box(_body, new Rect(0, y, left, 650 * u), "stats");
                _rightPanel = Box(_body, new Rect(w - right, top, right, 552 * u), "stats");
                _filters = Box(_leftPanel, new Rect(0, 0, left, 67 * u));
                _list = Box(_leftPanel, new Rect(0, 78 * u, left, 572 * u));
                DrawList();
                DrawPreview();
                if (_review)
                    DrawConfirmation();
            }
            else
            {
                if (_portrait)
                    left = .51f * w;
                Stage(_portrait ? .77f * w : .49f * w, y + 286 * u, _portrait ? Mathf.Min(.79f * w, 548 * u) : 646 * u);
                _leftPanel = Box(_body, new Rect(0, y + 56 * u, left, 540 * u), "stats");
                _rightPanel = Box(_body, new Rect(w - right, _portrait ? y + 610 * u : y + 24 * u, right, 618 * u), "stats");
                DrawStats();
                DrawOverview();
            }

            if (Celebrating)
                BuildRitual();
            else if (entering)
            {
                Enter(_leftPanel, 0);
                Enter(_rightPanel, 60);
            }
        }

        protected override void Navigation()
        {
            if (!Offering && _menu.Tabs != null)
                base.Navigation();
            else
            {
                PageHeading(Offering ? T("选择祭品", "選擇祭品") : T("魔剑养成", "魔劍養成"));
                if (Offering)
                    DrawFilters();
            }
        }

        protected override void DrawActions()
        {
            if (BlockTabs)
                return;
            BackHint(false);
            if (Offering)
            {
                Hint(_prompts.JoystickHints ? _prompts.Confirm : Pad ? _prompts.Shortcut : "F", T("确认消耗", "確認消耗"), ActionId.Review, true);
                Hint(Pad ? _prompts.Compare : "C", Order switch
                {
                    Sort.Ancient => T("按古值", "按古值"),
                    Sort.Price => T("按价格", "按價格"),
                    _ => T("默认顺序", "預設順序")
                }, ActionId.Sort);
                Hint(Pad ? _prompts.RightStickButton : "Del", "清空", ActionId.Clear);
                return;
            }
            if (_sword.HasSword && _sword.FacesKnown && !Purified(_face))
                Hint(_prompts.Confirm, T("选择祭品", "選擇祭品"), _face, true);
            if (_sword.OpenCrafting != null)
                Hint(_prompts.JoystickChords ? "↑ + 返回" : Pad ? _prompts.Compare : "C", T("合成制作", "合成製作"), ActionId.Craft);
            if (_sword.OpenFlight != null)
                Hint(_prompts.JoystickChords ? "↓ + 返回" : Pad ? _prompts.Shortcut : "F", T("御剑飞行", "御劍飛行"), ActionId.Flight);
        }

        private void DrawStats()
        {
            float w = _leftPanel.style.width.value.value;
            float u = _u;
            Text(_leftPanel, _sword.HasSword ? T("景天  ·  佩剑", "景天  ·  佩劍") : T("尚未装备", "尚未裝備"),
                new Rect(0, 0, w, 42 * u), 1.12f * u / U, "muted");
            Text(_leftPanel, T("魔 剑", "魔 劍"), new Rect(0, 43 * u, w, 87 * u), 2.6f * u / U);
            int element = _sword.ElementIndex;
            int count = 0;
            for (int i = 0; i < 10; i++)
            {
                if (Purified(i))
                    count++;
            }
            if ((uint)element < Elements.Length)
                Stat(_leftPanel, 141, T("五灵属性", "五靈屬性"), Element(element)).style.color = Elements[element];
            else
                Stat(_leftPanel, 141, T("五灵属性", "五靈屬性"), T("无", "無"));
            Stat(_leftPanel, 213, "武力加成", "+" + _sword.AttackBonus);
            Stat(_leftPanel, 285, "同步率", _sword.ChargeCoefficient.ToString());
            Stat(_leftPanel, 357, T("魔剑技", "魔劍技"), _sword.SkillName);
            Stat(_leftPanel, 429, T("净化进度", "淨化進度"), _sword.FacesKnown ? $"{count} / 10" : T("未记录", "未記錄"));
            if (_sword.FacesKnown)
            {
                for (int i = 0; i < 10; i++)
                    Diamond(_leftPanel, 12 * u + i * 33 * u, 524 * u, 14 * u, i < count ? Gold : new Color(1, 1, 1, .24f));
            }
        }

        private Label Stat(VisualElement parent, float y, string name, string value)
        {
            float u = _u;
            float w = parent.style.width.value.value;
            Box(parent, new Rect(0, (y + 72) * u, w, 1), "line");
            Text(parent, name, new Rect(0, y * u, w, 72 * u), 1.12f * u / U, "muted");
            return Text(parent, value, new Rect(.35f * w, y * u, .65f * w, 72 * u),
                Mathf.Min(1.4f * u, w * .62f / (20 * Math.Max(1, value.Length))) / U, null, TextAnchor.MiddleRight);
        }

        private void DrawOverview()
        {
            _rightPanel.Clear();
            float w = _rightPanel.style.width.value.value;
            float u = _u;
            Text(_rightPanel, T("五灵净化", "五靈淨化"), new Rect(0, 0, w, 74 * u), 1.56f * u / U, "gold");
            _crystal = Add(_rightPanel, new Image(), new Rect(w - 221 * u, 6 * u, 62 * u, 62 * u));
            if (_crystalModel == null)
                ItemPlaceholder(_crystal, thumbnail: true);
            _nextFrame = 0;
            Text(_rightPanel, T("龙精石", "龍精石") + " × " + _sword.LongjingshiCount,
                new Rect(w - 158 * u, 0, 158 * u, 74 * u), 1.07f * u / U, "gold", TextAnchor.MiddleRight);
            float cell = .305f * w;
            for (int i = 0; i < 5; i++)
            {
                float y = (94 + 88 * i) * u;
                Box(_rightPanel, new Rect(0, y, w, 1), "line");
                Add(_rightPanel, new Image
                {
                    image = Load<Texture2D>("UI/Party/SpellArt"),
                    uv = new Rect((i + 1) / 8f, .125f, .125f, .125f),
                    tintColor = Elements[i]
                }, new Rect(0, y + 23 * u, 42 * u, 42 * u));
                Text(_rightPanel, Element(i), new Rect(54 * u, y, 50 * u, 88 * u), 1.52f * u / U).style.color = Elements[i];
                for (int side = 0; side < 2; side++)
                {
                    int face = i * 2 + side;
                    bool done = Purified(face);
                    bool current = _face == face;
                    var hit = HitBox(_rightPanel, new Rect(w - cell - (1 - side) * w * .36f, y + 12 * u, cell, 64 * u), face);
                    if (!done || current)
                        hit.AddToClassList("decision");
                    Feedback.Select(hit, current);
                    if (current)
                        Box(hit, new Rect(5 * u, 5 * u, cell - 10 * u, 54 * u), "border");
                    string label = _sword.FacesKnown ? Side(face) : "—";
                    if (done)
                        Add(hit, new Image { image = Load<Texture2D>("UI/Options/check"), tintColor = Mint },
                            new Rect(.5f * cell - 43 * u, 21 * u, 22 * u, 22 * u));
                    var text = Text(hit, label, new Rect(done ? 14 * u : 0, 0, cell, 64 * u), 1.18f * u / U, null, TextAnchor.MiddleCenter);
                    if (done)
                        text.style.color = Mint;
                }
            }
            Box(_rightPanel, new Rect(0, 534 * u, w, 1), "line");
            string message = !_sword.FacesKnown ? T("旧档未记录阴阳面，已保留属性和剑技。导入原版存档可恢复记录。", "舊檔未記錄陰陽面，已保留屬性和劍技。匯入原版存檔可恢復記錄。") :
                !_sword.HasSword ? T("景天装备魔剑后方可净化。", "景天裝備魔劍後方可淨化。") :
                Purified(_face) ? FaceName + T(" 已净化", " 已淨化") :
                _sword.LongjingshiCount == 0 ? T("缺少龙精石，仍可预览净化效果。", "缺少龍精石，仍可預覽淨化效果。") :
                T("每面消耗一颗龙精石和所选祭品。", "每面消耗一顆龍精石和所選祭品。");
            Text(_rightPanel, message, new Rect(0, 552 * u, w, 83 * u), 1.07f * u / U, "muted", TextAnchor.UpperLeft)
                .style.whiteSpace = WhiteSpace.Normal;
        }

        private void DrawFooter()
        {
            if (_menu.Tabs == null || Offering)
                BeginFooter();
            else
                Footer();
        }
    }
}
#endif

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class SpellArt
    {
        internal const int Orbit = 57;

        private const int SilverWave = 64;
        private const int WarGod = 65;
        private const int DragonClaw = 66;

        private readonly Texture2D _spells = MenuScreen.Load<Texture2D>("UI/Party/SpellArt");
        private readonly Texture2D _techniques = MenuScreen.Load<Texture2D>("UI/Party/TechniqueArt");

        internal static int Glyph(int id) => id switch
        {
            >= 301 and <= 333 => id - 301,
            4101 => DragonClaw,
#if PAL3A
            4102 or 4404 or 4505 => 62,
            4103 or 4108 or 4407 => 42,
            4104 or 4402 or 4501 => 46,
            4105 => 40,
            4106 or 4206 => 39,
            4107 => SilverWave,
            4201 or 4403 or 4507 => 47,
            4202 => 43,
            4203 or 4205 or 4503 => 41,
            4204 => 59,
            4207 => WarGod,
            4301 => 33,
            4302 => 34,
            4304 => 35,
            4305 => 36,
            4306 => 60,
            4307 => 37,
            4308 or 4406 or 4502 => 45,
            4405 or 4506 => 58,
            4504 => 63,
#elif PAL3
            4102 or 4305 => 39,
            4103 or 4302 or 4403 or 4502 => 46,
            4104 or 4301 or 4405 => 45,
            4105 or 4501 => 43,
            4106 => SilverWave,
            4201 => 33,
            4202 => 41,
            4203 => 40,
            4204 => 34,
            4205 or 4303 => 47,
            4304 => 63,
            4401 => 35,
            4402 => 61,
            4404 => 62,
            4503 => 60,
            4504 => 42,
            4505 => 58,
#endif
            _ => 38
        };

        // A quick arrival and a small overshoot. The hit area stays fixed.
        internal static float RevealScale(float t)
        {
            float remaining = 1 - Mathf.Clamp01(t);
            return 1 + remaining * remaining * (.74f - .98f * remaining);
        }

        // Keep the 8 × 8 sheet shared with the sword menu intact. The new strip has three cells.
        internal (Texture2D Texture, Rect Uv) Get(int tile) => tile >= SilverWave
            ? (_techniques, new Rect((tile - SilverWave) / 3f, 0, 1f / 3, 1))
            : (_spells, new Rect(tile % 8 / 8f, (7 - tile / 8) / 8f, .125f, .125f));
    }

    internal sealed partial class SpellScreen
    {
        private VisualElement _bookPanel;
        private VisualElement _profile;
        private VisualElement _groups;
        private VisualElement _list;
        private VisualElement _details;
        private SpellArt _art;
        private Rect _leftPane;
        private Rect _rightPane;

        private string GroupName(SpellGroup group) => group switch
        {
            SpellGroup.All => "全部",
            SpellGroup.Technique => "特技",
            SpellGroup.Dual => T("双系", "雙系"),
            _ => T("水火雷风土", "水火雷風土")[(int)group - 1].ToString()
        };

        internal static Color Tint(SpellGroup group) => group switch
        {
            SpellGroup.All or SpellGroup.Technique => Gold,
            SpellGroup.Dual => new Color32(249, 185, 226, 255),
            _ => Elements[(int)group - 1]
        };

        private Image Art(VisualElement parent, int tile, float x, float y, float size, Color color)
        {
            var (texture, uv) = _art.Get(tile);
            return Add(parent, new Image { image = texture, uv = uv, tintColor = color },
                new Rect(x - size / 2, y - size / 2, size, size));
        }

        protected override Rect NoticeBounds => FooterNoticeBounds;

        protected override void BuildContent(bool entering)
        {
            _art ??= new SpellArt();
            float w = _bounds.width;
            float h = _bounds.height - 212 * U;
            float y = _bounds.y + 102 * U;
            _leftPane = new Rect(_bounds.x, y, _portrait ? w : w * .48f, _portrait ? h * .48f : h);
            _rightPane = _portrait ? new Rect(_bounds.x, y + h * .5f, w, h * .5f) :
                new Rect(_bounds.x + w * .535f, y, w * .465f, h);
            w = _leftPane.width;
            h = _leftPane.height;
            _bookPanel = Box(_page, _leftPane, "bag");
            _profile = Box(_bookPanel, new Rect(0, 0, w * .62f, .22f * h), "outfit");
            _groups = Box(_bookPanel, new Rect(0, .22f * h, w, .10f * h));
            _list = Box(_bookPanel, new Rect(0, .32f * h, w, .68f * h));
            _details = Box(_page, _rightPane, "bag-info");
            DrawList();
            DrawDetails();
            if (entering)
            {
                Enter(_bookPanel, 0);
                Enter(_details, 45);
            }
        }

        protected override void Navigation()
        {
            base.Navigation();
            DrawActor(_profile, _leftPane.width * .62f, _leftPane.height * .22f, directional: true);
            DrawGroups();
        }

        protected override void DrawActions()
        {
            if (_growth != null)
            {
                Notify(_growth, persistent: true);
                Hint(_prompts.Confirm, "知道了", ActionId.Cast, true);
                return;
            }
            if (NeedsRecipient)
                Hint("", T("请选择其他队员", "請選擇其他隊員"), null, false);
            else if (Selected is { Usable: true } spell)
            {
                string action = BlockTabs ? T("对", "對") + _menu.Members[_target].Name + "施放" :
                    spell.Single ? T("选择目标", "選擇目標") : "施放" + spell.Name;
                Hint(_prompts.Confirm, action, ActionId.Cast, true);
            }
            else if (Selected is { Field: true })
                Hint("", Selected.Status, null);
            BackHint(BlockTabs);
            if (BlockTabs)
                return;
            if (_prompts.JoystickChords)
                Hint("↓ + 返回", T("切换筛选", "切換篩選"), ActionId.Filter);
            else
                Hint(Pad ? _prompts.Shortcut : "F", _field ? T("取消筛选", "取消篩選") : T("仅看场外", "僅看場外"), ActionId.Field);
            if (_spells.Craft != null)
                Hint(_prompts.JoystickChords ? "↑ + 返回" : Pad ? _prompts.Compare : "C", T("制药", "製藥"), ActionId.Craft);
        }

        private void Refresh()
        {
            DrawList();
            DrawDetails();
            Navigation();
        }

        private void Aim(int index)
        {
            DismissNotice();
            bool change = BlockTabs != (index >= 0);
            if (change)
                ResetNavigation();
            _target = index;
            DrawEffects(change);
            if (change)
                Navigation();
            else
                Footer();
        }

        private void Select(int index)
        {
            if (index == _index || index < 0)
                return;
            int previous = Start;
            _index = index;
            if (Start != previous)
                DrawList();
            else
                Highlight();
            DrawDetails();
            Footer();
        }

        private void DrawGroups()
        {
            _bookPanel.EnableInClassList("dim", _target >= 0);
            _groups.Clear();
            float w = _leftPane.width;
            float h = _leftPane.height;
            float u = Mathf.Min(U, w / 655);
            var actor = _menu.Members[_menu.Selected];
            for (int i = 1; i <= 2; i++)
            {
                float y = (i == 1 ? -.186f : -.096f) * h;
                var rect = new Rect(w * .655f, y, w * .325f, .057f * h);
                Text(_groups, VitalNames[i].ToString(), rect, 1.06f).style.color = Vitals[i];
                int max = actor.Maximum[i];
                Text(_groups, $"{actor.Current[i]} / {max}", rect, 1.02f, "muted", TextAnchor.MiddleRight);
                Track(_groups, new Rect(rect.x, rect.yMax, rect.width, 5 * u), Vitals[i], (float)actor.Current[i] / Math.Max(1, max));
            }
            Box(_groups, new Rect(0, 0, w, 1), "line");
            float margin = SectionKeys(_groups, w, .05f * h, u * .85f);
            float x = margin;
            float available = w - 2 * margin;
            u = Mathf.Min(u, available / 610);
            for (int i = 0; i <= (int)SpellGroup.Technique; i++)
            {
                var group = (SpellGroup)i;
                bool selected = !_field && group == _group;
                float width = available * (i < 6 ? .115f : .155f);
                float height = .1f * h;
                var hit = HitBox(_groups, new Rect(x, 0, width, height), group);
                hit.SetEnabled(Available(group));
                float offset = i == 0 ? 0 : 26 * u;
                var tint = Tint(group);
                if (selected)
                {
                    hit.style.backgroundColor = new Color(tint.r, tint.g, tint.b, .11f);
                    Box(hit, new Rect(.08f * width, height - 3 * u, .84f * width, 3 * u)).style.backgroundColor = tint;
                }
                if (i != 0)
                    Art(hit, i == 7 ? 48 : 48 + i, .245f * width, height / 2, 22 * u, tint);
                var name = Text(hit, GroupName(group), new Rect(offset, 0, width - offset, height),
                    1.07f * u / U, "muted", TextAnchor.MiddleCenter);
                if (selected)
                    name.style.color = tint;
                x += width;
            }
        }

        private void DrawList()
        {
            _list.Clear();
            float w = _leftPane.width;
            float h = _leftPane.height;
            float u = Mathf.Min(U, w / 650);
            float bar = h * .08f;
            float row = h * .12f;
            Box(_list, new Rect(0, 0, w, 1), "line");
            string title = _field ? T("场外可用", "場外可用") : _group == SpellGroup.Technique ? "特技" : T("仙术", "仙術");
            Text(_list, $"{title}   {_rows.Count} " + T("项", "項"), new Rect(w * .04f, 0, w * .265f, bar), .92f * u / U, "muted");
            bool fixedRank = !_field && _group == SpellGroup.Technique;
            Text(_list, fixedRank ? T("施术范围", "施術範圍") : T("熟练等级", "熟練等級"),
                new Rect(.58f * w, 0, w * .23f, bar), .92f * u / U, "muted", TextAnchor.MiddleCenter);
            Text(_list, "消耗", new Rect(w * .81f, 0, w * .15f, bar), .92f * u / U, "muted", TextAnchor.MiddleRight);
            Box(_list, new Rect(0, bar - 1, w, 1), "line");
            if (_rows.Count > PageSize)
            {
                int pages = (_rows.Count + PageSize - 1) / PageSize;
                float cx = w * .44f;
                void Arrow(float offset, ActionId action, string glyph, bool enabled)
                {
                    var hit = HitBox(_list, new Rect(cx + offset * u, 0, 50 * u, bar), action);
                    hit.SetEnabled(enabled);
                    Text(hit, glyph, new Rect(0, 0, 50 * u, bar), 1.17f * u / U, "muted", TextAnchor.MiddleCenter);
                }
                Arrow(-84, ActionId.Earlier, "〈", Start > 0);
                Arrow(34, ActionId.Later, "〉", Start + PageSize < _rows.Count);
                Text(_list, $"{Start / PageSize + 1}/{pages}", new Rect(cx - 34 * u, 0, 68 * u, bar),
                    .92f * u / U, "muted", TextAnchor.MiddleCenter);
            }

            for (int n = Start; n < Math.Min(Start + PageSize, _rows.Count); n++)
            {
                var spell = _rows[n];
                var hit = HitBox(_list, new Rect(0, bar + row * (n - Start), w, row), spell);
                hit.AddToClassList("gear");
                var wash = Box(hit, new Rect(0, 0, w, row), "gear-focus");
                wash.generateVisualContent += MenuArt.DrawFocus;
                Diamond(wash, 9 * u, row / 2, 11 * u, Gold);
                Box(wash, new Rect(0, 0, w, 1)).generateVisualContent += MenuArt.DrawAccent;
                Box(wash, new Rect(0, row - 1, w, 1)).generateVisualContent += MenuArt.DrawAccent;
                float size = Mathf.Min(59 * u, .82f * row);
                Art(wash, SpellArt.Orbit, .08f * w, row / 2, size * 1.18f, Color.white);
                Art(hit, SpellArt.Glyph(spell.Id), .08f * w, row / 2, size, Color.white).AddToClassList("spell-icon");
                Text(hit, spell.Name, new Rect(.145f * w, 0, .32f * w, row), 1.28f * u / U, "gear-name");
                if (spell.Field)
                {
                    Art(hit, 55, .47f * w, row / 2, 19 * u, Mint);
                    Text(hit, T("场外", "場外"), new Rect(.49f * w, 0, .09f * w, row), .9f * u / U, "muted").style.color = Mint;
                }
                if (spell.Rank == 0)
                    Text(hit, fixedRank ? spell.Range : "—", new Rect(.58f * w, 0, .23f * w, row), .94f * u / U, "muted", TextAnchor.MiddleCenter);
                else
                {
                    bool showPips = u >= .75f;
                    float center = .695f * w;
                    if (showPips)
                    {
                        for (int rank = 1; rank <= 4; rank++)
                        {
                            var color = rank <= spell.Rank ? Tint(spell.Group) : new Color(1, 1, 1, .17f);
                            Diamond(hit, center + (rank - 5) * 14 * u, row / 2, 8 * u, color);
                        }
                        center += 31 * u;
                    }
                    Text(hit, $"Lv. {spell.Rank}", new Rect(center - 32 * u, 0, 64 * u, row),
                        1.04f * u / U, "gold", TextAnchor.MiddleCenter);
                }
                var cost = Text(hit, spell.Cost, new Rect(.81f * w, 0, w * .15f, row),
                    1.09f * u / U, "muted", TextAnchor.MiddleRight);
                cost.style.color = spell.Affordable ? Accent : Vitals[0];
            }
            Highlight();
        }

        private (int Member, int? Spell) _highlightedSpell;

        private void Highlight()
        {
            var selection = (_menu.Selected, Selected?.Id);
            bool changed = _highlightedSpell != selection;
            _highlightedSpell = selection;
            if (changed)
                _revealAt = Time.unscaledTime;
            foreach (var child in _list.Children())
                if (child.userData is Spell spell)
                    Feedback.Select(child, spell == Selected, animate: changed);
        }
    }
}

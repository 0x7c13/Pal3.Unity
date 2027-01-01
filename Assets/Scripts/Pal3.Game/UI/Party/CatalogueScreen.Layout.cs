// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Linq;
    using Core.Contract.Enums;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class CatalogueScreen
    {
        private const string Races = "神仙鬼妖人魔";
        private static readonly Color[] Spirits = { Elements[0], Elements[1], Elements[3], Elements[2], Elements[4] };
        private VisualElement _grid;
        private VisualElement _info;
        private VisualElement _modal;
        private VisualElement _inspect;
        private Label _raceCount;

        private int Incoming => _incoming == null ? 0 : 1;

        private readonly VisualElement[] _tiles = new VisualElement[PerPage];
        private float _u;
        private float _column;

        private Label Center(VisualElement parent, string text, float x, float y, float w, float h, float size, string style = null) =>
            Text(parent, text, new Rect(x - w / 2, y - h / 2, w, h), size, style, TextAnchor.MiddleCenter);

        protected override void Navigation()
        {
            // The gallery animates both bars, including while returning to the lobby.
            if (!Batch)
                _header.style.opacity = _footer.style.opacity = 1;
            if (Lobby && !BlockTabs)
            {
                base.Navigation();
                return;
            }

            _refreshPrompts = false;
            _totalLabel = null;
            _header.Clear();
            _footer.Clear();
            float w = _bounds.width;
            float u = Mathf.Min(U, w / (_portrait ? 680 : 1230));
            float h = 74 * U;
            if (_details)
                return;
            if (Revealing)
            {
                var skip = HitBox(_footer, new Rect(0, 0, w, 90 * U), ActionId.Skip);
                Center(skip, T("轻触或确认跳过", "輕觸或確認跳過"), w / 2, 45 * U, w, 60 * U, 1, "muted");
                return;
            }

            BackButton(Rect.zero, 64 * u, h / 2, MenuCommand.Back, _header);
            if (!_full)
            {
                Box(_header, new Rect(0, h, w, 1), "line");
                if (!_portrait || Lobby || !Monster && _recent.Length == 0)
                    Text(_header, Lobby ? "收藏" : Title(_hall), new Rect(78 * u, 0, 220 * u, h), 1.88f * u / U);
                if (!Lobby)
                {
                    if (Monster || _recent.Length > 0)
                        SectionTabs(w, h, u);
                    if (!_portrait || !Monster && _recent.Length == 0)
                    {
                        _totalLabel = Text(_header, "", new Rect(w - 236 * u, 0, 236 * u, h * .76f),
                            1.17f * u / U, "gold", TextAnchor.MiddleRight);
                        var track = Box(_header, new Rect(w - 216 * u, h * .71f, 216 * u, 3 * u), "track");
                        _totalTrack = Box(track, new Rect(0, 0, 0, 3 * u));
                        _totalTrack.generateVisualContent += c =>
                            MenuArt.Gradient(c, c.visualElement.contentRect, new Color(Gold.r, Gold.g, Gold.b, .68f), Gold);
                        ShowTotal(_counts[_hall] - Incoming - _batchCount);
                    }
                }
            }
            BeginFooter();
        }

        private Label _totalLabel;
        private VisualElement _totalTrack;
        private int _displayed;

        private void ShowTotal(int count)
        {
            _displayed = count;
            _totalLabel.text = (Combos ? "已施展" : T("收录", "收錄")) + $"    {count} / {_totals[_hall]}";
            _totalTrack.style.width = Length.Percent(100f * count / Math.Max(1, _totals[_hall]));
        }

        private void SectionTabs(float w, float h, float u)
        {
            bool recent = _recent.Length > 0;
            float step = Mathf.Min((Monster ? 104 : 158) * u,
                w * (_portrait ? .84f : .49f) / (SectionCount + (recent ? 1.55f : 0)));
            float extra = recent ? 1.55f * step : 0;
            float start = (w - SectionCount * step - extra) / 2 + (_portrait ? 35 * u : 0);
            if (!Direct && !_portrait && !_prompts.JoystickHints)
            {
                Key(_header, Pad ? _prompts.LeftShoulder : "Q", start - 36 * u, h / 2, u);
                Key(_header, Pad ? _prompts.RightShoulder : "E", w - start + 36 * u, h / 2, u);
            }
            for (int i = recent ? -1 : 0; i < SectionCount; i++)
            {
                float width = i < 0 ? extra : step;
                bool selected = i == _race;
                var button = TabButton(_header, new Rect(start, 0, width, h), (RaceTab)i, selected);
                string title = i < 0 ? T("新收录", "新收錄") : Monster ? Races[i].ToString() : "全部";
                Center(button, title, width / 2, h / 2, width, h, (i < 0 ? 1.13f : 1.42f) * u / U, selected ? "gold" : "muted");
                if (i < 0 ? _recent.Any(e => e.Fresh) : Monster && _book.Races[i].Any(e => e.Fresh))
                    Diamond(button, width * .86f, h * .28f, 7 * u, Gold);
                if (selected)
                {
                    Box(button, new Rect(.13f * width, h - 3 * u, .74f * width, 3 * u), "underline");
                    Diamond(button, width / 2, h, 13 * u, Gold);
                }
                start += width;
            }
        }

        protected override void DrawActions()
        {
            if (Lobby)
            {
                BackHint(false);
                Hint(_prompts.Confirm, T("进入", "進入"), ActionId.Inspect, true);
                return;
            }
            if (Combos)
            {
                BackHint(false);
                return;
            }
            float u = Mathf.Min(U, _bounds.width / 1250);
            BackHint(false);
            if (Current == null)
                return;
            if (Current.Collected)
            {
                if (_prompts.JoystickHints)
                {
                    if (_full && !_prompts.JoystickChords)
                        Hint(_prompts.Confirm, "返回", MenuCommand.Back);
                    else if (_full)
                        Hint(_prompts.Confirm, T("记载", "記載"), ActionId.Details);
                    else
                        Hint(_prompts.Confirm, T("鉴赏", "鑑賞"), ActionId.Inspect);
                }
                else if (_full)
                    Hint(_prompts.Shortcut, T("复位", "復位"), ActionId.Reset);
                else
                {
                    if (!Direct)
                        Hint(_prompts.Compare, T("记载", "記載"), ActionId.Details);
                    Hint(_prompts.Confirm, T("鉴赏", "鑑賞"), ActionId.Inspect);
                    Hint(_prompts.Shortcut, T("重放收录", "重播收錄"), ActionId.Replay);
                }
                if (Direct)
                {
                    Hint("", "＋", ActionId.ZoomIn);
                    Hint("", "－", ActionId.ZoomOut);
                }
                else if (_prompts.JoystickHints)
                {
                    if (_full)
                        Hint("↕", T("缩放", "縮放"), null);
                }
                else
                {
                    Hint(Pad ? _prompts.Triggers : "＋ －", T("缩放", "縮放"), null);
                    Hint(Pad ? "R" : "WASD", T("旋转", "旋轉"), null);
                }
            }
            if (!_portrait || _full)
            {
                string label = _full ? Current.Name : Monster
                    ? Current.Collected ? T("战斗经验", "戰鬥經驗") + $"    {Current.Actor.Experience:N0}" : T("尚未收录", "尚未收錄")
                    : (Recent ? T("本次新收录", "本次新收錄") : "藏品") + $"    {_index + 1:D2} / {_entries.Length:D2}";
                if (_full && _entries.Any(e => e.Collected && e != Current))
                {
                    float width = Mathf.Clamp((label.Length * 24 + 50) * u, 174 * u, 364 * u);
                    Arrow(_footer, 0, 45 * U, u, -1);
                    Center(_footer, label, 104 * u + width / 2, 45 * U, width, 90 * U, 1.12f * u / U, "gold");
                    Arrow(_footer, 104 * u + width, 45 * U, u, 1);
                    return;
                }
                Diamond(_footer, 10 * u, 45 * U, 9 * u, Gold);
                Text(_footer, label, new Rect(32 * u, 0, 364 * u, 90 * U), 1.12f * u / U, "gold");
            }
        }

        private void BuildGallery()
        {
            float w = _bounds.width;
            float h = _bounds.height;
            _u = Mathf.Min(U, w / (_portrait ? 758 : 1310));
            _column = 356 * _u;
            float y = _portrait ? h - 664 * _u - 90 * U : h / 2 - 326 * _u;
            if (_portrait)
            {
                var shade = Box(_body, new Rect(-_bounds.x, y - 44 * _u, Screen.width, h - y + 44 * _u));
                var color = _menu.Rose ? new Color32(25, 10, 24, 182) : new Color32(4, 16, 28, 182);
                shade.generateVisualContent += c =>
                {
                    var r = c.visualElement.contentRect;
                    MenuArt.Gradient(c, new Rect(0, 0, r.width, r.height * .15f), Color.clear, color, true);
                    MenuArt.Gradient(c, new Rect(0, r.height * .15f, r.width, r.height * .85f), color, Color.clear, true);
                };
            }
            BuildStage(w, h, _portrait ? (y + 64 * U) / 2 : h * .475f);
            _grid = Box(_body, new Rect(0, y, _column, 650 * _u));
            _info = Box(_body, new Rect(w - _column, y, _column, 650 * _u));
            _flight = Box(_body, new Rect(0, 0, w, h));
            _flight.generateVisualContent += DrawFlight;
            BuildGrid();
            ShowEntry();
            if (Batch)
                BuildBatch();
        }

        private void UpdateRaceCount()
        {
            _raceCount.text = Recent ? T("未读  ", "未讀  ") + _entries.Count(e => e.Fresh) :
                Monster ? $"{_entries.Count(e => e.Collected) - Incoming} / {_entries.Length}" :
                $"{_index / PerPage + 1} / {Pages}" + T(" 页", " 頁");
        }

        private void BuildGrid()
        {
            ClearThumbnails();
            _grid.Clear();
            Array.Clear(_tiles, 0, PerPage);
            float u = _u;
            float w = _column;
            string label = Recent ? T("新收录", "新收錄") : Monster ? Races[_race] + "族" : T("藏品一览", "藏品一覽");
            Text(_grid, label, new Rect(0, 0, 200 * u, 58 * u), 1.48f * u / U, "gold");
            _raceCount = Text(_grid, "", new Rect(w - 170 * u, 0, 170 * u, 58 * u),
                1.24f * u / U, "muted", TextAnchor.MiddleRight);
            UpdateRaceCount();
            float step = (w + 14 * u) / 3;
            float side = step - 14 * u;
            int start = _index / PerPage * PerPage;
            for (int i = 0; i < PerPage && start + i < _entries.Length; i++)
            {
                var e = _entries[start + i];
                var tile = _tiles[i] = HitBox(_grid, new Rect(i % 3 * step, 68 * u + i / 3 * step, side, side), start + i);
                tile.AddToClassList("specimen");
                StageArt(tile, "Glow", side / 2, side / 2, side, Accent).style.opacity = .37f;
                float size = side * .91f;
                var icon = ModelIcon(tile, start + i, new Rect((side - size) / 2, (side - size) / 2, size, size));
                icon.name = "miniature";
                if (!e.Collected)
                {
                    icon.tintColor = new Color32(10, 13, 21, 241);
                    Center(icon, "?", size / 2, size / 2, size, size, 1.64f * u / U, "muted");
                }
                if (e.Fresh)
                {
                    var badge = Box(tile, new Rect(side - 13 * u, 12 * u, 0, 0));
                    badge.name = "fresh";
                    Diamond(badge, 0, 0, 9 * u, Gold);
                }
                Box(tile, new Rect(5 * u, 5 * u, side - 10 * u, side - 10 * u), "highlight");
            }

            if (Pages <= 1)
                return;
            float y = 603 * u;
            float spacing = Mathf.Min(26 * u, (w - 220 * u) / (Pages - 1));
            for (int i = 0; i < Pages; i++)
                Diamond(_grid, w / 2 + (i - (Pages - 1) * .5f) * spacing, y, 7 * u, i == start / PerPage ? Gold : new Color(1, 1, 1, .24f));
            Arrow(_grid, 0, y, u, -1);
            Arrow(_grid, w - 104 * u, y, u, 1);
        }

        private void Arrow(VisualElement parent, float x, float y, float u, int step)
        {
            var button = HitBox(parent, new Rect(x, y - 34 * u, 104 * u, 68 * u),
                step < 0 ? ActionId.Earlier : ActionId.Later);
            Center(button, step < 0 ? "〈" : "〉", 52 * u, 34 * u, 104 * u, 68 * u, 1.45f * u / U, "gold");
        }

        protected override (Texture Image, double RetryAt) Thumbnail(int id)
        {
            var (path, skin) = _book.ModelPath(_entries[id]);
            var result = _book.Models.Get(path, skin);
            if (result.Texture != null)
                _book.Models.KeepBound(result.Texture);
            return result;
        }

        private void FocusTile()
        {
            foreach (var tile in _tiles)
                Feedback.Select(tile, tile?.userData is int index && index == _index, "selected");
        }

        private void ShowEntry(bool deferModel = false)
        {
            FocusTile();
            _viewAt = _stageTime + .42f;
            _info.Clear();
            SetPanelsEnabled(!_full && !Presenting);
            if (Current?.Collected == true && Monster)
                MonsterInfo(Current);
            else if (!Monster && Current != null)
                ItemInfo(Current);
            else
            {
                Heading(Current == null ? T("暂无记载", "暫無記載") : T("尚未收录", "尚未收錄"));
                if (Current != null)
                    Paragraph(T("战斗中击败此敌，即可解开封印。", "戰鬥中擊敗此敵，即可解開封印。"), 102, 130);
            }
            Enter(_info, 0);
            LoadModel(deferModel && !Presenting && Current is { Pending: false });
            if (Revealing)
                ShowBanner();
            else if (!Batch && Current?.Pending == true)
                StartReveal();
        }

        private void Heading(string name)
        {
            float scale = _u / U;
            Text(_info, name, new Rect(0, 0, _column, 84 * _u), Mathf.Min(2.24f, 14f / Mathf.Max(name.Length, 1)) * scale, "gold");
            float x = (name.Length * 46 + 35) * _u;
            if (Monster && Current?.Collected == true && x + 21 * _u < _column)
                Center(_info, Races[Current.Race].ToString(), x, 42 * _u, 37 * _u, 40 * _u, 1.3f * scale, "chop");
            Box(_info, new Rect(0, 96 * _u, _column, 1), "line");
            Diamond(_info, 5 * _u, 96 * _u, 8 * _u, Gold);
        }

        private static string Clean(string text) =>
            (text ?? "").Trim().Replace("$", " ").Replace("\\n", " ").Replace("\r", "").Replace("\n", " ");

        private void Paragraph(string text, float y, float height)
        {
            var label = Text(_info, text, new Rect(0, y * _u, _column, height * _u), 1.06f * _u / U, "muted", TextAnchor.UpperLeft);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.overflow = Overflow.Hidden;
        }

        private void Section(string title, float y)
        {
            float x = (title.Length * 24 + 18) * _u;
            Text(_info, title, new Rect(0, y * _u, x, 41 * _u), 1.13f * _u / U, "gold");
            Box(_info, new Rect(x, (y + 22) * _u, _column - x, 1), "line");
        }

        private void Description(CatalogueEntry entry, float y)
        {
            string lore = Clean(entry.Description);
            Paragraph(lore.Length > 42 ? lore.Substring(0, 41) + "…" : lore, y, 98);
            var button = HitBox(_info, new Rect(0, (y + 95) * _u, _column, 49 * _u), ActionId.Details);
            Text(button, T("完整记载  〉", "完整記載  〉"), new Rect(0, 0, 252 * _u, 49 * _u), _u / U, "gold");
        }

        private void MonsterInfo(CatalogueEntry entry)
        {
            var actor = entry.Actor;
            Heading(entry.Name);
            Description(entry, 116);
            Section(T("战斗属性", "戰鬥屬性"), 266);
            for (int i = 0; i < 6; i++)
            {
                float x = i % 3 * _column / 3;
                float y = (314 + i / 3 * 42) * _u;
                int value = actor.AttributeValues[(ActorAttributeType)(i == 0 ? 0 : i + 1)];
                Text(_info, T("精神武防速运", "精神武防速運")[i].ToString(), new Rect(x, y, 32 * _u, 36 * _u), _u / U, "muted");
                Text(_info, value.ToString(), new Rect(x + 30 * _u, y, 91 * _u, 36 * _u), 1.07f * _u / U);
            }
            Section(T("五灵", "五靈"), 403);
            for (int i = 0; i < 5; i++)
            {
                float x = i * _column / 5;
                var icon = StageArt(_info, "Elements", x + 12 * _u, 470 * _u, 25 * _u, Spirits[i]);
                icon.uv = new Rect(i * .2f, 0, .2f, 1);
                int value = actor.ElementAttributeValues[(ElementType)(i + 1)];
                Text(_info, value.ToString(), new Rect(x + 31 * _u, 449 * _u, 42 * _u, 42 * _u), 1.07f * _u / U);
            }
            Section("招式", 502);
            string skills = string.IsNullOrEmpty(entry.Skills) ? "—" : entry.Skills;
            Paragraph(skills.Length > 30 ? skills.Substring(0, 29) + "…" : skills, 552, 69);
            string status = entry.Corpse == null ? "" : (entry.HasCorpse ? "◆ " : "◇ ") + Title(1) + " " + entry.Corpse;
            if (entry.Steal != null)
                status += (entry.HasStolen ? "   ◆ " : "   ◇ ") + "可偷 " + entry.Steal;
            Text(_info, status.Trim(), new Rect(0, 625 * _u, _column, 32 * _u), .93f * _u / U, "gold");
        }

        private string Status(bool acquired) => acquired ? T("已获得", "已獲得") : T("未获得", "未獲得");

        private void ItemInfo(CatalogueEntry entry)
        {
            bool known = entry.Collected || entry.Sources.Any(s => s.Recorded);
            Heading(known ? entry.Name : T("未鉴明", "未鑑明"));
            Section(Status(entry.Collected), 124);
            if (entry.Collected)
                Description(entry, 178);
            else
                Paragraph(_hall == 1 ? T("以指定招式击败敌人，有机会获得尸块。", "以指定招式擊敗敵人，有機會獲得屍塊。") :
                    T("从敌人身上成功偷得此物，即可收录。", "從敵人身上成功偷得此物，即可收錄。"), 178, 138);
            Section(_hall == 1 ? T("尸块来源", "屍塊來源") : T("偷取来源", "偷取來源"), 326);
            float y = 388;
            foreach (var source in entry.Sources)
            {
                Text(_info, source.Recorded || source.Acquired ? source.Name : "？？？", new Rect(0, y * _u, _column, 43 * _u), 1.24f * _u / U);
                string status = Status(source.Acquired);
                Text(_info, status, new Rect(0, y * _u, _column, 43 * _u), _u / U, source.Acquired ? "gold" : "muted", TextAnchor.MiddleRight);
                y += 58;
            }
            if (_hall == 1)
            {
                Section(T("获取条件", "獲取條件"), 463);
                Paragraph(T("阵型中位须留空", "陣型中位須留空"), 519, 43);
                Paragraph(FinalBlow(entry, known), 567, 70);
            }
        }

        private string FinalBlow(CatalogueEntry entry, bool known)
        {
            string skill = known ? $"{entry.Skills}   {entry.Actor.CorpseSuccessRate}%" : "？？？";
            return T("最后一击  ", "最後一擊  ") + skill;
        }

        private void ShowDetails(bool show)
        {
            ResetInput();
            StopFlight();
            _details = show;
            if (_modal?.parent != null)
                _modal.RemoveFromHierarchy();
            Navigation();
            if (!show)
                return;
            MarkViewed();
            var e = Current;
            _modal = HitBox(_page, new Rect(0, 0, Screen.width, Screen.height), MenuCommand.Back, style: null);
            _modal.style.backgroundColor = new Color(0, 0, 0, .68f);
            float u = Mathf.Min(U, _bounds.width / 842);
            float w = 828 * u;
            float h = 636 * u;
            var sheet = Box(_modal, new Rect(_safe.center.x - w / 2, _safe.center.y - h / 2, w, h), "popup");
            BackButton(new Rect(32 * u, 0, 0, 0), 64 * u, 60 * u, MenuCommand.Back, sheet);
            Center(sheet, e.Name, w / 2, 60 * u, w, 68 * u, 1.94f * u / U, "gold");
            string body = Clean(e.Description);
            if (Monster && !string.IsNullOrEmpty(e.Skills))
                body += "\n\n招式    " + e.Skills;
            else if (_hall == 1)
                body += "\n\n" + FinalBlow(e, e.Collected);
            if (e.Loot != null)
                body += "\n" + T("战利品", "戰利品") + "    " + e.Loot;
            if (e.Corpse != null)
                body += "\n" + Title(1) + "    " + e.Corpse + "    " + Status(e.HasCorpse);
            if (e.Steal != null)
                body += "\n" + Title(2) + "    " + e.Steal + "    " + Status(e.HasStolen);
            var label = Text(sheet, body, new Rect(61 * u, 121 * u, w - 122 * u, h - 148 * u), 1.24f * u / U, "muted", TextAnchor.UpperLeft);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.height = StyleKeyword.Auto;
            label.RegisterCallbackOnce<GeometryChangedEvent>(evt =>
            {
                float height = Mathf.Max(292 * u, evt.newRect.height + 182 * u);
                sheet.style.height = height;
                sheet.style.top = _safe.center.y - height / 2;
                Corners(sheet, w, height, 72 * u);
            });
            Enter(sheet, 0);
        }
    }
}

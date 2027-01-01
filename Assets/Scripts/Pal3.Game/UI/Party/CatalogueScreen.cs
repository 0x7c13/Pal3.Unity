// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Linq;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class CatalogueScreen : PartyPage
    {
        private const int PerPage = 12;
        private const int ComboHall = 3;
        private const int HallCount = 4;

        private enum RaceTab
        {
            Recent = -1, God, Fairy, Ghost, Monster, Human, Demon
        }

        private enum ActionId
        {
            Stage, Inspect, Details, Replay, Reset, Earlier, Later, Skip, ZoomIn, ZoomOut
        }

        private CollectionMenu _book;
        private CatalogueEntry[] _entries;
        private CatalogueEntry[] _recent;
        private float _viewAt;
        private int _hall;
        private int _race;
        private int _index;
        private bool _full;
        private bool _details;
        private VisualElement _body;
        private readonly VisualElement[] _cards = new VisualElement[HallCount];
        private readonly int[] _counts = new int[HallCount];
        private readonly int[] _totals = new int[HallCount];

        private int FirstHall => _book.BookAccess == JusticeBookAccess.Locked ? 1 : 0;

        private bool Lobby => _entries == null;
        private bool Combos => !Lobby && _hall == ComboHall;
        private bool Monster => _hall == 0;

        private bool Recent => _race == (int)RaceTab.Recent;

        private int SectionCount => Monster ? _book.Races.Length : 1;

        private bool Presenting => Revealing || Batch;
        private CatalogueEntry Current => _entries.Length == 0 ? null : _entries[_index];
        private int Pages => (_entries.Length + PerPage - 1) / PerPage;

        private string Title(int hall) => hall switch
        {
            0 => T("降妖谱", "降妖譜"),
            1 => T("尸块", "屍塊"),
            2 => T("飞龙探云手", "飛龍探雲手"),
            ComboHall => T("合击技", "合擊技"),
            _ => throw new ArgumentOutOfRangeException(nameof(hall))
        };

        protected override MenuSection Page => MenuSection.Catalogue;
        protected override bool BlockTabs => !Lobby || _menu.Tabs == null;
        protected override bool TabNavigation => !BlockTabs || !Lobby && !_details && !Presenting;
        protected override bool CanBrowseList => !Lobby && !_details && !_full && !Presenting;
        protected override bool ThumbnailsVisible => !_full && !_details;
        protected override bool UsesRightStick => !Lobby && !Combos;
        protected override bool HasShortcut => !Lobby && !_details && Current?.Collected == true;

        protected override bool AcceptsPointer(VisualElement element) => element.enabledInHierarchy && element.userData != null;

        internal static CatalogueScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, CollectionMenu book) =>
            Open<CatalogueScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._book = book;
                screen._hall = screen.FirstHall;
                menu.ClearThumbnails = book.Models.ReleasePage;
                menu.ResumeThumbnails = () => book.Models.ResumeSuspended();
                screen.Count(0, book.Races.SelectMany(r => r).ToArray());
                screen.Count(1, book.Corpses);
                screen.Count(2, book.Thefts);
                screen._counts[ComboHall] = book.Combos.Count(c => c.Performed);
                screen._totals[ComboHall] = book.Combos.Length;
                screen.Root.Q("veil").style.display = DisplayStyle.None;
                screen.Root.AddToClassList("collection");
                screen.EnableListInput(screen.Wheel);
            });

        private void Count(int hall, CatalogueEntry[] entries)
        {
            _counts[hall] = entries.Count(e => e.Collected);
            _totals[hall] = entries.Length;
        }

        protected override void RefreshBackdrop()
        {
            if (_menu.Backdrop != null && !_menu.Backdrop.IsCreated())
                Destroy(TakeBackdrop());
            MenuArt.SetShushan(Root.Q<Image>("landscape"), _menu.Rose ? MenuPalette.Rose : MenuPalette.Blue, 44);
        }

        protected override void BuildContent(bool entering)
        {
            _body = Box(_page, _bounds);
            _header.BringToFront();
            _footer.BringToFront();
            if (entering && _book.BookAccess == JusticeBookAccess.Direct)
                SelectHall(0);
            Rebuild();
            if (_details)
                ShowDetails(true);
        }

        private void Rebuild()
        {
            ReleaseBatch();
            StopFlight();
            // The gallery drives the header fade in sync with the model.
            _header.EnableInClassList("bar", Lobby || Combos);
            _body.Clear();
            if (Lobby)
            {
                ClearThumbnails();
                BuildLobby();
            }
            else if (Combos)
                BuildCombos();
            else
                BuildGallery();
        }

        private void BuildLobby()
        {
            float w = _bounds.width;
            float h = _bounds.height;
            float u = Mathf.Min(U, w / (_portrait ? 660 : 1240));
            float gap = 24 * u;
            int columns = _portrait ? 2 : HallCount;
            float cw = (w - (columns - 1) * gap) / columns;
            float ch = Mathf.Min(1.44f * cw, (_portrait ? 470 : 534) * u);
            float side = Mathf.Min(.76f * ch, .8f * cw);
            for (int i = 0; i < HallCount; i++)
            {
                float x = i % columns * (cw + gap);
                float y = (h - ch) / 2 + (_portrait ? (i / columns - .5f) * (ch + gap) : 0);
                var card = _cards[i] = HitBox(_body, new Rect(x, y, cw, ch), i);
                bool locked = i < FirstHall;
                card.SetEnabled(!locked);
                card.AddToClassList("card");
                card.AddToClassList("hall");
                Corners(card, cw, ch, 64 * u);
                Box(card, new Rect(7 * u, 7 * u, cw - 14 * u, ch - 14 * u), "border");
                float cx = cw / 2;
                float cy = ch * .36f;
                var tint = locked ? Accent : Gold;
                if (!locked)
                    StageArt(card, "Glow", cx, cy, side * 1.26f, Accent).style.opacity = .54f;
                StageArt(card, "Halo", cx, cy, side, tint).style.opacity = locked ? .35f : .65f;
                var icon = i == ComboHall ? ComboEmblem(card, cx, cy, side * .58f) :
                    StageArt(card, "Icons", cx, cy, side * .56f, tint);
                if (i != ComboHall)
                    icon.uv = new Rect(i / 3f, 0, 1 / 3f, 1);
                icon.AddToClassList("emblem");
                float tx = cx;
                float ty = ch * .68f;
                Enter(card, 60 * i);
                Center(card, Title(i), tx, ty, 280 * u, 58 * u, 1.95f * u / U, locked ? "muted" : "gold");
                if (locked)
                {
                    icon.style.opacity = .55f;
#if PAL3
                    string hint = T("尚未获得", "尚未獲得");
#elif PAL3A
                    string hint = T("可向常傅借阅", "可向常傅借閱");
#endif
                    Center(card, hint, tx, ty + 66 * u, 248 * u, 40 * u, 1.15f * u / U, "muted");
                    continue;
                }
                int unread = i == ComboHall ? 0 : HallEntries(i).Count(e => e.Fresh);
                if (unread > 0)
                {
                    Diamond(card, cw - 78 * u, 40 * u, 11 * u, Gold);
                    Center(card, unread.ToString(), cw - 48 * u, 40 * u, 52 * u, 36 * u, 1.06f * u / U, "gold");
                }
                Center(card, $"{_counts[i]}  /  {_totals[i]}", tx, ty + 66 * u, 248 * u, 40 * u, 1.15f * u / U, "muted");
                Track(card, new Rect(tx - 102 * u, ty + 105 * u, 204 * u, 3 * u), Gold, _counts[i] / (float)Math.Max(1, _totals[i]));
            }
            FocusHall(_hall);
        }

        private void FocusHall(int index)
        {
            _hall = index < FirstHall ? _cards.Length - 1 : index >= _cards.Length ? FirstHall : index;
            for (int i = 0; i < HallCount; i++)
                Feedback.Select(_cards[i], i == _hall, "selected");
        }

        private System.Collections.Generic.IEnumerable<CatalogueEntry> HallEntries(int hall) =>
            hall == 0 ? _book.Races.SelectMany(r => r) : hall == 1 ? _book.Corpses : _book.Thefts;

        private void MarkViewed()
        {
            if (Current?.Fresh != true)
                return;
            _book.MarkViewed(_hall, Current.Id);
            Current.UnreadOrder = -1;
            _tiles[_index % PerPage].Q("fresh")?.RemoveFromHierarchy();
            UpdateRaceCount();
            _refreshPrompts = true;
        }

        private void OpenHall(int hall)
        {
            if (hall < FirstHall)
                return;
            SelectHall(hall);
            Rebuild();
            Navigation();
        }

        private void SelectHall(int hall)
        {
            _hall = hall;
            if (hall == ComboHall)
            {
                ResetNavigation();
                _entries = _recent = Array.Empty<CatalogueEntry>();
                _index = 0;
                return;
            }
            // Keep the list stable while reading. Viewed entries leave it on the next visit.
            _recent = HallEntries(hall).Where(e => e.Fresh).OrderByDescending(e => e.UnreadOrder).ToArray();
            int pending = _recent.Count(e => e.Pending);
            _batchCount = pending > 1 ? pending : 0;
            if (_recent.Length > 0 && pending != 1)
                SelectSection((int)RaceTab.Recent);
            else if (!Monster)
                SelectSection(0);
            else
            {
                int first = pending == 1 ? _recent[0].Race : Array.FindIndex(_book.Races, r => r.Any(e => e.Collected));
                SelectSection(first < 0 ? (int)RaceTab.Monster : first);
            }
        }

        private void SelectSection(int race)
        {
            ResetNavigation();
            int first = _recent.Length == 0 ? 0 : (int)RaceTab.Recent;
            _race = race < first ? SectionCount - 1 : race >= SectionCount ? first : race;
            _entries = Recent ? _recent : Monster ? _book.Races[_race] : _hall == 1 ? _book.Corpses : _book.Thefts;
            int index = Array.FindIndex(_entries, e => e.Pending);
            if (index < 0)
                index = Array.FindIndex(_entries, e => e.Fresh);
            if (index < 0)
                index = Array.FindIndex(_entries, e => e.Collected);
            _index = Mathf.Max(index, 0);
        }

        private void OpenSection(int race)
        {
            SelectSection(race);
            Rebuild();
            Navigation();
        }

        private void SelectEntry(int index)
        {
            if (index == _index || index < 0 || index >= _entries.Length)
                return;
            StopFlight();
            int page = _index / PerPage;
            _index = index;
            if (page != index / PerPage)
                BuildGrid();
            ShowEntry(deferModel: true);
            Navigation();
        }

        protected override void StepSection(int step) => FocusHall(_hall + step);

        private void TurnPage(int step)
        {
            if (Pages > 1)
                SelectEntry(((_index / PerPage + step + Pages) % Pages) * PerPage);
        }

        protected override void Back()
        {
            if (Lobby)
                _menu.Back();
            else if (_details)
                ShowDetails(false);
            else if (_full)
                Inspect(false);
            else if (_book.BookAccess == JusticeBookAccess.Direct)
                _menu.Back();
            else
            {
                ResetNavigation();
                StopFlight();
                ReleaseModel();
                _entries = null;
                Rebuild();
                Navigation();
            }
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (Presenting)
            {
                if (command is MenuCommand.Confirm or MenuCommand.Back or MenuCommand.Shortcut)
                {
                    UiSound.StopEffects();
                    if (Batch)
                        EndBatch();
                    else
                        FinishReveal();
                }
                return;
            }
            if (Lobby && command == MenuCommand.Point && target?.userData is int hall)
                FocusHall(hall);
            else if (!Lobby && command is MenuCommand.PreviousTab or MenuCommand.NextTab)
            {
                int step = command == MenuCommand.NextTab ? 1 : -1;
                if (!_details)
                {
                    if (Combos)
                        MoveCombo(step);
                    else if (_full)
                        StepModel(step);
                    else if (Monster || _recent.Length > 0)
                        OpenSection(_race + step);
                    else
                        TurnPage(step);
                }
            }
            else
                base.OnCommand(command, target);
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (Lobby)
            {
                if (command == MenuCommand.Confirm)
                    OpenHall(hit is int hall ? hall : _hall);
                else if (_portrait && command is MenuCommand.Previous or MenuCommand.Next)
                    FocusHall(Math.Max(FirstHall, _hall ^ 2));
                else
                    FocusHall(_hall + (command is MenuCommand.Left or MenuCommand.Previous ? -1 : 1));
                return;
            }
            if (Combos)
            {
                if (command == MenuCommand.Confirm && hit is int index)
                    SelectCombo(index);
                else if (command is MenuCommand.Left or MenuCommand.Right or MenuCommand.Previous or MenuCommand.Next)
                {
                    int stride = _portrait && command is MenuCommand.Previous or MenuCommand.Next ? 2 : 1;
                    MoveCombo(command is MenuCommand.Left or MenuCommand.Previous ? -stride : stride);
                }
                return;
            }
            if (_details)
            {
                if (command == MenuCommand.Confirm)
                    Back();
                return;
            }
            if (command == MenuCommand.Shortcut)
                hit = _full ? ActionId.Reset : ActionId.Replay;
            if (command is MenuCommand.Confirm or MenuCommand.Shortcut)
            {
                switch (hit)
                {
                    case RaceTab race:
                        if ((int)race != _race)
                            OpenSection((int)race);
                        break;
                    case int index:
                        SelectEntry(index);
                        break;
                    case ActionId.Earlier:
                    case ActionId.Later:
                        int step = hit is ActionId.Earlier ? -1 : 1;
                        if (_full)
                            StepModel(step);
                        else
                            TurnPage(step);
                        break;
                    // A one-button stick needs its trigger to leave inspection.
                    case null when _full && JoystickHasBack:
                    case ActionId.Details:
                        ShowDetails(true);
                        break;
                    case ActionId.Replay:
                        StartReveal();
                        break;
                    case ActionId.Reset:
                        ResetView();
                        break;
                    case ActionId.ZoomIn:
                    case ActionId.ZoomOut:
                        Zoom(hit is ActionId.ZoomIn ? .14f : -.14f);
                        break;
                    default:
                        if (Current?.Collected == true)
                            Inspect(!_full);
                        break;
                }
                return;
            }
            if (_full)
            {
                if (command is MenuCommand.Left or MenuCommand.Right)
                    StepModel(command == MenuCommand.Left ? -1 : 1);
                else
                    Zoom(command == MenuCommand.Previous ? .12f : -.12f);
                return;
            }
            if (UsingJoystick && (Monster || _recent.Length > 0) &&
                (command == MenuCommand.Left && _index <= 0 || command == MenuCommand.Right && _index >= _entries.Length - 1))
            {
                OpenSection(_race + (command == MenuCommand.Left ? -1 : 1));
                return;
            }
            int nextRow = (_index / 3 + 1) * 3;
            SelectEntry(command switch
            {
                MenuCommand.Left => _index - 1,
                MenuCommand.Right => _index + 1,
                MenuCommand.Previous => _index - 3,
                _ when nextRow < _entries.Length => Mathf.Min(_index + 3, _entries.Length - 1),
                _ => _index
            });
        }

        private void StepModel(int step)
        {
            for (int i = 1; i < _entries.Length; i++)
            {
                int next = (_index + i * step + _entries.Length) % _entries.Length;
                if (_entries[next].Collected)
                {
                    SelectEntry(next);
                    return;
                }
            }
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (Combos)
                MoveCombo(ConsumePageSwipe(delta));
            else if (_grid.worldBound.Contains(start))
                TurnPage(ConsumePageSwipe(delta));
        }

        private void Wheel(WheelEvent e)
        {
            if (!Interactive || Lobby || _details || Presenting || e.delta.y == 0)
                return;
            if (Combos)
            {
                if (ReadWheel(e, _body))
                    MoveCombo(e.delta.y > 0 ? 1 : -1);
            }
            else if (!_full && _grid.worldBound.Contains(e.mousePosition))
            {
                if (ReadWheel(e, _grid))
                    TurnPage(e.delta.y > 0 ? 1 : -1);
            }
            else if (_full || _stage.worldBound.Contains(e.mousePosition))
            {
                ChangeDevice(Mouse.current);
                Zoom(-e.delta.y * .05f);
            }
        }

        protected override void ReleaseResources()
        {
            if (Presenting || _arrivalAt >= 0)
                UiSound.StopEffects();
            ReleaseBatch();
            ReleaseModel();
            Destroy(_revealMaterial);
            base.ReleaseResources();
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using Input;
    using NativeMenus;
    using Settings;
    using State;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using Task = Core.DataReader.Txt.Task;

    internal sealed class TaskJournal
    {
        internal Task[] Entries;
        internal int Selected;
        internal TaskFilter Category;
        internal Action<string> Select;
        internal Func<string, byte[]> Picture;
        internal Func<string, bool> Completed;
        internal Action Flight;
        internal Action Craft;
        internal Action Collection;
    }

    internal enum TaskFilter
    {
        All, Active, Completed
    }

    internal sealed partial class TaskScreen : PartyPage
    {
        private enum ActionId
        {
            Earlier, Later, Craft, Collection, Flight
        }

        private const int PageSize = 6;
        private TaskJournal _journal;
        private readonly List<int> _rows = new();

        private TaskFilter _filter => _journal.Category;

        private int _index;

        private int Start => _index / PageSize * PageSize;

        private byte[] _picture;
        private readonly Dictionary<byte[], Texture2D> _thumbnailsByPicture = new();
        private Texture2D _preview;

        private Texture2D Photo => _preview != null ? _preview : _picture == null ? null : _thumbnailsByPicture[_picture];

        protected override NativeMenuPage Page => NativeMenuPage.Tasks;
        protected override bool BlockTabs => false;

        protected override bool AcceptsPointer(VisualElement target) => target.enabledInHierarchy && target.userData != null;

        protected override bool TabNavigation => _menu.Tabs != null;

        internal static TaskScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, TaskJournal journal) =>
            Open<TaskScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._journal = journal;
                screen.FilterRows();
                screen._index = Math.Max(0, screen._rows.IndexOf(journal.Selected));
                screen.EnableListInput(screen.Scroll);
            });

        protected override void Back() => _menu.Back();

        protected override void StepSection(int step) => Switch((TaskFilter)(((int)_filter + step + 3) % 3));

        private void Switch(TaskFilter filter)
        {
            if (filter == _filter)
                return;
            ResetNavigation();
            _journal.Category = filter;
            FilterRows();
            _index = Math.Max(0, _rows.IndexOf(_journal.Selected));
            DrawFilters();
            ShowSelection();
        }

        private void FilterRows()
        {
            _rows.Clear();
            for (int i = 0; i < _journal.Entries.Length; i++)
            {
                if (_filter == TaskFilter.All || _journal.Completed(_journal.Entries[i].Id) == (_filter == TaskFilter.Completed))
                    _rows.Add(i);
            }
        }

        private void Select(int index)
        {
            if (index == _index || (uint)index >= _rows.Count)
                return;
            int previous = _index;
            _index = index;
            ShowSelection(previous);
        }

        private void ShowSelection(int previous = -1)
        {
            RememberSelection();
            if (previous < Start || previous >= Start + PageSize)
            {
                ReleasePictures();
                DrawList();
            }
            else
            {
                foreach (var row in _list.Children())
                    if (row.userData is int index && (index == previous || index == _index))
                        DrawRow(row, index);
            }
            DrawEntry(true);
        }

        private void RememberSelection()
        {
            if (_rows.Count == 0)
                return;
            _journal.Selected = _rows[_index];
            _journal.Select(_journal.Entries[_journal.Selected].Id);
        }

        private void Turn(int step)
        {
            int page = Start + step * PageSize;
            if (page >= 0 && page < _rows.Count)
                Select(Math.Min(page + _index % PageSize, _rows.Count - 1));
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            switch (command)
            {
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    Select(_index + (command == MenuCommand.Previous ? -1 : 1));
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                    int step = command == MenuCommand.Left ? -1 : 1;
                    if (UsingJoystick && (uint)(Start + step * PageSize) >= _rows.Count)
                        StepSection(step);
                    else
                        Turn(step);
                    break;
                case MenuCommand.Confirm:
                    switch (hit)
                    {
                        case TaskFilter filter:
                            Switch(filter);
                            break;
                        case int index when index != _index:
                            Select(index);
                            break;
                        case int:
                        case null:
                            RememberSelection();
                            break;
                        case ActionId.Earlier:
                        case ActionId.Later:
                            Turn(hit is ActionId.Earlier ? -1 : 1);
                            break;
                        case ActionId.Flight:
                            _journal.Flight?.Invoke();
                            break;
                        case ActionId.Craft:
                            _journal.Craft?.Invoke();
                            break;
                        case ActionId.Collection:
                            _journal.Collection?.Invoke();
                            break;
                    }
                    break;
            }
        }

        protected override object StickAction(bool up) =>
            up && _journal.Craft != null ? ActionId.Craft : !up && _journal.Flight != null ? ActionId.Flight : null;

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
                if (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame)
                    return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? ActionId.Earlier : ActionId.Later);
                if (keys.nKey.wasPressedThisFrame && _journal.Flight != null)
                    return ShortcutAction(keys, ActionId.Flight);
                if (keys.cKey.wasPressedThisFrame && _journal.Craft != null)
                    return ShortcutAction(keys, ActionId.Craft);
                if (keys.fKey.wasPressedThisFrame && _journal.Collection != null)
                    return ShortcutAction(keys, ActionId.Collection);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
                if (pad.rightStickButton.wasPressedThisFrame && _journal.Flight != null)
                    return ShortcutAction(pad, ActionId.Flight);
                if (pad.buttonNorth.wasPressedThisFrame && _journal.Craft != null)
                    return ShortcutAction(pad, ActionId.Craft);
                if (pad.buttonWest.wasPressedThisFrame && _journal.Collection != null)
                    return ShortcutAction(pad, ActionId.Collection);
            }
            return false;
        }

        private void Scroll(WheelEvent e)
        {
            if (ReadWheel(e, _list, .105f))
                Select(_index + (e.delta.y > 0 ? 1 : -1));
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (!_list.worldBound.Contains(start))
                return;
            ResetInput();
            if (Mathf.Abs(delta.y) > Mathf.Abs(delta.x))
                Turn(delta.y < 0 ? 1 : -1);
            else
                StepSection(delta.x < 0 ? 1 : -1);
        }

        // Keep only the visited thumbnails on this page and one full-size preview.
        private void ReleasePictures()
        {
            Destroy(_preview);
            _preview = null;
            _picture = null;
            foreach (var thumbnail in _thumbnailsByPicture.Values)
                Destroy(thumbnail);
            _thumbnailsByPicture.Clear();
        }

        protected override void ReleaseResources()
        {
            ReleasePictures();
            base.ReleaseResources();
        }
    }
}
#endif

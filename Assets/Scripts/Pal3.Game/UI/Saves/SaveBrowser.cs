// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    internal enum SavePage
    {
        System, Load, Pick, Compare, Read, Manage, Import, ReturnTitle, Quit
    }

    internal enum SaveAction
    {
        Back, Load, Create, Pick, Sort, Check, ShowAll, Read, Replace, Manage, Import, ImportCompletion, Delete, Settings, ReturnTitle, Quit, ConfirmLeave
    }

    // Entries carry display data only. The owner retains the exact revisions used for submission.
    internal sealed class SaveEntry
    {
        internal int Slot;
        internal int Automatic;
        internal bool Backup;
        internal bool Writable;
        internal string Location;
        internal string Leader;
        internal int? Level;
        internal int Money;
        internal DateTime Date;
        internal double Seconds;
        internal byte[] Picture;
        internal Func<CancellationToken, Task<byte[]>> ReadPreview;

        internal string Time => $"{(long)(Seconds / 3600):00}:{(int)(Seconds / 60 % 60):00}";
    }

    internal sealed class SaveBrowser
    {
        internal const int AutomaticFilter = 2;
        internal readonly bool Title;
        internal readonly bool HasSystemPage;
        internal readonly bool ManageOnly;
        internal readonly bool CanSave;
        internal readonly bool CanQuit;
        internal readonly bool Expansion;
        internal readonly bool Traditional;
        internal readonly SaveEntry Current;

        internal SavePage Page
        {
            get; private set;
        }

        internal int Filter
        {
            get; private set;
        }

        internal bool NewestFirst
        {
            get; private set;
        }

        internal int? InitialSlot
        {
            get; set;
        }

        internal int Index
        {
            get; private set;
        }

        internal int Empty
        {
            get; private set;
        }

        internal bool Ready
        {
            get; private set;
        }

        internal bool ProtectedSlots
        {
            get; private set;
        }

        internal bool Failed
        {
            get; private set;
        }

        internal List<SaveEntry> Rows { get; private set; } = new();
        internal SaveEntry Selected => Rows.Count > 0 ? Rows[Index] : null;
        internal bool HasEntries => _entries.Count > 0;
        internal IReadOnlyList<SaveEntry> Recent { get; private set; } = Array.Empty<SaveEntry>();

        private List<SaveEntry> _entries = new();

        internal SaveBrowser(SavePage page, bool canSave, bool canQuit, bool expansion, bool traditional, SaveEntry current,
            bool fromSettings)
        {
            ManageOnly = fromSettings && page is SavePage.Load or SavePage.Manage;
            Page = ManageOnly ? SavePage.Manage : page;
            CanSave = canSave;
            CanQuit = canQuit;
            Expansion = expansion;
            Traditional = traditional;
            Current = current;
            Title = current == null;
            HasSystemPage = !Title && !fromSettings;
        }

        internal void Populate(IEnumerable<SaveEntry> entries, int empty, bool failed = false, bool protectedSlots = false)
        {
            _entries = entries.OrderByDescending(e => e.Date).ThenBy(e => e.Slot).ToList();
            Recent = _entries.Where(e => e.Writable && e.Automatic == 0).Take(3).ToArray();
            Empty = empty;
            Ready = true;
            Failed = failed;
            ProtectedSlots = protectedSlots;
            SelectFilter(Filter, InitialSlot.HasValue ? _entries.Find(e => e.Slot == InitialSlot.Value) : null);
        }

        internal void ToggleSort()
        {
            NewestFirst = !NewestFirst;
            SelectFilter(Filter, Selected);
        }

        internal void SelectFilter(int filter, SaveEntry keep = null)
        {
            bool pick = Page == SavePage.Pick;
            Filter = pick ? 0 : (filter + 3) % 3;
            IEnumerable<SaveEntry> visible = _entries;
            if (pick)
                visible = visible.Where(e => e.Writable && e.Automatic == 0);
            else if (Filter != 0)
                visible = visible.Where(e => (Filter == AutomaticFilter) == (e.Automatic > 0));

            // Slot zero is an automatic save. Keep the numbered manuals together before the automatic slots.
            Rows = NewestFirst ? visible.ToList() :
                visible.OrderBy(e => e.Automatic).ThenBy(e => e.Slot).ToList();
            Index = keep == null ? 0 : Math.Max(0, Rows.IndexOf(keep));
        }

        internal void Select(int index) => Index = Math.Clamp(index, 0, Math.Max(0, Rows.Count - 1));

        internal void Show(SavePage page)
        {
            SavePage previous = Page;
            Page = page;
            if (page == SavePage.Pick && previous != SavePage.Compare ||
                page == SavePage.Load && previous is not (SavePage.Read or SavePage.Manage))
                SelectFilter(0);
        }
    }
}

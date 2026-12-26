// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using System;
    using System.Collections.Generic;

    internal enum TitleAction
    {
        Continue, Load, NewGame, Collection, Settings, Quit,
        Gallery, Replay, Credits, Artbook, Back, SaveEditor
    }

    // Retained across native subpages. Focus is an action, never a row number.
    internal sealed class TitlePresenter
    {
        private readonly List<TitleAction> _main = new();
        private readonly TitleAction[] _collection;
        private TitleAction _mainFocus;
        private TitleAction _collectionFocus = TitleAction.Gallery;
        private bool _navigated;

        internal TitlePresenter(bool expansion, bool canQuit, bool intro)
        {
            Intro = intro;
            _collection = expansion
                ? new[] { TitleAction.Gallery, TitleAction.Artbook, TitleAction.Back }
                : new[] { TitleAction.Gallery, TitleAction.Replay, TitleAction.Credits, TitleAction.Back };
            _main.AddRange(new[] { TitleAction.Load, TitleAction.NewGame, TitleAction.Collection, TitleAction.Settings });
            if (canQuit)
                _main.Add(TitleAction.Quit);
            MainRowCapacity = _main.Count + 1; // Reserve space for the latest save while it loads.
            _mainFocus = TitleAction.NewGame;
        }

        internal int MainRowCapacity
        {
            get;
        }

        internal bool Intro
        {
            get; private set;
        }

        internal bool Collection
        {
            get; private set;
        }

        internal IReadOnlyList<TitleAction> Items => Collection ? _collection : _main;

        internal TitleAction Selected => Collection ? _collectionFocus : _mainFocus;

        internal TitleAction? PendingAction
        {
            get; private set;
        }

        internal void BeginContinueLookup()
        {
            // Only an unconfirmed default or a previously visible save needs to wait.
            PendingAction = _main[0] == TitleAction.Continue ? TitleAction.Continue :
                _navigated ? null : TitleAction.NewGame;
        }

        internal void SetContinue(bool available)
        {
            PendingAction = null;
            _main.Remove(TitleAction.Continue);
            if (available)
                _main.Insert(0, TitleAction.Continue);
            if (!_navigated || !_main.Contains(_mainFocus))
                _mainFocus = available ? TitleAction.Continue : TitleAction.NewGame;
        }

        internal bool Select(TitleAction action)
        {
            // Pointing at the default choice also pins it while the save lookup is pending.
            _navigated = true;
            if (PendingAction == TitleAction.NewGame)
                PendingAction = null;
            else if (action == Selected)
                return false;
            if (Collection)
                _collectionFocus = action;
            else
                _mainFocus = action;
            return true;
        }

        internal void Move(int step)
        {
            int index = Collection ? Array.IndexOf(_collection, Selected) : _main.IndexOf(Selected);
            Select(Items[(index + step + Items.Count) % Items.Count]);
        }

        internal void Back()
        {
            if (Collection)
                Collection = false;
            else
                Intro = true;
        }

        internal TitleAction? Confirm()
        {
            if (Intro)
            {
                Intro = false;
                return null;
            }
            if (Selected == PendingAction)
                return null;
            _navigated = true;
            switch (Selected)
            {
                case TitleAction.Collection:
                    Collection = true;
                    return null;
                case TitleAction.Back:
                    Back();
                    return null;
                default:
                    return Selected;
            }
        }
    }
}

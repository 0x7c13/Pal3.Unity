// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Input;
    using Party;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SaveScreen : PartyNavigation
    {
        private const float HoldDuration = 1.2f;

        private SaveBrowser _model;
        private Action<SaveAction, int> _run;
        private Action<SaveScreen> _populate;
        private bool _refreshTabs;
        private Label _notice;
        private float _until;
        private readonly List<VisualElement> _choices = new();
        private readonly Dictionary<SaveEntry, Texture2D> _pictures = new();
        private int _focus;
        private int _width;
        private int _height;
        private Rect _safe;
        private Func<byte[], bool, Texture2D> _decode;
        private Func<int, RenderTexture> _capture;
        private RenderTexture _currentView;
        private Image _currentImage;
        private Vector2Int _captureScreen;
        private Texture2D _full;
        private SaveEntry _shown;
        private Image _previewImage;
        private RenderTexture _backdrop;
        private VisualElement _fill;
        private VisualElement _holding;
        private bool _pointerHold;
        private float _start;

        protected override MenuSection Page => MenuSection.System;

        protected override bool BlockTabs => _menu == null || _model.Page != SavePage.System;

        private bool Confirming => _model.Page is SavePage.Read or SavePage.Compare or SavePage.Import or SavePage.ReturnTitle or SavePage.Quit;

        internal int ActiveFilter => _model.Filter;

        private bool CanFilter => _model.Page == SavePage.Load && _model.HasEntries;

        protected override bool HorizontalNavigation => Confirming || ShoulderNavigation;

        protected override bool ShoulderNavigation => CanFilter || _model.Page == SavePage.Pick;

        protected override bool HasShortcut => CanFilter ||
            _model.Page == SavePage.Load && _model.Ready && _model.Expansion && _model.Title;

        internal static SaveScreen Create(Transform owner, SaveBrowser model, PartyMenu navigation, InputManager input,
            InputPromptStyle prompts, Func<bool> canUse, Func<byte[], bool, Texture2D> decode,
            RenderTexture currentView, bool temporary, Func<int, RenderTexture> capture, Action<SaveScreen> populate, Action<SaveAction, int> run) =>
            Open<SaveScreen>(owner, "Saves", input, prompts, canUse, screen =>
            {
                screen._model = model;
                screen._menu = navigation;
                screen._run = run;
                screen._populate = populate;
                screen._decode = decode;
                screen._capture = capture;
                screen.InitPage(model.Expansion);
                screen._notice = screen.Root.Q<Label>("notice");
                if (currentView != null || !model.Title && !model.ManageOnly)
                    screen.ShowCurrentView(currentView, temporary);
            });

        private void ShowCurrentView(RenderTexture existing = null, bool temporary = false)
        {
            // Returning from settings needs a fresh preview, at the same size as the party backdrop.
            if (existing == null)
                temporary = _model.Page == SavePage.System;
            _captureScreen = temporary ? default : new Vector2Int(Screen.width, Screen.height);
            _currentView = existing ?? _capture(temporary ? BackdropDownsample : 1);
            Backdrop(_model.Current);
        }

        protected override void RefreshBackdrop()
        {
            if (_currentView == null || CurrentView != null || Screen.width <= 0 || Screen.height <= 0)
                return;
            Destroy(_currentView);
            ShowCurrentView();
            // Rebinding the image leaves the active selection and hold-to-replace gesture intact.
            if (_currentImage != null)
                _currentImage.image = _currentView;
        }

        internal void Populate(IEnumerable<SaveEntry> entries, int empty, bool failed = false, bool protectedSlots = false)
        {
            _model.Populate(entries, empty, failed, protectedSlots);
            if (_model.Page is SavePage.Save or SavePage.Load)
                Layout();
        }

        internal void Notify(string message)
        {
            _notice.text = message;
            _notice.style.display = DisplayStyle.Flex;
            _until = Time.unscaledTime + 2.6f;
            UpdateHints();
        }

        private void Go(SavePage page, int focus = 0)
        {
            _notice.style.display = DisplayStyle.None;
            _until = 0;
            _model.Show(page);
            // The management list needs no world preview until the player requests an import.
            if (page == SavePage.Import && !_model.Title && _currentView == null)
                ShowCurrentView();
            _focus = focus;
            Layout();
        }

        internal void Back()
        {
            switch (_model.Page)
            {
                case SavePage.Compare:
                    Go(SavePage.Pick);
                    break;
                case SavePage.Read:
                case SavePage.Manage when !_model.ManageOnly:
                    Go(SavePage.Load);
                    break;
                case SavePage.Import:
                    Go(_model.ManageOnly || _model.HasEntries ? SavePage.Manage : SavePage.Load);
                    break;
                case SavePage.Pick:
                    Go(SavePage.Save, 1);
                    break;
                case SavePage.Load or SavePage.Save when _model.HasSystemPage:
                case SavePage.ReturnTitle:
                case SavePage.Quit:
                    var action = _model.Page switch
                    {
                        SavePage.Load => SaveAction.Load,
                        SavePage.Quit => SaveAction.Quit,
                        SavePage.ReturnTitle => SaveAction.ReturnTitle,
                        _ => SaveAction.Save
                    };
                    Go(SavePage.System);
                    FocusAction(action);
                    break;
                default:
                    _run(SaveAction.Back, 0);
                    break;
            }
        }

        private void Activate(SaveAction action)
        {
            if (action is SaveAction.Save or SaveAction.Load or SaveAction.Manage or SaveAction.Pick or
                SaveAction.Import or SaveAction.ReturnTitle or SaveAction.Quit)
                UiSound.Play(UiCue.Open);
            else if (action == SaveAction.Back)
                UiSound.Play(UiCue.Back);
            else if (action == SaveAction.ConfirmLeave)
                UiSound.Play(UiCue.Confirm);
            switch (action)
            {
                case SaveAction.Back:
                    Back();
                    break;
                case SaveAction.Load:
                    Go(SavePage.Load);
                    break;
                case SaveAction.Save:
                    Go(SavePage.Save);
                    break;
                case SaveAction.Manage:
                    Go(SavePage.Manage);
                    break;
                case SaveAction.Pick:
                    Go(SavePage.Pick);
                    break;
                case SaveAction.ShowAll:
                    Filter(0);
                    break;
                case SaveAction.Check:
                    if (_model.Selected == null || !SelectionVisible())
                    {
                        SuppressDefaultSound();
                        return;
                    }
                    if (_model.Page == SavePage.Pick)
                        Go(SavePage.Compare);
                    else if (_model.Title)
                        _run(SaveAction.Read, _model.Selected.Slot);
                    else
                        Go(SavePage.Read);
                    break;
                case SaveAction.Import when !_model.Title:
                    Go(SavePage.Import);
                    break;
                case SaveAction.ReturnTitle:
                    Go(SavePage.ReturnTitle);
                    break;
                case SaveAction.Quit:
                    Go(SavePage.Quit);
                    break;
                case SaveAction.ConfirmLeave:
                    if (_model.Page == SavePage.Import)
                    {
                        Back();
                        _run(SaveAction.Import, 0);
                    }
                    else
                        _run(_model.Page == SavePage.Quit ? SaveAction.Quit : SaveAction.ReturnTitle, 0);
                    break;
                case SaveAction.Create:
                    _run(action, _model.Empty);
                    break;
                case SaveAction.Replace:
                    // A click or release is never an overwrite.
                    SuppressDefaultSound();
                    break;
                default:
                    _run(action, _model.Selected?.Slot ?? 0);
                    break;
            }
        }

        protected override bool AcceptsPointer(VisualElement target) =>
            target.enabledInHierarchy && target.userData is SaveAction or int or MenuSection or MenuCommand.Back;

        protected override bool InterruptsTouch(VisualElement target, Vector2 position) => Confirming;

        protected override void OnPress(VisualElement target)
        {
            if (target.userData is SaveAction.Back)
                OnInputReset();
            else if (target.userData is SaveAction.Replace)
                BeginHold(target, true);
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (HandleTab(command, target?.userData))
                return;
            if (command == MenuCommand.Back || command == MenuCommand.Confirm && target?.userData is SaveAction.Back or MenuCommand.Back)
            {
                Activate(SaveAction.Back);
                return;
            }
            if (_holding != null)
            {
                SuppressDefaultSound();
                return;
            }
            bool list = _model.Page is SavePage.Load or SavePage.Pick;
            switch (command)
            {
                case MenuCommand.Point:
                    int i = _choices.IndexOf(target);
                    if (i >= 0 && i != _focus && !Confirming)
                        Focus(i);
                    break;
                case MenuCommand.Shortcut:
                    Go(SavePage.Manage);
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                    int direction = command == MenuCommand.Left ? -1 : 1;
                    if (list)
                        Filter(_model.Filter + direction);
                    else
                        MoveFocus(direction);
                    break;
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    int step = command == MenuCommand.Previous ? -1 : 1;
                    if (list)
                        Select(_model.Index + step);
                    else
                        MoveFocus(step);
                    break;
                case MenuCommand.Confirm:
                    if (target?.userData is int filter)
                    {
                        Filter(filter);
                        return;
                    }
                    if (target == null && list && _model.Selected != null)
                    {
                        Activate(SaveAction.Check);
                        return;
                    }
                    if (target == null && _choices.Count != 0)
                    {
                        target = _choices[_focus];
                        if (target.userData is SaveAction.Replace)
                        {
                            SuppressDefaultSound();
                            if (SubmitHeld)
                                BeginHold(target, false);
                            return;
                        }
                    }
                    if (target is { enabledInHierarchy: true, userData: SaveAction action })
                        Activate(action);
                    else
                        SuppressDefaultSound();
                    break;
            }
        }

        private void MoveFocus(int delta)
        {
            if (_choices.Count > 0)
                Focus((_focus + delta + _choices.Count) % _choices.Count);
        }

        internal void FocusAction(SaveAction action)
        {
            int index = _choices.FindIndex(choice => choice.userData is SaveAction id && id == action);
            if (index >= 0)
                Focus(index);
        }

        private void Focus(int index, bool animate = true)
        {
            _focus = index;
            for (int i = 0; i < _choices.Count; i++)
                Feedback.Select(_choices[i], i == index, "focused", animate);
            UpdateHints();
        }

        private void Filter(int filter)
        {
            if (filter == _model.Filter)
                return;
            _model.SelectFilter(filter, _model.Selected);
            Layout();
        }

        private void BeginHold(VisualElement button, bool pointer)
        {
            _holding = button;
            _pointerHold = pointer;
            _start = Time.unscaledTime;
            Focus(_choices.IndexOf(button));
        }

        protected override void OnInputReset()
        {
            _holding = null;
            if (_fill != null)
                SetFill(_fill, 0);
        }

        protected override void OnFrame()
        {
            // Wait until the owner has installed this screen. The top-level tabs need no disk access.
            if (_populate != null && !_model.ManageOnly && _model.Page is SavePage.Load or SavePage.Save or SavePage.Manage)
            {
                var populate = _populate;
                _populate = null;
                populate(this);
            }
            if (_safe != GameViewport.Bounds || _width != Screen.width || _height != Screen.height)
                Layout(resizing: true);
            if (_refreshTabs && !PointerPressed && !BlockTabs)
            {
                _refreshTabs = false;
                DrawPartyTabs(_body.width);
            }
            if (Interactive && _currentView != null && !_currentView.IsCreated())
                RequestBackdropRefresh(immediate: true);
            else if (Interactive && _backdrop != null && !_backdrop.IsCreated())
                Backdrop(_model.Current ?? _model.Selected);
            if (_until > 0 && Time.unscaledTime >= _until)
            {
                _notice.style.display = DisplayStyle.None;
                _until = 0;
                UpdateHints();
            }
            if (_holding == null)
                return;
            if (!Interactive || !(_pointerHold ? Pressed(_holding) : SubmitHeld))
            {
                OnInputReset();
                Focus(0);
                return;
            }
            float progress = (Time.unscaledTime - _start) / HoldDuration;
            SetFill(_fill, progress);
            if (progress >= 1)
            {
                int slot = _model.Selected.Slot;
                ResetInput();
                _run(SaveAction.Replace, slot);
            }
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompts = prompts;
            if (_page.childCount == 0)
            {
                Layout();
                return;
            }
            _refreshTabs = !BlockTabs;
            UpdateHints();
        }

        private Texture Picture(SaveEntry entry)
        {
            if (entry != null && entry == _model.Current)
                return _currentView;
            if (entry?.Picture == null)
                return null;
            if (_pictures.TryGetValue(entry, out Texture2D cached))
                return cached;
            return _pictures[entry] = _decode(entry.Picture, false);
        }

        // Only the focused card owns a full-resolution texture. A late disk read must never
        // repaint a different row, especially while comparing a replacement.
        private async Task ShowPreviewAsync(Image image, SaveEntry entry)
        {
            var token = destroyCancellationToken;
            try
            {
                byte[] bytes = await entry.ReadPreview(token);
                if (bytes == null || token.IsCancellationRequested || image != _previewImage || image.panel == null)
                    return;
                _full = _decode(bytes, true);
                if (_full != null)
                    image.image = _full;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }

        private void Backdrop(SaveEntry entry)
        {
            var texture = Picture(entry);
            var image = Root.Q<Image>("landscape");
            if (texture == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                image.image = null;
                if (_backdrop != null)
                    Destroy(_backdrop);
                _backdrop = null;
                return;
            }
            if (_backdrop == null)
            {
                _backdrop = new RenderTexture(24, 14, 0) { filterMode = FilterMode.Bilinear };
                image.scaleMode = ScaleMode.StretchToFill;
            }
            image.image = _backdrop;
            Blit(texture, _backdrop);
        }

        private static void Blit(Texture texture, RenderTexture target)
        {
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(texture, target);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private void ClearPreview()
        {
            _previewImage = null;
            if (_full != null)
                Destroy(_full);
            _full = null;
            _shown = null;
        }

        internal RenderTexture CurrentView => _currentView != null && _currentView.IsCreated() &&
            _captureScreen.x == Screen.width && _captureScreen.y == Screen.height ? _currentView : null;

        internal RenderTexture TakeBackdrop()
        {
            // Tab changes can return the party snapshot directly.
            if (_captureScreen == default)
            {
                var temporary = _currentView;
                _currentView = null;
                return temporary;
            }

            // The party menu only needs a small copy of the full save preview.
            var view = CurrentView;
            if (view == null)
                return null;
            var backdrop = new RenderTexture(Mathf.Max(1, view.width / BackdropDownsample),
                Mathf.Max(1, view.height / BackdropDownsample), 0, RenderTextureFormat.ARGB32);
            Blit(view, backdrop);
            return backdrop;
        }

        internal RenderTexture TakeCurrentView()
        {
            var view = CurrentView;
            if (view == null)
                return null;
            _currentView = null;
            return view;
        }

        protected override void ReleaseResources()
        {
            ClearPreview();
            if (_currentView != null)
                Destroy(_currentView);
            if (_backdrop != null)
                Destroy(_backdrop);
            ClearPictures();
        }

        private void ClearPictures()
        {
            foreach (Texture2D texture in _pictures.Values)
                if (texture != null)
                    Destroy(texture);
            _pictures.Clear();
        }
    }
}

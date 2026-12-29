// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using System;
    using System.Collections.Generic;
    using Constants;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TitleScreen : MenuScreen
    {
        private TitlePresenter _model;
        private Action<TitleAction> _run;
        private bool _expansion;
        private bool _traditional;
        private VisualElement _choices;
        private readonly Dictionary<TitleAction, MenuRow<TitleAction>> _rows = new();
        private Label _shortcut;
        private VisualElement _enter;
        private Label _prompt;
        private VisualElement _hints;
        private Label _version;
        private string _detail;
        private int _resolvedFocusFrame = -1;

        internal Action<string> OpenUrl { get; set; } = Application.OpenURL;

        protected override bool HasShortcut => _model.Intro || _choicesVisible;

        protected override bool AcceptsNavigation => !_model.Intro && _choicesVisible;

        internal static TitleScreen Create(Transform owner, TitlePresenter presenter, bool expansion, bool traditional,
            InputManager input, InputPromptStyle prompts, Func<bool> canUse, Action<TitleAction> run)
        {
            return Open<TitleScreen>(owner, "Title", input, prompts, canUse, screen =>
            {
                screen._model = presenter;
                screen._expansion = expansion;
                screen._traditional = traditional;
                screen._run = run;
                screen.Build();
            });
        }

        private void Build()
        {
            _choices = Root.Q("choices");
            Root.EnableInClassList("rose", _expansion);
            _shortcut = new GameLabel { pickingMode = PickingMode.Ignore };
            _shortcut.AddToClassList("key");
            _enter = Root.Q("enter");
            _prompt = _enter.Q<Label>("prompt");
            _hints = Root.Q("hints");
            _hints.Q<Label>("move-caption").text = Text("选择", "選擇");
            _hints.Q<Label>("confirm-caption").text = Text("确认", "確認");
            _version = Root.Q<Label>("version");
            InitArt();
            _model.BeginContinueLookup();
            _started = Time.unscaledTime;
            Rebuild();
        }

        internal void SetContinue(string detail)
        {
            // A submit already sampled this frame belongs to the old preview, not its replacement.
            if (_model.Selected == _model.PendingAction)
                _resolvedFocusFrame = Time.frameCount;
            _detail = detail;
            _model.SetContinue(detail != null);
            // The main list is bottom-aligned. Only its first row changes, preserving in-flight presses.
            if (_model.Collection)
                return;
            if (detail == null && _rows.Remove(TitleAction.Continue, out var old))
                old.RemoveFromHierarchy();
            else if (detail != null && !_rows.ContainsKey(TitleAction.Continue))
                InsertRow(0, TitleAction.Continue);
            Highlight();
            Layout();
        }

        private string Text(string simplified, string traditional) => _traditional ? traditional : simplified;

        private string Caption(TitleAction action) => action switch
        {
            TitleAction.Continue => Text("继续游戏", "繼續遊戲"),
            TitleAction.Load => Text("旧的回忆", "舊的回憶"),
            TitleAction.NewGame => "新的故事",
            TitleAction.Collection => "典藏",
            TitleAction.Settings => Text("游戏设置", "遊戲設定"),
            TitleAction.Quit => Text("退出游戏", "退出遊戲"),
            TitleAction.Gallery => _expansion ? Text("前尘听梦", "前塵聽夢") : Text("前尘忆梦", "前塵憶夢"),
            TitleAction.Replay => Text("把臂同游", "把臂同遊"),
            TitleAction.Artbook => Text("仙剑图目", "仙劍圖目"),
            TitleAction.Credits => Text("制作群", "製作群"),
            TitleAction.Back => "返回",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        private void Rebuild()
        {
            ResetInput();
            _choices.Clear();
            _rows.Clear();
            foreach (var action in _model.Items)
                InsertRow(_choices.childCount, action);
            Highlight();
            Layout();
        }

        private void InsertRow(int index, TitleAction action)
        {
            var palette = _expansion ? MenuPalette.Rose : MenuPalette.Blue;
            var row = new MenuRow<TitleAction>(action, Caption(action), TitleArt.DrawGlyph, palette);
            if (action == TitleAction.Settings)
                row.Add(_shortcut);
            _choices.Insert(index, row);
            _rows.Add(action, row);
        }

        private void Highlight()
        {
            string pending = Text("正在加载存档…", "正在載入存檔…");
            if (_rows.TryGetValue(TitleAction.Continue, out var resume))
                resume.SetDetail(_model.PendingAction == TitleAction.Continue ? pending : _detail);
            if (_rows.TryGetValue(TitleAction.NewGame, out var start))
                start.SetDetail(_model.PendingAction == TitleAction.NewGame ? pending : null);
            foreach (var row in _rows)
                row.Value.Highlight(!_model.Intro && row.Key == _model.Selected, Feedback);
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompt.text = prompts.Mode switch
            {
                MenuDevice.Gamepad => Text($"按 {prompts.Confirm} 进入", $"按 {prompts.Confirm} 進入"),
                MenuDevice.Touch => Text("轻触进入", "輕觸進入"),
                MenuDevice.Keyboard => Text("按回车键进入", "按 Enter 進入"),
                _ => Text("点击进入", "點擊進入")
            };
            _shortcut.text = prompts.Shortcut;
            _shortcut.style.display = prompts.Shortcut.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            prompts.Apply(_hints, Text("十字键", "十字鍵"));
        }

        protected override bool AcceptsPointer(VisualElement target)
        {
            if (_model.Intro || target == _logo.Signature)
                return true;
            return _choicesVisible && target is MenuRow<TitleAction> row &&
                (row.Id != TitleAction.Continue || _model.PendingAction != TitleAction.Continue);
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (target is MenuRow<TitleAction> row && _model.Select(row.Id))
                Highlight();
            switch (command)
            {
                case MenuCommand.Point:
                    return;
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    _model.Move(command == MenuCommand.Next ? 1 : -1);
                    Highlight();
                    break;
                case MenuCommand.Confirm:
                    if (!_model.Intro && target == _logo.Signature)
                    {
                        OpenUrl(GameConstants.BilibiliProfileUrl);
                        return;
                    }
                    if (!_model.Intro && (!_choicesVisible || target == null && _resolvedFocusFrame == Time.frameCount))
                    {
                        SuppressDefaultSound();
                        return;
                    }
                    Confirm();
                    break;
                case MenuCommand.Back:
                    if (_model.Intro)
                    {
                        SuppressDefaultSound();
                        return;
                    }
                    _model.Back();
                    if (_model.Intro)
                    {
                        _started = Time.unscaledTime;
                        _flight = -1;
                        ResetInput();
                        Layout();
                    }
                    else
                        Rebuild();
                    break;
                case MenuCommand.Shortcut:
                    Run(TitleAction.Settings);
                    break;
            }
        }

        private void Run(TitleAction action)
        {
            ResetInput();
            _run(action);
        }

        private void Confirm()
        {
            bool intro = _model.Intro;
            bool collection = _model.Collection;
            if (_model.Confirm() is { } action)
            {
                Run(action);
                return;
            }
            if (intro)
            {
                ResetInput();
                _flight = Time.unscaledTime;
            }
            if (collection != _model.Collection)
            {
                UiSound.Play(_model.Collection ? UiCue.Open : UiCue.Back);
                Rebuild();
            }
            else if (intro)
                Layout();
            else
                SuppressDefaultSound();
        }

        protected override void OnFrame()
        {
            if (Screen.width != _width || Screen.height != _height || GameViewport.Bounds != _safe)
                Layout();
            else
                Animate();
            if (Interactive && _landscape.image is RenderTexture texture && !texture.IsCreated())
                RequestBackdropRefresh(immediate: true);
        }
    }
}

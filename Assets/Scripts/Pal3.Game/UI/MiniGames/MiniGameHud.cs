// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class MiniGameHud : IDisposable
    {
        private readonly GameObject _owner;
        private readonly PanelSettings _panel;
        internal readonly VisualElement Root;
        internal readonly VisualElement Stage;
        private readonly MenuLight _feedback;
        private Rect _safe;
        private Vector2Int _size;
        private readonly Action[] _cancel = new Action[2];

        internal MiniGameHud(string name, int order, Transform parent = null)
        {
            _owner = new GameObject(name);
            _owner.transform.SetParent(parent, false);
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.themeStyleSheet = MenuScreen.Load<ThemeStyleSheet>("UI/Toolkit/MenuTheme");
            _panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            _panel.sortingOrder = order;
            var document = _owner.AddComponent<UIDocument>();
            document.panelSettings = _panel;
            document.rootVisualElement.pickingMode = PickingMode.Ignore;
            Root = MenuPage.Box(document.rootVisualElement, Rect.zero, "challenge");
#if PAL3A
            Root.AddToClassList("rose");
#endif
            Root.styleSheets.Add(MenuScreen.Load<StyleSheet>("UI/Toolkit/Challenge"));
            Root.style.unityFontDefinition = FontDefinition.FromFont(MenuScreen.Load<Font>("Fonts/LXGWWenKai-Regular"));
            _feedback = new MenuLight(Root);
            Stage = MenuPage.Box(Root, Rect.zero);
            Fit();
        }

        internal PanelSettings Panel => _panel;
        internal float Scale => _panel.scale;

        internal float Width
        {
            get; private set;
        }

        internal float Height
        {
            get; private set;
        }

        internal bool Fit()
        {
            var target = _panel.targetTexture;
            var size = target == null ? new Vector2Int(Screen.width, Screen.height) : new Vector2Int(target.width, target.height);
            Rect safe = target == null ? GameViewport.Bounds : new Rect(Vector2.zero, size);
            if (safe == _safe && _size == size)
                return false;
            Cancel();
            _safe = safe;
            _size = size;
            if (safe.width < 1 || safe.height < 1)
                safe = new Rect(0, 0, size.x, size.y);
            float scale = _panel.scale = Mathf.Max(.01f, Mathf.Min(safe.width / 800, safe.height / 600));
            Width = Mathf.Min(1350, safe.width / scale);
            Height = safe.height / scale;
            MenuScreen.Place(Root, safe.center.x / scale - Width / 2, (size.y - safe.yMax) / scale, Width, Height);
            MenuScreen.Place(Stage, (Width - 800) / 2, (Height - 600) / 2, 800, 600);
            return true;
        }

        internal void Gallery()
        {
            var backdrop = MenuPage.Add(Root, new Image(), Rect.zero);
            backdrop.style.backgroundColor = (Color)new Color32(11, 26, 43, 255);
            MenuArt.SetShushan(backdrop, MenuPalette.Blue, 62);
            backdrop.style.width = backdrop.style.height = Length.Percent(100);
            backdrop.SendToBack();
            backdrop.style.opacity = .62f;
        }

        internal void Show(bool active)
        {
            if (!active)
                Cancel();
            Root.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
        }

        internal static Label Caption(VisualElement parent, string text, Rect rect, float fontSize = 18)
        {
            var label = MenuPage.Add(parent, new GameLabel(text) { enableRichText = false }, rect);
            label.style.fontSize = fontSize;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            return label;
        }

        // Keep the native press-on-down timing. A press before the dialog is ready
        // must never turn into a confirmation when the finger lifts later.
        internal VisualElement Dialog(string title, Rect rect, out Label body, string footer,
            Func<bool> ready, Action confirm, bool anywhere = false)
        {
            var modal = MenuPage.Box(Root, Rect.zero);
            modal.style.width = modal.style.height = Length.Percent(100);
            modal.pickingMode = PickingMode.Position;
            var paper = MenuPage.Box(modal, rect, "plaque");
            paper.style.left = paper.style.top = Length.Percent(50);
            paper.style.translate = new Translate(rect.x - 400, rect.y - 300);
            Caption(paper, title, new Rect(20, 16, rect.width - 40, 42), 24).AddToClassList("gold");
            MenuPage.Box(paper, new Rect(34, 68, rect.width - 68, 1), "rule");
            body = Caption(paper, "", new Rect(34, 76, rect.width - 68, rect.height - 148), 18);
            body.style.whiteSpace = WhiteSpace.Normal;
            var button = MenuPage.Box(paper, new Rect(rect.width / 2 - 86, rect.height - 64, 172, 46), "control");
            Caption(button, footer, new Rect(0, 0, 172, 46));
            button.pickingMode = PickingMode.Position;
            BindHover(button, ready);
            (anywhere ? modal : button).RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && ready())
                {
                    UI.UiSound.Play(UI.UiCue.Confirm);
                    confirm();
                }
            });
            return modal;
        }

        private void BindHover(VisualElement button, Func<bool> ready)
        {
            button.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (MenuScreen.MouseMoved(e) && button.ClassListContains("control") && ready())
                    _feedback.Hover(button);
            });
        }

        internal VisualElement ActionButton(string name, Rect rect, Func<bool> ready, Action click,
            Action<bool> hold = null, VisualElement parent = null, UI.UiCue cue = UI.UiCue.Tap)
        {
            var button = MenuPage.Box(parent ?? Root, rect, "control");
            button.name = name;
            button.pickingMode = PickingMode.Position;
            if (name.Length != 0)
                Caption(button, name, new Rect(Vector2.zero, rect.size));
            // The rudders share one hold. A second finger can still tap a gear.
            int group = click == null ? 1 : 0;
            int pointer = -1;
            Vector2 origin = default;
            (int Device, int Touch) key = default;
            int serial = 0;
            bool Inside(Vector2 point) => button.worldBound.Contains(point) &&
                (click == null || ((point - origin) * Scale).sqrMagnitude <= 100);
            void Release()
            {
                if (pointer < 0)
                    return;
                int id = pointer;
                pointer = -1;
                _cancel[group] = null;
                button.RemoveFromClassList("pressed");
                if (button.HasPointerCapture(id))
                    button.ReleasePointer(id);
                hold?.Invoke(false);
            }
            BindHover(button, ready);
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!ready() || e.button != 0 || _cancel[group] != null)
                    return;
                pointer = e.pointerId;
                origin = e.position;
                var contact = UI.FieldTouchInteractionArea.Contact(pointer);
                key = contact.Key;
                serial = contact.Serial;
                _cancel[group] = Release;
                button.CapturePointer(pointer);
                button.AddToClassList("pressed");
                _feedback.Play(button, e.localPosition);
                if (hold != null)
                {
                    UI.UiSound.Play();
                    hold(true);
                }
            });
            button.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (pointer == e.pointerId && !Inside(e.position))
                    Release();
            });
            button.RegisterCallback<PointerUpEvent>(e =>
            {
                if (pointer != e.pointerId || e.button != 0)
                    return;
                Release();
                if (click == null || !ready() || !Inside(e.position))
                    return;
                var frame = UI.FieldTouchInteractionArea.Gesture(key);
                if ((serial == 0 || frame.Serial == serial && frame.Released) && UI.FieldTouchInteractionArea.IsTap(frame))
                {
                    // Unavailable choices may provide their own rejection feedback.
                    bool available = !button.ClassListContains("disabled");
                    click();
                    if (available)
                        UI.UiSound.Play(cue);
                }
            });
            button.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == pointer) Release(); });
            button.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == pointer) Release(); });
            return button;
        }

        internal sealed class Decision
        {
            private readonly MiniGameHud _hud;
            private readonly VisualElement _modal;
            private readonly Label _title;
            private readonly Label _text;
            private readonly VisualElement _first;
            private readonly VisualElement _second;
            private readonly Label _primary;
            private readonly Label _alternate;
            private bool _visible;

            internal Decision(MiniGameHud hud, Func<bool> ready, Action primary, Action alternate, bool large = false)
            {
                _hud = hud;
                _modal = MenuPage.Box(hud.Root, Rect.zero);
                _modal.style.width = _modal.style.height = Length.Percent(100);
                _modal.pickingMode = PickingMode.Position;
                _modal.style.backgroundColor = new Color(0, .025f, .06f, .4f);
                float height = large ? 480 : 272;
                var paper = MenuPage.Box(_modal, new Rect(0, 0, 560, height), "plaque");
                paper.style.left = paper.style.top = Length.Percent(50);
                paper.style.translate = new Translate(-280, -height / 2);
                _title = Caption(paper, "", new Rect(24, 16, 512, 44), 25);
                _title.AddToClassList("gold");
                MenuPage.Box(paper, new Rect(32, 70, 496, 1), "rule");
                _text = Caption(paper, "", new Rect(24, 80, 512, height - 174), 18);
                _text.style.whiteSpace = WhiteSpace.Normal;
                _text.enableRichText = large;
                _first = hud.ActionButton("确定", new Rect(48, height - 80, 220, 56), ready, primary, parent: paper, cue: UI.UiCue.Confirm);
                _second = hud.ActionButton("取消", new Rect(292, height - 80, 220, 56), ready, alternate, parent: paper, cue: UI.UiCue.Back);
                _primary = _first.Q<Label>();
                _alternate = _second.Q<Label>();
                _modal.style.display = DisplayStyle.None;
            }

            internal void Show(string title, string message, string primary, string alternate = null, bool second = false)
            {
                if (!_visible || _primary.text != primary || _alternate.text != (alternate ?? ""))
                    _hud.Cancel();
                _visible = true;
                _modal.style.display = DisplayStyle.Flex;
                _title.text = title;
                _text.text = message;
                _primary.text = primary;
                _alternate.text = alternate ?? "";
                _second.style.display = alternate == null ? DisplayStyle.None : DisplayStyle.Flex;
                _first.style.left = alternate == null ? 170 : 48;
                _hud._feedback.Select(_first, !second, "selected");
                _hud._feedback.Select(_second, second, "selected");
            }

            internal void Hide()
            {
                if (!_visible)
                    return;
                _hud.Cancel();
                _visible = false;
                _modal.style.display = DisplayStyle.None;
            }
        }

        internal void Cancel()
        {
            foreach (Action release in _cancel)
                release?.Invoke();
        }

        public void Dispose()
        {
            Cancel();
            Root.RemoveFromHierarchy();
            MiniGameScreen.DestroyOwned(_owner);
            MiniGameScreen.DestroyOwned(_panel);
        }
    }
}

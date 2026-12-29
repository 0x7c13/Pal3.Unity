// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using global::Pal3.ResourceBrowser;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    // Inventory and equipment share one live model between the page and its inspection dialog.
    internal abstract class ItemPage : PartyPage
    {
        private int _itemId;
        private string _itemName;
        private string _summary;
        private bool _highResolution;
        private float _exhibitAt;
        private Image _art;
        private Image _thumbnail;
        protected VisualElement _overlay;
        private ResourceModelPreview _model;
        private Image _modelImage;
        private Vector2 _orbit;
        private RenderTexture _rendered;
        private Vector2 _renderedOrbit;
        private Label _rotationHint;

        protected bool Inspecting => _modelImage != null;
        protected override bool UsesRightStick => Inspecting;
        protected override bool BlockTabs => _overlay != null;

        private string RotationHint => _model == null ? string.Empty : _prompts.JoystickHints ? T("左右旋转", "左右旋轉") :
            Pad ? T("右摇杆旋转", "右搖桿旋轉") : Direct ? T("拖动旋转", "拖動旋轉") :
            T("拖动或按 ← → 旋转", "拖動或按 ← → 旋轉");

        protected override bool AcceptsPointer(VisualElement target) =>
            target.enabledInHierarchy && target.userData != null && (!BlockTabs || _overlay.Contains(target));

        protected override void OnPrompts(MenuPrompts prompts)
        {
            base.OnPrompts(prompts);
            if (Inspecting)
                _rotationHint.text = RotationHint;
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (!Inspecting)
                base.OnCommand(command, target);
            else if (command is MenuCommand.Back or MenuCommand.Confirm)
                CloseOverlay();
            else if (command is MenuCommand.Left or MenuCommand.Right)
                _orbit.x += command == MenuCommand.Left ? -15 : 15;
        }

        protected void Paragraph(VisualElement parent, string text, Rect r, float size, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            if (string.IsNullOrEmpty(text))
                return;
            size = Mathf.Min(size, Mathf.Sqrt(r.width * r.height / (text.Length * 1.4f)) / _unit);
            var label = Text(parent, text, r, size, "muted", anchor);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.overflow = Overflow.Hidden;
        }

        protected void ShopHeading(string title, bool canGoBack)
        {
            _refreshPrompts = false;
            _header.Clear();
            float w = _bounds.width;
            float u = U;
            if (canGoBack)
                BackButton(Rect.zero, 64 * u, 37 * u, MenuCommand.Back, _header);
            float x = canGoBack ? 79 * u : 0;
            float balance = 238 * u;
            float available = w - x - balance - 20 * u;
            Text(_header, title, new Rect(x, 0, available, 74 * u),
                Mathf.Min(1.6f, available / ((title.Length + .5f) * _unit)));
            Text(_header, $"{_menu.Money:N0} 文", new Rect(w - balance, 0, balance, 74 * u), 1.32f, "gold", TextAnchor.MiddleRight);
            Box(_header, new Rect(0, 74 * u, w, 1), "line");
            BeginFooter();
        }

        protected void StockHighlight(VisualElement row, float width, float height, float u, bool selected, bool animate = true)
        {
            row.AddToClassList("stock-row");
            var mark = Box(row, new Rect(0, 0, width, height), "stock-mark");
            mark.generateVisualContent += c => MenuArt.Gradient(c, c.visualElement.contentRect, new Color32(254, 213, 133, 60), Color.clear);
            Box(mark, new Rect(0, 0, 3 * u, height), "underline");
            Feedback.Select(row, selected, animate: animate);
        }

        protected void ShopPager(VisualElement list, Vector2 center, float u, int start, int count, int size, object previous, object next)
        {
            float y = center.y - 25 * u;
            Button(list, new Rect(center.x - 155 * u, y, 78 * u, 50 * u), "‹", previous, false, start > 0);
            Button(list, new Rect(center.x + 77 * u, y, 78 * u, 50 * u), "›", next, false, start + size < count);
            Text(list, $"{start / size + 1} / {(count + size - 1) / size}",
                new Rect(center.x - 77 * u, y, 154 * u, 50 * u), u / U, "muted", TextAnchor.MiddleCenter);
        }

        protected Label Button(VisualElement parent, Rect r, string label, object action, bool primary = false, bool enabled = true)
        {
            var button = HitBox(parent, r, action);
            button.AddToClassList("decision");
            button.EnableInClassList("chosen", primary && enabled);
            SetButtonEnabled(button, enabled);
            return Text(button, label, new Rect(0, 0, r.width, r.height), Mathf.Min(1.19f, r.width / ((label.Length + .5f) * _unit)),
                null, TextAnchor.MiddleCenter);
        }

        protected static void SetButtonEnabled(VisualElement button, bool enabled)
        {
            button.SetEnabled(enabled);
            button.style.opacity = enabled ? 1 : .45f;
        }

        protected void ClearExhibit()
        {
            ReleaseModel();
            _itemId = 0;
            _exhibitAt = 0;
            _art = _thumbnail = null;
        }

        protected void ShowItem(VisualElement parent, Rect rect, int id, string name, Image thumbnail,
            bool highResolution, string summary = null)
        {
            if (_itemId != id)
                ReleaseModel();
            _itemId = id;
            _itemName = name;
            _summary = summary;
            _highResolution = highResolution;
            _thumbnail = thumbnail;
            _art = Add(parent, new Image { image = highResolution && _rendered != null ? _rendered : thumbnail.image, scaleMode = ScaleMode.ScaleToFit }, rect, "exhibit-model");
            _art.style.rotate = thumbnail.style.rotate;
            // Wait for selection to settle, even if the page temporarily loses focus.
            _exhibitAt = highResolution && _model == null && !Inspecting ? Time.unscaledTime + PreviewDelayMs / 1000f : 0;
            if (Inspecting)
                DrawInspection();
        }

        private void OpenModel()
        {
            _exhibitAt = 0;
            if (_model != null || _thumbnail.ClassListContains("missing-model"))
                return;
            try
            {
                _model = _menu.Inspect(_itemId);
                if (_model != null)
                    _orbit = _model.Orbit;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Unable to inspect {_itemId}: {error.Message}");
            }
        }

        protected void Inspect()
        {
            if (_itemId == 0)
                return;
            OpenModel();
            DrawInspection();
        }

        protected VisualElement OpenPopup(float w, float h, string name)
        {
            ResetInput();
            _page.AddToClassList("obscured");
            _overlay?.RemoveFromHierarchy();
            _overlay = Box(Root, new Rect(0, 0, Screen.width, Screen.height), "shade");
            _overlay.pickingMode = PickingMode.Position;
            var panel = Box(_overlay, new Rect(_bounds.center.x - w / 2, _bounds.center.y - h / 2, w, h), "popup");
            panel.generateVisualContent += DrawCorners;
            float width = w - 64 * U;
            Text(panel, name, new Rect(32 * U, 26 * U, width, 54 * U),
                Mathf.Min(1.55f, width / ((name.Length + .5f) * _unit)), "gold", TextAnchor.MiddleCenter);
            return panel;
        }

        private void DrawInspection()
        {
            float u = U;
            float w = 610 * u;
            float h = 690 * u;
            var panel = OpenPopup(w, h, _itemName);
            bool details = !string.IsNullOrEmpty(_summary);
            float height = (details ? 360 : 446) * u;
            var stage = Box(panel, new Rect(0, 90 * u, w, height));
            Seal(stage, w, height);
            float size = height - 18 * u;
            _modelImage = Add(stage, new Image { image = _rendered }, new Rect((w - size) / 2, 9 * u, size, size));
            if (_model == null)
                ShowThumbnail(_modelImage);
            if (details)
            {
                var text = Text(panel, _summary, new Rect(32 * u, 451 * u, w - 64 * u, 80 * u),
                    1.1f, "gold", TextAnchor.MiddleCenter);
                text.style.whiteSpace = WhiteSpace.Normal;
            }
            _rotationHint = Text(panel, RotationHint, new Rect(0, h - 158 * u, w, 52 * u),
                1.06f, "muted", TextAnchor.MiddleCenter);
            DialogButton(panel, w / 2, h, "返回", MenuCommand.Back, true);
            Enter(panel, 0);
        }

        internal static void Seal(VisualElement parent, float w, float h)
        {
            Add(parent, new Image { image = Load<Texture2D>("UI/Party/Seal"), tintColor = Gold, scaleMode = ScaleMode.ScaleToFit },
                new Rect(-w * .06f, 0, w * 1.12f, h));
        }

        private void UpdateModel()
        {
            var image = _modelImage ?? _art;
            if (Inspecting && Gamepad.current is { enabled: true } pad)
            {
                Vector2 stick = pad.rightStick.ReadValue();
                if (stick.sqrMagnitude > .04f)
                {
                    ChangeDevice(pad);
                    RotateModel(new Vector2(stick.x, -stick.y) * (140 * Time.unscaledDeltaTime));
                }
            }
            int size = Mathf.Clamp(Mathf.CeilToInt(428 * U), 256, 1024);
            if (_rendered != null && _rendered.IsCreated() && _renderedOrbit == _orbit &&
                (ResizePending || _rendered.width == size))
                return;
            try
            {
                _model.SetOrbit(_orbit.x, _orbit.y);
                var result = _model.RenderIsolated(size, size, Color.clear);
                if (result != null)
                {
                    _rendered = result;
                    image.image = result;
                    if (_highResolution)
                        _art.image = result;
                    _renderedOrbit = _orbit;
                    return;
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Unable to render {_itemId}: {error.Message}");
            }

            // Keep the details open and use the cached icon until the next inspection.
            ReleaseModel();
            if (_rotationHint != null)
                _rotationHint.text = string.Empty;
        }

        private void ShowThumbnail(Image image)
        {
            // The icon's decorative tilt must not rotate the interactive camera axes.
            if (image.image != _thumbnail.image)
            {
                image.image = _thumbnail.image;
                image.style.rotate = _thumbnail.style.rotate;
            }
            if (_thumbnail.ClassListContains("missing-model") && !image.ClassListContains("missing-model"))
                ItemPlaceholder(image);
        }

        protected void CloseOverlay()
        {
            ResetInput();
            _overlay.RemoveFromHierarchy();
            _overlay = null;
            _page.RemoveFromClassList("obscured");
            _modelImage = null;
            _rotationHint = null;
            if (!_highResolution)
                ReleaseModel();
            Navigation();
        }

        private void ReleaseModel()
        {
            _model?.Dispose();
            _model = null;
            _rendered = null;
        }

        protected override void ReleaseResources()
        {
            ReleaseModel();
            base.ReleaseResources();
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (!Interactive)
                return;
            if (_exhibitAt > 0 && Time.unscaledTime >= _exhibitAt && !BlockTabs)
                OpenModel();
            if (_model != null)
                UpdateModel();
            if (_model == null && _art != null)
            {
                ShowThumbnail(_art);
                if (_modelImage != null)
                    ShowThumbnail(_modelImage);
            }
        }

        protected override bool DragPreview(Vector2 delta)
        {
            if (!Inspecting)
                return false;
            RotateModel(delta * (280 / _bounds.width));
            return true;
        }

        private void RotateModel(Vector2 turn)
        {
            _orbit.x += turn.x;
            _orbit.y = Mathf.Clamp(_orbit.y + turn.y, -66, 79);
        }
    }
}

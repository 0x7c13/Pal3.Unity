// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System.Collections.Generic;
    using NativeMenus;
    using State;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal abstract class PartyPage : MenuPage
    {
        protected static Color Gold => new Color32(255, 224, 161, 255);

        protected static readonly Color[] Vitals = { new Color32(255, 151, 134, 255), new Color32(245, 204, 120, 255), new Color32(130, 215, 244, 255) };
        protected static readonly Color[] Elements = { new Color32(149, 216, 255, 255), Vitals[0], new Color32(210, 177, 255, 255), new Color32(148, 230, 204, 255), Gold };
        protected static readonly float[] WheelRims = { 1f, .95f, .72f };
        protected static readonly int[] ElementOrder = { 7, 8, 10, 9, 11 };

        protected static readonly Color Mint = new Color32(148, 255, 215, 255);

        protected string VitalNames => T("精气神", "精氣神");

        protected PartyMenu _menu;
        protected MenuPrompts _prompts;
        protected Rect _safe;
        protected Rect _bounds;
        protected VisualElement _header;
        protected VisualElement _footer;
        protected bool _refreshPrompts;
        protected bool _portrait;

        // A single trigger can confirm, but shortcuts that need a second button use the keyboard.
        protected bool Pad => _prompts.Mode == MenuDevice.Gamepad && (!_prompts.JoystickHints || _prompts.JoystickChords);
        protected bool Direct => _prompts.Mode is MenuDevice.Touch or MenuDevice.Pointer;
        protected Color Accent => MenuArt.Accent(_menu.Rose ? MenuPalette.Rose : MenuPalette.Blue);

        protected string T(string simplified, string traditional) => _menu.Traditional ? traditional : simplified;

        protected float U => _unit / 20;

        protected abstract NativeMenuPage Page
        {
            get;
        }

        protected abstract bool BlockTabs
        {
            get;
        }

        protected override bool TabNavigation => !BlockTabs;
        protected override bool HorizontalNavigation => true;

        protected void Initialize(PartyMenu menu)
        {
            _menu = menu;
            InitPage(menu.Rose);
        }

        private RenderTexture _softBackdrop;

        internal RenderTexture TakeBackdrop()
        {
            var scene = _menu.Backdrop;
            _menu.Backdrop = null;
            return scene;
        }

        protected override void RefreshBackdrop()
        {
            var scene = _menu.Backdrop;
            // Allow one texel of rounding in the downsampled view when comparing aspect ratios.
            if (scene == null || !scene.IsCreated() ||
                Mathf.Abs(scene.width * Screen.height - scene.height * Screen.width) > Mathf.Max(Screen.width, Screen.height))
            {
                Destroy(scene);
                _menu.Backdrop = SaveScreenshot.CurrentView(Pal3.WorldCamera, BackdropDownsample);
            }
            // Keep the unfiltered snapshot for task photos, shops and the save browser.
            // Blur only the static background, without full-screen UI Toolkit filter targets.
            var backdrop = Root.Q<Image>("landscape");
            backdrop.scaleMode = ScaleMode.ScaleAndCrop;
            Destroy(_softBackdrop);
            _softBackdrop = null;
            scene = _menu.Backdrop;
            if (scene == null)
            {
                backdrop.image = null;
                return;
            }

            var previous = RenderTexture.active;
            var half = RenderTexture.GetTemporary(Mathf.Max(1, scene.width / 2), Mathf.Max(1, scene.height / 2), 0, RenderTextureFormat.ARGB32);
            try
            {
                half.filterMode = FilterMode.Bilinear;
                Graphics.Blit(scene, half);
                _softBackdrop = new RenderTexture(Mathf.Max(1, scene.width / 3), Mathf.Max(1, scene.height / 3), 0, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                Graphics.Blit(half, _softBackdrop);
                backdrop.image = _softBackdrop;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(half);
            }
        }

        protected override void ReleaseResources()
        {
            Destroy(_softBackdrop);
            Destroy(_menu?.Backdrop);
        }

        private readonly List<(int Id, Image Icon, double RetryAt)> _thumbnails = new();

        protected void ClearThumbnails()
        {
            _thumbnails.Clear();
            _menu.ClearThumbnails();
        }

        protected void RemoveThumbnails(VisualElement container) =>
            _thumbnails.RemoveAll(entry => container.Contains(entry.Icon));

        protected Image ItemIcon(VisualElement parent, int id, Rect bounds, string style = null) =>
            ModelIcon(parent, id, bounds, style);

        protected virtual (Texture Image, double RetryAt) Thumbnail(int id) => _menu.Thumbnail(id);

        protected Image ModelIcon(VisualElement parent, int id, Rect bounds, string style = null)
        {
            var icon = Add(parent, new Image { scaleMode = ScaleMode.ScaleToFit }, bounds, style);
            _thumbnails.Add((id, icon, 0));
            return icon;
        }

        // The small seal occupies more of a list cell. Larger previews already have an outer ring.
        protected void ItemPlaceholder(Image host, bool thumbnail = false)
        {
            host.AddToClassList("missing-model");
            host.style.rotate = StyleKeyword.Null;
            float size = host.style.width.value.value;
            float side = size * (thumbnail ? .64f : .51f);
            float inset = (size - side) * .5f;
            var frame = Box(host, new Rect(inset, inset, side, side), "item-placeholder");
            float height = side * 1.24f;
            var art = Landscape(frame, new Rect(side * .5f - height, (side - height) / 2, 2 * height, height));
            art.style.rotate = new Rotate(new Angle(-45));
            art.style.opacity = thumbnail ? .22f : .35f;

            var mark = Box(host, new Rect(inset, inset, side, side), "question-mark");
            mark.generateVisualContent += DrawQuestionMark;
            Diamond(mark, side * .5f, side * .875f, side * .16f, Gold);
        }

        // A tapered hook and the same diamond used by the menu focus markers.
        private static void DrawQuestionMark(MeshGenerationContext context)
        {
            float unit = context.visualElement.contentRect.width / 100;
            Vector2 Point(float x, float y) => new Vector2(x * unit, y * unit);
            var pen = context.painter2D;
            pen.fillColor = Gold;
            pen.BeginPath();
            pen.MoveTo(Point(21, 26));
            pen.BezierCurveTo(Point(24, -5), Point(79, -6), Point(79, 25));
            pen.BezierCurveTo(Point(79, 47), Point(54, 46), Point(54, 65));
            pen.LineTo(Point(45, 65));
            pen.BezierCurveTo(Point(41, 44), Point(63, 40), Point(63, 25));
            pen.BezierCurveTo(Point(63, 7), Point(36, 10), Point(36, 27));
            pen.BezierCurveTo(Point(36, 37), Point(20, 37), Point(21, 26));
            pen.ClosePath();
            pen.Fill();
        }

        protected override void OnResume()
        {
            if (_thumbnails.Count == 0)
                return;
            _menu.ResumeThumbnails();
            for (int i = 0; i < _thumbnails.Count; i++)
            {
                var entry = _thumbnails[i];
                if (double.IsPositiveInfinity(entry.RetryAt))
                    _thumbnails[i] = (entry.Id, entry.Icon, 0);
            }
        }

        // Both the inventory and quick recovery use the cache's retry clock and the same cold-frame budget.
        private void LoadThumbnails()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + .002;
            for (int i = 0; i < _thumbnails.Count; i++)
            {
                var (id, icon, retryAt) = _thumbnails[i];
                if (icon.image != null && (icon.image is not RenderTexture target || target.IsCreated()))
                    continue;
                if (Time.unscaledTimeAsDouble < retryAt)
                    continue;
                var result = Thumbnail(id);
                icon.image = result.Image;
                if (result.Image == null && result.RetryAt == 0)
                {
                    if (icon.childCount == 0)
                        ItemPlaceholder(icon, thumbnail: true);
                    _thumbnails.RemoveAt(i--);
                }
                else
                    _thumbnails[i] = (id, icon, result.RetryAt);
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    break;
            }
        }

        private Label _notice;
        private float _until;
        private Vector2 _origin;
        private int _gesture = -1;

        // Temporarily replace the wallet and play time without covering the item or its targets.
        protected Rect FooterNoticeBounds =>
            new(_bounds.x, _bounds.yMax - 68 * U, Mathf.Min(476 * U, _bounds.width * .38f), 62 * U);

        protected virtual Rect NoticeBounds => new(_bounds.center.x - 238 * U, _bounds.yMax - 158 * U, 476 * U, 62 * U);

        protected void Notify(string message, bool persistent = false)
        {
            if (_notice?.parent == null)
                _notice = Text(_page, "", NoticeBounds, 1.1f, "bag-notice", TextAnchor.MiddleCenter);
            if (NoticeBounds.yMax > _footer.style.top.value.value)
            {
                _footer.AddToClassList("showing-notice");
                FitFooterNotice();
            }
            _notice.text = message;
            _notice.BringToFront();
            _notice.style.opacity = 1;
            _until = persistent ? float.PositiveInfinity : Time.unscaledTime + 1.3f;
        }

        private void FitFooterNotice()
        {
            _notice.style.whiteSpace = WhiteSpace.Normal;
            _notice.style.maxWidth = Mathf.Max(0, _end - 8 * U);
        }

        protected void DismissNotice()
        {
            if (_until <= 0)
                return;
            _footer.RemoveFromClassList("showing-notice");
            _notice.style.opacity = 0;
            _until = 0;
        }

        protected virtual bool CanBrowseList => !BlockTabs;

        protected virtual bool ThumbnailsVisible => true;

        protected bool ReadWheel(WheelEvent e, VisualElement region, float interval = .2f) =>
            CanBrowseList && region.worldBound.Contains(e.mousePosition) && TakeWheelStep(e, interval);

        protected void EnableListInput(EventCallback<WheelEvent> scroll)
        {
            Root.RegisterCallback(scroll);
            Root.RegisterCallback<PointerDownEvent>(BeginGesture, TrickleDown.TrickleDown);
            Root.RegisterCallback<PointerMoveEvent>(MoveGesture, TrickleDown.TrickleDown);
            Root.RegisterCallback<PointerUpEvent>(e => EndGesture(e.pointerId), TrickleDown.TrickleDown);
            Root.RegisterCallback<PointerCancelEvent>(e => EndGesture(e.pointerId), TrickleDown.TrickleDown);
            Root.RegisterCallback<PointerLeaveEvent>(e => EndGesture(e.pointerId));
        }

        // Shoulders always move between pages. Triggers step through the row within the page.
        protected sealed override bool ReadPageShortcut()
        {
            if (BlockTabs)
                return false;
            if (Keyboard.current is { enabled: true } keys && (keys.aKey.wasPressedThisFrame || keys.dKey.wasPressedThisFrame))
                return SectionShortcut(keys, keys.aKey.wasPressedThisFrame);
            if (Gamepad.current is { enabled: true } pad && (pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame))
                return SectionShortcut(pad, pad.leftTrigger.wasPressedThisFrame);
            return ReadPartyShortcut();
        }

        private bool SectionShortcut(InputDevice device, bool previous)
        {
            ResetInput();
            ChangeDevice(device);
            StepSection(previous ? -1 : 1);
            return true;
        }

        protected abstract void StepSection(int step);

        protected virtual bool ReadPartyShortcut() => false;

        protected virtual object StickAction(bool up) => null;

        protected bool ShortcutAction(InputDevice source, object hit)
        {
            ResetInput();
            ChangeDevice(source);
            HandleCommand(MenuCommand.Confirm, hit);
            return true;
        }

        protected virtual bool DragPreview(Vector2 delta) => false;

        // Grids page on either axis. Consume the gesture once, even on a long swipe.
        protected int ConsumePageSwipe(Vector2 delta)
        {
            ResetInput();
            float movement = Mathf.Abs(delta.y) > Mathf.Abs(delta.x) ? delta.y : delta.x;
            return movement < 0 ? 1 : -1;
        }

        protected virtual void Swipe(Vector2 start, Vector2 delta)
        {
        }

        private void BeginGesture(PointerDownEvent e)
        {
            if (!Ready || !e.isPrimary || e.button != 0)
                return;
            _origin = e.position;
            _gesture = e.pointerId;
        }

        private void EndGesture(int id)
        {
            if (_gesture == id)
                _gesture = -1;
        }

        private void MoveGesture(PointerMoveEvent e)
        {
            if (_gesture != e.pointerId || (e.pressedButtons & 1) == 0 || !PointerReady)
                return;
            Vector2 delta = (Vector2)e.position - _origin;
            if (DragPreview(delta))
            {
                _origin = e.position;
            }
            else if (CanBrowseList && Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) > Mathf.Max(32, 60 * U))
                Swipe(_origin, delta);
        }

        protected override void OnInputReset() => _gesture = -1;

        protected float SectionKeys(VisualElement parent, float width, float y, float u)
        {
            if (Direct || BlockTabs || Pad && _prompts.LeftTrigger.Length == 0)
                return 0;
            Key(parent, Pad ? _prompts.LeftTrigger : "A", 23 * u, y, u);
            Key(parent, Pad ? _prompts.RightTrigger : "D", width - 23 * u, y, u);
            return 60 * u;
        }

        protected void DrawActor(VisualElement profile, float w, float h, bool directional = false)
        {
            profile.Clear();
            var actor = _menu.Members[_menu.Selected];
            float u = Mathf.Min(U, w / 386);
            profile.style.overflow = Overflow.Hidden;
            float hair = MenuArt.Hairline(_menu.Rose, actor.Artwork) / 256f;
            float size = Mathf.Min(w * .40f, h * .96f / (2 - hair));
            Add(profile, new Image { image = actor.Portrait }, new Rect(w * .20f - size / 2, h - size * 2, size, size * 2));
            float x = w * .42f;
            float space = w - x;
            float name = actor.Name.Length * 39 * u;
            float start = x + (space - name - 94 * u) / 2;
            Text(profile, actor.Name, new Rect(start, h * .14f, name + 6 * u, h * .40f), 1.75f * u / U);
            Text(profile, "Lv. " + actor.Level, new Rect(start + name + 13 * u, h * .19f, 86 * u, h * .4f),
                1.05f * u / U, "muted").style.color = Accent;

            int count = _menu.Members.Length;
            bool keys = count > 1 && !Direct && !BlockTabs && (directional || !Pad || _prompts.LeftTrigger.Length > 0);
            float margin = keys ? 45 * u : 0;
            float step = Mathf.Min(53 * u, (space - 2 * margin) / count);
            float cy = h * .72f;
            float diameter = Mathf.Min(step * .9f, h * .34f);
            if (keys)
            {
                Key(profile, directional ? "←" : Pad ? _prompts.LeftTrigger : "A", x + 22 * u, cy, .8f * u);
                Key(profile, directional ? "→" : Pad ? _prompts.RightTrigger : "D", w - 22 * u, cy, .8f * u);
            }
            for (int i = 0; i < count; i++)
            {
                float cx = x + space / 2 + (i - (count - 1) / 2f) * step;
                var member = _menu.Members[i];
                var hit = HitBox(profile, new Rect(cx - step / 2, cy - .22f * h, step, .44f * h), member);
                var circle = Box(hit, new Rect((step - diameter) / 2, .22f * h - diameter / 2, diameter, diameter), "member");
                circle.EnableInClassList("current", i == _menu.Selected);
                Face(circle, member, new Rect(0, 0, diameter, diameter));
            }
        }

        protected static void Track(VisualElement parent, Rect rect, Color color, float fraction)
        {
            float width = rect.width * Mathf.Clamp01(fraction);
            var track = Box(parent, rect, "track");
            if (width <= 0)
                return;
            Box(track, new Rect(0, 0, width, rect.height)).generateVisualContent +=
                    c => MenuArt.Gradient(c, c.visualElement.contentRect, new Color(color.r, color.g, color.b, .68f), color);
            Diamond(track, width, rect.height / 2, Mathf.Max(3, rect.height * 1.2f), color);
        }

        protected override void OnFrame()
        {
            if (_until > 0 && Time.unscaledTime >= _until)
                DismissNotice();
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
                Layout();
            else if (_refreshPrompts && !PointerPressed)
                Navigation();
            if (Interactive && _menu.Backdrop != null && (!_menu.Backdrop.IsCreated() || _softBackdrop != null && !_softBackdrop.IsCreated()))
                RequestBackdropRefresh(immediate: true);
            if (_thumbnails.Count > 0 && ThumbnailsVisible && Interactive)
                LoadThumbnails();
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompts = prompts;
            if (_header == null)
                Layout();
            else
                _refreshPrompts = true;
        }

        private void Layout()
        {
            ResetInput();
            bool entering = _header == null;
            _page.Clear();
            RequestBackdropRefresh(immediate: entering);
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _portrait = _safe.width < _safe.height * 1.08f;
            float w = _safe.width;
            float h = _safe.height;
            _unit = 20 * Mathf.Min(w / (_portrait ? 760 : 1266), h / (_portrait ? 1400 : 900));
            DragThreshold = Mathf.Max(10, _unit * .8f);
            float width = Mathf.Min(w * (w < 1.55f * h ? .94f : .896f), 1500 * U);
            _bounds = new Rect(_safe.center.x - width / 2, _safe.y + h * .036f, width, h * .936f);
            float bar = 74 * U;
            _header = Box(_page, new Rect(_bounds.x, _bounds.y, width, bar), "bar");
            _fieldInfo = null;
            _footer = Box(_page, new Rect(_bounds.x, _bounds.yMax - bar - 8 * U, width, bar + 16 * U));

            BuildContent(entering);
            Navigation();
        }

        protected abstract void BuildContent(bool entering);

        protected abstract void DrawActions();

        protected abstract void Back();

        protected abstract void HandleCommand(MenuCommand command, object hit);

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command == MenuCommand.Point)
                return;
            object hit = target?.userData;
            if (command == MenuCommand.Back && UsingJoystick && TabNavigation && !BlockTabs && Mathf.Abs(JoystickAxis.x) > .65f)
                _menu.StepTab(Page, JoystickAxis.x < 0 ? -1 : 1);
            else if (command == MenuCommand.Back && UsingJoystick && !BlockTabs &&
                Mathf.Abs(JoystickAxis.y) > .65f && StickAction(JoystickAxis.y > 0) is { } action)
            {
                ResetNavigation();
                HandleCommand(MenuCommand.Confirm, action);
            }
            else if (command == MenuCommand.Back || command == MenuCommand.Confirm && hit is MenuCommand.Back)
                Back();
            else if (command == MenuCommand.Confirm && hit is NativeMenuPage page)
            {
                if (!BlockTabs && page != Page)
                    _menu.Navigate(page);
            }
            else if (command is MenuCommand.NextTab or MenuCommand.PreviousTab)
            {
                if (!BlockTabs)
                    _menu.StepTab(Page, command == MenuCommand.NextTab ? 1 : -1);
            }
            else
                HandleCommand(command, hit);
        }

        protected void Face(VisualElement parent, PartyMember member, Rect r, bool cropTop = true)
        {
            var face = Box(parent, r);
            face.style.overflow = Overflow.Hidden;
            float width = Mathf.Min(r.width, r.height * 1.2f);
            float hair = MenuArt.Hairline(_menu.Rose, member.Artwork) / 256f;
            float y = (cropTop ? -.05f : .02f) * r.height - hair * width;
            Add(face, new Image { image = member.Portrait }, new Rect((r.width - width) / 2, y, width, width * 2));
        }

        protected static void Corners(VisualElement card, float w, float h, float size)
        {
            var cornerArt = Load<Texture2D>("UI/Party/Corner");
            for (int i = 0; i < 4; i++)
            {
                bool right = i % 2 == 1;
                bool bottom = i > 1;
                var corner = Add(card, new Image { image = cornerArt, tintColor = Gold },
                    new Rect(right ? w - size : 0, bottom ? h - size : 0, size, size), "corner");
                corner.style.scale = new Scale(new Vector2(right ? -1 : 1, bottom ? -1 : 1));
            }
        }

        protected static IVisualElementScheduledItem Enter(VisualElement element, int delay)
        {
            element.AddToClassList("arriving");
            return element.schedule.Execute(() => element.RemoveFromClassList("arriving")).StartingIn(25 + delay);
        }

        private float _end;

        protected virtual void Navigation()
        {
            _refreshPrompts = false;
            _header.Clear();
            float w = _bounds.width;
            float u = Mathf.Min(U, w / 1180);
            float h = 74 * U;
            Box(_header, new Rect(0, h, w, 1), "line");
            float margin = 76 * u;
            if (Direct && !BlockTabs)
                BackButton(Rect.zero, 64 * u, h / 2, MenuCommand.Back, _header);
            if (!Direct && !BlockTabs && (!Pad || _prompts.LeftShoulder.Length > 0))
            {
                Key(_header, Pad ? _prompts.LeftShoulder : "Q", 32 * u, h / 2, u);
                Key(_header, Pad ? _prompts.RightShoulder : "E", w - 32 * u, h / 2, u);
            }
            Color inactive = _menu.Rose ? new Color32(242, 213, 226, 255) : new Color32(206, 229, 244, 255);
            float step = (w - margin * (Direct ? 1 : 2)) / _menu.Tabs.Count;
            for (int i = 0; i < _menu.Tabs.Count; i++)
            {
                var tab = _menu.Tabs[i];
                var hit = TabButton(_header, new Rect(margin + i * step, 0, step, h), tab.Page, tab.Page == Page);
                hit.SetEnabled(tab.Enabled && !BlockTabs);
                var color = tab.Page == Page ? Gold : Accent;
                string label = tab.Label;
                float x = (step - (36 + 26 * label.Length) * u) / 2;
                Icon(hit, tab.Page.ToString(), x, h / 2, 26 * u, color);
                Text(hit, label, new Rect(x + 36 * u, 0, step - x - 36 * u, h), 1.28f * u / U).style.color = tab.Page == Page ? Gold : inactive;
                if (tab.Page == Page)
                {
                    Box(hit, new Rect(step * .1f, h - 2 * u, step * .8f, 3 * u), "underline");
                    Diamond(hit, step / 2, h, 11 * u, Gold);
                }
            }

            Footer();
        }

        private VisualElement _fieldInfo;
        private (float Width, int Money, string Time, string Status) _fieldData;

        protected void Footer()
        {
            BeginFooter();
            if (_footer.ClassListContains("showing-notice"))
                FitFooterNotice();
            var data = (_end, _menu.Money, _menu.PlayTime, _menu.FieldStatus);
            if (_fieldInfo != null && _fieldData == data)
            {
                _footer.Add(_fieldInfo);
                return;
            }
            _fieldData = data;
            _fieldInfo = Box(_footer, new Rect(0, 0, _end, 90 * U), "field-info");
            DrawFieldInfo(_end, 90 * U, Mathf.Min(U, _bounds.width / 1180));
        }

        protected void PageHeading(string title)
        {
            _refreshPrompts = false;
            _header.Clear();
            BackButton(Rect.zero, 64 * U, 37 * U, MenuCommand.Back, _header);
            Text(_header, title, new Rect(78 * U, 0, 220 * U, 74 * U), 1.7f);
            BeginFooter();
        }

        protected void DialogPair(VisualElement panel, float w, float h, string accept, object confirm, bool selected,
            object back, string cancel = "取消")
        {
            float width = (w - 108 * U) / 2;
            float offset = 40 * U + width / 2;
            DialogButton(panel, offset, h, accept, confirm, selected, width);
            DialogButton(panel, w - offset, h, cancel, back, !selected, width);
        }

        protected void DialogButton(VisualElement panel, float x, float h, string label, object action, bool selected, float width = 0)
        {
            float u = U;
            if (width == 0)
                width = 216 * u;
            var hit = HitBox(panel, new Rect(x - width / 2, h - 92 * u, width, 60 * u), action);
            hit.AddToClassList("decision");
            Feedback.Select(hit, selected);
            Text(hit, label, new Rect(0, 0, width, 60 * u), Mathf.Min(1.12f, width / ((label.Length + 1) * _unit)), null, TextAnchor.MiddleCenter);
        }

        // Carry fractional frames across refreshes, but never catch up after a pause.
        protected static float NextPreviewFrame(float now, float deadline, float interval) =>
            now < deadline || now - deadline >= interval ? now + interval : deadline + interval;

        protected static Image StageArt(VisualElement parent, string name, float x, float y, float side, Color tint) =>
            Add(parent, new Image { image = Load<Texture2D>("UI/Party/Catalogue" + name), tintColor = tint, scaleMode = ScaleMode.StretchToFill },
                new Rect(x - side / 2, y - side / 2, side, side));

        protected void BeginFooter()
        {
            _footer.Clear();
            _end = _bounds.width;
            Box(_footer, new Rect(0, 0, _end, 1), "line");
            DrawActions();
            if (_prompts.JoystickChords && TabNavigation && !BlockTabs)
                Hint("← → + 返回", T("切页", "切頁"), null);
        }

        protected void BackHint(bool cancel)
        {
            if (cancel || !Direct)
                Hint(_prompts.Back, cancel ? "取消" : "返回", MenuCommand.Back);
        }

        protected void Hint(string key, string label, object action, bool primary = false)
        {
            float u = Mathf.Min(U, _bounds.width / 1180);
            float h = 90 * U;
            float width = (label.Length * 22 + (Direct ? 68 : KeyWidth(key) + 35)) * u;
            _end -= width;
            float frameHeight = 58 * U;
            float height = Mathf.Min(h, Mathf.Max(44, frameHeight));
            var rect = new Rect(_end, (h - height) / 2, width, height);
            var hit = action != null ? HitBox(_footer, rect, action) : Box(_footer, rect);
            if (Direct && primary)
            {
                hit.AddToClassList("primary");
                Box(hit, new Rect(0, (height - frameHeight) / 2, width, frameHeight), "button-frame");
            }
            float left = Direct || string.IsNullOrEmpty(key) ? 0 : (KeyWidth(key) + 14) * u;
            if (!Direct && !string.IsNullOrEmpty(key))
                Key(hit, key, left / 2, height / 2, u);
            Text(hit, label, new Rect(left, 0, width - left, height), (Direct ? 1.22f : 1.05f) * u / U,
                primary ? "gold" : "muted", TextAnchor.MiddleCenter);
        }

        private void DrawFieldInfo(float width, float height, float u)
        {
            string money = _menu.Money.ToString("N0");
            float divider = Mathf.Max(197, 82 + money.Length * 13) * u;
            float statusX = divider + 213 * u;
            bool stacked = _menu.FieldStatus.Length > 0 && statusX + (_menu.FieldStatus.Length * 20 + 8) * u > width;
            float line = stacked ? height * .55f : height;
            if (width < divider)
                return;
            Icon(_fieldInfo, "Coins", 6 * u, line / 2, 24 * u, Gold);
            Text(_fieldInfo, money + " 文", new Rect(40 * u, 0, divider - 52 * u, line), 1.14f * u / U, "number").style.color = Gold;
            if (width >= statusX)
            {
                Box(_fieldInfo, new Rect(divider, line / 2 - 15 * u, 1, 30 * u), "line");
                Icon(_fieldInfo, "Clock", divider + 29 * u, line / 2, 23 * u, Accent);
                Text(_fieldInfo, _menu.PlayTime, new Rect(divider + 63 * u, 0, 144 * u, line), 1.12f * u / U, "muted");
            }
            if (_menu.FieldStatus.Length == 0)
                return;
            var status = stacked ? new Rect(6 * u, line, width - 14 * u, height - line)
                : new Rect(statusX, 0, width - statusX - 8 * u, line);
            Text(_fieldInfo, _menu.FieldStatus, status, u / U, "gold");
        }

        private static float KeyWidth(string key)
        {
            float width = 22;
            foreach (char c in key)
                width += c > 127 ? 18 : key.Length > 2 ? 13 : 10;
            return width;
        }

        protected void Key(VisualElement parent, string key, float x, float y, float u)
        {
            float width = KeyWidth(key) * u;
            Text(parent, key, new Rect(x - width / 2, y - 15 * u, width, 30 * u), .92f * u / U, "key", TextAnchor.MiddleCenter);
        }

        protected static void Icon(VisualElement parent, string name, float x, float y, float size, Color tint) =>
            Add(parent, new Image { image = Load<Texture2D>("UI/Party/" + name), tintColor = tint },
                new Rect(x, y - size / 2, size, size));

        protected static VisualElement SliderFill(VisualElement parent, Rect rect, float size)
        {
            var track = Box(parent, rect, "track");
            var fill = Box(track, new Rect(0, 0, 0, rect.height));
            fill.style.backgroundColor = Gold;
            var handle = Diamond(fill, 0, rect.height / 2, size, Gold);
            handle.style.left = Length.Percent(100);
            handle.style.marginLeft = -size / 2;
            return fill;
        }

        protected static VisualElement Diamond(VisualElement parent, float x, float y, float size, Color color)
        {
            var mark = Box(parent, new Rect(x - size / 2, y - size / 2, size, size));
            mark.style.backgroundColor = color;
            mark.style.rotate = new Rotate(new Angle(45));
            return mark;
        }

    }
}

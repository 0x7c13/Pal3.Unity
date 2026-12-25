// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.Collections.Generic;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using Input;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal partial class NativeMenuView : IDisposable,
        ICommandExecutor<ActiveInputDeviceChangedNotification>
    {
        internal const float LogicalWidth = 800f;
        internal const float LogicalHeight = 600f;

        internal static readonly Vector2 LogicalSize = new(LogicalWidth, LogicalHeight);
        internal static readonly Color DefaultTextColor = new Color32(255, 234, 177, 255);
        internal static readonly Color DarkTextColor = new Color32(0, 31, 12, 255);

        // Preview bytes are immutable and reused only for identical primary/backup revisions.
        private Dictionary<byte[], Texture2D> _pageImages = new();
        private Dictionary<byte[], Texture2D> _previousImages = new();

        private const float TriggerPressThreshold = 0.55f;
        private const float TriggerReleaseThreshold = 0.30f;

        private static readonly Color DarkBackdropColor = new(0.015f, 0.035f, 0.045f, 0.48f);

        private readonly TMP_FontAsset _font;
        private readonly EventSystem _events;
        private readonly CanvasGroup _parent;
        private readonly CanvasScaler _scaler;
        private readonly GameObject _root;
        private readonly Image _backdrop;
        private readonly List<Selectable> _selectables = new();
        private readonly List<ScrollRect> _scrolls = new();

        private CanvasScaler.ScaleMode _savedScaleMode;
        private float _savedScaleFactor;
        private bool _scalerModified;
        private Vector2Int _lastScreenSize;
        private Rect _lastSafeArea;

        private Action _back;
        private Action _releaseRightStick;

        internal bool DeferInitialSelection
        {
            get; set;
        }

        private Selectable _preferred;
        private Selectable _lastValidSelection;
        private InputDevice _lastInputDevice;

        internal bool AcceptsMouseHover => (_lastInputDevice ?? TryGetInputManager()?.GetLastActiveInputDevice()) is null or Mouse;

        internal MenuHighlightGroup Highlights
        {
            get; private set;
        } = new(followMouseOnLayout: true);

        internal NativeMenuControl MousePreview
        {
            get; set;
        }

        private bool _leftTriggerHeld;
        private bool _rightTriggerHeld;
        private bool _registeredCommandExecutor;
        private bool _disposed;

        internal bool IsVisible => _root != null && _root.activeSelf;

        internal RectTransform Viewport
        {
            get;
        }

        internal NativeMenuArt Art
        {
            get;
        }

        internal Transform Content
        {
            get; private set;
        }

        internal GameObject Root => _root;

        internal string Title { get; private set; } = string.Empty;

        internal Action Back => _back;

        internal bool DismissOnBackdrop
        {
            get; set;
        }

        internal IReadOnlyList<Selectable> Selectables => _selectables;

        internal IReadOnlyList<ScrollRect> Scrolls => _scrolls;

        internal Action<int> TabRequested
        {
            get; set;
        }

        internal Action<int> SystemPageRequested
        {
            get; set;
        }

        internal Action<int> ActorRequested
        {
            get; set;
        }

        internal NativeMenuView(
            GameResourceProvider resources,
            TMP_FontAsset font,
            EventSystem events,
            CanvasGroup parent)
        {
            _parent = Requires.IsNotNull(parent, nameof(parent));
            _font = font;
            _events = events;
            _scaler = parent.GetComponentInParent<CanvasScaler>();

            Art = resources != null ? new NativeMenuArt(resources) : null;
            _lastInputDevice = TryGetInputManager()?.GetLastActiveInputDevice();

            try
            {
                _root = new GameObject("NativeMenuRoot", typeof(RectTransform));
                _root.layer = parent.gameObject.layer;

                RectTransform rootRect = (RectTransform)_root.transform;
                rootRect.SetParent(parent.transform, false);
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.pivot = new Vector2(0.5f, 0.5f);
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;

                _backdrop = _root.AddComponent<Image>();
                _backdrop.color = DarkBackdropColor;
                _backdrop.raycastTarget = true;

                GameObject viewportGo = new("NativeMenuViewport", typeof(RectTransform));
                viewportGo.layer = _root.layer;

                RectTransform viewportRect = (RectTransform)viewportGo.transform;
                viewportRect.SetParent(rootRect, false);
                viewportRect.anchorMin = new Vector2(0.5f, 0.5f);
                viewportRect.anchorMax = new Vector2(0.5f, 0.5f);
                viewportRect.pivot = new Vector2(0.5f, 0.5f);
                viewportRect.sizeDelta = LogicalSize;
                viewportRect.anchoredPosition = Vector2.zero;
                viewportGo.AddComponent<RectMask2D>();
                Viewport = viewportRect;

                NativeMenuViewDriver driver = _root.AddComponent<NativeMenuViewDriver>();
                driver.View = this;

                _root.SetActive(false);

                CommandExecutorRegistry<ICommand>.Instance.Register(this);
                _registeredCommandExecutor = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal static Rect FitViewport(Rect safe)
        {
            if (safe.width <= 0f || safe.height <= 0f)
            {
                return new Rect(safe.x, safe.y, 0f, 0f);
            }

            float scale = Mathf.Min(safe.width / LogicalWidth, safe.height / LogicalHeight);
            float width = LogicalWidth * scale;
            float height = LogicalHeight * scale;
            float x = safe.x + (safe.width - width) * 0.5f;
            float y = safe.y + (safe.height - height) * 0.5f;
            return new Rect(x, y, width, height);
        }

        internal void Begin(string title, Action back, bool darkBackdrop = true, bool opaqueBackdrop = false)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(NativeMenuView));
            }

            bool wasVisible = IsVisible;
            Clear();
            Title = title ?? string.Empty;
            _back = back;

            if (_backdrop != null)
            {
                _backdrop.color = opaqueBackdrop ? Color.black : darkBackdrop ? DarkBackdropColor : Color.clear;
                _backdrop.raycastTarget = true;
            }

            if (_root != null)
            {
                _root.transform.SetAsLastSibling();
                _root.SetActive(true);
            }

            if (!wasVisible)
            {
                _releaseRightStick = TryGetInputManager()?.ReserveUiRightStick(_events);
                SyncTriggerLatchWithoutDispatch();
            }

            Fit(force: true);
            Content = Rect("Content", new Rect(0f, 0f, LogicalWidth, LogicalHeight), Viewport);
        }

        internal void BeginOverlay(string title, Action back)
        {
            // Retain the current visuals until the dialog is dismissed. Its
            // controls must no longer participate in navigation or raycasts.
            Transform background = Content;
            ClearSelectionInside(background);
            ClearControls();
            var group = background.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            Title = title;
            _back = back;
            TabRequested = null;
            ActorRequested = null;
            Rect bounds = new(0, 0, LogicalWidth, LogicalHeight);
            Content = Rect("Dialog", bounds, Viewport);
            background.SetParent(Content, false);
            var shade = Rect("Dialog shade", bounds).gameObject.AddComponent<Image>();
            shade.color = DarkBackdropColor;
        }

        private void ClearControls()
        {
            DismissOnBackdrop = false;
            SystemPageRequested = null;
            DeferInitialSelection = false;
            _preferred = null;
            _lastValidSelection = null;
            Highlights?.Presses.CancelPress();
            Highlights = new MenuHighlightGroup(followMouseOnLayout: true);
            MousePreview = null;

            for (int i = 0; i < _selectables.Count; i++)
            {
                Selectable selectable = _selectables[i];
                if (selectable == null)
                {
                    continue;
                }

                selectable.interactable = false;
                if (selectable is Button button)
                {
                    button.onClick.RemoveAllListeners();
                }
                else if (selectable is Slider slider)
                {
                    slider.onValueChanged.RemoveAllListeners();
                }
            }

            _horizontalPairs.Clear();
            _selectables.Clear();
            _scrolls.Clear();
        }

        internal void Clear()
        {
            Transform oldContent = Content;
            Content = null;
            ClearControls();
            if (oldContent != null)
            {
                ClearSelectionInside(oldContent);
                oldContent.gameObject.SetActive(false);
                DestroyObject(oldContent.gameObject);
            }
            ReleasePreviousImages();
            (_pageImages, _previousImages) = (_previousImages, _pageImages);
            _pendingThumbnails.Clear();
            _displayedThumbnails.Clear();
            _nextThumbnailUpdate = double.PositiveInfinity;
            Art?.ReleasePageThumbnails();
        }

        internal void ReleasePreviousImages()
        {
            foreach (Texture2D image in _previousImages.Values)
                SaveScreenshot.Destroy(image);
            _previousImages.Clear();
        }

        internal void Hide()
        {
            Clear();
            ReleasePreviousImages();
            _back = null;
            Title = string.Empty;

            if (_root != null)
            {
                ClearSelectionInside(_root.transform);
                _root.SetActive(false);
            }

            RestoreScaler();
            _releaseRightStick?.Invoke();
            _releaseRightStick = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_registeredCommandExecutor)
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                _registeredCommandExecutor = false;
            }

            TabRequested = null;
            ActorRequested = null;

            Hide();

            if (_root != null)
            {
                if (_root.TryGetComponent(out NativeMenuViewDriver driver))
                {
                    driver.View = null;
                }

                DestroyObject(_root);
            }

            Art?.Dispose();
        }

        public void Execute(ActiveInputDeviceChangedNotification command)
        {
            if (_disposed || command == null)
            {
                return;
            }

            bool fromPointer = _lastInputDevice is Pointer;
            _lastInputDevice = command.Device;
            if (!IsParentInteractive() || _events == null)
            {
                return;
            }

            NativeMenuControl preview = MousePreview;
            if (command.Device is not Mouse && preview != null)
            {
                MousePreview = null;
                preview.EndMousePreview?.Invoke();
            }

            if (command.Device is Keyboard or Gamepad)
            {
                // A scroll or page change can light a different button under a
                // stationary mouse without updating the last navigation target.
                if (preview == null)
                    Highlights.ResumeNavigation();
                else
                    Highlights.Presses.RetirePendingPresses();
                GameObject current = _events.currentSelectedGameObject;
                Selectable target = IsValidOwnedSelection(current) ? current.GetComponent<Selectable>() : FindRestoreSelection();
                // A live hover wins over an earlier cancelled press. Otherwise
                // restore the committed row before a same-frame Submit.
                if (preview != null && IsSelectableEligible(preview.Selectable))
                {
                    target = preview.Selectable;
                    // PointerDown may already have selected it without OnFocus.
                    if (current == target.gameObject)
                        _events.SetSelectedGameObject(null);
                }
                else if (fromPointer && target != null && target.TryGetComponent(out NativeMenuControl row))
                {
                    Selectable committed = row.CommittedSelection?.Invoke();
                    if (IsSelectableEligible(committed))
                        target = committed;
                }

                if (target != null && target.gameObject != _events.currentSelectedGameObject)
                    _events.SetSelectedGameObject(target.gameObject);
                else if (target != null && target.TryGetComponent(out NativeMenuControl control))
                {
                    if (control.FocusVisual != null)
                        control.FocusVisual.SetActive(true);
                    // Reusing the pointer selection skips OnSelect, which normally reveals the row.
                    if (fromPointer && target is NativeMenuButton button && control.ScrollContainer != null)
                        button.RevealForNavigation(control.ScrollContainer);
                }
            }
            else if (command.Device is Pointer)
            {
                if (command.Device is Touchscreen)
                    Highlights.Hover(null);
                GameObject current = _events.currentSelectedGameObject;
                if (current != null &&
                    _root != null &&
                    current.transform.IsChildOf(_root.transform) &&
                    current.TryGetComponent(out NativeMenuControl control) &&
                    control.FocusVisual != null)
                {
                    control.FocusVisual.SetActive(false);
                }
            }
        }

        private readonly List<(RawImage Image, ScrollRect Scroll, Rect Bounds, string Model, string Skin)> _pendingThumbnails = new();

        private readonly List<(RawImage Image, ScrollRect Scroll, Rect Bounds, string Model, string Skin)> _displayedThumbnails = new();

        // Zero schedules the next tick. A page with no visible work sleeps until
        // scrolling, a target loss or a pending retry makes it necessary to draw.
        private double _nextThumbnailUpdate = double.PositiveInfinity;

        internal void ItemThumbnail(int itemId, Rect bounds, Transform parent, string model, string skin, bool defer)
        {
            RectTransform host = Rect("Item " + itemId, bounds, parent);
            var image = host.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            ScrollRect scroll = FindOwningScrollRect(host);
            if (scroll == null && !defer)
            {
                BindThumbnail((image, null, default, model, skin));
                return;
            }

            image.enabled = false;
            _nextThumbnailUpdate = 0;
            // Paged grids have no scroll viewport. Their visible rows share the same frame budget.
            Rect area = scroll == null ? default : GetTopDownRectInAncestor(scroll.content, host);
            _pendingThumbnails.Add((image, scroll, area, model, skin));
        }

        private void BindThumbnail((RawImage Image, ScrollRect Scroll, Rect Bounds, string Model, string Skin) entry)
        {
            var (texture, retryAt) = Art.ItemThumbnails.Get(entry.Model, entry.Skin);
            entry.Image.texture = texture;
            entry.Image.enabled = texture != null;
            if (texture != null)
            {
                Art.ItemThumbnails.KeepBound(texture);
                _displayedThumbnails.Add(entry);
            }
            else if (retryAt > 0)
            {
                _pendingThumbnails.Add(entry);
                _nextThumbnailUpdate = Math.Min(_nextThumbnailUpdate, retryAt);
            }
        }

        internal void ResumeThumbnailRetries()
        {
            if (_pendingThumbnails.Count > 0 && Art?.ResumeSuspendedThumbnails() == true)
                _nextThumbnailUpdate = 0;
        }

        internal void ReleaseInactiveThumbnails()
        {
            if (IsVisible)
                RefreshThumbnailTargets(checkVisibility: true);
            Art?.ReleaseInactiveThumbnails(IsVisible);
        }

        private static bool IsThumbnailVisible(ScrollRect scroll, Rect bounds)
        {
            if (scroll == null)
                return true;
            float top = scroll.content.anchoredPosition.y;
            return bounds.yMax > top && bounds.yMin < top + scroll.viewport.rect.height;
        }

        internal void CheckThumbnailTargets() => RefreshThumbnailTargets(checkVisibility: false);

        private void RefreshThumbnailTargets(bool checkVisibility)
        {
            // Rebuild from visible images so scrolling one copy away never unpins another.
            if (checkVisibility)
                Art?.ResetThumbnailBindings();
            // A canvas draw can silently recreate an empty render texture. Hide
            // lost icons before that happens and reuse the normal drawing budget.
            for (int i = _displayedThumbnails.Count - 1; i >= 0; i--)
            {
                var entry = _displayedThumbnails[i];
                if (entry.Image != null)
                {
                    bool visible = !checkVisibility || IsThumbnailVisible(entry.Scroll, entry.Bounds);
                    if (visible && entry.Image.texture is RenderTexture target && target != null && target.IsCreated())
                    {
                        if (checkVisibility)
                            Art.ItemThumbnails.KeepBound(target);
                        continue;
                    }
                    entry.Image.enabled = false;
                    entry.Image.texture = null;
                    _pendingThumbnails.Add(entry);
                    if (visible)
                        _nextThumbnailUpdate = 0;
                }
                _displayedThumbnails.RemoveAt(i);
            }
        }

        private void RenderVisibleThumbnails()
        {
            // Rendering an uncached model needs a camera and must stay on the Unity thread.
            // Limit work per frame and reconsider visibility after every scroll or page change.
            if (Time.unscaledTimeAsDouble < _nextThumbnailUpdate)
                return;
            if (_nextThumbnailUpdate == 0)
                RefreshThumbnailTargets(checkVisibility: true);
            _nextThumbnailUpdate = double.PositiveInfinity;
            double deadline = Time.realtimeSinceStartupAsDouble + .003;
            // BindThumbnail can append failures. Visit only the original entries
            // so a failed icon yields to the rest of the page.
            for (int i = 0, remaining = _pendingThumbnails.Count; remaining > 0; i++, remaining--)
            {
                var entry = _pendingThumbnails[i];
                if (entry.Image == null)
                {
                    _pendingThumbnails.RemoveAt(i--);
                    continue;
                }

                if (!IsThumbnailVisible(entry.Scroll, entry.Bounds))
                    continue;

                _pendingThumbnails.RemoveAt(i--);
                BindThumbnail(entry);
                if (remaining > 1 && Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    _nextThumbnailUpdate = 0;
                    break;
                }
            }
        }

        internal void Tick()
        {
            if (_disposed || !IsVisible)
            {
                return;
            }

            Fit(force: false);
            RenderVisibleThumbnails();

            if (!IsParentInteractive())
            {
                SyncTriggerLatchWithoutDispatch();
                return;
            }

            if (PollGamepadShortcuts())
            {
                return;
            }

            int systemPage = Keyboard.current?.pageUpKey.wasPressedThisFrame == true ? -1 :
                Keyboard.current?.pageDownKey.wasPressedThisFrame == true ? 1 : 0;
            if (systemPage != 0 && SystemPageRequested is { } systemPageHandler)
            {
                systemPageHandler(systemPage);
                return;
            }

            PollScrollInput();

            if (_back != null &&
                Mouse.current is { } mouse &&
                mouse.rightButton.wasPressedThisFrame)
            {
                Action back = _back;
                back();
            }
        }

        private void PollScrollInput()
        {
            float direction = Gamepad.current?.rightStick.ReadValue().y ?? 0;
            bool previousPage = Keyboard.current?.pageUpKey.wasPressedThisFrame == true;
            bool nextPage = Keyboard.current?.pageDownKey.wasPressedThisFrame == true;
            if (Mathf.Abs(direction) < .2f && !previousPage && !nextPage)
                return;
            GameObject selected = _events?.currentSelectedGameObject;
            ScrollRect target = IsValidOwnedSelection(selected)
                ? selected.GetComponentInParent<NativeMenuScrollRect>() : null;
            if (target != null && target.content.rect.height <= target.viewport.rect.height + .5f)
                target = null;
            float area = 0;
            if (target == null)
                foreach (ScrollRect scroll in _scrolls)
                {
                    if (scroll == null || !scroll.gameObject.activeInHierarchy || scroll.content.rect.height <= scroll.viewport.rect.height)
                        continue;
                    float candidateArea = scroll.viewport.rect.width * scroll.viewport.rect.height;
                    if (candidateArea > area)
                    {
                        target = scroll;
                        area = candidateArea;
                    }
                }
            if (target == null)
                return;
            float delta = (nextPage ? 1 : previousPage ? -1 : 0) * target.viewport.rect.height * .75f -
                (Mathf.Abs(direction) >= .2f ? direction * Time.unscaledDeltaTime * 420 : 0);
            float range = Mathf.Max(0, target.content.rect.height - target.viewport.rect.height);
            target.StopMovement();
            target.content.anchoredPosition = new Vector2(target.content.anchoredPosition.x,
                Mathf.Clamp(target.content.anchoredPosition.y + delta, 0, range));
            if (target.TryGetComponent(out NativeMenuAutoScroll autoScroll))
            {
                autoScroll.NotifyManualInteraction();
            }
        }

        private void Fit(bool force)
        {
            if (Viewport == null)
            {
                return;
            }

            Vector2Int screenSize = new(Screen.width, Screen.height);
            Rect safe = Screen.safeArea;
            if (safe.width <= 0f || safe.height <= 0f)
            {
                safe = new Rect(0f, 0f, Mathf.Max(1f, screenSize.x), Mathf.Max(1f, screenSize.y));
            }

            if (!force &&
                _scalerModified &&
                screenSize == _lastScreenSize &&
                safe == _lastSafeArea)
            {
                return;
            }

            _lastScreenSize = screenSize;
            _lastSafeArea = safe;

            Rect fitted = FitViewport(safe);
            float scale = Mathf.Max(0.01f, fitted.width / LogicalWidth);
            Vector2 screenCenter = new(screenSize.x * 0.5f, screenSize.y * 0.5f);

            if (_scaler != null)
            {
                if (!_scalerModified)
                {
                    _savedScaleMode = _scaler.uiScaleMode;
                    _savedScaleFactor = _scaler.scaleFactor;
                    _scalerModified = true;
                }

                _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                _scaler.scaleFactor = scale;
                Viewport.localScale = Vector3.one;
                Viewport.anchoredPosition = (fitted.center - screenCenter) / scale;
            }
            else
            {
                Viewport.localScale = new Vector3(scale, scale, 1f);
                Viewport.anchoredPosition = fitted.center - screenCenter;
            }
        }

        private void RestoreScaler()
        {
            if (!_scalerModified || _scaler == null)
            {
                _scalerModified = false;
                return;
            }

            _scaler.uiScaleMode = _savedScaleMode;
            _scaler.scaleFactor = _savedScaleFactor;
            _scalerModified = false;
        }

        private bool CanAcceptUiInput()
        {
            GameStateManager state = ServiceLocator.GetExisting<GameStateManager>();
            return (state == null || (!state.IsDebugging && state.GetCurrentState() == GameState.UI)) &&
                !_disposed &&
                IsVisible &&
                _parent != null &&
                _parent.gameObject.activeInHierarchy &&
                _parent.alpha > 0f;
        }

        internal bool IsParentInteractive()
        {
            return CanAcceptUiInput() && _parent.interactable;
        }

        internal void CancelBlockedPress()
        {
            // An overlay may deliberately ignore the disabled parent CanvasGroup.
            if (Highlights != null && !IsParentInteractive() && !CanActivateControl(Highlights.Presses.PressedControl))
                Highlights.Presses.CancelPress();
        }

        private bool CanActivateControl(Selectable control)
        {
            return CanAcceptUiInput() &&
                control != null &&
                control.IsInteractable() &&
                control.gameObject.activeInHierarchy;
        }

        private bool PollGamepadShortcuts()
        {
            var gamepads = Gamepad.all;
            float leftTrigger = 0f;
            float rightTrigger = 0f;
            int tabDelta = 0;

            for (int i = 0; i < gamepads.Count; i++)
            {
                Gamepad pad = gamepads[i];
                if (pad == null || !pad.enabled)
                {
                    continue;
                }

                if (tabDelta == 0)
                {
                    if (pad.leftShoulder.wasPressedThisFrame)
                    {
                        tabDelta = -1;
                    }
                    else if (pad.rightShoulder.wasPressedThisFrame)
                    {
                        tabDelta = 1;
                    }
                }

                leftTrigger = Mathf.Max(leftTrigger, pad.leftTrigger.ReadValue());
                rightTrigger = Mathf.Max(rightTrigger, pad.rightTrigger.ReadValue());
            }

            int actorDelta = 0;
            if (!_leftTriggerHeld && leftTrigger >= TriggerPressThreshold)
            {
                _leftTriggerHeld = true;
                actorDelta = -1;
            }
            else if (_leftTriggerHeld && leftTrigger <= TriggerReleaseThreshold)
            {
                _leftTriggerHeld = false;
            }

            if (!_rightTriggerHeld && rightTrigger >= TriggerPressThreshold)
            {
                _rightTriggerHeld = true;
                if (actorDelta == 0)
                {
                    actorDelta = 1;
                }
            }
            else if (_rightTriggerHeld && rightTrigger <= TriggerReleaseThreshold)
            {
                _rightTriggerHeld = false;
            }

            if (tabDelta != 0 && TabRequested is { } tabHandler)
            {
                tabHandler(tabDelta);
                return true;
            }

            if (actorDelta != 0 && ActorRequested is { } actorHandler)
            {
                actorHandler(actorDelta);
                return true;
            }

            return false;
        }

        private void SyncTriggerLatchWithoutDispatch()
        {
            var gamepads = Gamepad.all;
            float leftTrigger = 0f;
            float rightTrigger = 0f;

            for (int i = 0; i < gamepads.Count; i++)
            {
                Gamepad pad = gamepads[i];
                if (pad == null || !pad.enabled)
                {
                    continue;
                }

                leftTrigger = Mathf.Max(leftTrigger, pad.leftTrigger.ReadValue());
                rightTrigger = Mathf.Max(rightTrigger, pad.rightTrigger.ReadValue());
            }

            _leftTriggerHeld = leftTrigger >= TriggerPressThreshold;
            _rightTriggerHeld = rightTrigger >= TriggerPressThreshold;
        }

        private void ClearSelectionInside(Transform container)
        {
            if (_events == null || container == null)
            {
                return;
            }

            GameObject selected = _events.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(container))
            {
                _events.SetSelectedGameObject(null);
            }

            if (_events.firstSelectedGameObject != null &&
                _events.firstSelectedGameObject.transform.IsChildOf(container))
            {
                _events.firstSelectedGameObject = null;
            }
        }

        private static InputManager TryGetInputManager() => ServiceLocator.GetExisting<InputManager>();

        private static void DestroyObject(Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}

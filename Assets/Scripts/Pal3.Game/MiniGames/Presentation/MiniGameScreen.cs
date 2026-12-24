// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Engine.Core.Abstraction;
    using Data;
    using UI;
    using UI.NativeMenus;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal sealed class MiniGameScreen : IDisposable
    {
        private readonly MiniGameRuntimeHost _host;
        private readonly GameObject _previousSelection;
        private readonly List<ITexture2D> _textures = new();
        private readonly List<IDisposable> _owned = new();
        private readonly GameObject _canvas;
        private readonly int _openedFrame;
        private readonly NativeMenuArt _art;
        private readonly TextMeshProUGUI _title;
        private int _manualFrames;
        internal MiniGameInput Input;

        internal MiniGameContext Context => _host.Context;
        internal global::Pal3.MiniGames.MiniGameOptions Options => Context.Options;
        internal global::Pal3.MiniGames.MiniGameRandom Random => _host.Random;
        internal GameObject PreviousSelection => _previousSelection;
        internal Canvas Canvas => _canvas.GetComponent<Canvas>();

        private bool _closed;
        private object _nativeLayoutOwner;
        private readonly MenuHighlightGroup _directions = new();
        private Vector2 _heldDirection;
        internal readonly RectTransform Root;
        internal readonly RectTransform Board;
        internal readonly TextMeshProUGUI Status;
        internal Action<float> Tick;
        internal Action<float> PrepareInput;
        internal Action Primary;
        internal Action Cancel;
        internal Action<Vector2> Point;
#if PAL3
        internal Action<Vector2> PointerMoved;
        internal Action PointerLeft;
#endif
        internal Action<bool> Closing;
        internal Action HeldInputCleared;
        internal bool PointerPressConfirms;
        internal Func<bool> IgnorePointerPress;
        internal int ConsumedInformationPointerFrame = int.MinValue;

        internal TextMeshProUGUI Title => _title;

        internal bool IsOpen => !_closed;
        internal bool IsManual => _host.Manual;

        // The independent editor renders to its own 800 x 600 target, even
        // before the preview camera is attached. Game View may be a different size.
        internal Vector2Int ViewportPixels => IsManual ? Vector2Int.RoundToInt(Root.sizeDelta) :
            new Vector2Int(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));

        internal bool IsInputBlocked => _host.IsInputBlocked?.Invoke() == true;

        internal MiniGameInput SampleDevices() => IsInputBlocked ? default : MiniGameInput.Devices();

        internal bool CanAcceptInput => IsOpen && IsReady && !IsInputBlocked;
        internal int InputFrame => _host.Manual ? _manualFrames : Time.frameCount;
        internal bool IsReady => _host.Manual ? _manualFrames > 1 : Time.frameCount > _openedFrame + 1;
        internal MiniGameData Resources => _host.Resources;
        internal NativeMenuArt Art => _art;

        internal MiniGameScreen(MiniGameRuntimeHost host, string title)
        {
            _host = host;
            _art = Own(new NativeMenuArt(Resources.Catalog));
            _previousSelection = host.Events.currentSelectedGameObject;
            _openedFrame = Time.frameCount;
            _canvas = new GameObject(title, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _host.Attach(_canvas);
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.GetComponent<Canvas>().sortingOrder = 100;
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var background = Rect("Shade", _canvas.transform, Vector2.zero, Vector2.zero);
            background.anchorMin = Vector2.zero;
            background.anchorMax = Vector2.one;
            background.sizeDelta = Vector2.zero;
            background.gameObject.AddComponent<Image>().color = NativeMenuSkin.PanelColor;
            Root = Rect("Game", background, new Vector2(800, 600), Vector2.zero);
            _title = Label(title, Root, new Vector2(740, 42), new Vector2(0, 272), 28);
            Status = Label("", Root, new Vector2(760, 58), new Vector2(0, 216), 20);
            Board = Rect("Board", Root, new Vector2(760, 360), new Vector2(0, 0));
            var surface = Board.gameObject.AddComponent<Image>();
            NativeMenuSkin.Frame(Board, _art);
            var pointer = Board.gameObject.AddComponent<MiniGamePointer>();
            pointer.IsInputBlocked = () => IsInputBlocked;
            pointer.Pressed = position =>
            {
                if (CanAcceptInput)
                {
                    Point?.Invoke(position);
                }
            };
#if PAL3
            pointer.Moved = position =>
            {
                if (CanAcceptInput)
                {
                    PointerMoved?.Invoke(position);
                }
            };
            pointer.Left = () =>
            {
                if (IsOpen)
                {
                    PointerLeft?.Invoke();
                }
            };
#endif
            var driver = _canvas.AddComponent<MiniGameDriver>();
            driver.IsExternallyPaused = () => IsInputBlocked;
            driver.Step = delta =>
            {
                if (!_host.Manual)
                {
                    Advance(delta, SampleDevices());
                }
            };
            driver.ResumeStep = () =>
            {
                if (!_host.Manual)
                {
                    Advance(0f, default);
                }
            };
            driver.Paused = ClearHeldInputs;
            host.Events.SetSelectedGameObject(null);
        }

        internal void UseWorldView()
        {
            var shade = Root.parent.GetComponent<Image>();
            shade.color = Color.clear;
            shade.raycastTarget = false;
            Board.gameObject.SetActive(false);
        }

        internal IDisposable UseAppraisalLayout() => UseNativeLayout();

        internal IDisposable UseSkiLayout() => UseNativeLayout();

        internal IDisposable UseEncampLayout() => UseNativeLayout();

#if PAL3
        internal IDisposable UseFlyLayout()
        {
            // Borrow the existing pointer surface, preserving Board.Find and all
            // callback coordinates. Other native layouts keep their old lease.
            var graphic = Board.GetComponent<Image>();
            Vector2 size = Board.sizeDelta, position = Board.anchoredPosition;
            Vector2 min = Board.anchorMin, max = Board.anchorMax, pivot = Board.pivot;
            Vector3 scale = Board.localScale;
            Quaternion rotation = Board.localRotation;
            Color color = graphic.color;
            bool enabled = graphic.enabled, raycast = graphic.raycastTarget;
            float alphaHit = graphic.alphaHitTestMinimumThreshold;
            RectMask2D clip = Board.GetComponent<RectMask2D>();
            bool ownsClip = clip == null;
            bool clipEnabled = clip != null && clip.enabled;
            Vector4 clipPadding = clip != null ? clip.padding : Vector4.zero;
            Vector2Int clipSoftness = clip != null ? clip.softness : Vector2Int.zero;
            var decorations = new List<(GameObject Object, bool Active)>();
            for (int index = 0; index < Board.childCount; index++)
            {
                GameObject child = Board.GetChild(index).gameObject;
                decorations.Add((child, child.activeSelf));
            }
            IDisposable native = UseNativeLayout();
            try
            {
                Board.anchorMin = Board.anchorMax = Board.pivot = Vector2.one * .5f;
                Board.sizeDelta = new Vector2(800, 600);
                Board.anchoredPosition = Vector2.zero;
                Board.localScale = Vector3.one;
                Board.localRotation = Quaternion.identity;
                graphic.color = Color.clear;
                graphic.enabled = true;
                graphic.raycastTarget = true;
                graphic.alphaHitTestMinimumThreshold = 0;
                Board.gameObject.SetActive(true);
                if (ownsClip)
                    clip = Board.gameObject.AddComponent<RectMask2D>();
                clip.padding = Vector4.zero;
                clip.softness = Vector2Int.zero;
                clip.enabled = true;
                foreach (var decoration in decorations)
                    decoration.Object.SetActive(false);
            }
            catch
            {
                Restore();
                throw;
            }
            return new LayoutLease(Restore);

            void Restore()
            {
                try
                {
                    if (clip != null)
                    {
                        if (ownsClip)
                        {
                            // Destroy is deferred in Play Mode; stop clipping now.
                            clip.enabled = false;
                            DestroyOwned(clip);
                        }
                        else
                        {
                            clip.padding = clipPadding;
                            clip.softness = clipSoftness;
                            clip.enabled = clipEnabled;
                        }
                    }
                    if (Board != null)
                    {
                        Board.anchorMin = min;
                        Board.anchorMax = max;
                        Board.pivot = pivot;
                        Board.sizeDelta = size;
                        Board.anchoredPosition = position;
                        Board.localScale = scale;
                        Board.localRotation = rotation;
                    }
                    if (graphic != null)
                    {
                        graphic.color = color;
                        graphic.enabled = enabled;
                        graphic.raycastTarget = raycast;
                        graphic.alphaHitTestMinimumThreshold = alphaHit;
                    }
                    foreach (var decoration in decorations)
                        if (decoration.Object != null)
                            decoration.Object.SetActive(decoration.Active);
                }
                finally
                {
                    native.Dispose();
                }
            }
        }
#endif

        // Native layouts borrow the common status label and art owner. A lease
        // restores the generic board/title for the other minigames.
        private IDisposable UseNativeLayout()
        {
            if (_closed)
                throw new ObjectDisposedException(nameof(MiniGameScreen));
            if (_nativeLayoutOwner != null)
                throw new InvalidOperationException("The native minigame layout already has an owner.");
            object owner = new();
            var shade = Root.parent.GetComponent<Image>();
            Color shadeColor = shade.color;
            bool shadeRaycast = shade.raycastTarget;
            bool titleActive = _title.gameObject.activeSelf;
            bool boardActive = Board.gameObject.activeSelf;
            bool statusActive = Status.gameObject.activeSelf;
            int sibling = Status.transform.GetSiblingIndex();
            Vector2 statusSize = Status.rectTransform.sizeDelta;
            Vector2 statusPosition = Status.rectTransform.anchoredPosition;
            float fontSize = Status.fontSize;
            Color statusColor = Status.color;
            string statusText = Status.text;
            TextAlignmentOptions alignment = Status.alignment;
            Vector4 margin = Status.margin;
            TextOverflowModes overflow = Status.overflowMode;
            TextWrappingModes wrapping = Status.textWrappingMode;
            _nativeLayoutOwner = owner;
            shade.color = Color.black;
            shade.raycastTarget = true;
            _title.gameObject.SetActive(false);
            Board.gameObject.SetActive(false);
            Status.gameObject.SetActive(false);
            return new LayoutLease(() =>
            {
                if (!ReferenceEquals(_nativeLayoutOwner, owner))
                    return;
                _nativeLayoutOwner = null;
                _heldDirection = Vector2.zero;
                if (shade != null)
                {
                    shade.color = shadeColor;
                    shade.raycastTarget = shadeRaycast;
                }
                if (_title != null)
                    _title.gameObject.SetActive(titleActive);
                if (Board != null)
                    Board.gameObject.SetActive(boardActive);
                if (Status == null)
                    return;
                Status.rectTransform.sizeDelta = statusSize;
                Status.rectTransform.anchoredPosition = statusPosition;
                Status.fontSize = fontSize;
                Status.color = statusColor;
                Status.text = statusText;
                Status.alignment = alignment;
                Status.margin = margin;
                Status.overflowMode = overflow;
                Status.textWrappingMode = wrapping;
                Status.transform.SetSiblingIndex(sibling);
                Status.gameObject.SetActive(statusActive);
            });
        }

        private sealed class LayoutLease : IDisposable
        {
            private Action _restore;

            internal LayoutLease(Action restore) => _restore = restore;

            public void Dispose()
            {
                Action restore = _restore;
                _restore = null;
                restore?.Invoke();
            }
        }

        internal static RectTransform Rect(string name, Transform parent, Vector2 size, Vector2 position)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.gameObject.layer = parent.gameObject.layer;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return rect;
        }

        internal TextMeshProUGUI Label(string text, Transform parent, Vector2 size, Vector2 position, int fontSize = 20)
        {
            var label = Rect("Label", parent, size, position).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _host.Font;
            label.fontSize = fontSize;
            label.text = text;
            label.alignment = TextAlignmentOptions.Center;
            label.margin = new Vector4(2, 2, 2, 2);
            label.overflowMode = TextOverflowModes.Truncate;
            label.raycastTarget = false;
            return label;
        }

        internal Button Button(string text, Vector2 position, Action action, float width = 155)
        {
            var rect = Rect(text, Root, new Vector2(width, 48), position);
            var image = rect.gameObject.AddComponent<Image>();
            var button = rect.gameObject.AddComponent<MiniGameButton>();
            button.IsInputBlocked = () => IsInputBlocked;
            button.PressOnPointerDown = () => PointerPressConfirms || ConsumedInformationPointerFrame == InputFrame;
            button.IgnorePointerPress = () => IgnorePointerPress?.Invoke() == true;
            button.targetGraphic = image;
            // Games consume keyboard/gamepad actions directly; touch and mouse use these buttons.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            Label(text, rect, new Vector2(width - 8, 44), Vector2.zero, 18);
            NativeMenuSkin.ApplyButton(button, _art);
            button.onClick.AddListener(() =>
            {
                if (CanAcceptInput)
                {
                    action();
                }
            });
            return button;
        }

        internal Button DirectionButton(string text, Vector2 position, Vector2 direction, float width = 62)
        {
            Button button = Button(text, position, () => { }, width);
            var hold = button.gameObject.AddComponent<MiniGamePointer>();
            hold.Directions = _directions;
            hold.IsInputBlocked = () => !CanAcceptInput || !button.IsInteractable();
            hold.Pressed = _ =>
            {
                if (CanAcceptInput && button.isActiveAndEnabled && button.IsInteractable())
                {
                    _heldDirection = direction;
                }
            };
            hold.Released = () => _heldDirection = Vector2.zero;
            return button;
        }

        internal Vector2 Direction
        {
            get
            {
                if (IsInputBlocked)
                {
                    ClearHeldInputs();
                    return Vector2.zero;
                }

                return Vector2.ClampMagnitude(_heldDirection + Input.Direction, 1);
            }
        }

        internal void ClearHeldInputs()
        {
            _heldDirection = Vector2.zero;
            Input = default;
            HeldInputCleared?.Invoke();
        }

        internal RawImage Picture(string path, Transform parent, Vector2 size, Vector2 position)
        {
            var provider = Resources.CreateTextureResourceProvider("basedata.cpk\\", useCache: false, usage: TextureUsage.Sprite);
            ITexture2D texture = provider.GetTexture(path) ?? throw new System.IO.FileNotFoundException(path);
            _textures.Add(texture);
            var image = Rect(path, parent, size, position).gameObject.AddComponent<RawImage>();
            image.texture = texture.NativeObject as Texture;
            image.raycastTarget = false;
            return image;
        }

        internal IDisposable PlayLoop(string name)
        {
            IDisposable sound = Context.LoopSound?.Invoke(name);
            if (sound != null)
                Own(sound);
            return sound;
        }

        internal void PlayMusic(string name)
        {
            IDisposable music = Context.Music?.Invoke(name);
            if (music != null)
                Own(music);
        }

        internal T Own<T>(T resource) where T : IDisposable
        {
            _owned.Add(resource);
            return resource;
        }

        internal static void FitToSafeArea(RectTransform root, RectTransform canvas)
        {
            if (Screen.width <= 0 || Screen.height <= 0)
                return;
            Vector2 available = canvas.rect.size;
            if (available.x <= 0 || available.y <= 0)
                return;
            Rect safe = Screen.safeArea;
            float width = available.x * safe.width / Screen.width;
            float height = available.y * safe.height / Screen.height;
            root.localScale = Vector3.one * Mathf.Min(1, width / 800, height / 600);
            root.anchoredPosition = new Vector2((safe.center.x / Screen.width - .5f) * available.x,
                (safe.center.y / Screen.height - .5f) * available.y);
        }

        internal void Advance(float deltaTime, MiniGameInput input)
        {
            if (_closed)
                return;
            if (IsInputBlocked)
            {
                ClearHeldInputs();
                return;
            }
            Input = input;
            _manualFrames++;
            if (!_host.Manual)
                FitToSafeArea(Root, (RectTransform)_canvas.transform);
            if (!IsReady)
                return;
            PrepareInput?.Invoke(deltaTime);
            if (_closed)
                return;
            if (input.Cancel)
                Cancel?.Invoke();
            if (_closed)
                return;
            if (input.Primary)
                Primary?.Invoke();
            if (!_closed)
                Tick?.Invoke(deltaTime);
        }

        internal static void DestroyOwned(Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(target);
            else
                Object.DestroyImmediate(target);
        }

        public void Dispose() => Close(interrupted: true);

        internal void Close(bool interrupted = false, uint callback = 0)
        {
            if (_closed)
                return;
            _closed = true;
            var failures = new List<Exception>();
            void Release(Action action)
            {
                try
                {
                    action();
                }
                catch (Exception error) { failures.Add(error); }
            }
            Release(() => Closing?.Invoke(interrupted));
            _canvas.SetActive(false);
            for (int index = _owned.Count - 1; index >= 0; index--)
                Release(_owned[index].Dispose);
            foreach (ITexture2D texture in _textures)
                Release(texture.Destroy);
            if (Application.isPlaying)
                Object.Destroy(_canvas);
            else
                Object.DestroyImmediate(_canvas);
            Release(() => _host.Finish(this, interrupted, callback));
            if (failures.Count > 0)
                throw new AggregateException("Minigame cleanup failed.", failures);
        }
    }

    internal sealed class MiniGameDriver : MonoBehaviour
    {
        internal const float MaxLiveStepSeconds = 0.1f;

        internal Action<float> Step;
        internal Action ResumeStep;
        internal Action Paused;
        internal Func<bool> IsExternallyPaused;
        private bool _paused;
        private bool _externallyPaused;
        private bool _resetNextStep;

        internal void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (paused)
            {
                _resetNextStep = true;
                Paused?.Invoke();
            }
        }

        private void Update() => Pump(Time.unscaledDeltaTime, Time.maximumDeltaTime);

        internal void Pump(float unscaledDeltaTime, float maximumDeltaTime)
        {
            bool externallyPaused = IsExternallyPaused?.Invoke() == true;
            if (externallyPaused)
            {
                if (!_externallyPaused)
                {
                    _externallyPaused = true;
                    _resetNextStep = true;
                    Paused?.Invoke();
                }

                return;
            }

            if (_externallyPaused)
            {
                _externallyPaused = false;
                _resetNextStep = true;
            }

            if (_paused)
                return;

            if (_resetNextStep)
            {
                _resetNextStep = false;
                if (ResumeStep != null)
                {
                    ResumeStep();
                }
                else
                {
                    Step?.Invoke(0f);
                }

                return;
            }

            float maxStep = maximumDeltaTime > 0f
                ? Mathf.Min(maximumDeltaTime, MaxLiveStepSeconds)
                : MaxLiveStepSeconds;
            float delta = float.IsFinite(unscaledDeltaTime)
                ? Mathf.Clamp(unscaledDeltaTime, 0f, maxStep)
                : 0f;
            Step?.Invoke(delta);
        }
    }

    // Information panels consume a press edge. Suppress that same pointer's
    // later Button.onClick release, even if the press opened a Yes/No panel.
    internal sealed class MiniGameButton : MenuTapButton
    {
        internal Func<bool> IsInputBlocked;
        internal Func<bool> PressOnPointerDown;
        internal Func<bool> IgnorePointerPress;
        private readonly HashSet<int> _consumedPresses = new();

        public override void OnPointerDown(PointerEventData data) => HandlePointerPress(data, select: true);

        // The mini-game editor dispatches presses without selecting a
        // control in the global EventSystem.
        internal void HandlePointerPress(PointerEventData data, bool select = false)
        {
            if (data.button != PointerEventData.InputButton.Left)
                return;
            if (IsInputBlocked?.Invoke() == true)
            {
                _consumedPresses.Add(data.pointerId);
                return;
            }

            // A rejected replay must neither repeat a Down action nor
            // swallow a valid click still waiting for its own release.
            if (select ? !TryPointerDown(data) : !data.StartedOn(gameObject, requireTouchDown: true))
                return;
            _consumedPresses.Remove(data.pointerId);
            bool consume = IsActive() && IsInteractable() && PressOnPointerDown?.Invoke() == true;
            bool ignore = IgnorePointerPress?.Invoke() == true;
            if (consume || ignore)
                _consumedPresses.Add(data.pointerId);
            if (consume && !ignore)
                onClick.Invoke();
        }

        public override void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left)
                return;
            if (_consumedPresses.Remove(data.pointerId))
                return;
            if (IsInputBlocked?.Invoke() == true)
                return;
            base.OnPointerClick(data);
        }

        public override void OnSubmit(BaseEventData eventData)
        {
            if (IsInputBlocked?.Invoke() == true)
                return;
            base.OnSubmit(eventData);
        }
    }

    internal sealed class MiniGamePointer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
#if PAL3
        , IPointerEnterHandler, IPointerMoveHandler
#endif
    {
        internal Func<bool> IsInputBlocked;
        internal MenuHighlightGroup Directions;
        internal bool UsePressOrigin;
        internal Action<Vector2> Pressed;
        internal Action Released;
#if PAL3
        internal Action<Vector2> Moved;
        internal Action Left;

        public void OnPointerEnter(PointerEventData data) => OnPointerMove(data);

        public void OnPointerMove(PointerEventData data)
        {
            if (Moved == null || IsInputBlocked?.Invoke() == true)
                return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, data.position,
                data.enterEventCamera, out Vector2 point))
                Moved(point);
        }
#endif

        public void OnPointerDown(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || IsInputBlocked?.Invoke() == true)
                return;
            if (Directions != null && (!data.StartedOn(gameObject) || !Directions.Presses.BeginPress(this, data, Released)))
                return;
            // A touch can cross from a button onto the board before uGUI sends Down.
            if (UsePressOrigin && !data.StartedOn(gameObject, requireTouchDown: true))
                return;
            Vector2 position = UsePressOrigin ? data.PressOrigin() : data.position;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, position, data.pressEventCamera, out Vector2 point);
            Pressed?.Invoke(point);
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left)
                Release(data);
        }

        private void Release(PointerEventData data = null)
        {
            if (Directions != null)
            {
                if (!Directions.Presses.IsPressed(this) || data != null && !Directions.Presses.OwnsPress(this, data))
                    return;
                if (isActiveAndEnabled)
                {
                    Directions.Presses.CancelPress(this);
                    return;
                }
                Directions.Presses.CancelPress(this);
            }
            Released?.Invoke();
        }

        public void OnPointerExit(PointerEventData data)
        {
            Release(data);
#if PAL3
            Left?.Invoke();
#endif
        }

        private void OnDisable() => Release();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                Release();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                Release();
        }
    }
}

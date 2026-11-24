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
        private int _manualFrames;
        internal MiniGameInput Input;

        internal MiniGameContext Context => _host.Context;
        internal global::Pal3.MiniGames.MiniGameOptions Options => Context.Options;
        internal global::Pal3.MiniGames.MiniGameRandom Random => _host.Random;
        internal GameObject PreviousSelection => _previousSelection;
        internal Canvas Canvas => _canvas.GetComponent<Canvas>();

        private bool _closed;
        private Vector2 _heldDirection;
        internal readonly RectTransform Root;
        internal readonly RectTransform Board;
        internal readonly TextMeshProUGUI Status;
        internal Action<float> Tick;
        internal Action Primary;
        internal Action Cancel;
        internal Action<Vector2> Point;
        internal Action<bool> Closing;

        internal bool IsOpen => !_closed;
        internal bool IsReady => _host.Manual ? _manualFrames > 1 : Time.frameCount > _openedFrame + 1;
        internal MiniGameData Resources => _host.Resources;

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
            Label(title, Root, new Vector2(740, 42), new Vector2(0, 272), 28);
            Status = Label("", Root, new Vector2(760, 58), new Vector2(0, 216), 20);
            Board = Rect("Board", Root, new Vector2(760, 360), new Vector2(0, 0));
            var surface = Board.gameObject.AddComponent<Image>();
            NativeMenuSkin.Frame(Board, _art);
            var pointer = Board.gameObject.AddComponent<MiniGamePointer>();
            pointer.Pressed = position => { if (IsReady) Point?.Invoke(position); };
            var driver = _canvas.AddComponent<MiniGameDriver>();
            driver.Step = delta => { if (!_host.Manual) Advance(delta, MiniGameInput.Devices()); };
            host.Events.SetSelectedGameObject(null);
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
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            // Games consume keyboard/gamepad actions directly; touch and mouse use these buttons.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            Label(text, rect, new Vector2(width - 8, 44), Vector2.zero, 18);
            NativeMenuSkin.ApplyButton(button, _art);
            button.onClick.AddListener(() => { if (IsReady && IsOpen) action(); });
            return button;
        }

        internal void DirectionButton(string text, Vector2 position, Vector2 direction, float width = 62)
        {
            Button button = Button(text, position, () => { }, width);
            var hold = button.gameObject.AddComponent<MiniGamePointer>();
            hold.Pressed = _ => _heldDirection = direction;
            hold.Released = () => _heldDirection = Vector2.zero;
        }

        internal Vector2 Direction => Vector2.ClampMagnitude(_heldDirection + Input.Direction, 1);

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
            Input = input;
            _manualFrames++;
            if (!_host.Manual)
                FitToSafeArea(Root, (RectTransform)_canvas.transform);
            if (!IsReady)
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
        internal Action<float> Step;

        private void Update() => Step?.Invoke(Time.unscaledDeltaTime);
    }

    internal sealed class MiniGamePointer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        internal Action<Vector2> Pressed;
        internal Action Released;

        public void OnPointerDown(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left)
                return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, data.position, data.pressEventCamera, out Vector2 point);
            Pressed?.Invoke(point);
        }

        public void OnPointerUp(PointerEventData data) => Released?.Invoke();

        public void OnPointerExit(PointerEventData data) => Released?.Invoke();

        private void OnDisable() => Released?.Invoke();
    }
}

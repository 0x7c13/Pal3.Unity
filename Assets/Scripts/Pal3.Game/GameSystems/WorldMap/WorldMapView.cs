// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.WorldMap
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Data;
    using Engine.Core.Abstraction;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal sealed class WorldMapView : IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly RectTransform _viewport;
        private readonly RectTransform _map;
        private readonly CanvasScaler _scaler;
        private readonly EventSystem _events;
        private readonly TMP_FontAsset _font;
        private readonly Func<bool> _mouseActive;
        private readonly Action<int> _select;
        private readonly Action<int> _arrive;
        private readonly Action _close;
        private readonly Dictionary<int, Button> _buttons = new();
        private readonly Dictionary<int, int> _states;
        private readonly HashSet<int> _newRegions;
        private readonly List<ITexture2D> _textures = new();
        private readonly Dictionary<string, ITexture2D[]> _frames = new();
        private readonly WorldMapFlight _flight = new();
        private readonly Material _regionMaterial;
        private readonly RawImage _spirit;
        private readonly Button _exit;
        private readonly TextMeshProUGUI _caption;
        private readonly CanvasGroup _group;
        private readonly GameResourceProvider _resources;
        private readonly NativeMenuArt _art;
        private readonly int _initialRegion;
        private GameObject _dialog;
        private Button _dialogDefaultButton;
        private GameObject _selectionBeforeDialog;
        private Vector2 _offset;
        private float _elapsed;
        private bool _disposed;

        internal bool IsFlying => _flight.IsFlying;
        internal bool HasDialog => _dialog != null;

        internal WorldMapView(GameResourceProvider resources, TMP_FontAsset font, EventSystem events,
            Dictionary<int, int> states, HashSet<int> newRegions, string city,
            Func<bool> mouseActive, bool selectWithNavigation, Action<int> select, Action<int> arrive, Action close)
        {
            _resources = resources;
            _art = new NativeMenuArt(resources);
            _font = font;
            _events = events;
            _states = states;
            _newRegions = newRegions;
            _mouseActive = mouseActive;
            _select = select;
            _arrive = arrive;
            _close = close;
            _root = new GameObject("World map", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            _root.transform.SetParent(Pal3.Instance.transform, false);
            _canvas = _root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            _scaler = _root.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            _group = _root.GetComponent<CanvasGroup>();
            try
            {
                var black = Rect("Letterbox", _root.transform, Vector2.zero, Vector2.zero);
                black.anchorMin = Vector2.zero;
                black.anchorMax = Vector2.one;
                black.gameObject.AddComponent<Image>().color = Color.black;
                _viewport = Rect("Map viewport", _root.transform, WorldMapDefinition.ViewSize, Vector2.zero);
                _viewport.anchorMin = _viewport.anchorMax = _viewport.pivot = Vector2.one * .5f;
                _viewport.gameObject.AddComponent<RectMask2D>();
                _viewport.gameObject.AddComponent<Image>().color = Color.black;
                _viewport.gameObject.AddComponent<WorldMapPanSurface>().View = this;
                _map = Rect("Map art", _viewport, WorldMapDefinition.MapSize, Vector2.zero);
                BuildBackground();
                _regionMaterial = new Material(Shader.Find("Pal3/WorldMap"));
                foreach (WorldMapRegion region in WorldMapDefinition.Regions.Where(region => region.Texture != null))
                    BuildRegion(region);
                foreach (string direction in new[] { "LU", "RU", "LD", "RD" })
                    _frames[direction] = new[] { Load($"Spirit_{direction}0.tga"), Load($"Spirit_{direction}1.tga") };
                _spirit = Picture("Flying spirit", _map, new Rect(0, 0, 64, 64), _frames["LU"][0]);
                _exit = TextButton("关闭", _viewport, new Rect(708, 10, 80, 34), _close);
                _caption = Text("Region name", _viewport, new Rect(16, 561, 580, 30), "", 21);
                _caption.color = new Color(1, .95f, .75f);
                _caption.raycastTarget = false;
                _initialRegion = WorldMapDefinition.FindCity(city);
                _flight.Place(_initialRegion);
                if (_initialRegion >= 0)
                    _offset = WorldMapDefinition.Reveal(Vector2.zero, WorldMapDefinition.Regions[_initialRegion].Bounds);
                Refresh();
                Fit();
                ApplyPositions();
                if (selectWithNavigation)
                    RestoreNavigationFocus();
                else
                    _events.SetSelectedGameObject(null);
                _root.AddComponent<WorldMapViewDriver>().View = this;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private ITexture2D Load(string name)
        {
            var provider = _resources.CreateTextureResourceProvider(FileConstants.UIFolderVirtualPath + "BigMap\\", useCache: false, usage: TextureUsage.Sprite);
            ITexture2D texture = provider.GetTexture(name) ?? throw new InvalidOperationException("Missing world map texture: " + name);
            texture.SetWrapMode(Engine.Core.Abstraction.WrapMode.Clamp);
            _textures.Add(texture);
            return texture;
        }

        private void BuildBackground()
        {
#if PAL3
            for (int tile = 0; tile < 24; tile++)
                Picture("Map tile " + tile, _map, new Rect(tile % 6 * 256, tile / 6 * 256, 256, 256), Load($"Map\\BigMap{tile}.tga"));
#elif PAL3A
            Picture("Map background", _map, new Rect(0, 0, 800, 600), Load("Map\\dadituditu-x.tga"));
#endif
        }

        private void BuildRegion(WorldMapRegion region)
        {
            ITexture2D texture = Load("Element\\" + region.Texture);
            RectTransform rect = Rect(WorldMapConstants.WorldMapRegions[region.Id], _map, region.Bounds.size, region.Bounds.position);
            var graphic = rect.gameObject.AddComponent<WorldMapRegionGraphic>();
            graphic.texture = texture.NativeObject as Texture;
            graphic.uvRect = new Rect(0, 0, region.Bounds.width / texture.Width, region.Bounds.height / texture.Height);
            graphic.material = _regionMaterial;
            graphic.Pixels = texture;
            graphic.View = this;
            graphic.Region = region.Id;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = graphic;
            var colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(0, 0, 0, 1);
            colors.highlightedColor = colors.selectedColor = region.Highlight;
            colors.pressedColor = new Color(10 / 255f, 10 / 255f, 10 / 255f);
            colors.disabledColor = colors.normalColor;
            colors.fadeDuration = 0;
            button.colors = colors;
            button.onClick.AddListener(() => _select(region.Id));
            _buttons.Add(region.Id, button);
        }

        internal void Refresh()
        {
            foreach ((int id, Button button) in _buttons)
            {
                button.gameObject.SetActive(_states.GetValueOrDefault(id) > 0);
                button.interactable = !IsFlying;
                Navigation navigation = button.navigation;
                navigation.mode = Navigation.Mode.Explicit;
                Button Neighbor(Vector2 direction)
                {
                    int next = WorldMapDefinition.Neighbor(id, direction, candidate => _states.GetValueOrDefault(candidate) > 0 && _buttons.ContainsKey(candidate));
                    return _buttons.GetValueOrDefault(next) ?? _exit;
                }
                navigation.selectOnLeft = Neighbor(Vector2.left);
                navigation.selectOnRight = Neighbor(Vector2.right);
                navigation.selectOnUp = Neighbor(Vector2.down); // Map coordinates grow downwards.
                navigation.selectOnDown = Neighbor(Vector2.up);
                button.navigation = navigation;
            }
            Button first = _buttons.Values.FirstOrDefault(button => button.gameObject.activeSelf);
            if (_exit != null)
            {
                Navigation navigation = _exit.navigation;
                navigation.mode = Navigation.Mode.Explicit;
                navigation.selectOnLeft = navigation.selectOnDown = first;
                navigation.selectOnRight = navigation.selectOnUp = first;
                _exit.navigation = navigation;
            }
        }

        internal void RestoreNavigationFocus()
        {
            GameObject scope = _dialog != null ? _dialog : _root;
            GameObject selected = _events.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(scope.transform) &&
                selected.TryGetComponent(out Button current) && IsUsableFocus(current))
                return;

            Button initial = _dialogDefaultButton;
            if (initial == null && !IsFlying)
            {
                initial = _buttons.GetValueOrDefault(_initialRegion);
                if (!IsUsableFocus(initial))
                    initial = _buttons.Values.FirstOrDefault(IsUsableFocus);
            }

            _events.SetSelectedGameObject((initial ?? _exit).gameObject);
        }

        private static bool IsUsableFocus(Button button) => button != null && button.isActiveAndEnabled && button.IsInteractable();

        internal void FocusRegion(int region, bool reveal)
        {
            if (_dialog != null || IsFlying)
                return;
            _caption.text = WorldMapConstants.WorldMapRegions[region];
            if (reveal)
            {
                _offset = WorldMapDefinition.Reveal(_offset, WorldMapDefinition.Regions[region].Bounds);
                ApplyPositions();
            }
        }

        internal void BeginFlight(int region)
        {
            DismissDialog();
            _flight.Begin(region);
            Refresh();
            _events.SetSelectedGameObject(_exit.gameObject);
        }

        internal bool DismissDialog()
        {
            if (_dialog == null)
                return false;
            _dialog.SetActive(false);
            Object.Destroy(_dialog);
            _dialog = null;
            _dialogDefaultButton = null;
            _events.SetSelectedGameObject(_selectionBeforeDialog != null && _selectionBeforeDialog.activeInHierarchy
                ? _selectionBeforeDialog : _exit.gameObject);
            return true;
        }

        internal void ShowDialog(string message, Action confirm = null)
        {
            DismissDialog();
            _selectionBeforeDialog = _events.currentSelectedGameObject;
            RectTransform blocker = Rect("Travel confirmation", _viewport, WorldMapDefinition.ViewSize, Vector2.zero);
            blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .35f);
            _dialog = blocker.gameObject;
            var box = Rect("Dialog", blocker, new Vector2(360, 156), new Vector2(220, 182));
            NativeMenuSkin.Frame(box, _art);
            Text("Question", box, new Rect(24, 16, 312, 64), message, 22).alignment = TextAlignmentOptions.Center;
            Button first;
            if (confirm != null)
            {
                first = TextButton("确定", box, new Rect(38, 92, 124, 44), confirm);
                var cancel = TextButton("取消", box, new Rect(198, 92, 124, 44), () => DismissDialog());
                Link(first, cancel);
            }
            else
                first = TextButton("确定", box, new Rect(118, 92, 124, 44), () => DismissDialog());
            _dialogDefaultButton = first;
            _events.SetSelectedGameObject(first.gameObject);
        }

        private static void Link(Button first, Button second)
        {
            var navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = second, selectOnRight = second };
            first.navigation = navigation;
            navigation.selectOnLeft = navigation.selectOnRight = first;
            second.navigation = navigation;
        }

        internal void Pan(Vector2 delta)
        {
            if (IsFlying || HasDialog)
                return;
            _offset = WorldMapDefinition.ClampOffset(_offset + delta);
            ApplyPositions();
        }

        internal void Tick(float delta)
        {
            if (_disposed)
                return;
            Fit();
            _elapsed += delta;
            if (!HasDialog && !IsFlying)
            {
                Vector2 pan = Gamepad.current?.rightStick.ReadValue() ?? Vector2.zero;
                pan.y = -pan.y;
                if (Keyboard.current is { } keys)
                    pan += new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                        (keys.sKey.isPressed ? 1 : 0) - (keys.wKey.isPressed ? 1 : 0));
                if (_mouseActive() && Mouse.current is { } mouse &&
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, mouse.position.ReadValue(), null, out Vector2 local) &&
                    new Rect(-400, -300, 800, 600).Contains(local))
                {
                    if (Mathf.Abs(local.x) > 380)
                        pan.x += Mathf.Sign(local.x);
                    if (Mathf.Abs(local.y) > 280)
                        pan.y -= Mathf.Sign(local.y);
                }
                Pan(pan * (240 * delta));
            }
            bool arrived = _flight.Step(delta);
            _spirit.texture = _frames[_flight.Direction][(int)(_elapsed * WorldMapFlight.FramesPerSecond) % 2].NativeObject as Texture;
            ApplyPositions();
            float blink = _elapsed < 1.7f ? Mathf.PingPong(_elapsed * 600, 255) / 255 : 1;
            foreach ((int id, Button button) in _buttons)
                button.targetGraphic.canvasRenderer.SetAlpha(_newRegions.Contains(id) ? blink : 1);
            if (_elapsed >= 1.7f)
                _newRegions.Clear();
            if (arrived)
                _arrive(_flight.Destination);
        }

        private void Fit()
        {
            Rect safe = Screen.safeArea;
            float scale = Mathf.Max(.01f, Mathf.Min(safe.width / 800, safe.height / 600));
            _scaler.scaleFactor = scale;
            _viewport.anchoredPosition = (safe.center - new Vector2(Screen.width, Screen.height) * .5f) / scale;
        }

        private void ApplyPositions()
        {
            _map.anchoredPosition = new Vector2(-_offset.x, _offset.y);
            _spirit.rectTransform.anchoredPosition = new Vector2((int)_flight.Position.x, -(int)_flight.Position.y);
        }

        private RawImage Picture(string name, Transform parent, Rect bounds, ITexture2D texture)
        {
            var image = Rect(name, parent, bounds.size, bounds.position).gameObject.AddComponent<RawImage>();
            image.texture = texture.NativeObject as Texture;
            image.uvRect = new Rect(0, 0, bounds.width / texture.Width, bounds.height / texture.Height);
            image.raycastTarget = false;
            return image;
        }

        private TextMeshProUGUI Text(string name, Transform parent, Rect bounds, string value, int size)
        {
            var label = Rect(name, parent, bounds.size, bounds.position).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = size;
            label.text = value;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            return label;
        }

        private Button TextButton(string text, Transform parent, Rect bounds, Action clicked)
        {
            var rect = Rect(text, parent, bounds.size, bounds.position);
            rect.gameObject.AddComponent<Image>();
            var button = rect.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() => clicked());
            Text(text, rect, new Rect(Vector2.zero, bounds.size), text, 21).alignment = TextAlignmentOptions.Center;
            NativeMenuSkin.ApplyButton(button, _art);
            return button;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 size, Vector2 position)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.sizeDelta = size;
            rect.anchoredPosition = new Vector2(position.x, -position.y);
            return rect;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _art.Dispose();
            _flight.Cancel();
            if (_group != null)
                _group.interactable = _group.blocksRaycasts = false;
            if (_root != null)
            {
                if (_events.currentSelectedGameObject != null && _events.currentSelectedGameObject.transform.IsChildOf(_root.transform))
                    _events.SetSelectedGameObject(null);
                _root.SetActive(false);
                Object.Destroy(_root);
            }
            foreach (ITexture2D texture in _textures)
                texture.Destroy();
            _textures.Clear();
            if (_regionMaterial != null)
                Object.Destroy(_regionMaterial);
        }
    }

    internal sealed class WorldMapViewDriver : MonoBehaviour
    {
        internal WorldMapView View;

        private void Update() => View?.Tick(Time.unscaledDeltaTime);
    }

    internal class WorldMapPanSurface : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal WorldMapView View;

        public void OnBeginDrag(PointerEventData data)
        {
        }

        public void OnEndDrag(PointerEventData data)
        {
        }

        public void OnDrag(PointerEventData data)
        {
            float scale = GetComponentInParent<Canvas>().scaleFactor;
            View.Pan(new Vector2(-data.delta.x, data.delta.y) / scale);
        }
    }

    internal sealed class WorldMapRegionGraphic : RawImage, ICanvasRaycastFilter, ISelectHandler, IPointerEnterHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal ITexture2D Pixels;
        internal WorldMapView View;
        internal int Region;

        public bool IsRaycastLocationValid(Vector2 point, Camera camera)
        {
            if (Pixels == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, point, camera, out Vector2 local))
                return false;
            int x = (int)local.x;
            int y = (int)(rectTransform.rect.height + local.y);
            return x >= 0 && y >= 0 && x < rectTransform.rect.width && y < rectTransform.rect.height && Pixels.GetPixel(x, y).a >= 6 / 255f;
        }

        // Pointer presses also select buttons; keep their hit target still until release.
        public void OnSelect(BaseEventData data) => View.FocusRegion(Region, reveal: data is not PointerEventData);

        public void OnPointerEnter(PointerEventData data) => View.FocusRegion(Region, reveal: false);

        public void OnBeginDrag(PointerEventData data)
        {
        }

        public void OnEndDrag(PointerEventData data)
        {
        }

        public void OnDrag(PointerEventData data)
        {
            float scale = GetComponentInParent<Canvas>().scaleFactor;
            View.Pan(new Vector2(-data.delta.x, data.delta.y) / scale);
        }
    }
}

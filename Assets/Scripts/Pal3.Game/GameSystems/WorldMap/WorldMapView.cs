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
    using Engine.Services;
    using State;
    using TMPro;
    using UI;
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
        private readonly MenuHighlightGroup _regions = new();
        private readonly MenuHighlightGroup _answers = new(fixedLayout: true);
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
        private Action _dialogAnswerAccepted;
        private Vector2 _offset;
        private (int Region, int Frame)? _revealedRegion;
        private float _elapsed;
        private float _blinkElapsed;
#if PAL3A
        private CanvasGroup _dialogInputLock;
        private double _dialogElapsed;
#endif
        private bool _disposed;

        internal bool IsFlying => _flight.IsFlying;
        internal bool HasDialog => _dialog != null;
#if PAL3A
        internal bool IsDialogInputLocked => _dialogInputLock != null;
#endif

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
                var surface = _viewport.gameObject.AddComponent<WorldMapPanSurface>();
                surface.View = this;
                surface.Highlights = _regions;
                _viewport.gameObject.AddComponent<MenuPressMonitor>().Group = _regions;
                _map = Rect("Map art", _viewport, WorldMapDefinition.MapSize, Vector2.zero);
                BuildBackground();
                _regionMaterial = new Material(Shader.Find("Pal3/WorldMap"));
                foreach (WorldMapRegion region in WorldMapDefinition.Regions.Where(region => region.Texture != null))
                    BuildRegion(region);
                foreach (string direction in new[] { "LU", "RU", "LD", "RD" })
                    _frames[direction] = new[] { Load($"Spirit_{direction}0.tga"), Load($"Spirit_{direction}1.tga") };
                _spirit = Picture("Flying spirit", _map, new Rect(0, 0, 64, 64), _frames["LU"][0]);
                _exit = TextButton("关闭", _viewport, new Rect(708, 10, 80, 34), _close);
                MenuHighlight.Attach(_exit, _regions);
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
            button.onClick.AddListener(() =>
            {
                if (_disposed || HasDialog || IsFlying || !CanAcceptInput() || !IsUsableFocus(button))
                    return;
                // Panning keeps the old selection. Reveal it before allowing
                // travel, including when navigation just restored that focus.
                if (!IsRegionVisible(region.Id))
                {
                    FocusRegion(region.Id, reveal: true);
                    return;
                }
                if (_revealedRegion != (region.Id, Time.frameCount))
                    _select(region.Id);
            });
            MenuHighlight.Attach(button, _regions, lit =>
            {
                if (lit)
                    FocusRegion(region.Id, reveal: false);
            });
            _buttons.Add(region.Id, button);
        }

        internal void Refresh()
        {
            if (_disposed)
                return;
            foreach ((int id, Button button) in _buttons)
            {
                button.gameObject.SetActive(_states.GetValueOrDefault(id) > 0);
                button.interactable = !IsFlying && !HasDialog;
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
                _exit.interactable = !IsFlying && !HasDialog;
                Navigation navigation = _exit.navigation;
                navigation.mode = Navigation.Mode.Explicit;
                navigation.selectOnLeft = navigation.selectOnDown = first;
                navigation.selectOnRight = navigation.selectOnUp = first;
                _exit.navigation = navigation;
            }
        }

        internal void RestoreNavigationFocus()
        {
            if (IsFlying)
            {
                _events.SetSelectedGameObject(null);
                return;
            }

            (HasDialog ? _answers : _regions).ResumeNavigation();
            GameObject scope = _dialog != null ? _dialog : _root;
            GameObject selected = _events.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(scope.transform) &&
                selected.TryGetComponent(out Button current) && IsUsableFocus(current))
                return;

            Button initial = _dialogDefaultButton;
            if (initial == null)
            {
                initial = _buttons.GetValueOrDefault(_initialRegion);
                if (!IsUsableFocus(initial))
                    initial = _buttons.Values.FirstOrDefault(IsUsableFocus);
            }

            _events.SetSelectedGameObject((initial ?? _exit).gameObject);
        }

        private static bool IsUsableFocus(Button button) => button != null && button.isActiveAndEnabled && button.IsInteractable();

        private bool CanAcceptInput()
        {
            GameStateManager state = ServiceLocator.GetExisting<GameStateManager>();
            return state == null || !state.IsDebugging && state.GetCurrentState() == GameState.UI;
        }

        private bool IsRegionVisible(int region) =>
            new Rect(_offset, WorldMapDefinition.ViewSize).Overlaps(WorldMapDefinition.Regions[region].Bounds);

        internal void FocusRegion(int region, bool reveal)
        {
            if (_dialog != null || IsFlying || !CanAcceptInput())
                return;
            _caption.text = WorldMapConstants.WorldMapRegions[region];
            if (reveal)
            {
                if (!IsRegionVisible(region))
                    _revealedRegion = (region, Time.frameCount);
                _offset = WorldMapDefinition.Reveal(_offset, WorldMapDefinition.Regions[region].Bounds);
                ApplyPositions();
            }
        }

        internal void BeginFlight(int region)
        {
            DismissDialog();
            _regions.Presses.CancelPress();
            _flight.Begin(region);
            Refresh();
            _events.SetSelectedGameObject(null);
        }

        internal bool DismissDialog()
        {
            if (_disposed || _dialog == null)
                return false;
            GameObject previousSelection = _selectionBeforeDialog;
            _dialog.SetActive(false);
            Object.Destroy(_dialog);
            _dialog = null;
#if PAL3A
            _dialogInputLock = null;
#endif
            _dialogDefaultButton = null;
            _selectionBeforeDialog = null;
            _dialogAnswerAccepted = null;
            Refresh();
            if (previousSelection != null && previousSelection.transform.IsChildOf(_root.transform) &&
                previousSelection.TryGetComponent(out Button previousButton) && IsUsableFocus(previousButton))
                _events.SetSelectedGameObject(previousSelection);
            else
                RestoreNavigationFocus();
            return true;
        }

        internal bool CancelDialog()
        {
            if (_disposed || _dialog == null)
                return false;
#if PAL3A
            // Consume early Back presses as well, so the map underneath cannot close.
            if (IsDialogInputLocked)
                return true;
#endif
            _dialogAnswerAccepted?.Invoke();
            return DismissDialog();
        }

        internal void ShowDialog(string message, Action confirm = null, Action answerAccepted = null)
        {
            if (_disposed || !_root.activeInHierarchy)
                return;
            // Resolve all seven images before choosing a layout. Missing art is compatible;
            // malformed artwork or actual construction failures still propagate to the owner.
            Sprite[] artwork = TryGetDialogArtwork(out string missingArtwork);
            DismissDialog();
            _regions.Presses.CancelPress();
            _selectionBeforeDialog = _events.currentSelectedGameObject;
            RectTransform blocker = Rect("Travel confirmation", _viewport, WorldMapDefinition.ViewSize, Vector2.zero);
            blocker.gameObject.SetActive(false);
            try
            {
                blocker.gameObject.AddComponent<MenuPressMonitor>().Group = _answers;
                blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .35f);
                Action acceptedConfirm = confirm == null ? null : () =>
                {
                    answerAccepted?.Invoke();
                    confirm();
                };
                Button first = artwork != null
                    ? BuildNativeDialog(blocker, message, acceptedConfirm, artwork)
                    : BuildCompatibleDialog(blocker, message, acceptedConfirm, missingArtwork);
                if (confirm == null)
                {
                    MenuHighlight.Attach(first, _answers);
                    first.navigation = new Navigation { mode = Navigation.Mode.None };
                }
                _dialog = blocker.gameObject;
                _dialogDefaultButton = first;
                _dialogAnswerAccepted = confirm != null ? answerAccepted : null;
#if PAL3A
                _dialogInputLock = blocker.gameObject.AddComponent<CanvasGroup>();
                _dialogInputLock.interactable = false;
                _dialogElapsed = -1;
#endif
                blocker.gameObject.SetActive(true);
                Refresh();
                _events.SetSelectedGameObject(first.gameObject);
            }
            catch
            {
                blocker.gameObject.SetActive(false);
                Object.Destroy(blocker.gameObject);
                _dialog = null;
#if PAL3A
                _dialogInputLock = null;
#endif
                _dialogDefaultButton = null;
                _selectionBeforeDialog = null;
                _dialogAnswerAccepted = null;
                Refresh();
                RestoreNavigationFocus();
                throw;
            }
        }

        private Sprite[] TryGetDialogArtwork(out string missingArtwork)
        {
            const string folder = @"ui\GameMainUI\MUIDialog\Normal\";
            string[] names = { "DlgBackground.tga", "Yes0.tga", "Yes1.tga", "Yes2.tga", "No0.tga", "No1.tga", "No2.tga" };
            foreach (string name in names)
            {
                if (!_art.Contains(folder + name))
                {
                    missingArtwork = folder + name;
                    return null;
                }
            }
            var artwork = new Sprite[names.Length];
            for (int index = 0; index < names.Length; index++)
            {
                artwork[index] = _art.Get(folder + names[index], 0);
                if (artwork[index] == null)
                {
                    missingArtwork = folder + names[index];
                    return null;
                }
            }
            missingArtwork = null;
            return artwork;
        }

        private Button BuildNativeDialog(Transform parent, string message, Action confirm, Sprite[] artwork)
        {
#if PAL3
            Rect bounds = new(250, 200, 308, 109);
            Rect textBounds = new(14, 14, 280, 49);
            Rect yesBounds = new(26, 77, 90, 26);
            Rect noBounds = new(192, 77, 90, 26);
            Rect singleBounds = new(109, 77, 90, 26);
            Color textColor = new Color32(31, 251, 255, 255);
            float dualHitShift = 0;
#elif PAL3A
            Rect bounds = new(250, 200, 256, 128);
            Rect textBounds = new(14, 14, 228, 68);
            Rect yesBounds = new(26, 98, 90, 25);
            Rect noBounds = new(140, 98, 90, 25);
            Rect singleBounds = new(83, 98, 90, 25);
            Color textColor = Color.white;
            float dualHitShift = 5;
#endif
            RectTransform box = Rect("Dialog", parent, bounds.size, bounds.position);
            Image background = Rect("Native dialog background", box, bounds.size, Vector2.zero).gameObject.AddComponent<Image>();
            background.sprite = artwork[0];
            background.type = Image.Type.Simple;
            background.color = Color.white;
            background.raycastTarget = false;
            TextMeshProUGUI question = Text("Question", box, textBounds, message, 16);
            question.alignment = TextAlignmentOptions.Center;
            question.color = textColor;
            question.margin = Vector4.zero;
            if (confirm != null)
            {
                Button yes = NativeDialogButton("确定", box, yesBounds, -dualHitShift, artwork[1], artwork[2], artwork[3], confirm);
                Button no = NativeDialogButton("取消", box, noBounds, dualHitShift, artwork[4], artwork[5], artwork[6], () => CancelDialog());
                Link(yes, no);
                return yes;
            }
            // PAL3 keeps the existing accessible single confirmation using common DLG_YES art;
            // its original map MSGBOX had no button. PAL3A's single Yes is native.
            return NativeDialogButton("确定", box, singleBounds, 0, artwork[1], artwork[2], artwork[3], () => DismissDialog());
        }

        private Button NativeDialogButton(string name, Transform parent, Rect visualBounds, float hitShift,
            Sprite normal, Sprite highlighted, Sprite pressed, Action clicked)
        {
            Vector2 hitSize = new(124, 44);
            Vector2 hitPosition = visualBounds.center - hitSize * .5f + new Vector2(hitShift, 0);
            RectTransform hit = Rect(name, parent, hitSize, hitPosition);
            Image target = hit.gameObject.AddComponent<Image>();
            target.color = Color.clear;
            target.raycastTarget = true;
            Image visual = Rect("Native visual", hit, visualBounds.size, visualBounds.position - hitPosition).gameObject.AddComponent<Image>();
            visual.sprite = normal;
            visual.type = Image.Type.Simple;
            visual.color = Color.white;
            visual.raycastTarget = false;
            Button button = hit.gameObject.AddComponent<MenuHighlightButton>();
            button.targetGraphic = visual;
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                highlightedSprite = highlighted,
                selectedSprite = highlighted,
                pressedSprite = pressed,
                disabledSprite = normal,
            };
            button.onClick.AddListener(() =>
            {
                if (!_disposed && CanAcceptInput() && IsUsableFocus(button))
                    clicked();
            });
            return button;
        }

        private Button BuildCompatibleDialog(Transform parent, string message, Action confirm, string missingArtwork)
        {
            var box = Rect("Dialog (compatible art missing: " + missingArtwork + ")", parent,
                new Vector2(360, 156), new Vector2(220, 182));
            NativeMenuSkin.Frame(box, _art);
            Text("Question", box, new Rect(24, 16, 312, 64), message, 22).alignment = TextAlignmentOptions.Center;
            if (confirm != null)
            {
                Button yes = TextButton("确定", box, new Rect(38, 92, 124, 44), confirm);
                Button no = TextButton("取消", box, new Rect(198, 92, 124, 44), () => CancelDialog());
                Link(yes, no);
                return yes;
            }
            return TextButton("确定", box, new Rect(118, 92, 124, 44), () => DismissDialog());
        }

        private void Link(Button first, Button second)
        {
            MenuHighlight.Attach(first, _answers);
            MenuHighlight.Attach(second, _answers);
            var navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = second,
                selectOnRight = second,
                selectOnUp = first,
                selectOnDown = first,
            };
            first.navigation = navigation;
            navigation.selectOnLeft = navigation.selectOnRight = first;
            navigation.selectOnUp = navigation.selectOnDown = second;
            second.navigation = navigation;
        }

        internal bool CanPan => !_disposed && !IsFlying && !HasDialog && CanAcceptInput();

        internal void Pan(Vector2 delta)
        {
            if (!CanPan)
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
#if PAL3A
            if (_dialogInputLock != null)
            {
                // 0x49BE69 -> 0x4509E8 samples GetTickCount on the first update,
                // then requires a whole-millisecond difference strictly greater than 600.
                _dialogElapsed = _dialogElapsed < 0 ? 0 : _dialogElapsed + delta;
                // Compare at the precision of the supplied deltas (e.g. 60 x .01f + .001f).
                if ((float)_dialogElapsed >= .601f)
                {
                    _dialogInputLock.interactable = true;
                    _dialogInputLock = null;
                }
            }
#endif
            if (!CanAcceptInput())
            {
                _regions.Presses.CancelPress();
                _answers.Presses.CancelPress();
            }
            else if (!HasDialog && !IsFlying)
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
            // UIBigMap::UpdateAlpha (PAL3A 0x44F21C) runs two rises and one fall, ten alpha units
            // per update. Keep the existing 60 Hz UI rate independent of rendering.
            if (!HasDialog)
                _blinkElapsed += delta;
            int step = Mathf.FloorToInt(_blinkElapsed * 60);
            if (step >= 78)
                _newRegions.Clear();
            float blink = Mathf.Clamp01((step is >= 26 and < 52 ? 255 - (step - 26) * 10 : step % 52 * 10) / 255f);
            foreach ((int id, Button button) in _buttons)
                button.targetGraphic.canvasRenderer.SetAlpha(_newRegions.Contains(id) ? blink : 1);
            if (arrived)
                _arrive(_flight.Destination);
        }

        internal void RestartRegionBlink() => _blinkElapsed = 0;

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
            button.onClick.AddListener(() =>
            {
                if (!_disposed && CanAcceptInput() && IsUsableFocus(button))
                    clicked();
            });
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
            _dialog = null;
#if PAL3A
            _dialogInputLock = null;
#endif
            _dialogDefaultButton = null;
            _selectionBeforeDialog = null;
            _dialogAnswerAccepted = null;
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

    internal sealed class WorldMapPanSurface : MonoBehaviour, IMenuPressSurface, IInitializePotentialDragHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal WorldMapView View;
        internal MenuHighlightGroup Highlights;

        bool IMenuPressSurface.CanTakePress(MenuHighlightGroup group) =>
            isActiveAndEnabled && Highlights == group && View.CanPan;

        public void OnInitializePotentialDrag(PointerEventData data)
        {
            // Dialogs share this viewport. Their gestures cannot turn into
            // map pans when another finger dismisses the dialog.
            if (data.button == PointerEventData.InputButton.Left && !Highlights.Presses.PrepareDrag(this, data))
                data.pointerDrag = null;
        }

        public void OnBeginDrag(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && View.CanPan && Highlights.Presses.CanBeginDrag(this, data))
                Highlights.Presses.BeginPress(this, data, null);
        }

        public void OnDrag(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || !Highlights.Presses.CanDrag(this, data))
                return;
            float scale = GetComponentInParent<Canvas>().scaleFactor;
            View.Pan(new Vector2(-data.delta.x, data.delta.y) / scale);
        }

        private void OnDisable() => Highlights?.Presses.CancelPress(this);

        public void OnEndDrag(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left)
                Highlights.Presses.EndPress(this, data);
        }
    }

    // The parent pan surface must own drags. Sharing the drag and press
    // target allows the UI module to click a region after a completed pan.
    internal sealed class WorldMapRegionGraphic : RawImage, ICanvasRaycastFilter, ISelectHandler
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
        public void OnSelect(BaseEventData data)
        {
            if (data is PointerEventData pointer && TryGetComponent(out MenuHighlight item) && !item.CanFocus(pointer))
                return;
            View.FocusRegion(Region, reveal: data is not PointerEventData);
        }
    }
}

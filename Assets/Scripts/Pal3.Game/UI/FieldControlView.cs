// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Data;
    using NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal sealed class FieldControlView : IDisposable
    {
        private readonly NativeMenuArt _art;
        private readonly Canvas _touchCanvas;
        private readonly Canvas _roleCanvas;
        private readonly GraphicRaycaster _touchRaycaster;
        private readonly GraphicRaycaster _roleRaycaster;
        private readonly Image _roleBackground;
        private readonly Image _health;
        private readonly Image _magic;
        private readonly RectTransform _movementArea;
        private readonly FloatingJoystickSkin _joystickSkin;
        private int _actor = -1;
        private Vector2Int _screenSize;
        private Vector2 _touchSize;
        private Vector2 _roleSize;
        private Rect _safeArea;

        internal FloatingJoystick Joystick
        {
            get;
        }

        internal FieldTouchInteractionArea InteractionArea
        {
            get;
        }

        internal Button MenuButton
        {
            get;
        }

        internal bool TouchVisible => _touchCanvas.enabled;

        internal FieldControlView(GameResourceProvider resources, Canvas touchCanvas)
        {
            _art = new NativeMenuArt(resources);
            _touchCanvas = touchCanvas;
            _touchCanvas.sortingOrder = 1000;
            _touchRaycaster = _touchCanvas.GetComponent<GraphicRaycaster>();
            ConfigureScaler(_touchCanvas.GetComponent<CanvasScaler>());
            Image zone = CreateImage("Floating movement area", _touchCanvas.transform, null, Vector2.zero);
            _movementArea = zone.rectTransform;
            _movementArea.anchorMin = Vector2.zero;
            _movementArea.anchorMax = new Vector2(.5f, 1);
            _movementArea.offsetMin = _movementArea.offsetMax = Vector2.zero;
            zone.color = Color.clear;
            zone.raycastTarget = true;
            zone.gameObject.SetActive(false);
            _joystickSkin = new FloatingJoystickSkin(_art);
            Image surface = CreateImage("Joystick origin", zone.transform, _joystickSkin.Ring, new Vector2(140, 140));
            Image trail = CreateImage("Joystick direction", surface.transform, _joystickSkin.Trail, Vector2.zero);
            trail.rectTransform.pivot = new Vector2(.5f, 0);
            Image glow = CreateImage("Joystick glow", surface.transform, _joystickSkin.Glow, new Vector2(68, 68));
            Image handle = CreateImage("Joystick thumb", surface.transform, _joystickSkin.Knob, new Vector2(34, 36));
            handle.preserveAspect = true;
            Joystick = zone.gameObject.AddComponent<FloatingJoystick>();
            Joystick.Initialize(surface.rectTransform, handle.rectTransform, glow.rectTransform, trail.rectTransform);
            Image interaction = CreateImage("Field interaction area", _touchCanvas.transform, null, Vector2.zero);
            interaction.rectTransform.anchorMin = new Vector2(.5f, 0);
            interaction.rectTransform.anchorMax = Vector2.one;
            interaction.rectTransform.offsetMin = interaction.rectTransform.offsetMax = Vector2.zero;
            interaction.color = Color.clear;
            interaction.raycastTarget = true;
            InteractionArea = interaction.gameObject.AddComponent<FieldTouchInteractionArea>();
            var role = new GameObject("Scene role HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            role.transform.SetParent(_touchCanvas.transform.parent, false);
            role.layer = _touchCanvas.gameObject.layer;
            _roleCanvas = role.GetComponent<Canvas>();
            _roleCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _roleCanvas.sortingOrder = 1002;
            _roleRaycaster = role.GetComponent<GraphicRaycaster>();
            ConfigureScaler(role.GetComponent<CanvasScaler>());
            Sprite background = _art.Get("ui/scene/face/bk.tga", 1);
            _roleBackground = CreateImage("Role menu", role.transform, background,
                background != null ? background.rect.size : new Vector2(76, 90));
            _roleBackground.raycastTarget = true;
            MenuButton = _roleBackground.gameObject.AddComponent<Button>();
            MenuButton.navigation = new Navigation { mode = Navigation.Mode.None };
            Image face = CreateImage("Current role", _roleBackground.transform, null, new Vector2(64, 64));
            face.rectTransform.anchorMin = face.rectTransform.anchorMax = Vector2.up;
            face.rectTransform.pivot = Vector2.up;
#if PAL3
            face.rectTransform.anchoredPosition = new Vector2(15, -4);
#elif PAL3A
            face.rectTransform.anchoredPosition = new Vector2(17, -5);
#endif
            MenuButton.targetGraphic = face;
            MenuButton.transition = Selectable.Transition.SpriteSwap;
            // Both releases pad the arc textures to 64x64. Position their visible pixels
            // against each variant's frame, rather than stretching the transparent storage area.
            // The native names map mp.tga to health and hp.tga to magic.
#if PAL3
            _health = CreateVital("Field health", "mp", new Vector2(5, 6));
            _magic = CreateVital("Field magic", "hp", new Vector2(5, 51));
#elif PAL3A
            _health = CreateVital("Field health", "mp", new Vector2(7, 8));
            _magic = CreateVital("Field magic", "hp", new Vector2(7, 54));
#endif
            SetVisible(false, false);
        }

        private Image CreateVital(string name, string art, Vector2 position)
        {
            Sprite sprite = _art.Get($"ui/scene/face/{art}.tga", 1);
            Image image = CreateImage(name, _roleBackground.transform, sprite,
                sprite != null ? sprite.rect.size : Vector2.zero);
            image.enabled = sprite != null;
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.up;
            image.rectTransform.pivot = Vector2.up;
            image.rectTransform.anchoredPosition = new Vector2(position.x, -position.y);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = 0;
            return image;
        }

        internal void SetVitals(int health, int maximumHealth, int magic, int maximumMagic)
        {
            _health.fillAmount = maximumHealth > 0 ? Mathf.Clamp01(health / (float)maximumHealth) : 0;
            _magic.fillAmount = maximumMagic > 0 ? Mathf.Clamp01(magic / (float)maximumMagic) : 0;
        }

        private static void ConfigureScaler(CanvasScaler scaler)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        }

        private static Image CreateImage(string name, Transform parent, Sprite sprite, Vector2 size)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.gameObject.layer = parent.gameObject.layer;
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.one * .5f;
            image.rectTransform.sizeDelta = size;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        internal void SetActor(int actor, string model)
        {
            if (_actor == actor)
                return;
            _actor = actor;
#if PAL3A
            int portrait = actor == 5 ? 2 : actor;
#elif PAL3
            int portrait = actor;
#endif
            string path = $"ui/scene/face/face{portrait}/face";
            var face = (Image)MenuButton.targetGraphic;
            Sprite native = _art.Get(path + "00.tga");
            face.sprite = native ?? (string.IsNullOrEmpty(model) ? null : _art.Get($"ROLE/{model}/{model}A.tga", 1));
            face.enabled = face.sprite != null;
            face.preserveAspect = native == null;
            MenuButton.spriteState = new SpriteState
            {
                highlightedSprite = _art.Get(path + "01.tga") ?? face.sprite,
                selectedSprite = _art.Get(path + "01.tga") ?? face.sprite,
                pressedSprite = _art.Get(path + "02.tga") ?? face.sprite,
            };
        }

        internal void SetVisible(bool scene, bool touch)
        {
            _roleCanvas.enabled = scene;
            _roleRaycaster.enabled = scene;
            MenuButton.interactable = scene;
            _touchCanvas.enabled = touch;
            _touchRaycaster.enabled = touch;
            // Keep the on-screen device registered after its first use. Removing it on a
            // profile change rebuilds UI pointer bindings, which can switch the profile again.
            if (touch && !_movementArea.gameObject.activeSelf)
                _movementArea.gameObject.SetActive(true);
            Joystick.SetInputEnabled(touch);
            InteractionArea.gameObject.SetActive(touch);
        }

        internal void UpdateLayout() => UpdateLayout(Screen.safeArea);

        internal void UpdateLayout(Rect safe)
        {
            var screenSize = new Vector2Int(Screen.width, Screen.height);
            if (safe.width <= 0f || safe.height <= 0f)
                safe = new Rect(0, 0, Screen.width, Screen.height);
            Vector2 touchSize = ((RectTransform)_touchCanvas.transform).rect.size;
            Vector2 roleSize = ((RectTransform)_roleCanvas.transform).rect.size;
            if (_screenSize == screenSize && _safeArea == safe && _touchSize == touchSize && _roleSize == roleSize)
                return;
            _screenSize = screenSize;
            _safeArea = safe;
            _touchSize = touchSize;
            _roleSize = roleSize;
            Joystick.Release();
            InteractionArea.Cancel();
            PlaceAtScreenPoint(_roleBackground.rectTransform, _roleCanvas,
                new Vector2(safe.xMax, safe.yMax), new Vector2(-_roleBackground.rectTransform.rect.width / 2,
                    -_roleBackground.rectTransform.rect.height / 2));
        }

        private static void PlaceAtScreenPoint(RectTransform rect, Canvas canvas, Vector2 screen, Vector2 offset)
        {
            var root = (RectTransform)canvas.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, null, out var point);
            rect.anchoredPosition = point - root.rect.center + offset;
        }

        internal bool IsOverMenu(Vector2 screenPoint) =>
            RectTransformUtility.RectangleContainsScreenPoint(_roleBackground.rectTransform, screenPoint);

        public void Dispose()
        {
            Object.Destroy(_movementArea.gameObject);
            Object.Destroy(InteractionArea.gameObject);
            Object.Destroy(_roleCanvas.gameObject);
            _joystickSkin.Dispose();
            _art.Dispose();
        }
    }
}

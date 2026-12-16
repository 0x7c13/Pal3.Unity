// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System;
    using System.Collections.Generic;
    using Data;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal sealed class NativeMinimapView : IDisposable
    {
        internal const float OpeningDuration = 1.15f;
#if PAL3
        private const float SafeLeftOffset = 0f;
        private static readonly Rect FrameBounds = new(36, 37, 182, 182);
        private static readonly Rect CompassBounds = new(4, 5, 61, 61);
        private static readonly Rect ProbeBounds = new(4, 5, 64, 64);
        private static readonly Vector2 CompassArtworkCenter = new(29, 29);
        private static readonly Vector2 ProbeArtworkCenter = new(30, 30);
        private static readonly Vector4 Insets = new(5, 5, 5, 10); // Left, bottom, right, top.
#elif PAL3A
        private const float SafeLeftOffset = 4f;
        private static readonly Rect FrameBounds = new(11, 11, 220, 220);
        private static readonly Rect CompassBounds = new(2, 2, 64, 74);
        private static readonly Rect ProbeBounds = new(2, 2, 64, 74);
        private static readonly Vector2 CompassArtworkCenter = new(32, 37);
        private static readonly Vector2 ProbeArtworkCenter = new(32, 37);
        private static readonly Vector4 Insets = new(15, 20, 15, 30);
#endif
        private readonly CanvasGroup _group;
        private readonly RectTransform _root;
        private readonly RectTransform _parent;
        private readonly Canvas _canvas;
        private readonly NativeMenuArt _art;
        private readonly List<GameObject> _owned = new();
        private readonly List<(GameObject Object, bool Active)> _legacyChildren = new();
        private readonly Image _mapImage;
        private readonly Transform _legacyImageParent;
        private readonly int _legacyImageSibling;
        private readonly RectTransform _frame;
        private readonly Image[] _frameParts = new Image[9];
        private readonly Rect[] _partBounds = new Rect[9];
        private readonly Image _compass;
        private readonly Image _role;
        private float _elapsed;
        private bool _expanded;
        private bool _available;
        private bool _disposed;

        internal RectTransform MapViewport
        {
            get;
        }

        internal Button Probe
        {
            get;
        }

        internal bool Expanded => _expanded;

        internal bool FullyOpen => _expanded && _elapsed >= OpeningDuration;

        internal float OpeningProgress => _expanded ? Mathf.Min(1f, _elapsed / OpeningDuration) : 0f;

        internal bool DrawMap => _available && _expanded && MapViewport.rect.width > 0f && MapViewport.rect.height > 0f;

        internal NativeMinimapView(GameResourceProvider resources, CanvasGroup group, Image mapImage, Action toggle)
        {
            _group = group;
            _root = (RectTransform)group.transform;
            _parent = (RectTransform)_root.parent;
            _canvas = _root.GetComponentInParent<Canvas>();
            _mapImage = mapImage;
            _legacyImageParent = mapImage.transform.parent;
            _legacyImageSibling = mapImage.transform.GetSiblingIndex();
            _art = new NativeMenuArt(resources);
            try
            {
                foreach (Transform child in _root)
                {
                    _legacyChildren.Add((child.gameObject, child.gameObject.activeSelf));
                    child.gameObject.SetActive(false);
                }
                _root.localRotation = Quaternion.identity;
                _root.anchorMin = _root.anchorMax = Vector2.one * .5f;
                _root.pivot = Vector2.one * .5f;
                _root.sizeDelta = new Vector2(800, 600);
                _frame = Rect("Native minimap frame", TopLeftBounds(FrameBounds), _root);
                for (int i = 0; i < _frameParts.Length; i++)
                    _frameParts[i] = Picture("Frame part " + i, @"ui\flex\map" + i + ".tga", default, _frame);
                MapViewport = Rect("Native minimap viewport", default, _root);
                MapViewport.gameObject.AddComponent<RectMask2D>();
                mapImage.transform.SetParent(MapViewport, false);
                mapImage.gameObject.SetActive(true);
                _role = Picture("Native minimap role", @"ui\scene\role.tga", new Rect(0, 0, 14, 14), MapViewport);
                _role.rectTransform.anchorMin = _role.rectTransform.anchorMax = Vector2.one * .5f;
                _role.rectTransform.pivot = Vector2.one * .5f;
                _role.rectTransform.anchoredPosition = Vector2.zero;
                Rect compassBounds = TopLeftBounds(CompassBounds);
                // Standalone compass textures carry power-of-two padding above the native window;
                // UIRenderQuadEX samples the lower-left (0, 0, width, height) sub-rect in Unity UVs.
                Rect compassCrop = new(0f, 0f, CompassBounds.width, CompassBounds.height);
                _compass = Picture("Native compass", @"ui\scene\map\compass.tga", compassBounds, _root, compassCrop);
                var probeImage = Picture("Native compass probe", @"ui\scene\map\probe0.tga", TopLeftBounds(ProbeBounds), _root);
                MirrorDecoration(probeImage);
                // Align the artwork's ring with the stationary probe, including PAL3A's 64x64 sprite
                // stretched into its 64x74 control. After mirroring, source lower-left pixels map
                // into top-left layout offsets. PAL3's ring is also off the original integer pivot.
                Vector2 probeCenter = Vector2.Scale(ProbeArtworkCenter / probeImage.sprite.rect.size, ProbeBounds.size);
                Vector2 compassCenter = new(ProbeBounds.x + probeCenter.x, 600f - ProbeBounds.y - probeCenter.y);
                _compass.rectTransform.pivot = CompassArtworkCenter / compassBounds.size;
                _compass.rectTransform.anchoredPosition = compassCenter;
                probeImage.raycastTarget = true;
                Probe = probeImage.gameObject.AddComponent<MenuTapButton>();
                Probe.gameObject.AddComponent<FieldJoystickRelay>();
                Probe.targetGraphic = probeImage;
                Probe.transition = Selectable.Transition.SpriteSwap;
                Probe.spriteState = new SpriteState
                {
                    highlightedSprite = Required(@"ui\scene\map\probe1.tga"),
                    pressedSprite = Required(@"ui\scene\map\probe2.tga"),
                    selectedSprite = Required(@"ui\scene\map\probe1.tga"),
                };
                Probe.navigation = new Navigation { mode = Navigation.Mode.None };
                Probe.onClick.AddListener(() => toggle());
                Fit();
                Update(0f, false, 0f, 0f);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private Sprite Required(string path, Rect? crop = null) =>
            _art.Get(path, crop: crop) ?? throw new System.IO.InvalidDataException("Missing minimap artwork: " + path);

        private RectTransform Rect(string name, Rect bounds, Transform parent)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.layer = _root.gameObject.layer;
            child.transform.SetParent(parent, false);
            _owned.Add(child);
            var rect = (RectTransform)child.transform;
            Place(rect, bounds);
            return rect;
        }

        private Image Picture(string name, string path, Rect bounds, Transform parent, Rect? crop = null)
        {
            var image = Rect(name, bounds, parent).gameObject.AddComponent<Image>();
            image.sprite = Required(path, crop);
            image.type = Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        private static void Place(RectTransform rect, Rect bounds)
        {
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = bounds.position;
            rect.sizeDelta = bounds.size;
        }

        // Move the complete HUD footprint to the safe area's upper-left.
        // Reflect layout Y, not map pixels: the fixed origin is now the
        // frame's upper-left and its opening grows rightward and downward.
        private static Rect TopLeftBounds(Rect bounds) => new(
            bounds.x, 600f - bounds.yMax, bounds.width, bounds.height);

        private static void MirrorDecoration(Image image)
        {
            // Reflect only the expansion probe. Compass lettering, role
            // heading and map stay upright.
            RectTransform rect = image.rectTransform;
            rect.anchoredPosition += rect.sizeDelta * .5f;
            rect.pivot = Vector2.one * .5f;
            rect.localScale = new Vector3(1f, -1f, 1f);
        }

        internal void Toggle()
        {
            _expanded = !_expanded;
            _elapsed = 0f;
        }

        internal void Update(float deltaTime, bool available, float cameraYaw, float playerYaw)
        {
            _available = available;
            if (available && _expanded)
                _elapsed = Mathf.Min(OpeningDuration, _elapsed + Mathf.Max(0f, deltaTime));
            Fit();
            _group.alpha = available ? 1f : 0f;
            _group.blocksRaycasts = available;
            _group.interactable = available;
            Probe.interactable = available;
            // Native camera yaw zero faces -Z, while Unity yaw zero faces +Z.
            // The north glyph is above the compass center in the source artwork.
            _compass.rectTransform.localRotation = Quaternion.Euler(0, 0, cameraYaw - 180f);
            _role.rectTransform.localRotation = Quaternion.Euler(0, 0, -playerYaw);
            float eased = (1f - Mathf.Cos(Mathf.PI * OpeningProgress)) * .5f;
            // Native RECT stores integer coordinates: right truncates down, top gives a ceil height.
            var size = new Vector2(Mathf.Floor(FrameBounds.width * eased), Mathf.Ceil(FrameBounds.height * eased));
            Place(_frame, TopLeftBounds(new Rect(FrameBounds.position, size)));
            _frame.gameObject.SetActive(_expanded);
            ArrangeFrame(size);
            Place(MapViewport, TopLeftBounds(new Rect(FrameBounds.x + Insets.x, FrameBounds.y + Insets.y,
                Mathf.Max(0f, size.x - Insets.x - Insets.z), Mathf.Max(0f, size.y - Insets.y - Insets.w))));
            MapViewport.gameObject.SetActive(DrawMap);
            Vector2 viewportSize = MapViewport.rect.size;
            _role.rectTransform.anchoredPosition = new Vector2(Mathf.Floor(viewportSize.x * .5f),
                Mathf.Ceil(viewportSize.y * .5f)) - viewportSize * .5f;
            _role.enabled = available && FullyOpen;
        }

        private void ArrangeFrame(Vector2 size)
        {
            float w = Mathf.Min(_frameParts[0].sprite.rect.width, Mathf.Floor(size.x * .5f));
            float h = Mathf.Min(_frameParts[0].sprite.rect.width, Mathf.Floor(size.y * .5f));
            _partBounds[0] = new Rect(0, size.y - h, w, h);
            _partBounds[1] = new Rect(0, 0, w, h);
            _partBounds[2] = new Rect(size.x - w, 0, w, h);
            _partBounds[3] = new Rect(size.x - w, size.y - h, w, h);
            _partBounds[4] = new Rect(0, h, w, size.y - h * 2);
            _partBounds[5] = new Rect(w, 0, size.x - w * 2, h);
            _partBounds[6] = new Rect(size.x - w, h, w, size.y - h * 2);
            _partBounds[7] = new Rect(w, size.y - h, size.x - w * 2, h);
            _partBounds[8] = new Rect(w, h, size.x - w * 2, size.y - h * 2);
            for (int i = 0; i < _partBounds.Length; i++)
            {
                Place(_frameParts[i].rectTransform, _partBounds[i]);
                _frameParts[i].enabled = _partBounds[i].width > 0f && _partBounds[i].height > 0f;
            }
        }

        private void Fit()
        {
            Rect safe = Screen.safeArea;
            if (safe.width <= 0 || safe.height <= 0)
                safe = new Rect(0, 0, Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            Rect fitted = NativeMenuView.FitViewport(safe);
            // Keep the native scale, but pin the HUD to the safe area's top-left.
            // Match the frame's left inset to its existing top inset and keep the
            // rotated compass artwork inside the left safe edge.
            fitted.position = new Vector2(
                safe.xMin + (FrameBounds.y - FrameBounds.x + SafeLeftOffset) * fitted.width / 800f,
                safe.yMax - fitted.height);
            Camera camera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_parent, fitted.center, camera, out var center);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_parent,
                fitted.center + Vector2.right * (fitted.width / 800f), camera, out var next);
            _root.localScale = Vector3.one * Vector2.Distance(center, next);
            _root.anchoredPosition = center - _parent.rect.center;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_mapImage != null && _legacyImageParent != null)
            {
                _mapImage.transform.SetParent(_legacyImageParent, false);
                _mapImage.transform.SetSiblingIndex(_legacyImageSibling);
            }
            foreach (GameObject child in _owned)
                if (child != null)
                    Object.Destroy(child);
            foreach (var child in _legacyChildren)
                if (child.Object != null)
                    child.Object.SetActive(child.Active);
            _art.Dispose();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            _group.interactable = false;
        }
    }
}

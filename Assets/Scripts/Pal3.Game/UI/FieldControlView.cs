// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
#if PAL3
    using Core.Contract.Enums;
#endif
    using Data;
    using Engine.Services;
    using NativeMenus;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;
    using FieldEffects = GameSystems.Team.PlayerProgressManager.FieldEffects;
    using Object = UnityEngine.Object;

    internal sealed class FieldControlView : IDisposable
    {
        private const float FieldEffectsPortraitGap = 6f;
        private const float FieldEffectsTopOffset = 10f;
        private const float FieldEffectsDiagnosticGap = 6f;
        private const float FieldEffectBadgeWidth = 104f;
        private const float FieldEffectBadgeHeight = 20f;
        private const float FieldEffectBadgeSpacing = 4f;
        private const float FieldEffectsMinVisibleAlpha = 0.15f;

        private readonly struct FieldEffectDescriptor
        {
            internal readonly FieldEffects Flag;
            internal readonly string Label;
            internal readonly Color AccentColor;

            internal FieldEffectDescriptor(FieldEffects flag, string label, Color accentColor)
            {
                Flag = flag;
                Label = label;
                AccentColor = accentColor;
            }
        }

        private sealed class FieldEffectBadge
        {
            internal readonly FieldEffects Flag;
            internal readonly string Label;
            internal readonly RectTransform Root;
            internal readonly TextMeshProUGUI Text;

            internal FieldEffectBadge(FieldEffects flag, string label, RectTransform root, TextMeshProUGUI text)
            {
                Flag = flag;
                Label = label;
                Root = root;
                Text = text;
            }
        }

        private static readonly FieldEffectDescriptor[] FieldEffectDescriptors =
        {
            new(FieldEffects.LureMoreMonsters, "紫幽诱敌", new Color32(238, 152, 74, 255)),
#if PAL3
            new(FieldEffects.RevealEnemyCount, "极目探敌", new Color32(106, 214, 238, 255)),
#endif
            new(FieldEffects.ExperienceBoost, "神炼经验", new Color32(250, 212, 102, 255)),
            new(FieldEffects.RepelDetection, "辟邪避敌", new Color32(130, 224, 154, 255)),
            new(FieldEffects.Evade, "退魔驱敌", new Color32(182, 168, 244, 255)),
        };

        private static readonly Color FieldEffectBorderColor = new(0.76f, 0.66f, 0.44f, 0.45f);
        private static readonly Color FieldEffectBackdropColor = new(0.05f, 0.08f, 0.09f, 0.82f);
        private static readonly Color FieldEffectTextColor = new Color32(255, 244, 214, 255);

        private readonly NativeMenuArt _art;
        private readonly Canvas _touchCanvas;
        private readonly Canvas _roleCanvas;
        private readonly GraphicRaycaster _touchRaycaster;
        private readonly GraphicRaycaster _roleRaycaster;
        private readonly Image _roleBackground;
        private readonly Image _health;
        private readonly Image _magic;
        private readonly RectTransform _fieldEffectsRoot;
        private readonly CanvasGroup _fieldEffectsGroup;
        private readonly FieldEffectBadge[] _fieldEffectBadges;
        private readonly RectTransform _movementArea;
        private readonly FloatingJoystickSkin _joystickSkin;
        private int _actor = -1;
        private Vector2Int _screenSize;
        private Vector2 _touchSize;
        private Vector2 _roleSize;
        private Rect _safeArea;
        private FieldEffects _displayedFieldEffects;
        private int _displayedFieldEffectSeconds = -1;
        private float _displayedFieldEffectAlpha = -1f;
        private float _fieldEffectsTopOffset = float.NaN;
        private InformationManager _informationManager;

        internal FloatingJoystick Joystick
        {
            get;
        }

        internal FieldTouchInteractionArea InteractionArea
        {
            get;
        }

        internal FieldPortraitButton MenuButton
        {
            get;
        }

        internal bool TouchVisible => _touchRaycaster.enabled;

        internal RectTransform FieldEffectsRoot => _fieldEffectsRoot;

        internal float FieldEffectsAlpha => _fieldEffectsGroup.alpha;

        internal bool FieldEffectsVisible =>
            _roleCanvas.enabled && _fieldEffectsRoot.gameObject.activeSelf && _fieldEffectsGroup.alpha > 0f;

        internal FieldControlView(GameResourceProvider resources, Canvas touchCanvas, bool supportsTouch, TMP_FontAsset font = null)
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
            // Register once before the first touch. Rebuilding bindings on press
            // can make the next drag position become the original down position.
            Joystick.enabled = supportsTouch;
            zone.gameObject.SetActive(true);
            Image interaction = CreateImage("Field interaction area", _touchCanvas.transform, null, Vector2.zero);
            interaction.rectTransform.anchorMin = new Vector2(.5f, 0);
            interaction.rectTransform.anchorMax = Vector2.one;
            interaction.rectTransform.offsetMin = interaction.rectTransform.offsetMax = Vector2.zero;
            interaction.color = Color.clear;
            interaction.raycastTarget = true;
            InteractionArea = interaction.gameObject.AddComponent<FieldTouchInteractionArea>();
            interaction.gameObject.AddComponent<FieldJoystickRelay>();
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
            MenuButton = _roleBackground.gameObject.AddComponent<FieldPortraitButton>();
            MenuButton.gameObject.AddComponent<FieldJoystickRelay>();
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
            _fieldEffectsRoot = new GameObject("Field effects HUD", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            _fieldEffectsRoot.SetParent(role.transform, false);
            _fieldEffectsRoot.gameObject.layer = role.layer;
            _fieldEffectsRoot.anchorMin = _fieldEffectsRoot.anchorMax = Vector2.one * .5f;
            _fieldEffectsRoot.pivot = Vector2.one;
            _fieldEffectsRoot.sizeDelta = Vector2.zero;
            _fieldEffectsGroup = _fieldEffectsRoot.GetComponent<CanvasGroup>();
            _fieldEffectsGroup.blocksRaycasts = false;
            _fieldEffectsGroup.interactable = false;
            _fieldEffectsGroup.alpha = 0f;
            _fieldEffectBadges = new FieldEffectBadge[FieldEffectDescriptors.Length];
            for (int i = 0; i < FieldEffectDescriptors.Length; i++)
                _fieldEffectBadges[i] = CreateFieldEffectBadge(FieldEffectDescriptors[i], font);
            _fieldEffectsRoot.gameObject.SetActive(false);
            SetVisible(false, false);
        }

        private FieldEffectBadge CreateFieldEffectBadge(FieldEffectDescriptor descriptor, TMP_FontAsset font)
        {
            Image border = CreateImage($"Field effect {descriptor.Flag}", _fieldEffectsRoot, null,
                new Vector2(FieldEffectBadgeWidth, FieldEffectBadgeHeight));
            border.color = FieldEffectBorderColor;
            border.rectTransform.anchorMin = border.rectTransform.anchorMax = Vector2.one;
            border.rectTransform.pivot = Vector2.one;

            Image fill = CreateImage("Backdrop", border.transform, null, Vector2.zero);
            fill.color = FieldEffectBackdropColor;
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = Vector2.one;
            fill.rectTransform.offsetMin = Vector2.one;
            fill.rectTransform.offsetMax = -Vector2.one;

            Image accent = CreateImage("Accent", border.transform, null, new Vector2(3f, FieldEffectBadgeHeight - 8f));
            accent.color = descriptor.AccentColor;
            accent.rectTransform.anchorMin = accent.rectTransform.anchorMax = new Vector2(1f, .5f);
            accent.rectTransform.pivot = new Vector2(1f, .5f);
            accent.rectTransform.anchoredPosition = new Vector2(-3f, 0f);

            var textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(border.transform, false);
            textObject.layer = border.gameObject.layer;
            var textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(6f, 0f);
            textRect.offsetMax = new Vector2(-10f, 0f);

            TextMeshProUGUI label = textObject.GetComponent<TextMeshProUGUI>();
            if (font != null)
                label.font = font;
            label.fontSize = 13f;
            label.enableAutoSizing = false;
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.alignment = TextAlignmentOptions.MidlineRight;
            label.color = FieldEffectTextColor;
            label.raycastTarget = false;
            label.text = string.Empty;

            border.gameObject.SetActive(false);
            return new FieldEffectBadge(descriptor.Flag, descriptor.Label, border.rectTransform, label);
        }

        internal static float ComputeFieldEffectAlpha(float remainingSeconds, float durationSeconds)
        {
            if (!(remainingSeconds > 0f) || !(durationSeconds > 0f))
                return 0f;

            float normalized = Mathf.Clamp01(remainingSeconds / durationSeconds);
            return Mathf.Lerp(FieldEffectsMinVisibleAlpha, 1f, normalized);
        }

        internal void SetFieldEffects(FieldEffects effects, float remainingSeconds, float durationSeconds)
        {
            float alpha = ComputeFieldEffectAlpha(remainingSeconds, durationSeconds);
            if (effects == FieldEffects.None || alpha <= 0f)
            {
                ClearFieldEffects();
                return;
            }

            int seconds = Mathf.Max(1, Mathf.CeilToInt(remainingSeconds));
            if (_displayedFieldEffects != effects || _displayedFieldEffectSeconds != seconds ||
                !_fieldEffectsRoot.gameObject.activeSelf)
            {
                int visibleCount = 0;
                for (int i = 0; i < _fieldEffectBadges.Length; i++)
                {
                    FieldEffectBadge badge = _fieldEffectBadges[i];
                    if ((effects & badge.Flag) != 0)
                    {
                        badge.Root.anchoredPosition = new Vector2(0f,
                            -visibleCount * (FieldEffectBadgeHeight + FieldEffectBadgeSpacing));
                        badge.Text.text = $"{badge.Label} {seconds}s";
                        if (!badge.Root.gameObject.activeSelf)
                            badge.Root.gameObject.SetActive(true);
                        visibleCount++;
                    }
                    else if (badge.Root.gameObject.activeSelf)
                    {
                        badge.Root.gameObject.SetActive(false);
                    }
                }

                if (visibleCount == 0)
                {
                    ClearFieldEffects();
                    return;
                }

                _displayedFieldEffects = effects;
                _displayedFieldEffectSeconds = seconds;
                _fieldEffectsRoot.sizeDelta = new Vector2(FieldEffectBadgeWidth,
                    visibleCount * FieldEffectBadgeHeight + (visibleCount - 1) * FieldEffectBadgeSpacing);
                if (!_fieldEffectsRoot.gameObject.activeSelf)
                    _fieldEffectsRoot.gameObject.SetActive(true);
            }

            if (!Mathf.Approximately(_displayedFieldEffectAlpha, alpha))
            {
                _displayedFieldEffectAlpha = alpha;
                _fieldEffectsGroup.alpha = alpha;
            }
        }

        private void ClearFieldEffects()
        {
            if (_displayedFieldEffects == FieldEffects.None &&
                _displayedFieldEffectSeconds == -1 &&
                _displayedFieldEffectAlpha == 0f &&
                !_fieldEffectsRoot.gameObject.activeSelf)
            {
                return;
            }

            for (int i = 0; i < _fieldEffectBadges.Length; i++)
            {
                if (_fieldEffectBadges[i].Root.gameObject.activeSelf)
                    _fieldEffectBadges[i].Root.gameObject.SetActive(false);
            }

            _displayedFieldEffects = FieldEffects.None;
            _displayedFieldEffectSeconds = -1;
            _displayedFieldEffectAlpha = 0f;
            _fieldEffectsGroup.alpha = 0f;
            _fieldEffectsRoot.sizeDelta = Vector2.zero;
            if (_fieldEffectsRoot.gameObject.activeSelf)
                _fieldEffectsRoot.gameObject.SetActive(false);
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

#if PAL3
        internal void SetLeaderPoison(ActorCombatStateType? poison)
        {
            // UISceneFace applies CB_COLOR_* to every button state, independently of portrait changes.
            MenuButton.targetGraphic.color = poison switch
            {
                ActorCombatStateType.PoisonWind => new Color32(82, 182, 107, 255),
                ActorCombatStateType.PoisonThunder => new Color32(164, 102, 234, 255),
                ActorCombatStateType.PoisonWater => new Color32(57, 154, 173, 255),
                ActorCombatStateType.PoisonFire => new Color32(222, 117, 49, 255),
                ActorCombatStateType.PoisonEarth => new Color32(214, 174, 90, 255),
                _ => Color.white,
            };
        }
#endif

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
            if (!scene)
                MenuButton.CancelHold();
            // Keep both transparent graphics registered. Reactivating a graphic on
            // touch down leaves its depth at -1 until the next canvas rebuild.
            _touchRaycaster.enabled = touch;
            Joystick.SetInputEnabled(touch);
            InteractionArea.enabled = touch;
        }

        internal void UpdateLayout()
        {
            Rect safe = Screen.safeArea;
            if (Application.isMobilePlatform)
                safe = MobilePortraitArea(safe, Screen.width, Screen.height);
            UpdateLayout(safe);
        }

        internal static Rect MobilePortraitArea(Rect safe, int width, int height)
        {
            // Some phones report the full display even at rounded corners.
            // Keep larger OS insets, and move the hit target and badges together.
            if (safe.width <= 0f || safe.height <= 0f)
                safe = new Rect(0, 0, width, height);
            float margin = Mathf.Min(width, height) * .03f;
            safe.xMax = Mathf.Clamp(width - margin, safe.xMin, safe.xMax);
            safe.yMax = Mathf.Clamp(height - margin, safe.yMin, safe.yMax);
            return safe;
        }

        internal void UpdateLayout(Rect safe)
        {
            var screenSize = new Vector2Int(Screen.width, Screen.height);
            if (safe.width <= 0f || safe.height <= 0f)
                safe = new Rect(0, 0, Screen.width, Screen.height);
            Vector2 touchSize = ((RectTransform)_touchCanvas.transform).rect.size;
            Vector2 roleSize = ((RectTransform)_roleCanvas.transform).rect.size;
            bool layoutChanged = _screenSize != screenSize || _safeArea != safe || _touchSize != touchSize || _roleSize != roleSize;
            if (layoutChanged)
            {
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

            float effectsTopOffset = ResolveFieldEffectsTopOffset(safe);
            if (layoutChanged || !Mathf.Approximately(_fieldEffectsTopOffset, effectsTopOffset))
            {
                _fieldEffectsTopOffset = effectsTopOffset;
                PlaceAtScreenPoint(_fieldEffectsRoot, _roleCanvas,
                    new Vector2(safe.xMax, safe.yMax),
                    new Vector2(-_roleBackground.rectTransform.rect.width - FieldEffectsPortraitGap, -effectsTopOffset));
            }
        }

        private float ResolveFieldEffectsTopOffset(Rect safe)
        {
            if (!_fieldEffectsRoot.gameObject.activeSelf)
                return FieldEffectsTopOffset;

            _informationManager ??= ServiceLocator.GetExisting<InformationManager>();
            if (_informationManager == null || !_informationManager.TryGetCompactDebugInfoScreenRect(out Rect debugScreen))
                return FieldEffectsTopOffset;

            var root = (RectTransform)_roleCanvas.transform;
            if (root.rect.width <= 0f || root.rect.height <= 0f)
                return FieldEffectsTopOffset;

            UnityEngine.Camera camera = _roleCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _roleCanvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, new Vector2(safe.xMax, safe.yMax), camera, out Vector2 anchorLocal);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, new Vector2(debugScreen.xMin, debugScreen.yMin), camera, out Vector2 debugMinLocal);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, new Vector2(debugScreen.xMax, debugScreen.yMax), camera, out Vector2 debugMaxLocal);

            float effectsRightLocal = anchorLocal.x - _roleBackground.rectTransform.rect.width - FieldEffectsPortraitGap;
            float effectsLeftLocal = effectsRightLocal - FieldEffectBadgeWidth;
            bool horizontalOverlap = effectsRightLocal > debugMinLocal.x - FieldEffectsDiagnosticGap &&
                effectsLeftLocal < debugMaxLocal.x + FieldEffectsDiagnosticGap;
            if (!horizontalOverlap)
                return FieldEffectsTopOffset;

            float effectsTopLocal = anchorLocal.y - FieldEffectsTopOffset;
            float effectsHeight = Mathf.Max(FieldEffectBadgeHeight, _fieldEffectsRoot.sizeDelta.y);
            float effectsBottomLocal = effectsTopLocal - effectsHeight;
            float clearanceTopLocal = debugMinLocal.y - FieldEffectsDiagnosticGap;
            if (effectsTopLocal > clearanceTopLocal && effectsBottomLocal < debugMaxLocal.y + FieldEffectsDiagnosticGap)
                return Mathf.Max(FieldEffectsTopOffset, anchorLocal.y - clearanceTopLocal);

            return FieldEffectsTopOffset;
        }

        private static void PlaceAtScreenPoint(RectTransform rect, Canvas canvas, Vector2 screen, Vector2 offset)
        {
            var root = (RectTransform)canvas.transform;
            UnityEngine.Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, camera, out var point);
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

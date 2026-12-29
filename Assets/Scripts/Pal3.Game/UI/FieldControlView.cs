// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Engine.Core.Abstraction;
    using UnityEngine;
    using FieldEffects = GameSystems.Team.PlayerProgressManager.FieldEffects;
    using Object = UnityEngine.Object;

    internal sealed class FieldControlView : IDisposable
    {
        private const float FieldEffectsMinVisibleAlpha = 0.15f;

        internal readonly struct FieldEffectDescriptor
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

        internal static readonly FieldEffectDescriptor[] FieldEffectDescriptors =
        {
            new(FieldEffects.LureMoreMonsters, "紫幽诱敌", new Color32(238, 152, 74, 255)),
#if PAL3
            new(FieldEffects.RevealEnemyCount, "极目探敌", new Color32(106, 214, 238, 255)),
#endif
            new(FieldEffects.ExperienceBoost, "神炼经验", new Color32(250, 212, 102, 255)),
            new(FieldEffects.RepelDetection, "辟邪避敌", new Color32(130, 224, 154, 255)),
            new(FieldEffects.Evade, "退魔驱敌", new Color32(182, 168, 244, 255)),
        };

        private readonly GameResourceProvider _resources;
        private readonly ITexture2D[] _faces = new ITexture2D[3];

        internal Color PortraitTint { get; private set; } = Color.white;

        private readonly GameObject _movementArea;
        private int _actor = -1;
        private Vector2Int _screenSize;
        private Rect _safeArea;

        internal FloatingJoystick Joystick
        {
            get;
        }

        internal FieldTouchInteractionArea InteractionArea
        {
            get;
        }

        internal FieldHudButton MenuButton => Hud.Portrait;

        internal Field.FieldHud Hud
        {
            get;
        }

        internal bool TouchVisible => InteractionArea.enabled;

        internal FieldControlView(GameResourceProvider resources, Transform owner, bool supportsTouch)
        {
            _resources = resources;
            _movementArea = new GameObject("Field input");
            _movementArea.transform.SetParent(owner, false);
            _movementArea.SetActive(false);
            Hud = new Field.FieldHud(owner);
            Joystick = _movementArea.AddComponent<FloatingJoystick>();
            Joystick.Initialize(Hud);
            // Register once before the first touch. Rebuilding bindings on press
            // can make the next drag position become the original down position.
            Joystick.enabled = supportsTouch;
            _movementArea.SetActive(true);
            var interaction = new GameObject("Field gestures");
            interaction.transform.SetParent(owner, false);
            InteractionArea = interaction.AddComponent<FieldTouchInteractionArea>();
            InteractionArea.Initialize(Hud, Joystick);
            SetVisible(false, false);
        }

        internal static float ComputeFieldEffectAlpha(float remainingSeconds, float durationSeconds)
        {
            if (!(remainingSeconds > 0f) || !(durationSeconds > 0f))
                return 0f;

            float normalized = Mathf.Clamp01(remainingSeconds / durationSeconds);
            return Mathf.Lerp(FieldEffectsMinVisibleAlpha, 1f, normalized);
        }

        internal void SetFieldEffects(FieldEffects effects, float remainingSeconds, float durationSeconds) =>
            Hud.SetEffects(effects, remainingSeconds, durationSeconds);

#if PAL3
        internal void SetLeaderPoison(ActorCombatStateType? poison)
        {
            // UISceneFace applies CB_COLOR_* to every button state, independently of portrait changes.
            PortraitTint = poison switch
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

        internal void SetVitals(int health, int maximumHealth, int magic, int maximumMagic) =>
            Hud.SetVitals(health, maximumHealth, magic, maximumMagic);

        internal void SetActor(int actor)
        {
            if (_actor == actor)
                return;
            _actor = actor;
            // UISceneFace uses idle, hover and pressed artwork. The HUD outlives the scene texture cache.
            var provider = _resources.CreateTextureResourceProvider(
                $@"{FileConstants.UISceneFolderVirtualPath}face\face{actor}", useCache: false, usage: TextureUsage.Sprite);
            for (int i = 0; i < _faces.Length; i++)
            {
                _faces[i]?.Destroy();
                _faces[i] = provider.GetTexture($"face{i:00}.tga");
            }
        }

        internal void SetVisible(bool scene, bool touch)
        {
            Hud.ShowRole(scene);
            InteractionArea.enabled = touch;
            Joystick.SetInputEnabled(touch);
        }

        internal void UpdateLayout()
        {
            Rect safe = GameViewport.Bounds;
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
            bool layoutChanged = _screenSize != screenSize || _safeArea != safe;
            if (layoutChanged)
            {
                _screenSize = screenSize;
                _safeArea = safe;
                InteractionArea.Cancel();
                Hud.Layout(safe);
            }

            if (MenuButton.Enabled)
            {
                int frame = MenuButton.Pressed ? 2 : MenuButton.Hovered ? 1 : 0;
                var portrait = _faces[frame] ?? _faces[0];
                Hud.SetPortraitState(portrait?.NativeObject as Texture, PortraitTint, MenuButton.Pressed, MenuButton.Hovered);
            }
        }

        internal bool IsOverMenu(Vector2 screenPoint) => MenuButton.Contains(screenPoint);

        public void Dispose()
        {
            Object.Destroy(_movementArea);
            Object.Destroy(InteractionArea.gameObject);
            Hud.Dispose();
            foreach (var face in _faces)
                face?.Destroy();
        }
    }
}

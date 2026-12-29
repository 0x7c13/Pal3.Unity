// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.MiniGames
{
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using global::Pal3.Game.MiniGames;

    public sealed partial class SailingMiniGame
    {
        private static readonly string[] GearLabels = { "一挡", "二挡", "三挡", "四挡" };

        private MiniGameHud _hud;
        private VisualElement _header;
        private Label _routeLabel;
        private Label _healthLabel;
        private Label _speedLabel;
        private Label _gearHint;
        private VisualElement _healthBar;
        private readonly VisualElement[] _gearFaces = new VisualElement[GearLabels.Length];
        private readonly VisualElement[] _rudders = new VisualElement[2];

        private void UpdateStatus()
        {
            _routeLabel.text = $"{(_segment < 2 ? "长江" : "海上")} · 航段 {_segment + 1}/{Segments.Length}";
            _healthLabel.text = $"船体 {_hp}/1000";
            _speedLabel.text = _gear is int gear ? GearLabels[gear] : "原速";
            _gearHint.style.display = _gear.HasValue ? DisplayStyle.None : DisplayStyle.Flex;
            for (int i = 0; i < _gearFaces.Length; i++)
                _gearFaces[i].EnableInClassList("selected", _gear == i);
            _healthBar.style.width = Length.Percent(Mathf.Clamp01(_hp / 1000f) * 100);
            _healthBar.style.backgroundColor = (Color)(_hp <= 400 ? new Color32(255, 115, 88, 255) : new Color32(80, 220, 190, 255));
        }

        private void CreateHud()
        {
            _hud = new MiniGameHud("Sailing HUD", 50);
            _header = MenuPage.Box(_hud.Root, Rect.zero, "plaque");
            _routeLabel = MiniGameHud.Caption(_header, "", Rect.zero);
            _healthLabel = MiniGameHud.Caption(_header, "", Rect.zero, 16);
            var track = MenuPage.Box(_header, Rect.zero);
            track.style.backgroundColor = new Color(1, 1, 1, .2f);
            _healthBar = MenuPage.Box(track, new Rect(0, 0, 140, 4));
            _speedLabel = MiniGameHud.Caption(_header, "", Rect.zero);
            _speedLabel.AddToClassList("gold");
            for (int i = 0; i < _rudders.Length; i++)
            {
                int direction = i == 0 ? -1 : 1;
                _rudders[i] = _hud.ActionButton(i == 0 ? "‹ 左舵" : "右舵 ›", new Rect(0, 0, 96, 68),
                    () => CanControl, null, down =>
                    {
                        if (down)
                            _heldTurn = direction;
                        else
                            ReleaseRudder();
                    });
            }
            for (int i = 0; i < GearLabels.Length; i++)
            {
                int gear = i;
                _gearFaces[i] = _hud.ActionButton(GearLabels[i], new Rect(0, 0, 86, 50), () => CanControl, () => SetGear(gear));
            }
            _gearHint = MiniGameHud.Caption(_hud.Root, "换挡会减速，本段不可恢复", new Rect(0, 0, 212, 34), 15);
            _gearHint.AddToClassList("plaque");
            _gearHint.AddToClassList("gold");
            FitHud();
            UpdateHudVisibility();
        }

        private void FitHud()
        {
            float w = _hud.Width;
            float h = _hud.Height;
            // Leave room for the expanded map and the party vitals even at 4:3.
            bool compact = w < 960;
            float width = compact ? 312 : 466;
            float hullX = compact ? 130 : 200;
            float hullWidth = compact ? 128 : 154;
            MenuScreen.Place(_header, (w - width) / 2, 20, width, 56);
            _routeLabel.style.fontSize = compact ? 16 : 18;
            MenuScreen.Place(_routeLabel, 4, 4, hullX - 4, 44);
            MenuScreen.Place(_healthLabel, hullX, 2, hullWidth, 32);
            MenuScreen.Place(_healthBar.parent, hullX + 7, 37, hullWidth - 14, 4);
            MenuScreen.Place(_speedLabel, hullX + hullWidth, 4, width - hullX - hullWidth, 44);
            for (int i = 0; i < _rudders.Length; i++)
                MenuScreen.Place(_rudders[i], 34 + 108 * i, h - 121, 96, 68);
            for (int i = 0; i < _gearFaces.Length; i++)
                MenuScreen.Place(_gearFaces[i], w - 217 + i % 2 * 96, h - 145 + i / 2 * 60, 86, 50);
            MenuScreen.Place(_gearHint, w - 247, h - 190, 212, 34);
        }

        private void UpdateHudVisibility()
        {
            if (_hud != null)
            {
                bool visible = CanControl;
                _hud.Show(visible);
                _messages.SetSailing(visible);
            }
        }
    }
}
#endif

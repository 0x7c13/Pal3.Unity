// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class GameOverScreen : MenuPage
    {
        private Action _title;
        private Sprite _art;
        private Rect _safe;
        private float _age;

        internal static GameOverScreen Create(Transform parent, InputManager input, InputPromptStyle prompts,
            Func<bool> enabled, bool rose, Sprite artwork, Action title) =>
            Open<GameOverScreen>(parent, "Library", input, prompts, enabled, s =>
            {
                s.InitPage(rose);
                s._title = title;
                s._art = artwork;
                s._page.style.opacity = 0;
                s.Layout();
            });

        private void Layout()
        {
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _page.Clear();
            float u = _unit = Mathf.Min(_safe.width / 34, _safe.height / 28);
            float x = _safe.center.x - (_art != null ? 0 : 7 * u), y = _safe.center.y;
            if (_art != null)
                Add(_page, new Image { sprite = _art, scaleMode = ScaleMode.ScaleToFit }, new Rect(x - 12 * u, y - 10 * u, 9 * u, 20 * u));
            var title = Text(_page, "游戏结束", new Rect(x, y - 4.1f * u, 14 * u, 4 * u), 2, "gold", TextAnchor.MiddleCenter);
            title.style.letterSpacing = u * .26f;
            Box(_page, new Rect(x, y + .6f * u, 14 * u, 1), "line");
            var back = HitBox(_page, new Rect(x + 2 * u, y + 2.15f * u, 10 * u, 2.75f * u), "title");
            back.AddToClassList("tool");
            back.AddToClassList("selected");
            Text(back, "返回标题", new Rect(0, 0, 10 * u, 2.75f * u), 1, null, TextAnchor.MiddleCenter);
        }

        protected override bool AcceptsPointer(VisualElement target) => target.userData is "title";

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command is MenuCommand.Back or MenuCommand.Confirm)
                _title();
        }

        protected override void OnFrame()
        {
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
                Layout();
            if (_age < 1)
            {
                _age += Time.unscaledDeltaTime * 2;
                _page.style.opacity = Mathf.SmoothStep(0, 1, _age);
            }
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
        }
    }
}

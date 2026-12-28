// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private (int Element, bool Enemy) _fieldKey;
        private string _fieldSprite;

        private string SceneFieldSprite()
        {
            if (!_layout.IsPal3A || _battle.FiveSpiritElement is < 1 or > 5)
                return null;
            var key = (_battle.FiveSpiritElement, _battle.FiveSpiritForce == 2);
            if (_fieldKey != key)
            {
                _fieldKey = key;
                string force = _fieldKey.Enemy ? "e" : "w";
                _fieldSprite = $"control/{force}_sx{SpiritIndex(_fieldKey.Element - 1)}";
            }
            return _fieldSprite;
        }

        private void DrawSceneField()
        {
            if (SceneFieldSprite() is string sprite)
                Sprite(sprite, new Rect(_viewport.CanvasSize.x - 56, 81, 45, 60));
        }
    }
}

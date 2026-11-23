// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using UnityEngine;

    internal static class BattleGui
    {
        private static Font _runtimeFont;

        internal static Font GameFont
        {
            get
            {
                if (_runtimeFont == null)
                    _runtimeFont = Resources.Load<Font>("Fonts/LXGWWenKai-Regular");
                return _runtimeFont;
            }
        }

        internal static GUIStyle Label => Style(button: false);

        internal static GUIStyle Button => Style(button: true);

        private static GUIStyle Style(bool button)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                return button ? UnityEditor.EditorStyles.miniButton : UnityEditor.EditorStyles.label;
#endif
            var style = new GUIStyle(button ? GUI.skin.button : GUI.skin.label);
            style.font = GameFont;
            return style;
        }

        internal static double TimeSeconds
        {
            get
            {
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    return UnityEditor.EditorApplication.timeSinceStartup;
#endif
                return Time.unscaledTimeAsDouble;
            }
        }

        internal static void Fill(Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            Color previous = GUI.color;
            GUI.color = previous * color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}

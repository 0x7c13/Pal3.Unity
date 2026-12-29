// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        // A signed 32-bit value and either localized prefix or suffix.
        private const int CaptionCapacity = 16;
        private BattleSession _numberOwner;
        private BattleNumberProjection _numbers;
        private static Texture2D _startupNumberAtlas;
        private readonly Texture2D _numberAtlas = _startupNumberAtlas != null
            ? _startupNumberAtlas
            : Resources.Load<Texture2D>(BattleNumberAtlas.Path);

        public IReadOnlyList<BattleNumberFrame> NumberFrames => _numbers?.Sample() ?? Array.Empty<BattleNumberFrame>();

        public BattleDamageNumberColorMode DamageNumberColorMode
        {
            get;
            set;
        } = BattleDamageNumberColorMode.ByTarget;

        public void ApplyNumbers(BattleSession combat)
        {
            if (_numberOwner != combat)
            {
                _numberOwner = combat;
                _numbers = _data.Resources.Codepage == 950
                    ? new BattleNumberProjection("蠱", "文錢")
                    : new BattleNumberProjection();
            }
            if (combat.Status != BattleSessionStatus.Running)
            {
                _numbers.Clear();
                return;
            }
            _numbers.Synchronize(combat.Events, combat.SimulationTick);
        }

        public static Rect NumberBounds(BattleNumberFrame frame, Vector2 projected, BattleHudViewport viewport)
        {
            Span<char> text = stackalloc char[CaptionCapacity];
            int count = frame.WriteText(text);
            return NumberBounds(frame, projected, viewport.Scale, text.Slice(0, count));
        }

        private static Rect NumberBounds(BattleNumberFrame frame, Vector2 projected, float scale, ReadOnlySpan<char> text)
        {
            int width = 0;
            foreach (char character in text)
                width += character < 128 ? 10 : 20;
            return new Rect(projected.x + frame.OffsetX * scale, projected.y + (frame.OffsetY - 20) * scale,
                width * scale, 20 * scale);
        }

        public void DrawBattleNumbers(BattleSession combat, Rect viewport, Vector4 safeInsets = default)
        {
            if (combat == null || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running ||
                Event.current.type != EventType.Repaint || viewport.width < 1 || viewport.height < 1)
                return;
            ApplyNumbers(combat);
            _numbers.SampleInto(_numberSamples);
            if (_numberSamples.Count == 0)
                return;
            View.SetViewportContext(viewport);
            var context = new BattleHudViewport(viewport, safeInsets);
            Color previous = GUI.color;
            GUI.BeginGroup(context.SafeRect);
            try
            {
                LayoutNumbers(context);
                DrawNumberImpacts(context.Scale);
                DrawNumberLabels(context.Scale);
            }
            finally
            {
                GUI.EndGroup();
                GUI.color = previous;
            }
        }

        private void DisposeNumbers()
        {
            _numbers?.Clear();
            _numberSamples.Clear();
            _numberLabels.Clear();
            _numberGroups.Clear();
            _impactCenters.Clear();
            _numberOwner = null;
        }
    }
}

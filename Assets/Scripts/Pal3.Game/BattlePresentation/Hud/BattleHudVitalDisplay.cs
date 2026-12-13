// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;

    // UIProgressBar retains pixel progress separately from its target and max.
    internal sealed class NativeVitalProgress
    {
        internal const float Width = 76f;
        internal const float PixelsPerSecond = 108f;

        internal float Pixels
        {
            get; private set;
        }

        internal float Target
        {
            get; private set;
        }

        internal int Maximum
        {
            get; private set;
        }

        internal float Fraction => Maximum > 0 ? Pixels / Width : 0f;
        internal int Value => Maximum > 0 ? (int)Math.Round(Pixels * (Maximum / Width), MidpointRounding.ToEven) : 0;

        internal void SetTarget(int value, int maximum)
        {
            Maximum = Math.Max(0, maximum);
            Target = Maximum > 0 ? Math.Clamp(value, 0, Maximum) * (Width / Maximum) : 0f;
            if (Maximum == 0)
                Pixels = 0f;
        }

        internal void Advance(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds <= 0f)
                return;
            float distance = PixelsPerSecond * seconds;
            Pixels = Pixels < Target ? Math.Min(Target, Pixels + distance) : Math.Max(Target, Pixels - distance);
        }
    }

    // Owned by the HUD host, like the native CCBUI panels, not by the session.
    internal sealed class BattleHudVitalDisplay
    {
        private readonly List<NativeVitalProgress[]> _panels = new();
        private readonly Dictionary<string, NativeVitalProgress[]> _actors = new(StringComparer.Ordinal);
        private BattleSession _owner;
        private bool _visible;

        internal void Bind(BattleSession battle)
        {
            if (ReferenceEquals(_owner, battle))
                return;
            _owner = battle;
            _actors.Clear();
            _visible = false;
            if (battle == null || battle.Variant != "PAL3")
                return;
            int index = 0;
            foreach (BattleActorSnapshot actor in battle.Actors)
            {
                if (actor.Side != BattleSide.Ally)
                    continue;
                if (index == _panels.Count)
                    _panels.Add(new[] { new NativeVitalProgress(), new NativeVitalProgress(), new NativeVitalProgress() });
                _actors.Add(actor.Id, _panels[index++]);
            }
            UpdateTargets(battle);
        }

        private void UpdateTargets(BattleSession battle)
        {
            foreach (var panel in _actors)
                if (battle.TryGetHudVitals(panel.Key, out var actor))
                {
                    NativeVitalProgress[] values = panel.Value;
                    values[0].SetTarget(actor.Hp, actor.MaxHp);
                    values[1].SetTarget(actor.Sp, actor.MaxSp);
                    values[2].SetTarget(actor.Mp, actor.MaxMp);
                }
        }

        internal void Advance(BattleSession battle, float seconds, bool visible)
        {
            Bind(battle);
            visible &= battle != null && battle.Variant == "PAL3" && battle.Status == BattleSessionStatus.Running && !battle.IsModalPresentation;
            if (!visible)
            {
                _visible = false;
                return;
            }
            UpdateTargets(battle);
            if (_visible)
                foreach (NativeVitalProgress[] values in _actors.Values)
                    foreach (NativeVitalProgress value in values)
                        value.Advance(seconds);
            _visible = true;
        }

        internal NativeVitalProgress Get(string actor, int resource) => _actors.TryGetValue(actor, out NativeVitalProgress[] values) ? values[resource] : null;

        internal void Suspend(BattleSession battle)
        {
            if (battle != null && ReferenceEquals(_owner, battle))
                _visible = false;
        }

        internal void Detach(BattleSession battle)
        {
            if (battle != null && ReferenceEquals(_owner, battle))
                Bind(null);
        }

        internal void Clear()
        {
            _owner = null;
            _visible = false;
            _actors.Clear();
            _panels.Clear();
        }
    }
}

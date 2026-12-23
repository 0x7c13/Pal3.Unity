// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using System.Collections.Generic;
    using Engine.Services;
    using Settings;
    using UnityEngine;

    public static class ModernEffects
    {
#if UNITY_EDITOR
        // Editor previews can select an edition without touching player preferences.
        public static bool? OverrideEnabled
        {
            get; set;
        }
#endif

        internal static bool Enabled => Quality != EffectQuality.Original;

        internal static EffectQuality Quality
        {
            get
            {
#if UNITY_EDITOR
                if (OverrideEnabled.HasValue)
                    return OverrideEnabled.Value ? EffectQuality.Ultra : EffectQuality.Original;
#endif
                return ServiceLocator.GetExisting<GameSettings>() is { EnhancedGraphicsActive: true } settings ? settings.SpellEffects : EffectQuality.Original;
            }
        }
    }

    internal enum ModernMotif
    {
        Accents,
        Dream,
        Mandala,
        Wraith,
        Flare,
        Finish,
        MonsterEvent,
        Wind,
        Thunder,
        Water,
        Ice,
        Fire,
        Earth,
        Poison,
        Heal,
        Revive,
        Shield,
        Transform,
        Revert,
        Sword,
        Ultimate,
        Coins,
        Blizzard,
        Bridge,
        Spirit,
        Impact,
        Meteor,
        Portal
    }

    internal sealed class ModernPresentation : IDisposable
    {
        private readonly ModernCanvas _canvas;
        private readonly ModernMotif _motif;
        private readonly int _group;
        private readonly bool _pal3A, _battle;
        private readonly uint _seed;
        private readonly float _hit;
        private readonly float _duration;
        private readonly float _height;
        private readonly (Color32 Outer, Color32 Inner)? _portalColors;

        internal float OriginalWeight
        {
            get;
        }

        internal float VisualEnd
        {
            get;
        }

        internal bool FollowsTargets
        {
            get;
        }

        internal bool ReplacesOriginal
        {
            get;
        }

        internal ModernPresentation(GameObject root, Material material, int group, bool pal3A, uint seed, bool battle,
            float? impact, bool area, float duration, EffectQuality? quality = null,
            (Color32 Outer, Color32 Inner)? portalColors = null, int? abilityId = null)
        {
            _battle = battle;
            _portalColors = portalColors;
            _group = group;
            _pal3A = pal3A;
            _seed = seed;
            _motif = ModernEffectCatalog.Resolve(group, pal3A, battle, abilityId);
            bool magicSword = battle && !pal3A && group is >= 415 and <= 438 && !impact.HasValue;
            _hit = battle && ModernEffectCatalog.CinematicPeak(group, pal3A) is float peak ? peak
                : magicSword ? group == 437 ? 9.04f : Mathf.Max(.3f, duration * .72f)
                : impact ?? ModernEffectCatalog.Peak(_motif, duration);
            // A callback can finish before its action's work time.
            VisualEnd = battle && _motif != ModernMotif.Accents
                ? _hit + ModernEffectCatalog.Afterglow(group, pal3A, _hit)
                : 0;
            _duration = magicSword ? Mathf.Max(duration, VisualEnd) : battle ? VisualEnd : duration;
            FollowsTargets = ModernEffectCatalog.FollowsTargets(_motif, group, pal3A, battle);
            ReplacesOriginal = ModernEffectCatalog.Replace(group, pal3A, battle, _motif);
            OriginalWeight = _motif == ModernMotif.MonsterEvent ? 1f : ModernEffectCatalog.OriginalWeight(group, pal3A, battle);
            _height = ModernEffectCatalog.Height(_motif, area, group, pal3A, battle);
            _canvas = new ModernCanvas(root, material, _height, battle, aboveLineup: _motif == ModernMotif.Earth, quality: quality);
        }

        internal void SetTargets(ReadOnlySpan<Vector3> offsets, bool anchorToReceiver = false)
        {
            Vector3 origin = Vector3.zero;
            // A receiver-bound replacement owns the whole hit. The native
            // root stays at its authored position when the formation changes.
            if (anchorToReceiver && ReplacesOriginal && offsets.Length == 1)
                origin = offsets[0];
            else if (offsets.Length > 0 && FollowsTargets)
            {
                // Some groups are authored around the stage origin, others
                // around a formation slot. Centre the storm on actual recipients.
                foreach (var offset in offsets)
                    origin += offset;
                origin /= offsets.Length;
            }
            _canvas.SetOrigin(origin);
            var relative = _canvas.Targets;
            if (relative.Length != offsets.Length)
                relative = new Vector3[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
                relative[i] = (offsets[i] - origin) / _height;
            _canvas.Targets = relative;
        }

        internal int Draw(Camera camera, float time, List<EffectNode> nodes, bool repeating = false, bool drawSharedImpact = true)
        {
            _canvas.Begin(camera);
            if (_motif == ModernMotif.Bridge)
            {
                float opacity = 0;
                foreach (var node in nodes)
                {
                    if (node.TryGetStroke(out _, out Color tint, out _))
                        opacity = Mathf.Max(opacity, tint.a);
                }
                if (opacity > 0)
                {
                    _canvas.Opacity = opacity;
                    ModernChoreography.Draw(_canvas, _motif, time, _hit, 0, _seed, _group, _pal3A, _battle);
                }
            }
            else if (_motif == ModernMotif.Accents)
            {
                // Preserve shapes with a narrative role (props, summons, moving
                // projectiles). Pick up their own colour and motion for the wake.
                int sources = 0;
                foreach (var node in nodes)
                {
                    if (!node.TryGetStroke(out Vector3 position, out Color tint, out float size))
                        continue;
                    Accent(position, tint, size, time, node.StrokeId);
                    if (++sources == 6)
                        break;
                }
            }
            else if (!_battle || _duration <= 0 || time < _duration)
            {
                // PAL3's persistent group 275 adds overlapping emitters at
                // 9.5-second intervals. Its overlay must outlive the first burst.
                float duration = repeating && !_battle ? 0 : _duration;
                ModernChoreography.Draw(_canvas, _motif, time, _hit, duration, _seed, _group, _pal3A, _battle, _portalColors, drawSharedImpact);
            }
            _canvas.End();
            return _canvas.Count;
        }

        private void Accent(Vector3 point, Color tint, float size, float time, int source)
        {
            float radius = Mathf.Clamp(size, .25f, 2.8f);
            float alpha = tint.a;
            float phase = (_seed % 83) * .07f + source * 1.7f;
            for (int i = 0; i < 12; i++)
            {
                float age = Mathf.Repeat(time * (.49f + .08f * (i % 4)) + i * .618f + phase, 1);
                float angle = i * 2.4f + phase + age * 1.8f;
                Vector3 radial = new(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 p = point + radius * ((.22f + age * .65f) * radial + (age - .15f) * Vector3.up);
                float fade = Mathf.Sin(age * Mathf.PI);
                float width = radius * (.014f + .018f * fade);
                Vector3 u = width * _canvas.Right;
                Vector3 v = width * (1.5f * _canvas.Up + Vector3.Cross(radial, Vector3.up));
                Color ink = Color.Lerp(tint, Color.white, .32f);
                ink.a = alpha * fade * fade * .81f;
                _canvas.Quad(p - u - v, p + u - v, p + u + v, p - u + v, ink, ink, ink, ink, ModernBrush.Spark);
            }
            Vector3 x = _canvas.Right * radius;
            Vector3 y = _canvas.Up * radius;
            tint.a *= .16f;
            _canvas.Quad(point - x - y, point + x - y, point + x + y, point - x + y, tint, tint, tint, tint, ModernBrush.Spark);
        }

        public void Dispose() => _canvas.Dispose();
    }
}

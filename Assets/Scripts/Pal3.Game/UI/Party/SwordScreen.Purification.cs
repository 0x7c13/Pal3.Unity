// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using UnityEngine;
    using UnityEngine.UIElements;
    using static ExhibitLight;

    internal sealed partial class SwordScreen
    {
        private const float Strike = 1.04f;
        private const float Duration = 3.1f;
        private VisualElement _result;
        private readonly Image[] _spirits = new Image[5];
        private (int Attack, uint Charge, string Skill) _before;

        private void BuildRitual()
        {
            _rightPanel.style.visibility = Visibility.Hidden;
            _leftPanel.style.opacity = .32f;
            var area = _rightPanel;
            float w = area.style.width.value.value;
            float u = _u;
            _result = Box(_body, new Rect(area.style.left.value.value, area.style.top.value.value + 93 * u, w, 410 * u));
            _result.style.opacity = 0;
            Text(_result, FaceName + T("   ·   净化完成", "   ·   淨化完成"), new Rect(0, 0, w, 62 * u),
                1.26f * u / U, "gold", TextAnchor.MiddleCenter);
            Rule(78);
            string title = _before.Skill == _sword.SkillName ? T("魔剑技", "魔劍技") : T("领悟魔剑技", "領悟魔劍技");
            Text(_result, title, new Rect(0, 103 * u, w, 50 * u), 1.12f * u / U, "muted", TextAnchor.MiddleCenter);
            var name = Text(_result, _sword.SkillName, new Rect(0, 154 * u, w, 92 * u),
                2.26f * u / U, "gold", TextAnchor.MiddleCenter);
            name.style.letterSpacing = 4 * u;
            Rule(267);
            int count = 0;
            for (int i = 0; i < 10; i++)
                if (Purified(i))
                    count++;
            Stat(_result, 276, T("净化进度", "淨化進度"), $"{count - 1}  →  {count} / 10").style.color = Gold;
            if (_before.Attack != _sword.AttackBonus)
                Stat(_result, 348, "武力加成", $"+{_before.Attack}  →  +{_sword.AttackBonus}");
            if (_before.Charge != _sword.ChargeCoefficient)
                Stat(_result, _before.Attack == _sword.AttackBonus ? 348 : 420, "同步率",
                    $"{_before.Charge}  →  {_sword.ChargeCoefficient}");

            void Rule(float y)
            {
                Box(_result, new Rect(w * .08f, y * u, w * .84f, 1), "line");
                Diamond(_result, w * .5f, y * u, 11 * u, Gold);
            }
        }

        private static Vector2 SpiritPosition(int i, float time, out float gather)
        {
            gather = Mathf.SmoothStep(0, 1, (time - .32f) / (Strike - .32f));
            float angle = i * Mathf.PI * .4f - Mathf.PI / 2 + time * .85f + gather * 1.3f;
            float radius = .38f * Ease(time / .34f) * (1 - gather);
            return new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius - gather * .16f);
        }

        private void RitualFrame(float time)
        {
            float reveal = Ease((time - Strike) / .46f);
            float fade = Mathf.SmoothStep(0, 1, (time - Duration + .30f) / .30f);
            _result.style.opacity = reveal * (1 - fade);
            _result.style.translate = new Translate(0, _u * (46 * (1 - reveal) - 15 * fade));
            if (time > Strike + .60f)
                _leftPanel.style.opacity = 1;
            if (time >= Strike && !_spirits[0].visible)
                return;
            for (int i = 0; i < _spirits.Length; i++)
            {
                var glyph = _spirits[i];
                glyph.visible = time < Strike;
                Vector2 offset = SpiritPosition(i, time, out float gather) * _diameter;
                glyph.style.translate = new Translate(offset.x, offset.y);
                glyph.style.opacity = Ease(time / .21f) * (1 - gather * gather);
                glyph.style.scale = new Scale(Vector2.one * (.55f + .55f * Ease(time / .34f) - .6f * gather));
            }
        }

        private void DrawLight(MeshGenerationContext context)
        {
            if (!Celebrating)
                return;
            float t = Time.unscaledTime - _purifiedAt;
            float d = _diameter;
            bool front = context.visualElement == _front;
            Color tint = Elements[_face / 2];
            Orbit(context, d, t * .9f, front, _glow.image, tint);
            if (!front)
                return;

            Vector2 gem = new Vector2(.5f, .34f) * d;
            // Each tracer follows one of the five seals into the guard.
            if (t < Strike + .18f)
            {
                for (int i = 0; i < 5; i++)
                {
                    const int steps = 30;
                    var line = new LightStrip(context, steps);
                    for (int j = 0; j <= steps; j++)
                    {
                        float k = j / (float)steps;
                        float age = Mathf.Max(0, t - (1 - k) * .34f);
                        Vector2 point = Vector2.one * .5f + SpiritPosition(i, age, out float a);
                        Color color = Color.Lerp(Elements[i], Silk, k * k);
                        color.a = k * (1 - a * a) * Ease(age / .25f);
                        line.Add(point * d, d * (.003f + .009f * k), color);
                    }
                }
            }

            float hit = t - Strike;
            if (hit <= 0)
                return;
            // A narrow cross of light travels down the edge. Keep the text outside the flare.
            if (hit < .78f)
            {
                float p = Ease(hit / .78f);
                Vector2 head = gem + Vector2.up * (.59f * d * p);
                // Run an elemental edge and an ivory spine down the blade before the floor lights up.
                for (int i = 0; i < 2; i++)
                {
                    var beam = new LightStrip(context, 3);
                    float width = d * (i == 0 ? .051f : .008f);
                    Color color = i == 0 ? tint : Silk;
                    color.a = Mathf.Sin(hit / .78f * Mathf.PI) * (i == 0 ? .58f : .35f);
                    beam.Add(gem, 0, color);
                    beam.Add(Vector2.Lerp(gem, head, .23f), width, color);
                    beam.Add(Vector2.Lerp(gem, head, .9f), width * .68f, color);
                    beam.Add(head, 0, color);
                }
                var sparks = new Lights(context, _glow.image, 2);
                sparks.Spark(gem, .092f * d * (1 - p), 1);
                sparks.Spark(head, .046f * d * (1 - p * .7f), 1 - p * p);
                for (int i = 0; i < 6; i++)
                {
                    float a = i * Mathf.PI / 3;
                    Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    var ray = new LightStrip(context, 2);
                    float reach = d * (i % 3 == 0 ? .46f : .21f) * (1 - p);
                    ray.Add(gem - dir, 0, Color.clear);
                    ray.Add(gem, .018f * d * (1 - p), Silk);
                    ray.Add(gem + dir * reach, 0, Color.clear);
                }
            }
            if (hit is > .38f and < 1.24f)
            {
                float wave = (hit - .38f) / .86f;
                Vector2 floor = new Vector2(.5f, .946f);
                for (int i = 0; i < 2; i++)
                {
                    const int steps = 80;
                    var ring = new LightStrip(context, steps);
                    Color color = i == 0 ? tint : Silk;
                    color.a = 1 - wave;
                    for (int j = 0; j <= steps; j++)
                    {
                        float angle = j * Mathf.PI * 2 / steps;
                        Vector2 circle = new Vector2(Mathf.Cos(angle), .15f * Mathf.Sin(angle));
                        ring.Add((floor + circle * (.46f * Ease(wave) * (1 - i * .07f))) * d,
                            d * (i == 0 ? .016f : .0035f), color);
                    }
                }
            }
            const int count = 64;
            var embers = new Lights(context, _glow.image, count);
            for (int i = 0; i < count; i++)
            {
                float k = Mathf.Clamp01(hit / (Duration - Strike) + Seed(i, 61) * .32f);
                float drift = Seed(i, 47);
                var point = new Vector2(.5f + .38f * Mathf.Sin(i * 2.4f + k * 1.3f) * (.35f + .65f * drift),
                    .96f - .91f * k);
                embers.Spark(point * d, d * (.001f + .005f * drift), Mathf.Sin(k * Mathf.PI));
            }
        }
    }
}
#endif

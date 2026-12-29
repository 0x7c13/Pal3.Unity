// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    // One non-interactive mesh follows the active control, including its scroll clip and transforms.
    internal sealed class MenuLight : VisualElement
    {
        private readonly IVisualElementScheduledItem _animation;
        private double _start;
        private uint _seed;
        private Vector2? _press;
        private VisualElement _hovered;

        internal MenuLight(VisualElement root)
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.right = style.top = style.bottom = 0;
            generateVisualContent += Draw;
            root.RegisterCallback<PointerOutEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.target == _hovered)
                    _hovered = null;
            });
            _animation = root.schedule.Execute(Animate).Every(1);
            _animation.Pause();
        }

        // Rebuilt rows may need their selected style back without a new focus sweep.
        internal void Select(VisualElement target, bool selected, string state = "chosen", bool animate = true)
        {
            if (target == null || target.ClassListContains(state) == selected)
                return;
            target.EnableInClassList(state, selected);
            if (selected && animate)
                Play(target);
            else if (!selected && parent == target)
                Stop();
        }

        // The first enter after a panel appears can have zero delta. Wait for real movement
        // and play once, even if the mouse stays on this control longer than the animation.
        internal void Hover(VisualElement target)
        {
            if (target == _hovered)
                return;
            Play(target);
            if (parent == target)
                _hovered = target;
        }

        internal void Play(VisualElement target, Vector2? press = null)
        {
            if (!target.enabledInHierarchy || target.ClassListContains("disabled") || parent == target && !press.HasValue)
                return;
            if (target != parent)
                target.Add(this);
            _press = press;
            _seed = (uint)(Time.unscaledTimeAsDouble * 1000);
            _start = Time.unscaledTimeAsDouble;
            _animation.Resume();
            MarkDirtyRepaint();
        }

        internal void Stop()
        {
            _animation.Pause();
            RemoveFromHierarchy();
        }

        private float Age => (float)(Time.unscaledTimeAsDouble - _start) / (_press.HasValue ? .56f : .60f);

        private void Animate()
        {
            if (panel == null || !enabledInHierarchy || parent.ClassListContains("disabled"))
            {
                if (_hovered == parent)
                    _hovered = null;
                Stop();
            }
            else if (Age >= 1)
                Stop();
            else
                MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext c)
        {
            var r = contentRect;
            float t = Mathf.Clamp01(Age);
            float unit = Mathf.Min(r.width, r.height);
            if (t >= 1 || unit < 12)
                return;

            // Replay the same samples on every repaint, independent of frame rate and game RNG.
            uint state = _seed;
            float Next()
            {
                state = unchecked(state * 1664525u + 1013904223u);
                return (state >> 8) / 16777216f;
            }

            float size = Mathf.Min(17, unit * .21f);
            if (_press is not { } point)
            {
                // A staggered sweep from rim to rim. One star for every three threads.
                const int threads = 13;
                const int stars = (threads + 1) / 3;
                var sweep = new MenuArt.Lights(c, 1 + threads * 2 + stars * 3);
                float x = MenuMotion.Sweep(t) * r.width;
                sweep.Add(new Vector2(x, r.center.y), Mathf.Min(r.width * .28f, Mathf.Min(x, r.width - x)),
                    r.height * .5f, .125f * Mathf.Sin(Mathf.PI * t), true);
                for (int i = 0; i < threads; i++)
                {
                    float delay = Next() * .25f;
                    float duration = .50f + Next() * .25f;
                    float u = Mathf.Clamp01((t - delay) / duration);
                    float travel = MenuMotion.Sweep(u);
                    float drift = .025f * Mathf.Sin(7 * u + i);
                    float y = (i + .5f + (Next() - .5f) * .6f) / threads + drift;
                    float inset = size * .22f;
                    var head = new Vector2(r.width * travel, Mathf.Clamp(r.height * y, inset, r.height - inset));
                    float length = Mathf.Min(84, r.width * (.045f + .105f * Next())) * 4 * travel * (1 - travel);
                    length = Mathf.Min(length, head.x * .5f);
                    float slope = size * .12f * Mathf.Sin(5 * u + i);
                    float alpha = Mathf.SmoothStep(0, 1, 6 * Mathf.Min(u, 1 - u)) * (.5f + .5f * Next());
                    float radius = size * (.095f + .105f * Next());
                    if (Mathf.Abs(i - threads / 2) <= 2)
                        alpha *= .55f;
                    sweep.Add(head - new Vector2(length, slope), length, .6f + radius * .24f, alpha * .68f, true, slope);
                    sweep.Add(head, radius, radius, alpha);
                    if (i % 3 == 1)
                        sweep.Star(head, radius * 2.1f, alpha);
                }
                return;
            }

            const int sparks = 11;
            var lights = new MenuArt.Lights(c, 4 + sparks * 2 + 3 * 3 + 4);
            float fade = 1 - Mathf.SmoothStep(0, 1, t * 2.4f);
            float flash = size * (1 + 1.15f * MenuMotion.EaseOut(t * 2.4f));
            point.x = Mathf.Clamp(point.x, 3, r.width - 3);
            point.y = Mathf.Clamp(point.y, 3, r.height - 3);
            float dx = Mathf.Min(point.x, r.width - point.x);
            float dy = Mathf.Min(point.y, r.height - point.y);
            lights.Add(point, Mathf.Min(flash * 2, dx), Mathf.Min(flash, dy), .38f * fade, true);
            lights.Star(point, Mathf.Min(flash, Mathf.Min(dx, dy)), fade);
            float spin = Next() * 2 * Mathf.PI;
            for (int i = 0; i < sparks; i++)
            {
                float u = Mathf.Clamp01((t - .16f * Next()) / (.51f + .33f * Next()));
                float angle = spin + (i + Next() * .75f) * (2 * Mathf.PI / sparks);
                float reach = size * (1.1f + 2.4f * Next()) * MenuMotion.EaseOut(u);
                var at = point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * .68f) * reach;
                at.y += size * u * (1.6f * u - 1.12f);
                float alpha = Mathf.Sin(u * Mathf.PI) * Edge(at);
                float radius = size * (.08f + .13f * Next());
                lights.Add(at, radius * 2.8f, radius * 2.8f, alpha * .48f, true);
                lights.Add(at, radius, radius, alpha);
                if (i % 4 == 0)
                    lights.Star(at, radius * 2.3f, alpha);
            }

            // A little butterfly breaks away from the burst, fluttering into the available space.
            float side = dx < size * 2.8f ? Mathf.Sign(r.center.x - point.x) : Mathf.Sign(Next() - .5f);
            float lift = MenuMotion.Sweep(t);
            var body = point + size * new Vector2(side * lift * Mathf.Min(1.45f + Next(), .34f * r.width / size),
                (.68f - 2.4f * point.y / r.height) * lift + .22f * Mathf.Sin(t * 9));
            float opacity = Mathf.Clamp01(4 * Mathf.Min(t, 1 - t)) * Edge(body);
            lights.Butterfly(body, size, t * 22 + spin, opacity);

            float Edge(Vector2 at) => Mathf.Clamp01(Mathf.Min(Mathf.Min(at.x, r.width - at.x),
                Mathf.Min(at.y, r.height - at.y)) / (size * .6f));
        }
    }
}

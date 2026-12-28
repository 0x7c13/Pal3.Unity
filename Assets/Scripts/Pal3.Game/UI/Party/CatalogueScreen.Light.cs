// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static ExhibitLight;

    internal sealed partial class CatalogueScreen
    {
        private const float FlightTime = .64f;
        private const float Gather = .52f;
        private const float RevealCenter = .425f;
        private const float SealTime = .58f;

        private void DrawOrbit(MeshGenerationContext context)
        {
            if (Revealing)
                Orbit(context, _diameter, _stageTime - _revealAt, context.visualElement == _forelight, _aura.image, Gold);
        }

        private float _flightFloorOffset;

        private Vector2 FlightOrigin => new(_bounds.width * .5f, _centerY + _flightFloorOffset);

        private Vector2 FlightPoint(Vector2 start, Vector2 end, float u)
        {
            float lift = _portrait ? 135 * U : Mathf.Min(_bounds.height * .19f, end.y * .68f);
            lift = Mathf.Min(lift, start.y * .48f);
            float a = u - .07f * Mathf.Sin(Mathf.PI * u);
            return Vector2.Lerp(start, end, a) - Vector2.up * (lift * Mathf.Sin(Mathf.PI * a));
        }

        private static float FlightProgress(float t) => Mathf.Max(0, (t - .06f) / (FlightTime - .06f));

        private void FlyOutline(float t)
        {
            float u = FlightProgress(t);
            if (u >= Gather)
            {
                ReleaseTrace(_outline);
                return;
            }

            if (_outline.image == null && _figure.image != null)
            {
                _flightFloorOffset = _floorOffset;
                _outline.image = Trace(_figure.image, 512);
            }

            Vector2 end = _grid.layout.position + _tiles[_index % PerPage].layout.center;
            Vector2 offset = FlightPoint(FlightOrigin, end, u) - new Vector2(_bounds.width * .5f, _centerY);
            float remaining = 1 - u / Gather;
            float size = Mathf.Lerp(.018f, 1, remaining * (.44f + .56f * remaining));
            _outline.style.translate = new Translate(offset.x, offset.y);
            _outline.style.scale = new Scale(Vector2.one * size);
            _outline.style.opacity = Mathf.SmoothStep(0, 1, remaining * 4);
        }

        private RenderTexture Trace(Texture source, int side)
        {
            var trace = new RenderTexture(side, side, 0) { useMipMap = true, filterMode = FilterMode.Trilinear };
            _revealMaterial ??= new Material(Load<Shader>("UI/Party/CatalogueReveal"));
            BlitReveal(source, trace, 1);
            return trace;
        }

        private void BlitReveal(Texture source, RenderTexture target, int pass)
        {
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, target, _revealMaterial, pass);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private static void ReleaseTrace(Image image)
        {
            if (image?.image is not RenderTexture trace)
                return;
            image.image = null;
            trace.Release();
            Destroy(trace);
        }

        private void DrawFlight(MeshGenerationContext context)
        {
            if (_arrivalAt >= 0 && !_full)
                DrawComet(context, FlightOrigin, _tiles[_index % PerPage], _stageTime - _arrivalAt);
        }

        private void DrawComet(MeshGenerationContext context, Vector2 start, VisualElement tile, float t)
        {
            float duration = Batch ? .42f : SealTime;
            if (t < 0 || t >= FlightTime + duration)
                return;
            // Aim at the resting cell, independent of the grid's entrance translation.
            Vector2 end = _grid.layout.position + tile.layout.center;
            if (t < FlightTime + .15f)
            {
                float progress = FlightProgress(t);
                float u = Mathf.Min(1, progress);
                float fade = Mathf.SmoothStep(0, 1, (u - .18f) / .26f) * Mathf.Clamp01((FlightTime + .15f - t) / .17f);
                int steps = Batch ? 26 : 52;
                for (int pass = 0; pass < 2; pass++)
                {
                    var line = new LightStrip(context, steps);
                    for (int i = 0; i <= steps; i++)
                    {
                        float q = i / (float)steps;
                        float a = Mathf.Lerp(Mathf.Max(0, progress - .27f), u, q);
                        Color color = pass == 0 ? Amber : Silk;
                        color.a = fade * q * (pass == 0 ? .53f : 1);
                        float width = pass == 0 ? 15 : 4.2f;
                        line.Add(Point(a), Mathf.Max(.8f, width * U * q), color);
                    }
                }
                var tail = new Lights(context, _aura.image, 15);
                float flare = Mathf.Exp(-Mathf.Pow((u - Gather + .11f) * 14, 2));
                tail.Spark(Point(u), (8 + 19 * flare) * U, fade);
                for (int i = 1; i < 15; i++)
                {
                    float q = Seed(i, 41);
                    Vector2 offset = new Vector2(Seed(i, 53) - .5f, Seed(i, 83) - .5f) * (29 * q * U);
                    tail.Spark(Point(Mathf.Lerp(u, Mathf.Max(0, progress - .33f), q)) + offset, 2.5f * U * (1 - q), fade * Mathf.Min(1, u * 4));
                }
            }

            if (t >= FlightTime)
            {
                float p = Mathf.Clamp01((t - FlightTime) / duration);
                float flash = (1 - p) * (1 - p);
                var rect = new Rect(end - tile.layout.size * .5f, tile.layout.size);
                MenuArt.Gradient(context, rect, new Color(1, .93f, .64f, .62f * flash), new Color(1, .66f, .25f, .35f * flash), true);
                int count = Batch ? 16 : 36;
                var burst = new Lights(context, _aura.image, count + 1);
                burst.Spark(end, (Batch && tile != _tiles[0] ? 24 : 35) * _u, flash);
                for (int i = 0; i < count; i++)
                {
                    float a = i * 2.4f;
                    Vector2 offset = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * ((25 + 72 * Seed(i, 71)) * _u * Ease(p));
                    burst.Spark(end + offset, (1.6f + 2 * Seed(i, 53)) * _u, Mathf.Sin(Mathf.PI * p));
                }
            }

            Vector2 Point(float a) => FlightPoint(start, end, a);
        }

        // A continuous feathered strip keeps the tail smooth regardless of frame rate or resolution.
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    internal enum MenuPalette
    {
        Blue, Rose
    }

    internal static class MenuArt
    {
        internal static Color32 Accent(MenuPalette palette) =>
            palette == MenuPalette.Rose ? new Color32(245, 181, 204, 255) : new Color32(154, 204, 243, 255);

        internal static VectorImage Shushan => MenuScreen.Load<VectorImage>("UI/Toolkit/Shushan");

        internal static void SetShushan(Image image, MenuPalette palette, byte alpha = 130)
        {
            image.vectorImage = Shushan;
            image.scaleMode = ScaleMode.ScaleToFit;
            image.tintColor = palette == MenuPalette.Rose
                ? new Color32(218, 159, 158, alpha)
                : new Color32(156, 201, 232, alpha);
        }

        // Top inset in the original 256 × 512 dialogue portraits.
        private static readonly int[] BlueHairline = { 233, 264, 263, 240, 241 };
        private static readonly int[] RoseHairline = { 251, 202, 226, 218, 219 };

        internal static int Hairline(bool rose, int index) => (rose ? RoseHairline : BlueHairline)[index];

        // Taper just the bottom of the portrait into the live backdrop.
        internal static void DrawPortrait(MeshGenerationContext context, Texture texture, Rect? crop = null, Color? tint = null)
        {
            if (texture == null)
                return;
            Rect uv = crop ?? new Rect(0, 0, 1, 1);
            Rect rect = context.visualElement.contentRect;
            var mesh = context.Allocate(6, 12, texture);
            Row(0, tint ?? Color.white);
            Row(.88f, tint ?? Color.white);
            Row(1, new Color(1, 1, 1, 0));
            for (ushort i = 0; i < 4; i += 2)
            {
                mesh.SetNextIndex(i);
                mesh.SetNextIndex((ushort)(i + 1));
                mesh.SetNextIndex((ushort)(i + 2));
                mesh.SetNextIndex((ushort)(i + 2));
                mesh.SetNextIndex((ushort)(i + 1));
                mesh.SetNextIndex((ushort)(i + 3));
            }

            void Row(float y, Color tint)
            {
                for (int x = 0; x <= 1; x++)
                    mesh.SetNextVertex(new Vertex
                    {
                        position = new Vector3(x * rect.width, y * rect.height, Vertex.nearZ),
                        uv = new Vector2(uv.x + x * uv.width, uv.yMax - y * uv.height),
                        tint = tint
                    });
            }
        }

        internal static void DrawWash(MeshGenerationContext context)
        {
            var r = context.visualElement.contentRect;
            Color ink = (MenuPalette)context.visualElement.userData == MenuPalette.Rose ? new Color32(92, 30, 60, 184) : new Color32(12, 43, 76, 185);
            float peak = r.width * .21f;
            Gradient(context, new Rect(0, 0, peak, r.height), Color.clear, ink);
            Gradient(context, new Rect(peak, 0, r.width - peak, r.height), ink, Color.clear);
        }

        internal static void DrawFocus(MeshGenerationContext c)
        {
            var r = c.visualElement.contentRect;
            var peak = new Color32(255, 222, 148, 56);
            Gradient(c, new Rect(0, 0, r.width * .34f, r.height), Color.clear, peak);
            Gradient(c, new Rect(r.width * .34f, 0, r.width * .66f, r.height), peak, Color.clear);
        }

        internal static void DrawAccent(MeshGenerationContext context)
        {
            Gradient(context, context.visualElement.contentRect, new Color32(252, 228, 175, 192), Color.clear);
        }

        internal static void Gradient(MeshGenerationContext context, Rect rect, Color start, Color end, bool vertical = false)
        {
            // UI Toolkit interpolates straight RGBA. Fading to black would leave dark fringes.
            if (start.a == 0)
                start = new Color(end.r, end.g, end.b, 0);
            if (end.a == 0)
                end = new Color(start.r, start.g, start.b, 0);
            MeshWriteData data = context.Allocate(4, 6);
            Add(rect.xMin, rect.yMin, start);
            Add(rect.xMax, rect.yMin, vertical ? start : end);
            Add(rect.xMax, rect.yMax, end);
            Add(rect.xMin, rect.yMax, vertical ? end : start);
            data.SetNextIndex(0);
            data.SetNextIndex(1);
            data.SetNextIndex(2);
            data.SetNextIndex(2);
            data.SetNextIndex(3);
            data.SetNextIndex(0);

            void Add(float x, float y, Color tint)
            {
                data.SetNextVertex(new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = tint });
            }
        }

        // All motes share one mesh. Use a local seed so presentation never advances the game's random state.
        private static readonly Vector4[] Motes = CreateMotes();
        private static readonly Vector3[] GlowRim =
        {
            new(1, 0), new(.707f, .707f), new(0, 1), new(-.707f, .707f),
            new(-1, 0), new(-.707f, -.707f), new(0, -1), new(.707f, -.707f)
        };

        private static Vector4[] CreateMotes()
        {
            var random = new System.Random(325);
            var motes = new Vector4[32];
            for (int i = 0; i < motes.Length; i++)
                motes[i] = new Vector4(Next(), .2f + .93f * Next(), 6 + 9 * Next(), 13 * Next());
            return motes;

            float Next() => (float)random.NextDouble();
        }

        internal static void DrawGlints(MeshGenerationContext context)
        {
            var r = context.visualElement.contentRect;
            var lights = new Lights(context, Motes.Length * 2);
            float radius = Mathf.Clamp(r.height * .0015f, .75f, 2);
            float time = Time.unscaledTime;
            foreach (Vector4 mote in Motes)
            {
                float age = Mathf.Repeat((time + mote.w) / mote.z, 1);
                float alpha = Mathf.Clamp01(Mathf.Min(age, 1 - age) * 3);
                var center = new Vector2(mote.x * r.width + age * .05f * r.height,
                    (mote.y + .02f - age * .16f) * r.height);
                lights.Add(center, radius * 6, radius * 6, alpha * .18f);
                lights.Add(center, radius * 1.4f, radius * 1.4f, alpha);
            }
        }

        internal struct Lights
        {
            private readonly MeshWriteData _mesh;
            private ushort _index;

            internal Lights(MeshGenerationContext context, int count)
            {
                _mesh = context.Allocate(count * 9, count * 24);
                _index = 0;
            }

            // One soft halo and two fine rays.
            internal void Star(Vector2 point, float size, float alpha)
            {
                Add(point, size * 1.6f, size * 1.6f, alpha * .4f, true);
                Add(point, size, size * .23f, alpha);
                Add(point, size * .23f, size * 1.18f, alpha);
            }

            internal void Butterfly(Vector2 body, float size, float phase, float alpha)
            {
                float wing = size * (.32f + .17f * Mathf.Sin(phase));
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Add(body + new Vector2(sign * wing, -size * .2f), wing * 1.18f, size * .24f,
                        alpha, tilt: -sign * size * .22f);
                    Add(body + new Vector2(sign * wing * .72f, size * .14f), wing * .9f, size * .18f,
                        alpha, true, sign * size * .14f);
                }
            }

            internal void Add(Vector2 point, float rx, float ry, float alpha, bool gold = false, float tilt = 0)
            {
                var center = new Vector3(point.x, point.y, Vertex.nearZ);
                var tint = gold ? new Color(1, .74f, .3f, alpha) : new Color(1, .94f, .74f, alpha);
                _mesh.SetNextVertex(new Vertex { position = center, tint = tint });
                tint.a = 0;
                for (int i = 0; i < GlowRim.Length; i++)
                {
                    var rim = GlowRim[i];
                    _mesh.SetNextVertex(new Vertex { position = center + new Vector3(rim.x * rx, rim.y * ry + rim.x * tilt), tint = tint });
                    _mesh.SetNextIndex(_index);
                    _mesh.SetNextIndex((ushort)(_index + 1 + i));
                    _mesh.SetNextIndex((ushort)(_index + 1 + (i + 1) % GlowRim.Length));
                }
                _index += 9;
            }
        }

        internal static void DrawDial(MeshGenerationContext context)
        {
            var p = context.painter2D;
            float u = context.visualElement.contentRect.width / 44;
            Vector2 center = new Vector2(22, 22) * u;
            p.strokeColor = p.fillColor = new Color32(255, 224, 163, 255);
            p.lineWidth = Mathf.Max(1, .85f * u);
            Arc(18.4f, 103, 257);
            Arc(18.4f, -77, 77);
            Arc(15, 143, 217);
            Arc(15, -37, 37);
            Diamond(4);
            Diamond(40);

            void Arc(float radius, float from, float to)
            {
                p.BeginPath();
                p.Arc(center, radius * u, Angle.Degrees(from), Angle.Degrees(to));
                p.Stroke();
            }

            void Diamond(float y)
            {
                p.BeginPath();
                p.MoveTo(new Vector2(22, y - 3) * u);
                p.LineTo(new Vector2(24, y) * u);
                p.LineTo(new Vector2(22, y + 3) * u);
                p.LineTo(new Vector2(20, y) * u);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}

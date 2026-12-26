// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static global::Pal3.Game.UI.Toolkit.MenuArt;

    internal static class TitleArt
    {
        internal static void DrawShade(MeshGenerationContext context)
        {
            var area = context.visualElement.contentRect;
            bool expansion = (bool)context.visualElement.userData;
            Color tint = expansion ? new Color32(104, 54, 78, 174) : new Color32(12, 40, 66, 222);
            if (area.width <= area.height)
            {
                Gradient(context, new Rect(0, .3f * area.height, area.width, .7f * area.height),
                    Color.clear, expansion ? new Color32(60, 26, 45, 212) : new Color32(7, 23, 42, 237), true);
                return;
            }

            if (area.width > area.height * (22f / 9))
            {
                // On ultrawide displays keep the contrast behind the menu, leaving both horizons open.
                tint.a = expansion ? .78f : .95f;
                DrawMenuShade(context, area, tint);
            }
            else
            {
                float width = Mathf.Min(area.width, area.width * .104f + area.height * .8f);
                Gradient(context, new Rect(0, 0, width, area.height), tint, Color.clear);
            }
            Gradient(context, new Rect(0, area.height * .45f, area.width, area.height * .55f),
                Color.clear, expansion ? new Color32(39, 13, 29, 78) : new Color32(4, 17, 33, 114), true);
        }

        private static void DrawMenuShade(MeshGenerationContext context, Rect area, Color tint)
        {
            const int segments = 48;
            var mesh = context.Allocate(segments + 1, segments * 3);
            var center = new Vector3(area.width * .5f - .89f * area.height, area.height * .7f, Vertex.nearZ);
            mesh.SetNextVertex(new Vertex { position = center, tint = tint });
            tint.a = 0;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * (2 * Mathf.PI / segments);
                var offset = new Vector3(.76f * Mathf.Cos(angle), .96f * Mathf.Sin(angle)) * area.height;
                mesh.SetNextVertex(new Vertex { position = center + offset, tint = tint });
                mesh.SetNextIndex(0);
                mesh.SetNextIndex((ushort)(i + 1));
                mesh.SetNextIndex((ushort)((i + 1) % segments + 1));
            }
        }

        internal static void DrawVignette(MeshGenerationContext context)
        {
            var r = context.visualElement.contentRect;
            bool expansion = (bool)context.visualElement.userData;
            Gradient(context, new Rect(0, r.height * .68f, r.width, r.height * .32f),
                Color.clear, expansion ? new Color32(41, 14, 30, 158) : new Color32(2, 14, 29, 186), true);
            Gradient(context, new Rect(0, 0, r.width, r.height * .18f),
                expansion ? new Color32(104, 54, 78, 48) : new Color32(12, 40, 66, 66), Color.clear, true);
            Color edge = expansion ? new Color32(151, 68, 103, 56) : new Color32(42, 91, 135, 46);
            float width = Mathf.Min(.18f * r.width, .38f * r.height);
            Gradient(context, new Rect(r.width - width, 0, width, r.height), Color.clear, edge);
        }

        private static void DrawGear(Painter2D p, float u)
        {
            Vector2 center = new Vector2(12, 12) * u;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                if (i == 0)
                    p.MoveTo(Point(a - .24f, 8.1f));
                else
                    p.LineTo(Point(a - .24f, 8.1f));
                p.LineTo(Point(a - .15f, 10.5f));
                p.LineTo(Point(a + .15f, 10.5f));
                p.LineTo(Point(a + .24f, 8.1f));
            }
            p.ClosePath();
            p.Stroke();
            p.BeginPath();
            p.Arc(center, u * 3.5f, Angle.Degrees(0), Angle.Degrees(360));
            p.Stroke();

            Vector2 Point(float angle, float radius) =>
                center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (radius * u);
        }

        internal static void DrawRule(MeshGenerationContext context)
        {
            var r = context.visualElement.contentRect;
            bool left = context.visualElement.name == "left-rule";
            Color gold = new Color32(255, 232, 179, 255);
            Color shadow = new Color32(0, 20, 33, 135);
            Gradient(context, new Rect(r.x, r.y + r.height, r.width, r.height),
                left ? Color.clear : shadow, left ? shadow : Color.clear);
            Gradient(context, r, left ? Color.clear : gold, left ? gold : Color.clear);
        }

        internal static void DrawGlyph(MeshGenerationContext context)
        {
            var glyph = context.visualElement;
            var row = (MenuRow<TitleAction>)glyph.parent;
            var palette = (MenuPalette)glyph.userData;
            var p = context.painter2D;
            float u = glyph.contentRect.width / 24;
            p.lineWidth = Mathf.Max(1, u * 1.35f);
            p.strokeColor = row.ClassListContains("selected") ? new Color32(255, 224, 163, 255) :
                Accent(palette);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            switch (row.Id)
            {
                case TitleAction.Continue:
                    Line(8, 6, 18, 12, 8, 18);
                    p.ClosePath();
                    p.fillColor = p.strokeColor;
                    p.Fill();
                    return;
                case TitleAction.Load:
                    Line(4, 16, 4, 6, 18, 6, 18, 18, 6, 18);
                    p.BezierCurveTo(Point(3, 18), Point(3, 14), Point(6, 14));
                    p.BezierCurveTo(Point(9, 14), Point(10, 17), Point(7, 18));
                    Line(9, 6, 9, 15);
                    Line(12, 9, 15, 9);
                    Line(12, 12, 15, 12);
                    Line(18, 4, 18, 20);
                    break;
                case TitleAction.NewGame:
                    Line(5, 19, 9, 15);
                    p.MoveTo(Point(6, 11));
                    p.BezierCurveTo(Point(6, 15), Point(9, 18), Point(13, 18));
                    Line(8, 13, 18, 3, 21, 2, 20, 6, 10, 16);
                    Line(4, 18, 6, 20);
                    break;
                case TitleAction.Settings:
                    DrawGear(p, u);
                    return;
                case TitleAction.Quit:
                    Line(11, 4, 5, 4, 5, 20, 11, 20);
                    Line(10, 12, 21, 12);
                    Line(17, 8, 21, 12, 17, 16);
                    break;
                case TitleAction.Back:
                    Line(11, 5, 4, 12, 11, 19);
                    Line(4, 12, 20, 12);
                    break;
                case TitleAction.Replay:
                    Line(9, 5, 9, 19, 20, 12, 9, 5);
                    Line(5, 5, 5, 19);
                    break;
                case TitleAction.Credits:
                    Line(5, 4, 19, 4, 19, 20, 5, 20, 5, 4);
                    Line(9, 8, 15, 8);
                    Line(9, 12, 15, 12);
                    Line(9, 16, 12, 16);
                    break;
                case TitleAction.Artbook:
                    Line(3, 5, 21, 5, 21, 19, 3, 19, 3, 5);
                    Line(3, 16, 9, 10, 14, 15, 17, 12, 21, 16);
                    break;
                case TitleAction.Collection:
                case TitleAction.Gallery:
                    p.MoveTo(Point(3, 16));
                    p.BezierCurveTo(Point(4, 8), Point(11, 4), Point(19, 5));
                    p.LineTo(Point(21, 12));
                    p.LineTo(Point(9, 20));
                    p.ClosePath();
                    Line(9, 20, 12, 7);
                    Line(9, 20, 17, 8);
                    Line(5, 18, 8, 9);
                    Line(7, 20, 5, 22);
                    break;
            }
            p.Stroke();

            Vector2 Point(float x, float y) => new Vector2(x, y) * u;

            void Line(params float[] coords)
            {
                p.MoveTo(Point(coords[0], coords[1]));
                for (int i = 2; i < coords.Length; i += 2)
                    p.LineTo(Point(coords[i], coords[i + 1]));
            }
        }
    }
}

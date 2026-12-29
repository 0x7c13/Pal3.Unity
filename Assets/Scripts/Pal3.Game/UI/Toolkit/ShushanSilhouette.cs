// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    // Side elevation in a 420 × 140 view. Thumbnails crop the outer peaks, keeping both chain anchors.
    internal readonly struct ShushanSilhouette
    {
        private readonly Painter2D _pen;
        private readonly float _scale;
        private readonly Vector2 _origin;
        private readonly bool _small;
        private readonly Color _ink;
        private readonly Color _sky;
        private static readonly Color Gold = new Color32(255, 213, 135, 255);

        private ShushanSilhouette(MeshGenerationContext context)
        {
            Rect rect = context.visualElement.contentRect;
            var palette = (MenuPalette)context.visualElement.userData;
            _small = rect.width < 180;
            _scale = Mathf.Min(rect.width / (_small ? 250 : 420), rect.height / 140);
            _origin = rect.center - new Vector2(210, 70) * _scale;
            _ink = palette == MenuPalette.Rose ? new Color32(37, 16, 35, 255) : new Color32(6, 20, 36, 255);
            _sky = MenuArt.Accent(palette);
            _pen = context.painter2D;
            _pen.lineCap = LineCap.Round;
            _pen.lineJoin = LineJoin.Round;
        }

        internal static void Draw(MeshGenerationContext context)
        {
            var art = new ShushanSilhouette(context);
            if (art._scale <= 0)
                return;

            art.Moon();
            art.Peaks();
            art.Chains();
            art.Cliffs();
            art.Tower();
        }

        private Color Shade(float light) => Color.Lerp(_ink, _sky, light);

        private Vector2 Point(float x, float y) => _origin + new Vector2(x, y) * _scale;

        private void Shape(Color color, params float[] xy)
        {
            _pen.fillColor = color;
            _pen.BeginPath();
            _pen.MoveTo(Point(xy[0], xy[1]));
            for (int i = 2; i < xy.Length; i += 2)
                _pen.LineTo(Point(xy[i], xy[i + 1]));
            _pen.ClosePath();
            _pen.Fill();
        }

        private void Moon()
        {
            var center = Point(210, 59);
            for (int i = _small ? 0 : 7; i >= 0; i--)
            {
                _pen.fillColor = i == 0 ? new Color32(255, 232, 187, 255) : new Color32(255, 216, 152, 7);
                _pen.BeginPath();
                _pen.Arc(center, (49 + i * 1.32f) * _scale, Angle.Degrees(0), Angle.Degrees(360));
                _pen.Fill();
            }
            if (_small)
                return;
            Color mist = new Color32(255, 233, 187, 152);
            Shape(mist, 120, 39, 147, 38, 151, 36, 166, 36, 174, 39);
            Shape(mist, 143, 42, 162, 41, 174, 42);
            Shape(mist, 242, 31, 255, 28, 265, 29, 278, 31);
            Shape(mist, 247, 34, 264, 33, 292, 34);
            Bird(133, 27, 5);
            Bird(118, 22, 3.6f);
            Bird(144, 19, 3);
        }

        private void Bird(float x, float y, float r)
        {
            Shape(Gold, x - r, y, x - r * .35f, y + .6f, x, y + 2, x + .45f * r, y, x + r, y - .4f,
                x + .4f * r, y + 1.4f, x, y + 3.7f, x - .43f * r, y + 1.7f);
        }

        private void Peaks()
        {
            Shape(Shade(.68f), 33, 98, 78, 76, 93, 53, 102, 56, 110, 42, 117, 49, 120, 48, 127, 61,
                140, 54, 146, 57, 152, 49, 165, 66, 170, 64, 182, 73, 204, 84, 232, 76, 249, 54,
                254, 55, 263, 43, 268, 48, 272, 47, 283, 61, 297, 50, 300, 53, 315, 34, 321, 43,
                324, 42, 328, 54, 346, 64, 360, 83, 396, 98);
            Shape(Shade(.49f), 7, 99, 45, 83, 52, 73, 59, 72, 72, 48, 76, 52, 80, 50, 87, 65,
                95, 62, 109, 75, 125, 68, 152, 86, 170, 79, 197, 89, 224, 92, 247, 77, 253, 80,
                279, 61, 285, 68, 290, 66, 305, 81, 313, 71, 328, 65, 335, 54, 342, 63, 346, 61,
                356, 76, 366, 79, 378, 92, 412, 99, 326, 108, 244, 111, 170, 111, 93, 108);
            if (_small)
                return;
            Color cloud = new Color32(255, 240, 209, 90);
            Shape(cloud, 20, 76, 76, 72, 101, 76);
            Shape(cloud, 4, 80, 75, 78, 88, 80);
            Shape(cloud, 305, 72, 346, 69, 383, 72);
            Shape(cloud, 328, 75, 360, 74, 397, 75);
        }

        private void Chains()
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var roof = Point(210 + side * 17, 34);
                var stake = Point(210 + side * 94, 72);
                if (!_small)
                {
                    Chain(roof, Point(210 + side * 120, 69), 12, false);
                    Chain(Point(210 + side * 29, 96), Point(210 + side * 87, 83), 13, false);
                }
                Chain(roof, stake, 19, true);
            }
        }

        // Alternate face-on and edge-on iron links along a sagging span.
        private void Chain(Vector2 start, Vector2 end, float sag, bool main)
        {
            _pen.lineWidth = (_small ? 3.6f : main ? 1.22f : .95f) * _scale;
            _pen.strokeColor = _ink;
            _pen.BeginPath();
            int count = _small ? 10 : main ? 29 : 35;
            Vector2 a = start;
            for (int i = 1; i <= count; i++)
            {
                float t = (float)i / count;
                Vector2 b = Vector2.Lerp(start, end, t) + Vector2.up * (4 * t * (1 - t) * sag * _scale);
                if (main && !_small && i % 2 == 1)
                {
                    Vector2 axis = (b - a).normalized * _scale;
                    Vector2 n = new Vector2(-axis.y, axis.x) * 1.28f;
                    _pen.MoveTo(a - axis);
                    _pen.LineTo(a + n);
                    _pen.LineTo(b + n);
                    _pen.LineTo(b + axis);
                    _pen.LineTo(b - n);
                    _pen.LineTo(a - n);
                    _pen.ClosePath();
                }
                else
                {
                    _pen.MoveTo(a);
                    _pen.LineTo(b);
                }
                a = b;
            }
            _pen.Stroke();
        }

        private void Cliffs()
        {
            Shape(Shade(.24f), 0, 100, 30, 94, 59, 82, 68, 82, 87, 72, 92, 72, 103, 81, 112, 80,
                134, 97, 160, 105, 146, 110, 102, 108, 48, 102);
            Shape(Shade(.24f), 271, 109, 286, 101, 290, 91, 313, 80, 322, 81, 326, 73, 335, 71,
                347, 78, 360, 79, 390, 96, 420, 101, 357, 103, 331, 109);
            if (!_small)
            {
                Anchor(90);
                Anchor(330);
                Pine(55, 94, 19);
                Pine(75, 87, 12);
                Pine(342, 87, 16);
                Pine(355, 92, 23);
                Pine(370, 97, 14);
            }
            Shape(_ink, 16, 101, 47, 93, 69, 89, 74, 85, 97, 84, 104, 78, 113, 78, 113, 70,
                118, 70, 118, 82, 126, 82, 130, 87, 125, 92, 121, 92, 116, 106,
                107, 109, 98, 118, 91, 112, 81, 112, 69, 104);
            Shape(_ink, 297, 82, 302, 82, 302, 70, 307, 70, 307, 80, 320, 82, 334, 85, 353, 90,
                370, 96, 401, 101, 352, 104, 341, 111, 331, 110, 320, 119, 311, 105, 305, 104, 300, 91, 293, 87);
            Shape(_ink, 177, 96, 243, 96, 237, 107, 230, 110, 225, 121, 219, 118, 208, 137,
                204, 125, 198, 122, 194, 111, 184, 109);
            if (_small)
                return;
            Shape(Shade(.2f), 183, 100, 194, 103, 200, 117, 194, 109, 190, 108);
            Shape(Shade(.16f), 231, 101, 225, 114, 223, 111, 212, 126, 218, 109);
            Shape(Shade(.14f), 125, 88, 114, 103, 109, 103, 99, 113, 106, 99);
            Shape(Shade(.14f), 298, 88, 311, 96, 322, 114, 312, 102, 309, 103);
            Color cloud = Shade(.48f);
            Shape(cloud, 47, 107, 92, 104, 168, 106, 98, 108);
            Shape(cloud, 246, 105, 326, 103, 384, 106, 302, 107);
            Shape(cloud, 129, 116, 190, 112, 217, 115, 164, 116);
            Shape(cloud, 208, 120, 235, 117, 296, 119);
            Shape(Shade(.22f), 157, 124, 193, 122, 210, 124);
        }

        // The two rear chains terminate in roofed stone pylons on the outer ridges.
        private void Anchor(float x)
        {
            Shape(_ink, x - 6, 88, x - 4, 67, x + 4, 67, x + 6, 88);
            Shape(_ink, x - 10, 63, x - 7, 64, x - 2, 61, x, 57, x + 2, 61, x + 7, 64,
                x + 10, 63, x + 7, 67, x - 7, 67);
            Shape(Gold, x - 1, 70, x, 69, x + 1, 70, x + 1, 74, x - 1, 74);
        }

        private void Pine(float x, float y, float height)
        {
            for (int i = 0; i < 3; i++)
            {
                float r = height * (.15f + .064f * i);
                float top = y - height + i * height * .24f;
                Shape(_ink, x, top, x + r, top + height * .52f, x, top + height * .46f, x - r, top + height * .52f);
            }
        }

        private void Tower()
        {
            // The square cap, five flared roofs and broad stone plinth carry the silhouette.
            Shape(_ink, 206, 15, 214, 15, 215, 20, 213, 24, 207, 24, 205, 20);
            Shape(_ink, 178, 91, 242, 91, 245, 95, 242, 99, 178, 99, 175, 95);
            Roof(78, 33, 8);
            Roof(68, 26, 7);
            Roof(58, 23, 7);
            Roof(48, 21, 8);
            Roof(37, 18, 14);
            if (_small)
                return;
            Shape(Gold, 206, 17, 214, 17, 210, 18);
            Shape(Shade(.34f), 210, 25, 211, 34, 209, 34);
            Shape(Shade(.39f), 208, 39, 212, 39, 212, 44, 210, 46, 208, 44);
            Shape(Gold, 210, 40, 211, 42, 210, 45, 209, 42);
            Shape(Shade(.65f), 176, 95, 244, 95, 237, 96, 183, 96);
            Shape(Gold, 208, 92, 208, 85, 210, 83, 212, 85, 212, 92);
            Shape(_ink, 210, 84, 210.45f, 92, 209.55f, 92);
        }

        private void Roof(float y, float radius, float rise)
        {
            float left = 210 - radius;
            float right = 210 + radius;
            float half = radius * .63f;
            Shape(_ink, 210 - half, y, 210 + half, y, 210 + half, y + 14, 210 - half, y + 14);
            _pen.fillColor = _ink;
            _pen.BeginPath();
            _pen.MoveTo(Point(left - 2, y - 5));
            _pen.BezierCurveTo(Point(left + 2, y), Point(198, y - 5), Point(207, y - rise));
            _pen.LineTo(Point(213, y - rise));
            _pen.BezierCurveTo(Point(222, y - 5), Point(right - 2, y), Point(right + 2, y - 5));
            _pen.LineTo(Point(right, y));
            _pen.LineTo(Point(right - 4, y + 2));
            _pen.LineTo(Point(left + 4, y + 2));
            _pen.LineTo(Point(left, y));
            _pen.ClosePath();
            _pen.Fill();
            if (_small)
                return;

            Shape(Shade(.43f), left + 1, y - 1, 210, y, right - 1, y - 1, right - 5, y + .4f, left + 5, y + .4f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = 210 + side * (radius - 3);
                Shape(_ink, x - .45f, y, x + .45f, y, x + .45f, y + 4, x + 1.3f, y + 5, x - 1.3f, y + 5, x - .45f, y + 4);
                x = 210 + side * half * .72f;
                Shape(Gold, x - .8f, y + 3, x + .8f, y + 3, x + .8f, y + 6, x - .8f, y + 6);
            }
        }
    }
}

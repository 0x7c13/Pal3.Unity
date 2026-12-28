// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class TitleLogo
    {
        private readonly Image _mist;
        private readonly Image _pearls;
        private readonly Image _left;
        private readonly Image _right;
        private readonly Image _top;
        private readonly Image[] _petals;

        internal Image Signature
        {
            get;
        }

        internal static float Aspect(bool expansion) => expansion ? 692f / 1848 : 560f / 2108;

        internal TitleLogo(VisualElement host, bool expansion)
        {
            // Keep the visible lettering as the layout and hit-test bounds. Ornaments can extend past it.
            Rect ink = expansion ? new Rect(46, 54, 404, 151) : new Rect(1, 27, 373, 99);
            Image Layer(string name, float x, float y, float width, float height)
            {
                var layer = new Image
                {
                    image = MenuScreen.Load<Texture2D>("UI/Title/" + name),
                    scaleMode = ScaleMode.StretchToFill,
                    pickingMode = PickingMode.Ignore
                };
                layer.style.position = Position.Absolute;
                layer.style.left = Length.Percent((x - ink.x) * 100 / ink.width);
                layer.style.top = Length.Percent((y - ink.y) * 100 / ink.height);
                layer.style.width = Length.Percent(width * 100 / ink.width);
                layer.style.height = Length.Percent(height * 100 / ink.height);
                host.Add(layer);
                return layer;
            }

            if (expansion)
            {
                _mist = Layer("MistPal3A", 0, 0, 509, 253);
                Layer("MoonPal3A", 200, 30, 250, 184);
                _pearls = Layer("Pearls", 30, 48, 432, 170);
                Layer("InkPal3A", ink.x - .02165f * ink.width, ink.y - .078f * ink.height,
                    ink.width * 1.05087f, ink.height * 1.16908f);
                Signature = Layer("SignaturePal3A", 47, 190, 84, 25);
            }
            else
            {
                _mist = Layer("MistPal3", -36, -12, 448, 180);
                Layer("MoonPal3", 106, -1, 108, 108);
                _left = Layer("BoughLeft", 40, 70, 140, 56);
                _right = Layer("BoughRight", 184, 64, 156, 78);
                _top = Layer("BoughTop", 164, 8, 84, 72);
                _left.style.transformOrigin = new TransformOrigin(Length.Percent(96), Length.Percent(65));
                _right.style.transformOrigin = new TransformOrigin(Length.Percent(4), Length.Percent(28));
                _top.style.transformOrigin = new TransformOrigin(Length.Percent(25), Length.Percent(90));
                _petals = new[]
                {
                    Layer("Petal", 76, 107, 5, 11),
                    Layer("Petal", 225, 30, 6, 13),
                    Layer("Petal", 275, 110, 5, 11)
                };
                Layer("InkPal3", ink.x - .01091f * ink.width, ink.y - .11429f * ink.height,
                    ink.width * 1.03036f, ink.height * 1.29286f);
                Signature = Layer("SignaturePal3", 16, 120, 78, 23.4f);
            }
        }

        internal void Animate(float time)
        {
            _mist.style.translate = new Translate(Length.Percent(.85f * Mathf.Sin(time * .48f)), 0);
            float breeze = Mathf.Sin(time * 1.45f) + .32f * Mathf.Sin(time * 2.67f);
            if (_pearls != null)
            {
                _pearls.style.rotate = new Rotate(Angle.Degrees(.55f * breeze));
                _pearls.style.translate = new Translate(0, Length.Percent(.75f * Mathf.Sin(time * 1.1f)));
                return;
            }

            _top.style.rotate = new Rotate(Angle.Degrees(2.7f * breeze));
            _left.style.rotate = new Rotate(Angle.Degrees(1.1f * Mathf.Sin(time * 1.45f + .7f)));
            _right.style.rotate = new Rotate(Angle.Degrees(-1.2f * Mathf.Sin(time * 1.45f - .9f)));
            for (int i = 0; i < _petals.Length; i++)
            {
                var petal = _petals[i];
                float t = Mathf.Repeat(time / (5.4f + i * .53f) + i * .36f, 1);
                float phase = t * Mathf.PI * 2 + i;
                float drift = 520 * t + 130 * Mathf.Sin(phase);
                float fall = (250 + i * 23) * t + 22 * Mathf.Sin(phase * 2);
                petal.style.translate = new Translate(Length.Percent(drift), Length.Percent(fall));
                petal.style.rotate = new Rotate(Angle.Degrees(200 * t + 55 * Mathf.Sin(phase) + 80 * i));
                petal.style.scale = new Scale(new Vector2(.68f + .3f * Mathf.Cos(phase * 2), 1));
                petal.style.opacity = .82f * Mathf.Sin(Mathf.PI * t);
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Title
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TitleScreen
    {
        private Func<int, int, RenderTexture> _resize;
        private Image _landscape;
        private Image _ink;
        private Image _mist;
        private Image _haze;
        private VisualElement _leftRule;
        private VisualElement _rightRule;
        private VisualElement _brand;
        private VisualElement _shade;
        private int _width;
        private int _height;
        private Rect _safe;
        private float _rowHeight;
        private float _started;
        private float _flight = -1;
        private float _initialOpacity;
        private Rect _opening;
        private Rect _dock;
        private float _previousProgress = -1;
        private bool _choicesVisible;

        private void InitArt()
        {
            _landscape = Root.Q<Image>("landscape");
            _landscape.scaleMode = ScaleMode.StretchToFill;
            _shade = Root.Q("shade");
            var vignette = Root.Q("vignette");
            vignette.userData = _expansion;
            vignette.generateVisualContent += TitleArt.DrawVignette;
            _leftRule = _enter.Q("left-rule");
            _rightRule = _enter.Q("right-rule");
            _leftRule.generateVisualContent += TitleArt.DrawRule;
            _rightRule.generateVisualContent += TitleArt.DrawRule;
            _shade.userData = _expansion;
            _shade.generateVisualContent += TitleArt.DrawShade;
            _brand = Root.Q("brand");
            _ink = Root.Q<Image>("ink");
            _ink.image = Load<Texture2D>(_expansion ? "UI/Title/InkPal3A" : "UI/Title/InkPal3");
            _mist = Root.Q<Image>("mist");
            _haze = Root.Q<Image>("haze");
            _mist.image = _haze.image = Load<Texture2D>("UI/Title/cloud");
            _mist.scaleMode = _haze.scaleMode = _ink.scaleMode = ScaleMode.StretchToFill;
            _haze.style.rotate = new Rotate(Angle.Degrees(180));
            _mist.tintColor = _expansion ? new Color(1, .93f, .96f) : new Color(.92f, .97f, 1);
        }

        internal void ShowLandscape(Func<int, int, RenderTexture> resize)
        {
            _resize = resize;
            _landscape.image = resize(_width, _height);
            _started = Time.unscaledTime;
        }

        private void Layout()
        {
            bool resized = _width != Screen.width || _height != Screen.height;
            _width = Math.Max(1, Screen.width);
            _height = Math.Max(1, Screen.height);
            _safe = Screen.safeArea;
            if (_resize != null && (resized || _landscape.image is RenderTexture texture && !texture.IsCreated()))
            {
                var image = _resize(_width, _height);
                if (image == null)
                    return;
                _landscape.image = image;
            }

            Rect safe = SafeArea(_safe, _width, _height);
            float x = safe.x;
            float y = safe.y;
            float w = safe.width;
            float h = safe.height;
            bool portrait = w <= h;
            float left = x + Mathf.Max(w * (portrait ? .115f : .104f), w * .5f - .99f * h);
            float right = x + w - Mathf.Max(w * .04f, w * .5f - 1.64f * h);
            float ratio = _expansion ? 692f / 1848 : 560f / 2108;
            float big = portrait ? w * .88f : Mathf.Min(w * .68f, h * 1.25f);
            _opening = new Rect(x + (w - big) / 2, y + (h - big * ratio) / 2, big, big * ratio);

            bool compact = h <= 450;
            float bottom = y + h * (portrait ? .895f : compact ? .95f : h <= 610 ? .91f : .88f);
            float min = Application.isMobilePlatform ? Mathf.Max(44f, Screen.dpi * .28f) : 44f;
            float rowHeight = h <= 610 ? Mathf.Clamp(h * .076f, 44, 46) : Mathf.Max(46, h * .0685f);
            int capacity = _model.MainRowCapacity;
            _rowHeight = Mathf.Min(Mathf.Max(min, rowHeight), (bottom - y - h * .19f) / capacity);
            DragThreshold = Mathf.Max(10f, _rowHeight * .3f);
            float font = Mathf.Min(_rowHeight * .47f, w * (portrait ? .047f : .04f),
                Mathf.Max(compact ? 19 : 21, h * .0308f));
            float column = Mathf.Min(font * 16f, x + w - left - .05f * w);

            // Keep the left edge beside the menu icons and reserve room for the optional continue row.
            float dockLeft = left - .035f * Mathf.Min(w, h);
            float gap = h * .025f;
            float dockBottom = bottom - capacity * _rowHeight - gap;
            float dockWidth = Mathf.Min(w * (portrait ? .66f : .4f), h * .58f, (dockBottom - y - gap) / ratio);
            float dockHeight = dockWidth * ratio;
            float dockTop = Mathf.Min(y + .265f * h - dockHeight / 2, dockBottom - dockHeight);
            _dock = new Rect(dockLeft, dockTop, dockWidth, dockHeight);
            Place(_choices, left, bottom - _rows.Count * _rowHeight, column, _rowHeight * _rows.Count);
            foreach (var row in _rows.Values)
                row.Layout(_rowHeight, font);

            _shortcut.style.fontSize = font * .55f;
            _shortcut.style.height = font * .9f;
            _shortcut.style.minWidth = font;
            _shortcut.style.paddingLeft = _shortcut.style.paddingRight = font * .2f;
            _shortcut.style.marginLeft = font * .65f;

            float prompt = Mathf.Min(Mathf.Max(21, h * .0315f), w * .058f);
            Place(_enter, x, y + h * .883f - prompt, w, prompt * 2);
            _prompt.style.fontSize = prompt;
            _prompt.style.letterSpacing = 18;
            _prompt.style.marginLeft = _prompt.style.marginRight = prompt;
            _leftRule.style.width = _rightRule.style.width = prompt * 3.8f;
            _leftRule.style.height = _rightRule.style.height = Mathf.Max(1, Mathf.Round(prompt / 21));

            LayoutFooter(left, right, x + w / 2, y + h, h, compact);
            _brand.pickingMode = _model.Intro ? PickingMode.Ignore : PickingMode.Position;
            _choices.style.display = _model.Intro ? DisplayStyle.None : DisplayStyle.Flex;
            _enter.style.display = _model.Intro ? DisplayStyle.Flex : DisplayStyle.None;
            _previousProgress = -1;
            Animate();
        }

        private void LayoutFooter(float left, float right, float midpoint, float bottom, float height, bool compact)
        {
            bool hidden = compact || _model.Intro;
            _version.style.display = hidden ? DisplayStyle.None : DisplayStyle.Flex;
            _hints.style.display = hidden ? DisplayStyle.None : DisplayStyle.Flex;
            if (hidden)
                return;

            float foot = Mathf.Max(12, height * .0172f);
            float width = right - left;
            float center = bottom - height * (height <= 610 ? .045f : .068f);
            // Keep the group number together, even when the credits need a second line.
            float lineWidth = foot * 20;
            bool wrap = width < lineWidth;
            string separator = wrap ? "\n" : " ";
            _version.text = $"v{Application.version}   柒才 @ B站{separator}Q群: 252315306";
            _version.style.fontSize = Mathf.Min(foot * .94f, width / 12);
            _version.style.letterSpacing = 8;
            float versionWidth = Mathf.Min(width, lineWidth);
            float versionHeight = foot * (wrap ? 3 : 2);
            Place(_version, left, center - versionHeight / 2, versionWidth, versionHeight);

            float hintStart = left + versionWidth;
            if (right - hintStart < 21 * 11)
            {
                // On narrow screens keep controller hints below the credits when space permits.
                hintStart = left;
                center += versionHeight / 2 + foot;
            }
            float hintWidth = Mathf.Min(right - hintStart, foot * 22);
            if (hintWidth < 21 * 11 || center + foot > bottom)
            {
                _hints.style.display = DisplayStyle.None;
                return;
            }
            float hintLeft = Mathf.Clamp(midpoint - hintWidth / 2, hintStart, right - hintWidth);
            Place(_hints, hintLeft, center - foot, hintWidth, foot * 2);
            MenuPrompts.Layout(_hints, Mathf.Min(foot, hintWidth / 21));
        }

        private void Animate()
        {
            float now = Time.unscaledTime;
            float since = now - _started;
            float progress = _model.Intro ? 0 : _flight < 0 ? 1 : Mathf.Clamp01((now - _flight) / .68f);
            float t = 1 - Mathf.Pow(1 - progress, 4);
            float w = Mathf.Lerp(_opening.width, _dock.width, t);
            float h = Mathf.Lerp(_opening.height, _dock.height, t);
            if (_previousProgress != progress)
            {
                _previousProgress = progress;
                Place(_brand, Mathf.Lerp(_opening.x, _dock.x, t), Mathf.Lerp(_opening.y, _dock.y, t), w, h);
                if (_expansion)
                    Place(_ink, -w * .02165f, -h * .078f, w * 1.05087f, h * 1.16908f);
                else
                    Place(_ink, -w * .01091f, -h * .11429f, w * 1.03036f, h * 1.29286f);
                Place(_mist, -w * .085f, -h * (_expansion ? .10f : .14f), w * 1.17f, h * (_expansion ? .94f : 1.28f));
                Place(_haze, w * (_expansion ? .15f : -.04f), h * (_expansion ? .31f : 0), w * (_expansion ? .74f : 1.15f), h * (_expansion ? .76f : 1.28f));
                _shade.style.opacity = t;
                float unveil = Mathf.SmoothStep(0, 1, progress * 2.1f);
                // A second tap on the entrance prompt can overlap a menu row on small screens.
                _choicesVisible = unveil >= .5f;
                _choices.style.opacity = _version.style.opacity = _hints.style.opacity = unveil;
                _choices.style.translate = new Translate(0, _rowHeight * .14f * (1 - unveil));
            }
            if (_model.Intro)
                _initialOpacity = Mathf.SmoothStep(0, 1, (since - .34f) / 1.65f);
            float ink = Mathf.Lerp(_initialOpacity, 1, t);
            _brand.style.opacity = _model.Intro ? 1 : Mathf.Max(ink, t);
            _ink.style.opacity = _model.Intro ? ink : 1;
            _ink.style.scale = new Scale(Vector3.one * (1 + .025f * (1 - ink)));
            if (_model.Intro)
            {
                float appear = Mathf.SmoothStep(0, 1, (since - 1.48f) / .84f);
                _enter.style.opacity = appear;
                _enter.style.translate = new Translate(0, _height * .01f * (1 - appear));
                _prompt.style.opacity = .86f + .14f * Mathf.Cos(since * (2 * Mathf.PI / 3.8f));
            }
            float fog = Mathf.Lerp(.51f, .42f, t) * (_model.Intro ? Mathf.SmoothStep(0, 1, (since - .18f) / 1.7f) : 1);
            _mist.style.opacity = fog * .75f;
            _haze.style.opacity = fog * .53f;
            _mist.style.translate = new Translate(w * .018f * Mathf.Sin(since * Mathf.PI / 9), 0);
            _haze.style.translate = new Translate(-w * .016f * Mathf.Sin((since + 4) * Mathf.PI / 13), 0);
        }
    }
}

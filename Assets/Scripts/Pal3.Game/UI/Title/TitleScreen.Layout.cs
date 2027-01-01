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
        private TitleLogo _logo;
        private VisualElement _leftRule;
        private VisualElement _rightRule;
        private VisualElement _brand;
        private VisualElement _introCover;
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
        private bool _silhouette;
        private bool _choicesPainted;

        private void InitArt()
        {
            _landscape = Root.Q<Image>("landscape");
            _landscape.scaleMode = ScaleMode.ScaleAndCrop;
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
            _brand.pickingMode = PickingMode.Ignore;
            _brand.style.transformOrigin = new TransformOrigin(0, 0);
            _logo = new TitleLogo(_brand, _expansion);
        }

        internal bool PanelAttached => Root.panel != null && _choices.panel == Root.panel;

        internal bool ChoicesReady => _choicesPainted && PanelAttached && Interactive && _choicesVisible && _choices.childCount > 0 &&
            _choices.worldBound.width > 0 && _choices.worldBound.height > 0 && _choices.resolvedStyle.opacity > 0;

        // Back returns to the entrance prompt on the same screen, deliberately hiding the choices.
        internal bool ReturnViewReady => _model.Intro
            ? PanelAttached && Interactive && _enter.worldBound.width > 0 && _enter.resolvedStyle.opacity > 0
            : ChoicesReady;

        internal void ShowStaticTitle()
        {
            _choices.generateVisualContent += _ => _choicesPainted = true;
            ShowSilhouette();
        }

        private void ShowSilhouette()
        {
            if (_silhouette)
                return;
            _silhouette = true;
            _landscape.image = null;
            _landscape.userData = _expansion ? MenuPalette.Rose : MenuPalette.Blue;
            _landscape.generateVisualContent += ShushanSilhouette.Draw;
            _landscape.MarkDirtyRepaint();
        }

        internal void ShowLandscape(Func<int, int, RenderTexture> resize)
        {
            bool alreadyVisible = _silhouette;
            _resize = resize;
            RefreshBackdrop();
            if (!alreadyVisible)
                _started = Time.unscaledTime;
        }

        protected override void RefreshBackdrop()
        {
            var image = _resize?.Invoke(_width, _height);
            if (image == null)
            {
                _resize = null;
                ShowSilhouette();
                return;
            }
            if (_silhouette)
            {
                _landscape.generateVisualContent -= ShushanSilhouette.Draw;
                _silhouette = false;
            }
            _landscape.image = image;
        }

        private void Layout()
        {
            bool resized = _width != Screen.width || _height != Screen.height;
            _width = Math.Max(1, Screen.width);
            _height = Math.Max(1, Screen.height);
            _safe = GameViewport.Bounds;
            if (_resize != null && resized)
                RequestBackdropRefresh(immediate: false);

            Rect safe = SafeArea(_safe, _width, _height);
            float x = safe.x;
            float y = safe.y;
            float w = safe.width;
            float h = safe.height;
            bool portrait = w <= h;
            float left = x + Mathf.Max(w * (portrait ? .115f : .104f), w * .5f - .99f * h);
            float right = x + w - Mathf.Max(w * .04f, w * .5f - 1.64f * h);
            float ratio = TitleLogo.Aspect(_expansion);
            float big = portrait ? w * .88f : Mathf.Min(w * .68f, h * 1.25f);
            _opening = new Rect(x + (w - big) / 2, y + (h - big * ratio) / 2, big, big * ratio);

            bool compact = h <= 450;
            float bottom = y + h * (portrait ? .895f : h <= 610 ? .91f : .88f);
            // Scale both minimums below 540p so the six rows leave the same room for the logo.
            float scale = Mathf.Min(1f, h / 540f);
            float font = Mathf.Min(w * (portrait ? .047f : .04f), Mathf.Max(21f * scale, h * .0308f));
            int capacity = _model.MainRowCapacity;
            _rowHeight = Mathf.Max(44f * scale, font * 2.25f);
            // Allow fingertip drift without stretching the rows on high-DPI phones.
            DragThreshold = Mathf.Max(10f, _rowHeight * (Application.isMobilePlatform ? .45f : .3f));
            float column = Mathf.Min(font * 16f, x + w - left - .05f * w);

            // Keep the left edge beside the menu icons and reserve room for the optional continue row.
            float dockLeft = left - .035f * Mathf.Min(w, h);
            float gap = h * .025f;
            float dockBottom = bottom - capacity * _rowHeight - gap;
            float dockWidth = Mathf.Min(w * (portrait ? .66f : .4f), h * .58f, (dockBottom - y - gap) / (ratio + .13f));
            float dockHeight = dockWidth * ratio;
            float dockTop = Mathf.Min(y + .265f * h - dockHeight / 2, dockBottom - dockHeight - dockWidth * .045f);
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
            _choices.style.display = _model.Intro ? DisplayStyle.None : DisplayStyle.Flex;
            _enter.style.display = _model.Intro ? DisplayStyle.Flex : DisplayStyle.None;
            Place(_brand, _opening.x, _opening.y, _opening.width, _opening.height);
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
            // Stack the attribution if the original footer and controls fit side by side.
            const float minHintWidth = 21 * 11;
            float fullWidth = foot * 22;
            float compactWidth = foot * 15;
            bool wrap = width < fullWidth || (width - fullWidth < minHintWidth && width - compactWidth >= minHintWidth);
            string separator = wrap ? "\n" : "   ";
            _version.text = $"v{Application.version}   Q群: 252315306{separator}柒才(0x7c13)";
            _version.style.fontSize = Mathf.Min(foot * .94f, width / 15);
            _version.style.letterSpacing = 8;
            float versionWidth = Mathf.Min(width, wrap ? compactWidth : fullWidth);
            float versionHeight = foot * (wrap ? 3 : 2);
            Place(_version, left, center - versionHeight / 2, versionWidth, versionHeight);

            float hintStart = left + versionWidth;
            if (right - hintStart < minHintWidth)
            {
                // On narrow screens keep controller hints below the version when space permits.
                hintStart = left;
                center += versionHeight / 2 + foot;
            }
            float hintWidth = Mathf.Min(right - hintStart, foot * 22);
            if (hintWidth < minHintWidth || center + foot > bottom)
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
            if (_previousProgress != progress)
            {
                _previousProgress = progress;
                Vector2 offset = (_dock.position - _opening.position) * t;
                _brand.style.translate = new Translate(offset.x, offset.y);
                _brand.style.scale = new Scale(Vector2.one * (w / _opening.width));
                // The opening logo is part of the tap-to-enter area until it docks.
                _logo.Signature.pickingMode = progress >= 1 ? PickingMode.Position : PickingMode.Ignore;
                _shade.style.opacity = t;
                float unveil = Mathf.SmoothStep(0, 1, progress * 2.1f);
                // A second tap on the entrance prompt can overlap a menu row on small screens.
                if (!_choicesVisible && unveil >= .5f)
                    Highlight();
                _choicesVisible = unveil >= .5f;
                _choices.style.opacity = _version.style.opacity = _hints.style.opacity = unveil;
                _choices.style.translate = new Translate(0, _rowHeight * .14f * (1 - unveil));
            }
            if (_model.Intro)
                _initialOpacity = Mathf.SmoothStep(0, 1, (since - .34f) / 1.65f);
            float ink = Mathf.Lerp(_initialOpacity, 1, t);
            if (ink < 1 && _introCover == null)
            {
                _introCover = new VisualElement { pickingMode = PickingMode.Ignore };
                _introCover.AddToClassList("fill");
                _introCover.style.backgroundColor = StartupNotice.BackgroundColor;
                Root.Insert(Root.IndexOf(_brand), _introCover);
            }
            if (_introCover != null)
            {
                _introCover.style.opacity = 1 - ink;
                if (ink >= 1)
                {
                    _introCover.RemoveFromHierarchy();
                    _introCover = null;
                }
            }
            _brand.style.opacity = ink;
            _logo.Animate(since);
            if (_model.Intro)
            {
                float appear = Mathf.SmoothStep(0, 1, (since - 1.48f) / .84f);
                _enter.style.opacity = appear;
                _enter.style.translate = new Translate(0, _height * .01f * (1 - appear));
                _prompt.style.opacity = .86f + .14f * Mathf.Cos(since * (2 * Mathf.PI / 3.8f));
            }
        }
    }
}

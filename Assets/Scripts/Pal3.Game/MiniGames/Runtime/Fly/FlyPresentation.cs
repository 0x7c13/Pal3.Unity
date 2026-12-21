// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class FlyPresentation : IDisposable
    {
        private const string FlyFolder = @"SubGame\KillFlyer\";
        private readonly MiniGameScreen _screen;
        private readonly Dictionary<string, Sprite> _sprites = new();
        private readonly List<RawImage> _flies = new();
        private readonly IDisposable _layout;
        private readonly RectTransform _background;
        private readonly RectTransform _resultLayer;
        private readonly TextMeshProUGUI _cost;
        private readonly TextMeshProUGUI _result;
        private readonly Image[] _note = new Image[9];
        private readonly Texture2D _snapshot;
        private readonly bool _previousPointerPressConfirms;
        private readonly string _killedText;
        private readonly string _moneyText;
        private bool _disposed;

        internal FlyPresentationState State
        {
            get; private set;
        }

        internal bool HasBackground => _snapshot != null;

        internal bool CanConfirm => !_disposed && _screen.CanAcceptInput && State.CanConfirm(_screen.InputFrame);

        internal Action Confirm;

        internal FlyPresentation(MiniGameScreen screen, int healthCost)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            if (!screen.IsOpen)
                throw new ObjectDisposedException(nameof(screen));
            State = new FlyPresentationState(healthCost);
            _previousPointerPressConfirms = screen.PointerPressConfirms;
            foreach (string leaf in new[] { "Flyer_nor", "Flyer_gold", "FlyerDie" })
                Require(FlyFolder + leaf + ".tga", 32, 32, atlas: true);
            foreach (string leaf in new[] { "Kill", "Kill_pa" })
                Require(FlyFolder + leaf + ".tga", 64, 57, atlas: true);
            for (int index = 0; index < _note.Length; index++)
                Require(@"UI\Flex\Note" + index + ".tga", 32, 32);
            string language = screen.Resources.ReadBaseDataText("AssisLang.lang");
            string Text(int id)
            {
                Match match = Regex.Match(language, $@"(?m)^\s*Lang{id:000}\s+\$([^&]+)&");
                if (!match.Success)
                    throw new InvalidDataException("Missing native fly language entry: " + id);
                return match.Groups[1].Value.Replace("\\n", "\n");
            }
            _killedText = Text(258);
            _moneyText = Text(259);
            try
            {
                // Null delegate is the explicitly supported resource-editor preview.
                // A formal game service must either return its owned image or fail.
                if (screen.Context.CaptureFlyBackground != null)
                    _snapshot = screen.Context.CaptureFlyBackground() ??
                        throw new InvalidOperationException("The world snapshot service returned no image.");
                _layout = screen.UseFlyLayout();
                screen.PointerPressConfirms = true;
                _background = MiniGameScreen.Rect("Native fly background", screen.Root,
                    new Vector2(800, 600), Vector2.zero);
                _background.SetAsFirstSibling();
                var backgroundImage = _background.gameObject.AddComponent<RawImage>();
                backgroundImage.texture = _snapshot;
                backgroundImage.color = new Color(1, 1, 1, 62f / 255);
                backgroundImage.raycastTarget = false;
                backgroundImage.enabled = HasBackground;
                _cost = screen.Label($"精减少 {healthCost}", screen.Root,
                    new Vector2(168, 32), new Vector2(-16, 126), 16);
                _cost.name = "Native fly cost";
                _cost.alignment = TextAlignmentOptions.TopLeft;
                _cost.margin = new Vector4(8, 4, 8, 4);
                _cost.textWrappingMode = TextWrappingModes.NoWrap;
                _cost.overflowMode = TextOverflowModes.Truncate;
                _resultLayer = MiniGameScreen.Rect("Native fly result layer", screen.Root,
                    new Vector2(800, 600), Vector2.zero);
                var targetRect = MiniGameScreen.Rect("确认结果", _resultLayer, new Vector2(800, 600), Vector2.zero);
                var blocker = targetRect.gameObject.AddComponent<Image>();
                blocker.color = Color.clear;
                var target = targetRect.gameObject.AddComponent<MiniGameButton>();
                target.IsInputBlocked = () => _screen.IsInputBlocked;
                target.targetGraphic = blocker;
                target.transition = Selectable.Transition.None;
                target.navigation = new Navigation { mode = Navigation.Mode.None };
                target.PressOnPointerDown = () => true;
                target.IgnorePointerPress = () => !CanConfirm;
                target.onClick.AddListener(() => { if (CanConfirm) Confirm?.Invoke(); });
                for (int index = 0; index < _note.Length; index++)
                {
                    var rect = MiniGameScreen.Rect("Native fly note " + index, _resultLayer, Vector2.zero, Vector2.zero);
                    _note[index] = rect.gameObject.AddComponent<Image>();
                    // Get retains Note8's real black pixels with alpha207.
                    _note[index].sprite = _sprites[@"UI\Flex\Note" + index + ".tga"];
                    _note[index].raycastTarget = false;
                }
                _result = screen.Label(string.Empty, _resultLayer, new Vector2(132, 132), new Vector2(-34, 76), 16);
                _result.name = "Native fly result";
                _result.margin = new Vector4(8, 8, 8, 8);
                _result.alignment = TextAlignmentOptions.TopLeft;
                _result.color = new Color32(31, 251, 255, 255);
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Require(string path, int width, int height, bool atlas = false)
        {
            Sprite sprite = _screen.Art.Get(path, 0) ?? throw new FileNotFoundException("Missing native fly artwork", path);
            if (sprite.rect.width != width || sprite.rect.height != height)
                throw new InvalidDataException("Unexpected native fly artwork size: " + path);
            if (atlas && !_screen.Art.ContainsAtlasEntry(path))
                throw new InvalidDataException("Expected a native UI_opt atlas frame: " + path);
            _sprites.Add(path, sprite);
        }

        internal void Restart(int healthCost)
        {
            ClearFlies();
            State = new FlyPresentationState(healthCost);
            _cost.text = $"精减少 {healthCost}";
            Render();
        }

        internal RawImage CreateFly(bool gold)
        {
            if (_disposed || !_screen.IsOpen)
                throw new ObjectDisposedException(nameof(FlyPresentation));
            string path = FlyFolder + (gold ? "Flyer_gold.tga" : "Flyer_nor.tga");
            var image = MiniGameScreen.Rect(path, _screen.Board, Vector2.one * FlyPresentationState.FlySize, Vector2.zero)
                .gameObject.AddComponent<RawImage>();
            _flies.Add(image);
            image.raycastTarget = false;
            SetFrame(image, _sprites[path]);
            return image;
        }

        private static void SetFrame(RawImage image, Sprite sprite)
        {
            image.texture = sprite.texture;
            Rect rect = sprite.rect;
            image.uvRect = new Rect(rect.x / sprite.texture.width, rect.y / sprite.texture.height,
                rect.width / sprite.texture.width, rect.height / sprite.texture.height);
        }

        internal void MarkDead(RawImage image)
        {
            if (!_disposed && _screen.IsOpen)
                SetFrame(image, _sprites[FlyFolder + "FlyerDie.tga"]);
        }

        internal void Advance(float deltaTime)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            State.Advance(deltaTime, _screen.InputFrame);
            Render();
        }

        internal void BeginResult(int killed, int money)
        {
            if (_disposed || !_screen.IsOpen || State.ResultVisible)
                return;
            _result.text = $"\n\n {_killedText} {killed} 只\n {_moneyText} {money}";
            State.BeginResult(_screen.InputFrame);
            Render();
        }

        internal void SetMessage(string message)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _screen.Status.text = message ?? string.Empty;
            _screen.Status.rectTransform.sizeDelta = new Vector2(740, 58);
            _screen.Status.rectTransform.anchoredPosition = new Vector2(0, -160);
            _screen.Status.gameObject.SetActive(!string.IsNullOrEmpty(message));
            _screen.Status.transform.SetAsLastSibling();
        }

        private void Render()
        {
            _cost.gameObject.SetActive(State.CostVisible);
            _cost.color = new Color(31f / 255, 251f / 255, 1, State.CostAlpha);
            _resultLayer.gameObject.SetActive(State.ResultVisible);
            if (!State.ResultVisible)
                return;
            Rect r = State.NoteRect;
            float w = Math.Min(32, (int)r.width / 2), h = Math.Min(32, (int)r.height / 2);
            Rect[] pieces =
            {
                new(r.xMin, r.yMin, w, h), new(r.xMin, r.yMax - h, w, h),
                new(r.xMax - w, r.yMax - h, w, h), new(r.xMax - w, r.yMin, w, h),
                new(r.xMin, r.yMin + h, w, r.height - 2 * h),
                new(r.xMin + w, r.yMax - h, r.width - 2 * w, h),
                new(r.xMax - w, r.yMin + h, w, r.height - 2 * h),
                new(r.xMin + w, r.yMin, r.width - 2 * w, h),
                new(r.xMin + w, r.yMin + h, r.width - 2 * w, r.height - 2 * h),
            };
            for (int index = 0; index < _note.Length; index++)
            {
                Rect piece = pieces[index];
                _note[index].rectTransform.anchoredPosition = FlyPresentationState.ToBoardRect(piece).center;
                _note[index].rectTransform.sizeDelta = piece.size;
                _note[index].enabled = piece.width > 0 && piece.height > 0;
            }
            _result.gameObject.SetActive(State.ResultElapsed >= .5f);
        }

        private static void Retire(GameObject item)
        {
            item.SetActive(false);
            // Remove deferred-destruction children before restoring sibling indices.
            item.transform.SetParent(null, false);
            MiniGameScreen.DestroyOwned(item);
        }

        private void ClearFlies()
        {
            foreach (RawImage fly in _flies)
                if (fly != null)
                    Retire(fly.gameObject);
            _flies.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Confirm = null;
            ClearFlies();
            if (_background != null)
                Retire(_background.gameObject);
            if (_cost != null)
                Retire(_cost.gameObject);
            if (_resultLayer != null)
                Retire(_resultLayer.gameObject);
            if (_snapshot != null)
                MiniGameScreen.DestroyOwned(_snapshot);
            _screen.PointerPressConfirms = _previousPointerPressConfirms;
            _layout?.Dispose();
        }
    }
}
#endif

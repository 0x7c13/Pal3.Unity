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
    using UnityEngine;
    using UnityEngine.UIElements;
    using UI.Toolkit;

    internal sealed class FlyPresentation : IDisposable
    {
        private const string FlyFolder = @"SubGame\KillFlyer\";
        private readonly MiniGameScreen _screen;
        private readonly Dictionary<string, Sprite> _sprites = new();
        private readonly List<Image> _flies = new();
        private readonly Image _background;
        private readonly UnityEngine.UIElements.Label _cost;
        private readonly UnityEngine.UIElements.Label _result;
        private readonly UnityEngine.UIElements.VisualElement _report;
        private readonly Texture2D _snapshot;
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
            foreach (string leaf in new[] { "Flyer_nor", "Flyer_gold", "FlyerDie" })
                Require(FlyFolder + leaf + ".tga", 32, 32, atlas: true);
            foreach (string leaf in new[] { "Kill", "Kill_pa" })
                Require(FlyFolder + leaf + ".tga", 64, 57, atlas: true);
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
                screen.SizeBoard(new Vector2(800, 600));
                screen.Board.style.overflow = Overflow.Hidden;
                screen.HideReadout();
                _background = MenuPage.Add(screen.Hud.Root, new Image { image = _snapshot, scaleMode = ScaleMode.ScaleAndCrop }, default);
                _background.style.width = _background.style.height = Length.Percent(100);
                _background.style.opacity = .59f;
                _background.SendToBack();
                _cost = MiniGameHud.Caption(screen.Hud.Stage, $"精减少 {healthCost}", new Rect(308, 18, 184, 44));
                _cost.AddToClassList("plaque");
                _report = screen.Hud.Dialog("打苍蝇", new Rect(210, 158, 380, 248), out _result, "继续",
                    () => CanConfirm, () => Confirm?.Invoke());
                // Only the confirm button should intercept clicks over the board controls.
                _report.pickingMode = PickingMode.Ignore;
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

        internal Image CreateFly(bool gold)
        {
            if (_disposed || !_screen.IsOpen)
                throw new ObjectDisposedException(nameof(FlyPresentation));
            string path = FlyFolder + (gold ? "Flyer_gold.tga" : "Flyer_nor.tga");
            var image = MenuPage.Add(_screen.Board, new Image(), new Rect(Vector2.zero, Vector2.one * FlyPresentationState.FlySize));
            _flies.Add(image);
            image.pickingMode = PickingMode.Ignore;
            SetFrame(image, _sprites[path]);
            return image;
        }

        private static void SetFrame(Image image, Sprite sprite)
        {
            image.sprite = sprite;
        }

        internal void MarkDead(Image image)
        {
            if (!_disposed && _screen.IsOpen)
                SetFrame(image, _sprites[FlyFolder + "FlyerDie.tga"]);
        }

        internal void Advance(float deltaTime)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            bool settled = State.ResultVisible && State.ResultElapsed >= .5f;
            State.Advance(deltaTime, _screen.InputFrame);
            if (!settled)
                Render();
        }

        internal void BeginResult(int killed, int money)
        {
            if (_disposed || !_screen.IsOpen || State.ResultVisible)
                return;
            string result = $"{_killedText} {killed} 只\n {_moneyText} {money}";
            _result.text = result;
            State.BeginResult(_screen.InputFrame);
            Render();
        }

        internal void SetMessage(string message)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _screen.Status.text = message ?? string.Empty;
            if (string.IsNullOrEmpty(message))
                _screen.HideReadout();
            else
                _screen.ShowReadout(new Rect(30, 431, 740, 58), 18, true);
        }

        private void Render()
        {
            _cost.visible = State.CostVisible;
            _cost.style.opacity = State.CostAlpha;
            _report.visible = State.ResultVisible;
            if (!State.ResultVisible)
                return;
            float t = Mathf.Clamp01(State.ResultElapsed / .5f);
            _report.style.opacity = t;
            _report.style.scale = new UnityEngine.UIElements.Scale(Vector3.one * (1 - .14f * (1 - t) * (1 - t)));
        }

        private void ClearFlies()
        {
            foreach (Image fly in _flies)
                if (fly != null)
                    fly.RemoveFromHierarchy();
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
                _background.RemoveFromHierarchy();
            _cost?.RemoveFromHierarchy();
            _report?.RemoveFromHierarchy();
            _screen.HideReadout();
            if (_snapshot != null)
                MiniGameScreen.DestroyOwned(_snapshot);
        }
    }
}
#endif

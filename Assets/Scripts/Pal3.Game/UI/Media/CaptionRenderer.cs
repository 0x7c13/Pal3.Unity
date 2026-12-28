// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Media
{
    using System;
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Logging;
    using Engine.Services;
    using Input;
    using Script.Waiter;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using UI.Toolkit;

    public sealed class CaptionRenderer : IDisposable,
#if PAL3A
        ICommandExecutor<UIDisplayNextCaptionCommand>,
#endif
        ICommandExecutor<UIDisplayXueJianPictureCommand>,
        ICommandExecutor<UIDisplayCaptionCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private const int COLUMN_PIXELS = 42;
        private const float COLUMN_SECONDS = 2f;
#if PAL3A
        private const float HOLD_SECONDS = 3f;
        private const float SECOND_ROW_TOP = 312f;
#elif PAL3
        private const float HOLD_SECONDS = 5f;
#endif
        private const float FADE_SECONDS = 3f;

        private readonly GameResourceProvider _gameResourceProvider;
        private readonly PlayerInputActions _playerInputActions;

        private Coroutine _playback;
        private WaitUntilCanceled _waiter;
        private VisualOverlay _page;
        private ITexture2D _texture;
        private bool _skipRequested;
#if PAL3A
        private bool _expectsNextRow;
        private Image[] _nextColumns;
        private ITexture2D _nextTexture;
#endif

        public CaptionRenderer(GameResourceProvider gameResourceProvider,
            PlayerInputActions playerInputActions)
        {
            _gameResourceProvider = Requires.IsNotNull(gameResourceProvider, nameof(gameResourceProvider));
            _playerInputActions = Requires.IsNotNull(playerInputActions, nameof(playerInputActions));
            _playerInputActions.Cutscene.Continue.performed += CutsceneContinueOnPerformed;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            ClearPage();
            _playerInputActions.Cutscene.Continue.performed -= CutsceneContinueOnPerformed;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private void CutsceneContinueOnPerformed(InputAction.CallbackContext obj)
        {
            if (_page != null)
                _skipRequested = true;
        }

        internal bool ShowingPoem
        {
            get; private set;
        }

        private void ClearPage()
        {
            ShowingPoem = false;
            if (_playback != null)
            {
                Pal3.Instance.StopCoroutine(_playback);
                _playback = null;
            }

            if (_page != null)
            {
                _page.Close();
                _page = null;
            }

            _texture?.Destroy();
            _texture = null;
#if PAL3A
            _nextTexture?.Destroy();
            _nextTexture = null;
            _expectsNextRow = false;
            _nextColumns = null;
#endif
            _skipRequested = false;
            _waiter?.CancelWait();
            _waiter = null;
        }

        private void ShowPage(string textureName, int numberOfLines, bool hasNextPage)
        {
            ClearPage();
            if (numberOfLines <= 0)
                return;

            try
            {
                _texture = _gameResourceProvider.GetCaptionTexture(textureName);
                if (_texture?.NativeObject is not Texture texture)
                {
                    ClearPage();
                    return;
                }

                _page = VisualOverlay.Create(Pal3.Instance.transform, "Caption", 2);
                var columns = BuildRow(texture, numberOfLines, hasNextPage ? 50f : null);
#if PAL3A
                _expectsNextRow = hasNextPage;
#endif

                if (!hasNextPage)
                {
                    _waiter = new WaitUntilCanceled();
                    Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_waiter));
                }

                _skipRequested = false;
                _playback = Pal3.Instance.StartCoroutine(PlayPage(columns, _page.Root,
                    holdForNextPage: hasNextPage));
            }
            catch (Exception exception)
            {
                ClearPage();
                EngineLogger.LogWarning($"Unable to play caption {textureName}: {exception.Message}");
            }
        }

        private Image[] BuildRow(Texture texture, int numberOfLines, float? top)
        {
            var row = MenuPage.Box(_page.Root, default);
            int count = Mathf.Min(numberOfLines + 1, Mathf.CeilToInt((float)texture.width / COLUMN_PIXELS));
            float width = top.HasValue ? texture.width : Mathf.Min(texture.width, Mathf.Max(512f, count * COLUMN_PIXELS));
            var columns = new Image[count];
            for (int index = 0; index < count; index++)
            {
                int right = texture.width - index * COLUMN_PIXELS;
                int pixels = Mathf.Min(COLUMN_PIXELS, right);
                var image = MenuPage.Add(row, new Image { image = texture, scaleMode = ScaleMode.StretchToFill }, default);
                image.uv = new Rect((float)(right - pixels) / texture.width, 0, (float)pixels / texture.width, 1);
                image.style.opacity = 0;
                columns[index] = image;
            }

            // Paired poems share the original 800 by 600 frame and right edge.
            _page.Layout += safe =>
            {
                float scale = top.HasValue ? Mathf.Min(safe.width / 800, safe.height / 600) :
                    Mathf.Min(safe.width * .86f / width, safe.height * .78f / texture.height);
                float x = safe.center.x + (top.HasValue ? 360 - width : -width * .5f) * scale;
                float y = safe.center.y + (top.HasValue ? top.Value - 300 : -texture.height * .5f) * scale;
                MenuScreen.Place(row, x, y, width * scale, texture.height * scale);
                float right = Mathf.Round(width * scale);
                for (int i = 0; i < count; i++)
                {
                    float left = Mathf.Max(0, Mathf.Round((width - (i + 1) * COLUMN_PIXELS) * scale));
                    MenuScreen.Place(columns[i], left, 0, right - left, texture.height * scale);
                    right = left;
                }
            };
            _page.Resize();
            return columns;
        }

        private IEnumerator RevealRow(Image[] columns)
        {
            float elapsed = 0f;
            float duration = COLUMN_SECONDS * columns.Length;
            while (elapsed < duration && !_skipRequested)
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    float alpha = Mathf.Clamp01(elapsed / COLUMN_SECONDS - i);
                    columns[i].style.opacity = alpha;
                }
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            foreach (Image column in columns)
                column.style.opacity = 1;
        }

        private IEnumerator PlayPage(Image[] columns, VisualElement group, bool holdForNextPage)
        {
            ShowingPoem = true;
            yield return RevealRow(columns);
#if PAL3A
            if (holdForNextPage)
            {
                while (_expectsNextRow && _nextColumns == null && !_skipRequested)
                    yield return null;

                if (_nextColumns != null)
                    yield return RevealRow(_nextColumns);
            }
#endif

            float elapsed = 0f;
            while (elapsed < HOLD_SECONDS + FADE_SECONDS && !_skipRequested)
            {
                group.style.opacity = 1f - Mathf.Clamp01((elapsed - HOLD_SECONDS) / FADE_SECONDS);
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            _playback = null;
            ClearPage();
        }

        public void Execute(UIDisplayCaptionCommand command)
        {
#if PAL3A
            bool hasNextPage = command.HasNextRow > 0;
#elif PAL3
            const bool hasNextPage = false;
#endif
            ShowPage(command.TextureName, command.NumberOfLines, hasNextPage);
        }

#if PAL3A
        public void Execute(UIDisplayNextCaptionCommand command)
        {
            if (!_expectsNextRow)
            {
                ShowPage(command.TextureName, command.NumberOfLines, hasNextPage: false);
                return;
            }

            _expectsNextRow = false;
            if (command.NumberOfLines <= 0)
                return;

            try
            {
                _nextTexture = _gameResourceProvider.GetCaptionTexture(command.TextureName);
                if (_nextTexture?.NativeObject is not Texture texture)
                    return;

                _nextColumns = BuildRow(texture, command.NumberOfLines, SECOND_ROW_TOP);
                _waiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_waiter));
            }
            catch (Exception exception)
            {
                ClearPage();
                EngineLogger.LogWarning($"Unable to load the next caption {command.TextureName}: {exception.Message}");
            }
        }
#endif

        public void Execute(UIDisplayXueJianPictureCommand command)
        {
            ClearPage();
            try
            {
                var textures = _gameResourceProvider.CreateTextureResourceProvider(
                    FileConstants.EffectScnFolderVirtualPath, useCache: false, usage: TextureUsage.Sprite);
                _texture = textures.GetTexture("104s.tga");
                if (_texture?.NativeObject is not Texture texture)
                {
                    ClearPage();
                    return;
                }

                _page = VisualOverlay.Create(Pal3.Instance.transform, "Xuejian portrait", 2);
                var image = MenuPage.Add(_page.Root, new Image { image = texture, scaleMode = ScaleMode.ScaleToFit }, default);
                _page.Layout = safe =>
                {
                    float size = 256 * Mathf.Min(safe.height / 600, safe.width / 800);
                    MenuScreen.Place(image, safe.center.x - size / 2, safe.center.y - size / 2, size, size);
                };
                _page.Resize();

                _waiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_waiter));
                _playback = Pal3.Instance.StartCoroutine(PlayPortrait(image));
            }
            catch (Exception exception)
            {
                ClearPage();
                EngineLogger.LogWarning($"Unable to play Xuejian portrait: {exception.Message}");
            }
        }

        private IEnumerator PlayPortrait(Image portrait)
        {
            const float duration = 4f;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float opacity = 160f / 255f * Mathf.Sin(Mathf.PI * elapsed / duration);
                portrait.style.opacity = opacity;
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            _playback = null;
            ClearPage();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command) => ClearPage();

        public void Execute(ResetGameStateCommand command) => ClearPage();
    }
}

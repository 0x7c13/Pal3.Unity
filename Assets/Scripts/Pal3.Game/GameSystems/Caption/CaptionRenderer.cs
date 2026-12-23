// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Caption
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
    using UnityEngine.UI;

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
        private const float FIRST_ROW_TOP = 50f;
        private const float SECOND_ROW_TOP = FIRST_ROW_TOP + 262f;
#elif PAL3
        private const float HOLD_SECONDS = 5f;
#endif
        private const float FADE_SECONDS = 3f;

        private readonly GameResourceProvider _gameResourceProvider;
        private readonly PlayerInputActions _playerInputActions;
        private readonly Image _captionImage;

        private Coroutine _playback;
        private WaitUntilCanceled _waiter;
        private GameObject _page;
        private ITexture2D _texture;
        private bool _skipRequested;
#if PAL3A
        private bool _expectsNextRow;
        private RawImage[] _nextColumns;
        private ITexture2D _nextTexture;
#endif

        public CaptionRenderer(GameResourceProvider gameResourceProvider,
            PlayerInputActions playerInputActions,
            Image captionImage)
        {
            _gameResourceProvider = Requires.IsNotNull(gameResourceProvider, nameof(gameResourceProvider));
            _playerInputActions = Requires.IsNotNull(playerInputActions, nameof(playerInputActions));
            _captionImage = Requires.IsNotNull(captionImage, nameof(captionImage));
            _captionImage.color = Color.clear;
            _captionImage.raycastTarget = false;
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

        private void ClearPage()
        {
            if (_playback != null)
            {
                Pal3.Instance.StopCoroutine(_playback);
                _playback = null;
            }

            if (_page != null)
            {
                _page.SetActive(false);
                UnityEngine.Object.Destroy(_page);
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

                _page = new GameObject("Caption", typeof(RectTransform), typeof(CanvasGroup));
                var parent = (RectTransform)_page.transform;
                parent.SetParent(_captionImage.rectTransform, false);
                SetRowBounds(parent, 0f, 1f);

                RawImage[] columns = BuildRow(parent, texture, numberOfLines, out RectTransform row, fitColumns: !hasNextPage);
#if PAL3A
                _expectsNextRow = hasNextPage;
                if (hasNextPage)
                {
                    // Paired captions use the full original frame, outside CaptionImage's padding.
                    _page.AddComponent<LayoutElement>().ignoreLayout = true;
                    parent.SetParent(_captionImage.canvas.transform, false);
                    var frame = _page.AddComponent<AspectRatioFitter>();
                    frame.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    frame.aspectRatio = 800f / 600f;
                    PositionCaptionRow(row, texture, FIRST_ROW_TOP);
                }
#endif

                if (!hasNextPage)
                {
                    _waiter = new WaitUntilCanceled();
                    Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_waiter));
                }

                _skipRequested = false;
                _playback = Pal3.Instance.StartCoroutine(PlayPage(columns, _page.GetComponent<CanvasGroup>(),
                    holdForNextPage: hasNextPage));
            }
            catch (Exception exception)
            {
                ClearPage();
                EngineLogger.LogWarning($"Unable to play caption {textureName}: {exception.Message}");
            }
        }

        private static void SetRowBounds(RectTransform row, float bottom, float top)
        {
            row.anchorMin = new Vector2(0f, bottom);
            row.anchorMax = new Vector2(1f, top);
            row.offsetMin = Vector2.zero;
            row.offsetMax = Vector2.zero;
        }

        private static RawImage[] BuildRow(RectTransform parent, Texture texture, int numberOfLines,
            out RectTransform row, bool fitColumns = false)
        {
            var section = new GameObject("Caption row", typeof(RectTransform));
            row = (RectTransform)section.transform;
            row.SetParent(parent, false);
            SetRowBounds(row, 0f, 1f);

            var artwork = new GameObject("Caption artwork", typeof(RectTransform), typeof(AspectRatioFitter));
            artwork.transform.SetParent(row, false);
            var aspect = artwork.GetComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            float width = (float)COLUMN_PIXELS / texture.width;
            int count = Mathf.Min(numberOfLines, Mathf.CeilToInt(1f / width) - 1) + 1;
            // Both 10D and S5 have unused space on the left. Fit the scripted
            // columns while keeping the common sheet scale for paired rows.
            float displayWidth = fitColumns
                ? Mathf.Min(texture.width, Mathf.Max(512f, count * COLUMN_PIXELS))
                : texture.width;
            aspect.aspectRatio = displayWidth / texture.height;
            float columnWidth = COLUMN_PIXELS / displayWidth;
            var columns = new RawImage[count];
            for (int index = 0; index < count; index++)
            {
                float right = 1f - index * width;
                float left = Mathf.Max(0f, right - width);
                var column = new GameObject("Caption column", typeof(RectTransform), typeof(RawImage));
                column.transform.SetParent(artwork.transform, false);
                var image = column.GetComponent<RawImage>();
                image.rectTransform.anchorMin = new Vector2(Mathf.Max(0f, 1f - (index + 1) * columnWidth), 0f);
                image.rectTransform.anchorMax = new Vector2(1f - index * columnWidth, 1f);
                image.rectTransform.offsetMin = Vector2.zero;
                image.rectTransform.offsetMax = Vector2.zero;
                image.texture = texture;
                image.uvRect = new Rect(left, 0f, right - left, 1f);
                image.raycastTarget = false;
                image.color = Color.clear;
                columns[index] = image;
            }

            return columns;
        }

        private IEnumerator RevealRow(RawImage[] columns)
        {
            float elapsed = 0f;
            float duration = COLUMN_SECONDS * columns.Length;
            while (elapsed < duration && !_skipRequested)
            {
                for (int i = 0; i < columns.Length; i++)
                {
                    float alpha = Mathf.Clamp01(elapsed / COLUMN_SECONDS - i);
                    columns[i].color = new Color(1f, 1f, 1f, alpha);
                }
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            foreach (RawImage column in columns)
                column.color = Color.white;
        }

        private IEnumerator PlayPage(RawImage[] columns, CanvasGroup group, bool holdForNextPage)
        {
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
                group.alpha = 1f - Mathf.Clamp01((elapsed - HOLD_SECONDS) / FADE_SECONDS);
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
        private static void PositionCaptionRow(RectTransform row, Texture texture, float top)
        {
            // UICaption draws 42-pixel strips leftwards from x=760. The unused
            // part of the 1024-wide sheet may extend beyond the left frame edge.
            row.anchorMin = new Vector2((760f - texture.width) / 800f, 1f - (top + texture.height) / 600f);
            row.anchorMax = new Vector2(760f / 800f, 1f - top / 600f);
        }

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

                _nextColumns = BuildRow((RectTransform)_page.transform, texture, command.NumberOfLines,
                    out RectTransform row);
                PositionCaptionRow(row, texture, SECOND_ROW_TOP);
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

                _page = new GameObject("Xuejian portrait", typeof(RectTransform), typeof(RawImage));
                _page.transform.SetParent(_captionImage.rectTransform, false);
                var image = _page.GetComponent<RawImage>();
                image.texture = texture;
                image.raycastTarget = false;
                image.rectTransform.sizeDelta = new Vector2(256f, 256f);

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

        private IEnumerator PlayPortrait(RawImage portrait)
        {
            const float duration = 4f;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float opacity = 160f / 255f * Mathf.Sin(Mathf.PI * elapsed / duration);
                portrait.color = new Color(1f, 1f, 1f, opacity);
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

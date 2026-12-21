// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.Runtime.InteropServices;
    using Command;
    using Command.Extensions;
    using Constants;
    using Data;
    using Dev;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Engine.Coroutine;
    using Engine.Services;
    using Engine.Utilities;
    using Settings;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.Profiling;

    public sealed partial class InformationManager : IDisposable,
        ICommandExecutor<UIDisplayNoteCommand>,
        ICommandExecutor<UIDisplayHeadMessageCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<SettingChangedNotification>,
        ICommandExecutor<GameStateChangedNotification>
    {
        private const float NOTE_LAST_TIME_IN_SECONDS = 2.5f;
        private const float NOTE_DISAPPEAR_ANIMATION_TIME_IN_SECONDS = 1f;
        private const float COMPACT_DEBUG_HEADER_GAP = 12f;

        private readonly GameSettings _gameSettings;
        private readonly CanvasGroup _noteCanvasGroup;
        private readonly TextMeshProUGUI _noteText;
        private readonly TextMeshProUGUI _debugInfo;

        private readonly Func<bool> _isMiniGameActive;
        private readonly FpsCounter _fpsCounter;
        private readonly string _debugInfoStringFormat;
        private readonly string _compactDebugInfoStringFormat;
        private readonly TextAlignmentOptions _detailedDebugInfoAlignment;
        private readonly Vector2 _detailedDebugInfoOffsetMin;
        private readonly Vector2 _detailedDebugInfoOffsetMax;
        private readonly Canvas _debugInfoCanvas;
        private readonly RectTransform _debugInfoParentRect;
        private readonly Vector3[] _parentWorldCorners = new Vector3[4];
        private readonly Vector3[] _debugTextLocalCorners = new Vector3[4];
        private bool _hasCompactDebugInfo;
        private float _lastCompactFps;
        private int _lastCompactWidth;
        private int _lastCompactHeight;

        private Coroutine _noteAnimation;
        private object _contextNoteOwner;
        private readonly NativeInformationView _nativeInformation;

        private double _heapSizeLastQueryTime;
        private float _heapSize;
        private float _totalAllocatedMemorySize;
        private float _totalReservedMemorySize;

        private bool _isNoteShowingEnabled = true;

        private readonly string _defaultText;
        private MainMenu _mainMenu;
        private bool _videoPlaying;

        public InformationManager(GameSettings gameSettings,
            FpsCounter fpsCounter,
            CanvasGroup noteCanvasGroup,
            TextMeshProUGUI noteText,
            TextMeshProUGUI debugInfo,
            GameResourceProvider resources = null,
            Func<bool> isMiniGameActive = null)
        {
            _isMiniGameActive = isMiniGameActive;
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _fpsCounter = Requires.IsNotNull(fpsCounter, nameof(fpsCounter));
            _noteCanvasGroup = Requires.IsNotNull(noteCanvasGroup, nameof(noteCanvasGroup));
            _noteText = Requires.IsNotNull(noteText, nameof(noteText));
            _debugInfo = Requires.IsNotNull(debugInfo, nameof(debugInfo));
            _detailedDebugInfoAlignment = _debugInfo.alignment;
            _detailedDebugInfoOffsetMin = _debugInfo.rectTransform.offsetMin;
            _detailedDebugInfoOffsetMax = _debugInfo.rectTransform.offsetMax;
            _debugInfoCanvas = _debugInfo.GetComponentInParent<Canvas>();
            _debugInfoParentRect = _debugInfo.rectTransform.parent as RectTransform;

            _noteCanvasGroup.alpha = 0f;
            if (resources != null)
                _nativeInformation = new NativeInformationView(resources, noteCanvasGroup, noteText);
            _heapSize = GC.GetTotalMemory(false) / (1024f * 1024f);
            _heapSizeLastQueryTime = GameTimeProvider.Instance.RealTimeSinceStartup;

#if ENABLE_IL2CPP
            const string scriptingBackend = "IL2CPP";
#else
            const string scriptingBackend = "Mono";
#endif

            _defaultText = $"{GameConstants.ContactInfo} v{Application.version} {GameConstants.TestingType} ({Application.platform}-{scriptingBackend})\n";
            _compactDebugInfoStringFormat = $"{GameConstants.AppName} v{Application.version} " +
                $"({Application.platform}-{RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant()}-{scriptingBackend})" +
                " · {0:0} fps · {1:0}×{2:0}" +
                $" · {GameConstants.ContactChannels}";
            _debugInfo.SetText(_defaultText);

#if UNITY_2022_1_OR_NEWER
            int refreshRate = (int)Screen.currentResolution.refreshRateRatio.value;
#else
            var refreshRate = Screen.currentResolution.refreshRate;
#endif

            string deviceInfo =
                $"Device: {SystemInfo.deviceModel.Trim()} OS: {SystemInfo.operatingSystem.Trim()}\n" +
                $"CPU: {SystemInfo.processorType.Trim()} ({SystemInfo.processorCount} vCores) RAM: {SystemInfo.systemMemorySize / 1024f:0.0} GB\n" +
                $"GPU: {SystemInfo.graphicsDeviceName.Trim()} ({SystemInfo.graphicsDeviceType}) VRAM: {SystemInfo.graphicsMemorySize / 1024f:0.0} GB\n";

            _debugInfoStringFormat = _defaultText + deviceInfo +
                                     "Heap: {0:0.} MB Allocated: {1:0.} MB Reserved: {2:0.} MB\n" +
                                     "{3:0.} fps ({4}x{5}, " + refreshRate + "Hz)";

            RefreshDebugInfo();
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _nativeInformation?.Dispose();
#if PAL3A
            DisposeNativeChestSpeech();
#endif
            if (_noteAnimation != null)
                Pal3.Instance.StopCoroutine(_noteAnimation);
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Update(float deltaTime)
        {
            _nativeInformation?.Update(deltaTime);
#if PAL3A
            UpdateNativeChestSpeech(deltaTime);
#endif
            RefreshDebugInfo();
        }

        private void RefreshDebugInfo()
        {
            _debugInfo.enabled = _gameSettings.IsDebugInfoEnabled && !_videoPlaying && _isMiniGameActive?.Invoke() != true;
            if (!_gameSettings.IsDebugInfoEnabled)
            {
                _hasCompactDebugInfo = false;
                ResetDebugInfoBounds();
                _debugInfo.text = string.Empty;
                return;
            }
            if (!_debugInfo.enabled)
                return;
            if (!_gameSettings.IsDebugInfoDetailed)
            {
                _debugInfo.textWrappingMode = TextWrappingModes.NoWrap;
                _debugInfo.alignment = TextAlignmentOptions.Top;
                UpdateCompactDebugInfoBounds();
                float fps = MathF.Ceiling(_fpsCounter.GetFps());
                if (!_hasCompactDebugInfo || _lastCompactFps != fps ||
                    _lastCompactWidth != Screen.width || _lastCompactHeight != Screen.height)
                {
                    _lastCompactFps = fps;
                    _lastCompactWidth = Screen.width;
                    _lastCompactHeight = Screen.height;
                    _hasCompactDebugInfo = true;
                    _debugInfo.SetText(_compactDebugInfoStringFormat, fps, Screen.width, Screen.height);
                }
                return;
            }
            _hasCompactDebugInfo = false;
            ResetDebugInfoBounds();
            _debugInfo.textWrappingMode = TextWrappingModes.Normal;
            _debugInfo.alignment = _detailedDebugInfoAlignment;
            double currentTime = GameTimeProvider.Instance.RealTimeSinceStartup;
            if (currentTime - _heapSizeLastQueryTime > 5f)
            {
                _heapSize = GC.GetTotalMemory(false) / (1024f * 1024f);
                _totalAllocatedMemorySize = Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
                _totalReservedMemorySize = Profiler.GetTotalReservedMemoryLong() / (1024f * 1024f);
                _heapSizeLastQueryTime = currentTime;
            }
            _debugInfo.SetText(_debugInfoStringFormat, _heapSize, _totalAllocatedMemorySize,
                _totalReservedMemorySize, MathF.Ceiling(_fpsCounter.GetFps()), Screen.width, Screen.height);
        }

        private void ResetDebugInfoBounds()
        {
            RectTransform rect = _debugInfo.rectTransform;
            if (rect.offsetMin != _detailedDebugInfoOffsetMin)
            {
                rect.offsetMin = _detailedDebugInfoOffsetMin;
            }

            if (rect.offsetMax != _detailedDebugInfoOffsetMax)
            {
                rect.offsetMax = _detailedDebugInfoOffsetMax;
            }
        }

        private void UpdateCompactDebugInfoBounds()
        {
            _mainMenu ??= ServiceLocator.GetExisting<MainMenu>();
            if (_mainMenu == null ||
                _debugInfoParentRect == null ||
                !_mainMenu.TryGetTopRightHeaderScreenRect(out Rect headerScreenRect))
            {
                ResetDebugInfoBounds();
                return;
            }

            Camera canvasCamera = _debugInfoCanvas != null &&
                _debugInfoCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _debugInfoCanvas.worldCamera
                : null;
            _debugInfoParentRect.GetWorldCorners(_parentWorldCorners);
            Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(canvasCamera, _parentWorldCorners[0]);
            Vector2 topLeft = RectTransformUtility.WorldToScreenPoint(canvasCamera, _parentWorldCorners[1]);
            Vector2 topRight = RectTransformUtility.WorldToScreenPoint(canvasCamera, _parentWorldCorners[2]);

            float parentScreenWidth = topRight.x - bottomLeft.x;
            float parentLocalWidth = _debugInfoParentRect.rect.width;
            if (parentScreenWidth <= 0f || parentLocalWidth <= 0f)
            {
                ResetDebugInfoBounds();
                return;
            }

            float pixelsPerUnit = parentScreenWidth / parentLocalWidth;
            float baseLeftScreenX = bottomLeft.x + _detailedDebugInfoOffsetMin.x * pixelsPerUnit;
            float baseRightScreenX = topRight.x + _detailedDebugInfoOffsetMax.x * pixelsPerUnit;
            float compactTopScreenY = topLeft.y + _detailedDebugInfoOffsetMax.y * pixelsPerUnit;
            float compactBottomScreenY = compactTopScreenY - _debugInfo.fontSize * 1.5f * pixelsPerUnit;

            bool verticallyOverlaps = compactTopScreenY > headerScreenRect.yMin &&
                compactBottomScreenY < headerScreenRect.yMax;
            if (!verticallyOverlaps)
            {
                ResetDebugInfoBounds();
                return;
            }

            float usableRightScreenX = headerScreenRect.xMin - COMPACT_DEBUG_HEADER_GAP * pixelsPerUnit;
            float rightInsetScreenPx = Mathf.Max(0f, baseRightScreenX - usableRightScreenX);
            float maxInsetUnits = Mathf.Max(0f, (baseRightScreenX - baseLeftScreenX) / pixelsPerUnit - 1f);
            float rightInsetUnits = Mathf.Clamp(rightInsetScreenPx / pixelsPerUnit, 0f, maxInsetUnits);

            Vector2 targetOffsetMax = new(_detailedDebugInfoOffsetMax.x - rightInsetUnits, _detailedDebugInfoOffsetMax.y);
            RectTransform rect = _debugInfo.rectTransform;
            if (rect.offsetMin != _detailedDebugInfoOffsetMin)
            {
                rect.offsetMin = _detailedDebugInfoOffsetMin;
            }

            if ((rect.offsetMax - targetOffsetMax).sqrMagnitude > 0.0001f)
            {
                rect.offsetMax = targetOffsetMax;
            }
        }

        internal bool TryGetCompactDebugInfoScreenRect(out Rect screenRect)
        {
            if (!_gameSettings.IsDebugInfoEnabled ||
                _gameSettings.IsDebugInfoDetailed ||
                _videoPlaying ||
                !_debugInfo.enabled ||
                !_hasCompactDebugInfo)
            {
                screenRect = default;
                return false;
            }

            if (_debugInfo.havePropertiesChanged || _debugInfo.textBounds.size.x <= 0f || _debugInfo.textBounds.size.y <= 0f)
            {
                _debugInfo.ForceMeshUpdate();
            }

            Bounds bounds = _debugInfo.textBounds;
            if (bounds.size.x <= 0f || bounds.size.y <= 0f)
            {
                screenRect = default;
                return false;
            }

            Camera canvasCamera = _debugInfoCanvas != null &&
                _debugInfoCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _debugInfoCanvas.worldCamera
                : null;
            Vector3 minLocal = bounds.min;
            Vector3 maxLocal = bounds.max;
            _debugTextLocalCorners[0] = new Vector3(minLocal.x, minLocal.y, 0f);
            _debugTextLocalCorners[1] = new Vector3(minLocal.x, maxLocal.y, 0f);
            _debugTextLocalCorners[2] = new Vector3(maxLocal.x, maxLocal.y, 0f);
            _debugTextLocalCorners[3] = new Vector3(maxLocal.x, minLocal.y, 0f);

            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                Vector3 world = _debugInfo.rectTransform.TransformPoint(_debugTextLocalCorners[i]);
                Vector2 point = RectTransformUtility.WorldToScreenPoint(canvasCamera, world);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            screenRect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }

        private IEnumerator AnimateNoteUIAsync()
        {
            _noteCanvasGroup.alpha = 1f;
            yield return CoroutineYieldInstruction.WaitForSeconds(NOTE_LAST_TIME_IN_SECONDS);
            float elapsed = 0f;
            while (elapsed < NOTE_DISAPPEAR_ANIMATION_TIME_IN_SECONDS)
            {
                _noteCanvasGroup.alpha = 1f - Mathf.Clamp01(elapsed / NOTE_DISAPPEAR_ANIMATION_TIME_IN_SECONDS);
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            _noteCanvasGroup.alpha = 0f;
        }

        public void EnableNoteDisplay(bool enable)
        {
            _isNoteShowingEnabled = enable;
        }

        // Context help must not replace a map name, reward, or other active message.
        internal void ShowContextNote(object owner, string text)
        {
            if (!_isNoteShowingEnabled || owner == null || string.IsNullOrWhiteSpace(text) ||
                (_nativeInformation?.HasActiveMessages ?? _noteCanvasGroup.alpha > 0f))
                return;

            Execute(new UIDisplayNoteCommand(text));
            _contextNoteOwner = owner;
        }

        internal void ClearContextNote(object owner)
        {
            if (owner == null || !ReferenceEquals(_contextNoteOwner, owner))
                return;

            _contextNoteOwner = null;
            _nativeInformation?.ClearNote();
            if (_noteAnimation != null)
            {
                Pal3.Instance.StopCoroutine(_noteAnimation);
                _noteAnimation = null;
            }
            _noteCanvasGroup.alpha = 0f;
            _noteText.text = string.Empty;
        }

        public void Execute(UIDisplayNoteCommand command)
        {
            if (!_isNoteShowingEnabled)
                return;

            if (_contextNoteOwner != null)
                ClearContextNote(_contextNoteOwner);
            if (_nativeInformation != null)
            {
                _nativeInformation.Note(command.Note);
                return;
            }

            if (_noteCanvasGroup.alpha > 0f)
            {
                string currentText = _noteText.text;
                if (_noteAnimation != null)
                {
                    Pal3.Instance.StopCoroutine(_noteAnimation);
                }

                if (!string.Equals(currentText, command.Note) &&
                    !string.Equals(currentText.Split('\n')[^1], command.Note))
                {
                    _noteText.text = currentText + '\n' + command.Note;
                }
            }
            else
            {
                _noteText.text = command.Note;
            }

            _noteAnimation = Pal3.Instance.StartCoroutine(AnimateNoteUIAsync());
        }

        public void Execute(UIDisplayHeadMessageCommand command)
        {
            if (!_isNoteShowingEnabled)
                return;
            if (_contextNoteOwner != null)
                ClearContextNote(_contextNoteOwner);
            if (_nativeInformation != null)
                _nativeInformation.Head(command.Text);
            else
                Execute(new UIDisplayNoteCommand(command.Text));
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _contextNoteOwner = null;
            _nativeInformation?.Clear();
#if PAL3A
            ClearNativeChestSpeech();
#endif
            if (_noteAnimation != null)
            {
                Pal3.Instance.StopCoroutine(_noteAnimation);
            }
            _noteCanvasGroup.alpha = 0f;
            _noteText.text = string.Empty;
        }

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName is nameof(GameSettings.IsDebugInfoEnabled) or nameof(GameSettings.IsDebugInfoDetailed))
                RefreshDebugInfo();
        }

        public void Execute(GameStateChangedNotification command)
        {
            _videoPlaying = command.NewState == GameState.VideoPlaying;
            RefreshDebugInfo();
        }
    }
}

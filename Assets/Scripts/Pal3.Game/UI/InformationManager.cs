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

        private readonly GameSettings _gameSettings;
        private readonly CanvasGroup _noteCanvasGroup;
        private readonly TextMeshProUGUI _noteText;
        private readonly TextMeshProUGUI _debugInfo;

        private readonly FpsCounter _fpsCounter;
        private readonly string _debugInfoStringFormat;
        private readonly string _compactDebugInfoStringFormat;
        private readonly TextAlignmentOptions _detailedDebugInfoAlignment;

        private Coroutine _noteAnimation;
        private readonly NativeInformationView _nativeInformation;

        private double _heapSizeLastQueryTime;
        private float _heapSize;
        private float _totalAllocatedMemorySize;
        private float _totalReservedMemorySize;

        private bool _isNoteShowingEnabled = true;

        private readonly string _defaultText;
        private bool _videoPlaying;

        public InformationManager(GameSettings gameSettings,
            FpsCounter fpsCounter,
            CanvasGroup noteCanvasGroup,
            TextMeshProUGUI noteText,
            TextMeshProUGUI debugInfo,
            GameResourceProvider resources = null)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _fpsCounter = Requires.IsNotNull(fpsCounter, nameof(fpsCounter));
            _noteCanvasGroup = Requires.IsNotNull(noteCanvasGroup, nameof(noteCanvasGroup));
            _noteText = Requires.IsNotNull(noteText, nameof(noteText));
            _debugInfo = Requires.IsNotNull(debugInfo, nameof(debugInfo));
            _detailedDebugInfoAlignment = _debugInfo.alignment;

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
                " · {0:0} fps · {1:0}×{2:0}";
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
            _debugInfo.enabled = _gameSettings.IsDebugInfoEnabled && !_videoPlaying;
            if (!_gameSettings.IsDebugInfoEnabled)
            {
                _debugInfo.text = string.Empty;
                return;
            }
            if (!_gameSettings.IsDebugInfoDetailed)
            {
                _debugInfo.textWrappingMode = TextWrappingModes.NoWrap;
                _debugInfo.alignment = TextAlignmentOptions.Top;
                _debugInfo.SetText(_compactDebugInfoStringFormat,
                    MathF.Ceiling(_fpsCounter.GetFps()), Screen.width, Screen.height);
                return;
            }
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

        public void Execute(UIDisplayNoteCommand command)
        {
            if (!_isNoteShowingEnabled)
                return;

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
            if (_nativeInformation != null)
                _nativeInformation.Head(command.Text);
            else
                Execute(new UIDisplayNoteCommand(command.Text));
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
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

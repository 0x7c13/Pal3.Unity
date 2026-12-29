// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Runtime.InteropServices;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Engine.Services;
    using Engine.Utilities;
    using Settings;
    using State;
    using Toolkit;
    using UnityEngine.UIElements;
    using UnityEngine;
    using UnityEngine.Profiling;

    public sealed partial class InformationManager : IDisposable,
        ICommandExecutor<UIDisplayNoteCommand>,
        ICommandExecutor<UIDisplayHeadMessageCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<SettingChangedNotification>,
        ICommandExecutor<GameStateChangedNotification>
    {
        private const float COMPACT_DEBUG_HEADER_GAP = 12f;

        private readonly GameSettings _gameSettings;
        private readonly Label _debugInfo;
        private readonly VisualOverlay _debugOverlay;

        private readonly Func<bool> _isMiniGameActive;
        private readonly FpsCounter _fpsCounter;
        private readonly string _debugInfoStringFormat;
        private readonly string _compactDebugInfoStringFormat;
        private (bool Detailed, float Fps, int Width, int Height) _lastDebugInfo;

        private object _contextNoteOwner;
        private readonly Field.FieldHud _hud;

        private double _heapSizeLastQueryTime;
        private float _heapSize;
        private float _totalAllocatedMemorySize;
        private float _totalReservedMemorySize;

        private readonly string _defaultText;
        private bool _videoPlaying;

        internal InformationManager(GameSettings gameSettings,
            FpsCounter fpsCounter,
            Field.FieldHud hud,
            Func<bool> isMiniGameActive = null)
        {
            _isMiniGameActive = isMiniGameActive;
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _fpsCounter = Requires.IsNotNull(fpsCounter, nameof(fpsCounter));
            _debugOverlay = VisualOverlay.Create(Pal3.Instance.transform, "Runtime information", 1000);
            _debugInfo = MenuPage.Add(_debugOverlay.Root, new GameLabel(), default);
            _debugInfo.style.color = Color.white;
            _debugInfo.style.textShadow = new TextShadow { color = Color.black, offset = Vector2.one, blurRadius = 3 };
            _debugInfo.enableRichText = false;
            _hud = hud;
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
            _debugOverlay.Close();
            _hud.Messages.Clear();
#if PAL3A
            ClearNativeChestSpeech();
#endif
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Update(float deltaTime)
        {
            _hud.Messages.Update(deltaTime);
#if PAL3A
            UpdateNativeChestSpeech(deltaTime);
#endif
            RefreshDebugInfo();
        }

        private void RefreshDebugInfo()
        {
            _debugInfo.visible = _gameSettings.IsDebugInfoEnabled && !_videoPlaying && _isMiniGameActive?.Invoke() != true;
            if (!_gameSettings.IsDebugInfoEnabled)
            {
                _lastDebugInfo = default;
                _debugInfo.text = string.Empty;
                return;
            }
            if (!_debugInfo.visible)
                return;
            bool detailed = _gameSettings.IsDebugInfoDetailed;
            float fps = MathF.Ceiling(_fpsCounter.GetFps());
            var info = (detailed, fps, Screen.width, Screen.height);
            double currentTime = GameTimeProvider.Instance.RealTimeSinceStartup;
            bool sampleMemory = detailed && currentTime - _heapSizeLastQueryTime > 5f;
            if (_lastDebugInfo == info && !sampleMemory)
                return;
            _lastDebugInfo = info;
            float size = Mathf.Min(Screen.width / 88f, Screen.height / 62f);
            _debugInfo.style.fontSize = size;
            _debugInfo.style.unityTextAlign = detailed ? TextAnchor.UpperLeft : TextAnchor.UpperCenter;
            _debugInfo.style.whiteSpace = detailed ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            MenuScreen.Place(_debugInfo, 12, 6, Screen.width - 24, detailed ? size * 12 : size * 1.6f);
            if (!detailed)
            {
                _debugInfo.text = string.Format(_compactDebugInfoStringFormat, fps, Screen.width, Screen.height);
                return;
            }

            if (sampleMemory)
            {
                _heapSize = GC.GetTotalMemory(false) / (1024f * 1024f);
                _totalAllocatedMemorySize = Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
                _totalReservedMemorySize = Profiler.GetTotalReservedMemoryLong() / (1024f * 1024f);
                _heapSizeLastQueryTime = currentTime;
            }
            _debugInfo.text = string.Format(_debugInfoStringFormat, _heapSize, _totalAllocatedMemorySize,
                _totalReservedMemorySize, fps, Screen.width, Screen.height);
        }

        internal bool TryGetCompactDebugInfoScreenRect(out Rect screenRect)
        {
            if (!_gameSettings.IsDebugInfoEnabled ||
                _gameSettings.IsDebugInfoDetailed ||
                _videoPlaying ||
                !_debugInfo.visible ||
                _lastDebugInfo.Width == 0)
            {
                screenRect = default;
                return false;
            }

            float height = _debugInfo.style.fontSize.value.value * 1.6f;
            float width = _debugInfo.MeasureTextSize(_debugInfo.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            screenRect = new Rect((Screen.width - width) / 2, Screen.height - height - 6, width, height);
            return width > 0;
        }

        // Context help must not replace a map name, reward, or other active message.
        internal void ShowContextNote(object owner, string text)
        {
            if (owner == null || string.IsNullOrWhiteSpace(text) ||
                _hud.Messages.HasActiveMessages)
                return;

            Execute(new UIDisplayNoteCommand(text));
            _contextNoteOwner = owner;
        }

        internal void ClearContextNote(object owner)
        {
            if (owner == null || !ReferenceEquals(_contextNoteOwner, owner))
                return;

            _contextNoteOwner = null;
            _hud.Messages.ClearNote();
        }

        public void Execute(UIDisplayNoteCommand command)
        {

            if (_contextNoteOwner != null)
                ClearContextNote(_contextNoteOwner);
            _hud.Messages.Note(command.Note);
        }

        public void Execute(UIDisplayHeadMessageCommand command)
        {
            if (_contextNoteOwner != null)
                ClearContextNote(_contextNoteOwner);
            _hud.Messages.Head(command.Text);
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _contextNoteOwner = null;
            _hud.Messages.Clear();
#if PAL3A
            ClearNativeChestSpeech();
#endif
        }

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName is nameof(GameSettings.IsDebugInfoEnabled) or nameof(GameSettings.IsDebugInfoDetailed))
                RefreshDebugInfo();
        }

        public void Execute(GameStateChangedNotification command)
        {
#if PAL3A
            // World-anchored speech belongs to the field. Menu feedback shares the notice stack.
            if (command.NewState is not (GameState.Gameplay or GameState.Cutscene))
                ClearNativeChestSpeech();
#endif
            _hud.Messages.SetFieldPaused(command.NewState is GameState.UI or GameState.Combat);
            _videoPlaying = command.NewState == GameState.VideoPlaying;
            RefreshDebugInfo();
        }
    }
}

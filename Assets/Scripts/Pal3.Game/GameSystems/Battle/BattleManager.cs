// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Audio;
    using BattleEditor;
    using Data;
    using Engine.Logging;
    using Game.Scene;
    using Game.Scene.SceneObjects;
    using Settings;
    using Game.State;
    using UnityEngine;
    using BattleModel = global::Pal3.Battle;

    public sealed class BattleManager : IDisposable
    {
        private readonly GameResourceProvider _resources;
        private readonly SceneManager _scenes;
        private readonly AudioManager _audio;
        private readonly GameSettings _settings;
        private readonly BattleProgress _progress;
        private readonly GameStateManager _gameState;

        internal BattleModel.Presentation.BattleHudMenuMemory MenuMemory
        {
            get => _progress.MenuMemory;
            private set => _progress.MenuMemory = value;
        }

        internal System.Collections.Generic.Dictionary<string, int> MagicCategories => MenuMemory.MagicCategories;

        internal BattleHudVitalDisplay VitalDisplay { get; } = new();

        internal void ClearMenuMemory()
        {
            _progress.ClearMenuMemory();
            VitalDisplay.Clear();
        }

        private BattleData _data;
        private BattleAnimationCatalog _animations;
        private BattlePreview _view;
        private UnityEngine.Camera _battleCamera;
        private BattleGameOverlay _overlay;
        private BattleModel.BattleResultPresentation _results;
        private double _resultTime;
        private BattleContext _context;
        private GameScene _overworld;
        private bool _gameOverConfirmed;
        private bool _finishedRaised;
        private bool _debugPaused;
        private bool _audioPlaybackBeforeDebug;
        private bool _effectsAudioPlaybackBeforeDebug;
#if PAL3A
        private Special.TitleAchievementManager _titles;
        private Inventory.InventoryManager _titleInventory;
        private Special.BattleTitleProgressBinding _titleBinding;

        internal void TrackTitleProgress(Special.TitleAchievementManager titles, Inventory.InventoryManager inventory)
        {
            _titles = titles ?? throw new ArgumentNullException(nameof(titles));
            _titleInventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        }

        internal void ActivateTitleProgress(BattleContext context)
        {
            if (!ReferenceEquals(context, _context) || Session == null || context.ScriptWaiter == null ||
                _gameState.GetCurrentState() != GameState.Combat)
                throw new InvalidOperationException("The encounter has not entered combat.");
            _titleBinding?.Activate(Session);
        }

        internal void InvalidateTitleProgress()
        {
            _titleBinding?.Discard();
            _titleBinding = null;
        }
#endif

        public event Action<BattleContext, BattleModel.BattleResult> OnBattleFinished;

        public BattleModel.BattleSession Session
        {
            get; private set;
        }

        internal BattleProgress Progress => _progress;

        internal BattleManager(GameResourceProvider resources, SceneManager scenes, AudioManager audio,
            GameSettings settings, GameStateManager gameState, BattleProgress progress, BattleStartupCache startupCache = null)
        {
            _resources = resources;
            _scenes = scenes;
            _audio = audio;
            _settings = settings;
            _gameState = gameState;
            _progress = progress;
            _data = startupCache?.TakeData();
            _data?.Lineup.Upload();
            _data?.LineupCenter.Upload();
            _settings.PropertyChanged += OnSettingsChanged;
            _gameState.DebugStateLeft += OnDebugStateLeft;
        }

        internal void PrepareEnvironments(IEnumerable<string> scenes, IEnumerable<int> monsters)
        {
            bool toon = _resources.GetMaterialManager().UsesToonRendering;
            _data?.PrepareEnvironments(scenes.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(BattleData.EnvironmentPath).ToArray(), monsters, includeNativeNormals: !toon);
            // Resource loading and lighting conversion require the Unity main thread.
            if (toon)
                BattleToonLightingCatalog.PrepareForMaze();
        }

        internal void WarmEnvironmentTextures() => _data?.EnvironmentData?.WarmTextures();

        internal void ClearEnvironments() => _data?.ClearEnvironments();

        internal void ReleaseScenePreloads()
        {
            // Hurt and victory models are prepared only at startup and reused across battles.
            _view?.ReleaseScenePreloads();
            _data?.TakeSessionWarmup();
            ClearEnvironments();
        }

        internal void EnterBattle(BattleContext context, bool replacesScriptMusic)
        {
            if (_context != null)
                throw new InvalidOperationException("A battle is already active.");

            // Original CUtil::Init reseeds its own process stream on every
            // battle entry. It does not call EXE CRT srand or seed CG rounds.
            NativeBattleRandom.SeedForBattle(unchecked((uint)Environment.TickCount));
            _data ??= BattleData.OpenRuntime(_resources.DataRoot, _resources.Codepage);
            // A scripted battle can precede the first maze.
            _data.TakeSessionWarmup();
            BattleModel.BattleScenario scenario = _progress.CreateScenario(_data, context,
                _resources.GetMaterialManager().UsesToonRendering);
            BattleModel.BattleSetup setup = _data.Capture(scenario, forBattle: true);
            BattleModel.BattleDefinitions definitions = BattleDefinitionCompiler.Build(_data, setup);
            var animations = new BattleAnimationCatalog(_data, setup, definitions);
            // MetalFX keys native upscalers by camera ID. Keep one ID across encounters,
            // even when the user switches scaling modes in the middle of a session.
            if (_battleCamera == null && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Metal)
            {
                var cameraObject = new GameObject("Battle camera");
                cameraObject.SetActive(false);
                _battleCamera = cameraObject.AddComponent<UnityEngine.Camera>();
                _battleCamera.enabled = false;
            }
            var view = new BattlePreview(_data, setup, scenario.Music, manualAudioUpdate: true, battleCamera: _battleCamera);
            try
            {
                view.View.ApplyRuntimeSettings(_settings);
                view.EnableFrameInterpolation();
#if PAL3A
                _titleBinding = _titles?.PrepareBattle((item, count) => _titleInventory.TryAdd(item, count));
                Action<BattleModel.BattleSession, BattleModel.BattleProgressSignal> progress =
                    _titleBinding != null ? _titleBinding.Record : null;
#elif PAL3
                Action<BattleModel.BattleSession, BattleModel.BattleProgressSignal> progress = null;
#endif
                var session = new BattleModel.BattleSession(setup, animations, definitions: definitions, effects: view.Effects, progress: progress);
                view.BindBattle(session, animations);
                _progress.ApplyAiProfiles(session);
                if (_settings.IsAutomaticCombatEnabled)
                    ApplyAutomaticBattle(session, true);
                view.ApplyBattle(session, animations);
                view.Audio.SetUserMusicGain(_settings.MusicVolume);
                view.Audio.SetSfxGain(_settings.SfxVolume);
                _overworld = _scenes.GetCurrentScene();
                _scenes.SuspendOverworldForBattle(_overworld);
                view.Audio.PlaybackEnabled = true;
                view.Effects.AudioPlaybackEnabled = true;
                _view = view;
                _animations = animations;
                _context = context;
                Session = session;

                var display = new GameObject("Battle HUD");
                _overlay = display.AddComponent<BattleGameOverlay>();
                _overlay.Bind(this, _data, view);
                _audio.BeginBattleMusic(!string.IsNullOrWhiteSpace(scenario.Music), replacesScriptMusic);
            }
            catch
            {
                if (!ReferenceEquals(_view, view))
                    view.Dispose();
                ExitBattle();
                throw;
            }
        }

        internal void ExitBattle(bool restoreOverworld = true)
        {
            // Native LastRoleCmd is written when a manual command is accepted,
            // independently of victory/escape/progress settlement.
            if (Session != null)
                _progress.CaptureRepeatCommands(Session);
#if PAL3A
            Special.BattleTitleProgressBinding binding = _titleBinding;
            _titleBinding = null;
            binding?.Detach();
#endif
            GameScene overworld = _overworld;
            _overworld = null;
            _context = null;
            Session = null;
            CancelQueuedRepeat();
            _results = null;
            _finishedRaised = false;
            _gameOverConfirmed = false;
            _debugPaused = false;
            _audioPlaybackBeforeDebug = false;
            _effectsAudioPlaybackBeforeDebug = false;
            _resultTime = 0;
            _animations = null;
            BattlePreview view = _view;
            _view = null;
            BattleGameOverlay overlay = _overlay;
            _overlay = null;
            try
            {
                if (overlay != null)
                {
                    MenuMemory = overlay.CaptureMenuMemory();
                    overlay.Release();
                    UnityEngine.Object.Destroy(overlay.gameObject);
                }
                view?.Dispose();
            }
            finally
            {
                if (overworld != null)
                {
                    _audio.EndBattleMusic(restoreOverworld);
                    _scenes.ResumeOverworldAfterBattle(overworld, restoreOverworld);
                }
            }
        }

        private void OnSettingsChanged(object sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            _view?.View.ApplyRuntimeSettings(_settings);
            if (change.PropertyName != nameof(GameSettings.IsAutomaticCombatEnabled) || Session == null)
                return;

            if (_settings.IsAutomaticCombatEnabled)
            {
                CancelQueuedRepeat();
                ApplyAutomaticBattle(Session, true);
            }
            else
            {
                // Restore personal strategies. An explicit stop already cleared the combatants' enable bits.
                _progress.ApplyAiProfiles(Session);
                Session.SetAiAutoOnly(false);
            }
        }

        private bool _repeatOnReady;
        private string _repeatActor;

        internal bool HasQueuedRepeat => _repeatOnReady;

        internal void CancelQueuedRepeat()
        {
            _repeatOnReady = false;
            _repeatActor = null;
        }

        internal enum RepeatHandling
        {
            PassToHud,
            Queued,
            Unavailable
        }

        // Native R arms one repeat for the next manual turn, not a command
        // for each ally. The session records only the actual submission.
        internal RepeatHandling RouteRepeat()
        {
            // A transformed actor cannot repeat a throw. Reject the gesture
            // before navigation can take ownership from a live pointer.
            string actor = Session?.WaitingActor;
            if (actor != null && !Session.CanRepeatInCurrentForm(actor))
                return RepeatHandling.Unavailable;

            if (!CanAcceptInput || Session.Status != BattleModel.BattleSessionStatus.Running ||
                Session.IsModalPresentation || Session.IsCoAttackPresentationBlockingInput ||
                Session.ActiveFormationController != null || Session.AreActiveAlliesAutomatic)
            {
                return RepeatHandling.PassToHud;
            }

            // A full gauge during a formation move does not yet own the wheel.
            // Bind only to an actual controller, including one interrupted by a hit.
            if (Session.CanRequestAiRepeat(actor))
                return RepeatHandling.PassToHud;

            _repeatActor = actor;
            _repeatOnReady = true;
            return RepeatHandling.Queued;
        }

        private void SubmitQueuedRepeat()
        {
            if (!_repeatOnReady)
                return;

            if (Session.Status != BattleModel.BattleSessionStatus.Running || Session.AreActiveAlliesAutomatic ||
                Session.ActiveFormationController != null || _repeatActor != null && !Session.IsInputPending(_repeatActor))
            {
                CancelQueuedRepeat();
                return;
            }

            // A hit can interrupt the first ready frame. Keep that ally's
            // request only while they still own the turn.
            _repeatActor ??= Session.WaitingActor;
            // Transforming can make the remembered throw unavailable for
            // the whole turn. Drop the queued press but keep the command.
            if (_repeatActor != null && !Session.CanRepeatInCurrentForm(_repeatActor))
            {
                CancelQueuedRepeat();
                return;
            }
            if (Session.IsCoAttackPresentationBlockingInput || !Session.CanRequestAiRepeat(_repeatActor))
                return;

            string actor = _repeatActor;
            CancelQueuedRepeat();
            Session.RequestAiRepeat(actor);
        }

        internal bool AutomaticBattleEnabled => Session?.AreActiveAlliesAutomatic ?? _settings.IsAutomaticCombatEnabled;

        internal void SetAutomaticBattle(bool enabled)
        {
            if (!enabled)
            {
                _progress.DisableAutomaticProfiles(Session);
            }

            if (_settings.IsAutomaticCombatEnabled != enabled)
            {
                _settings.IsAutomaticCombatEnabled = enabled;
                _settings.SaveSettings();
            }
            else if (Session != null)
            {
                // Personal AI can be active even when the preference is already off.
                ApplyAutomaticBattle(Session, enabled);
            }
        }

        internal static int GlobalAutomaticProfile(int profile)
        {
            // F can leave a manual character with only item or spell permissions.
            // Keep those preferences and guarantee an attack when no resources remain.
            const int attack = 1;
            const int allActions = 15;
            const int automatic = 32;
            return profile | automatic | ((profile & allActions) == 0 ? allActions : attack);
        }

        private static void ApplyAutomaticBattle(BattleModel.BattleSession session, bool enabled)
        {
            // Stop future AI commands; an action already playing completes normally.
            foreach (var actor in session.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
            {
                int profile = session.GetConfiguredAiProfile(actor.Id);
                if (enabled || (profile & 32) != 0)
                {
                    session.SetAiProfile(actor.Id, enabled ? GlobalAutomaticProfile(profile) : profile & ~32);
                }
            }
            session.SetAiAutoOnly(enabled);
        }

        public void Dispose()
        {
            _gameState.DebugStateLeft -= OnDebugStateLeft;
            _settings.PropertyChanged -= OnSettingsChanged;
#if PAL3A
            InvalidateTitleProgress();
#endif
            ExitBattle(restoreOverworld: false);
            if (_battleCamera != null)
                UnityEngine.Object.Destroy(_battleCamera.gameObject);
            _battleCamera = null;
            VitalDisplay.Clear();
            _data?.Dispose();
            _data = null;
        }

        internal void SettleProgress()
        {
            BattleModel.BattleSession session = Session ?? throw new InvalidOperationException("No active battle to settle.");
            _progress.Settle(session, () =>
            {
#if PAL3A
                _titleBinding?.MarkInventoryDelivered(session);
#endif
            }, globalAutomaticBattle: _settings.IsAutomaticCombatEnabled);
        }

        internal bool CanPresent => Session != null && _gameState.GetCurrentState() == GameState.Combat;

        internal bool CanAcceptInput => CanPresent && !_gameState.IsDebugging;

        internal long DebugExitGeneration => _gameState.DebugExitGeneration;

        private void OnDebugStateLeft() => _overlay?.NoteDebugStateLeft();

        internal bool IsDebugPaused => _debugPaused;

        internal BattleModel.BattleResultPresentation Results => _results;

        internal bool ShowingGameOver => _results is { Completed: true } && Session.Result.GameOver;

        internal void ConfirmGameOver() => _gameOverConfirmed = true;

        internal bool SkipResultStep()
        {
            if (_results?.SkipCurrent() != true)
                return false;
            ApplyResultPresentation(animate: false);
            return true;
        }

        private void ApplyResultPresentation(bool animate)
        {
            _audio.ApplyBattleResultMusic(_results.MusicGain, _results.MusicStopCount > 0);
            _view.ApplyResultPresentation(_results, animate);
        }

        public void Update(float deltaTime, float? unscaledDeltaTime = null)
        {
            if (Session == null || _finishedRaised)
                return;

            try
            {
                if (_gameState.IsDebugging)
                {
                    if (!_debugPaused)
                    {
                        _debugPaused = true;
                        _audioPlaybackBeforeDebug = _view.Audio.PlaybackEnabled;
                        _effectsAudioPlaybackBeforeDebug = _view.Effects.AudioPlaybackEnabled;
                        _view.Audio.PlaybackEnabled = false;
                        _view.Effects.AudioPlaybackEnabled = false;
                    }

                    _view.Audio.Update();
                    _view.Audio.SetUserMusicGain(_settings.MusicVolume);
                    _view.Audio.SetSfxGain(_settings.SfxVolume);
                    return;
                }

                if (_debugPaused)
                {
                    _debugPaused = false;
                    if (!ShowingGameOver)
                        _view.Audio.PlaybackEnabled = _audioPlaybackBeforeDebug;
                    _view.Effects.AudioPlaybackEnabled = _effectsAudioPlaybackBeforeDebug;
                }

                // Audio and water run in real time. Only battle actions and
                // settlement animations follow the gameplay speed multiplier.
                float mediaDelta = unscaledDeltaTime ?? deltaTime;
                _view.AdvanceRuntimeMedia(mediaDelta);
                _view.Audio.Update();
                _view.Audio.SetUserMusicGain(_settings.MusicVolume);
                _view.Audio.SetSfxGain(_settings.SfxVolume);
                if (_results != null)
                {
                    _view.WarmVictoryCard(_results);
                    _resultTime += Math.Min(deltaTime, 0.25);
                    while (_resultTime >= BattleModel.BattleSession.StepSeconds && !_results.Completed)
                    {
                        _resultTime -= BattleModel.BattleSession.StepSeconds;
                        _view.PrepareResultBodyPass();
                        _results.Step();
                        ApplyResultPresentation(animate: true);
                    }
                    if (!_results.Completed)
                    {
                        _view.PresentFrame(_resultTime / BattleModel.BattleSession.StepSeconds);
                        return;
                    }
                }
                else
                {
                    Session.Advance(Math.Min(Session.IsModalPresentation ? mediaDelta : deltaTime, 0.25));
                    SubmitQueuedRepeat();
                    _view.PresentBattle(Session, _animations);
                    if (Session.Status == BattleModel.BattleSessionStatus.Running)
                        return;
                    if (Session.Status == BattleModel.BattleSessionStatus.Completed)
                    {
                        _results = new BattleModel.BattleResultPresentation(Session.Variant, Session.Result, Session.Events, _view);
                        _view.BeginResultPresentation(Session, _animations, _results);
                        return;
                    }
                }
            }
            catch (Exception exception)
            {
                Session.Fault(exception.Message);
                EngineLogger.LogException(exception);
            }

            if (ShowingGameOver)
            {
                _view.Audio.PlaybackEnabled = false;
                _audio.MuteOverworldMusic();
                if (!_gameOverConfirmed)
                    return;
            }

            if (Session.Status == BattleModel.BattleSessionStatus.Faulted)
                EngineLogger.LogError($"Battle fault at tick {Session.Tick}, {_context}: {Session.Result.Reason}" +
                    (Session.FaultException == null ? string.Empty : "\n" + Session.FaultException));
            _finishedRaised = true;
            BattleContext context = _context;
            BattleModel.BattleResult result = Session.Result;
            OnBattleFinished?.Invoke(context, result);
        }
    }
}

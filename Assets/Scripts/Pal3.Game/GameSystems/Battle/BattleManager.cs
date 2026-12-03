// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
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
        private BattleData _data;
        private BattleAnimationCatalog _animations;
        private BattlePreview _view;
        private BattleGameOverlay _overlay;
        private BattleModel.BattleResultPresentation _results;
        private double _resultTime;
        private BattleContext _context;
        private GameScene _overworld;
        private bool _gameOverConfirmed;
        private bool _finishedRaised;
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
            GameSettings settings, GameStateManager gameState, BattleProgress progress)
        {
            _resources = resources;
            _scenes = scenes;
            _audio = audio;
            _settings = settings;
            _gameState = gameState;
            _progress = progress;
        }

        internal void EnterBattle(BattleContext context, bool replacesScriptMusic)
        {
            if (_context != null)
                throw new InvalidOperationException("A battle is already active.");

            // Original CUtil::Init reseeds its own process stream on every
            // battle entry. It does not call EXE CRT srand or seed CG rounds.
            NativeBattleRandom.SeedForBattle(unchecked((uint)Environment.TickCount));
            _data ??= BattleData.OpenRuntime(_resources.DataRoot, _resources.Codepage);
            BattleModel.BattleScenario scenario = _progress.CreateScenario(_data, context,
                _resources.GetMaterialManager().UsesToonRendering);
            BattleModel.BattleSetup setup = _data.Capture(scenario, forBattle: true);
            BattleModel.BattleDefinitions definitions = BattleDefinitionCompiler.Build(_data, setup);
            var animations = new BattleAnimationCatalog(_data, setup, definitions);
            var view = new BattlePreview(_data, setup, scenario.Music, manualAudioUpdate: true);
            try
            {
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
#if PAL3A
            Special.BattleTitleProgressBinding binding = _titleBinding;
            _titleBinding = null;
            binding?.Detach();
#endif
            GameScene overworld = _overworld;
            _overworld = null;
            _context = null;
            Session = null;
            _results = null;
            _finishedRaised = false;
            _gameOverConfirmed = false;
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

        public void Dispose()
        {
#if PAL3A
            InvalidateTitleProgress();
#endif
            ExitBattle(restoreOverworld: false);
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
            });
        }

        internal bool CanAcceptInput => Session != null && !_gameState.IsDebugging &&
            _gameState.GetCurrentState() == GameState.Combat;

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

        public void Update(float deltaTime)
        {
            if (Session == null || _finishedRaised)
                return;

            try
            {
                _view.Audio.Update();
                _view.Audio.SetUserMusicGain(_settings.MusicVolume);
                _view.Audio.SetSfxGain(_settings.SfxVolume);
                if (_results != null)
                {
                    _resultTime += Math.Min(deltaTime, 0.25);
                    while (_resultTime >= BattleModel.BattleSession.StepSeconds && !_results.Completed)
                    {
                        _resultTime -= BattleModel.BattleSession.StepSeconds;
                        _view.PrepareResultBodyPass();
                        _results.Step();
                        ApplyResultPresentation(animate: true);
                    }
                    if (!_results.Completed)
                        return;
                }
                else
                {
                    Session.Advance(Math.Min(deltaTime, 0.25));
                    _view.ApplyBattle(Session, _animations);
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

            _finishedRaised = true;
            BattleContext context = _context;
            BattleModel.BattleResult result = Session.Result;
            OnBattleFinished?.Invoke(context, result);
        }
    }
}

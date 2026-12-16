// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using GamePlay;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using Input;
    using Scene;
    using Script;
    using Special;
    using State;
    using Team;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;

    internal sealed class TitleReplayManager : IDisposable, ICommandExecutor<ResetGameStateCommand>
    {
        private const int WolfOverlaySortingOrder = 1001;

        private readonly Func<MiniGameData> _createData;
        private readonly GameStateManager _states;
        private readonly ScriptManager _scripts;
        private readonly SceneManager _scenes;
        private readonly TeamManager _team;
        private readonly PlayerGamePlayManager _gameplay;
        private readonly SceneChallengeManager _challenge;
        private readonly SaveManager _saves;
        private readonly AudioManager _audio;
        private readonly GlobalProgress _progress;
        private readonly TMP_FontAsset _font;
        private readonly EventSystem _events;
        private MiniGameData _data;
        private Action _returned;
        private bool _waitingForWolf;
        private bool _disposed;

        internal TitleMiniGame? Active
        {
            get; private set;
        }

        internal MiniGameRuntimeHost Runtime
        {
            get; private set;
        }

        internal TitleReplayManager(GameResourceProvider resources, GameStateManager states, ScriptManager scripts,
            SceneManager scenes, TeamManager team, PlayerGamePlayManager gameplay, SceneChallengeManager challenge,
            SaveManager saves, AudioManager audio, GlobalProgress progress, TMP_FontAsset font, EventSystem events, Func<MiniGameData> createData = null)
        {
            _createData = createData ?? (() => new MiniGameData(resources.DataRoot, resources.Codepage));
            _states = states;
            _scripts = scripts;
            _scenes = scenes;
            _team = team;
            _gameplay = gameplay;
            _challenge = challenge;
            _saves = saves;
            _audio = audio;
            _progress = progress;
            _font = font;
            _events = events;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal bool Start(TitleMiniGame game, Action returned)
        {
            if (_disposed || Active != null || !_progress.IsMiniGameUnlocked(game) ||
                _states.GetCurrentState() != GameState.UI || _scenes.GetCurrentScene() != null)
                return false;
            Active = game;
            _saves.IsTitleReplayActive = true;
            _saves.IsAutoSaveEnabled = false;
            try
            {
                _data = _createData();
                var sandbox = new MiniGameSandboxState(_data.GetGameItemInfos().Keys,
                    new[] { "景天", "雪见", "龙葵", "紫萱", "长卿" });
                var context = new MiniGameContext(sandbox, sandbox, new MiniGameOptions(), appraisalRewardsAllowed: false, skiRewardsAllowed: false);
                context.PlaySound = name => _audio.Execute(new PlaySfxCommand(name, 1));
                context.LoopSound = _audio.BeginMiniGameSound;
                context.Music = _audio.BeginMiniGameMusic;
                Runtime = new MiniGameRuntimeHost(_data, _font, _events, context);
                Runtime.IsInputBlocked = () => _states.IsDebugging;
                switch (game)
                {
                    case TitleMiniGame.Appraisal:
                        AppraisalSession.Open(Runtime);
                        break;
                    case TitleMiniGame.Ski:
                        SkiSession.Open(Runtime);
                        break;
                    case TitleMiniGame.Wolf:
                        _team.AddActor((PlayerActorId)0);
                        _gameplay.IsTitleReplay = true;
                        _waitingForWolf = true;
                        Runtime.Open("山洞之狼", screen =>
                        {
                            screen.UseWorldView();
                            // Keep Wolf's world-view return button above TouchControlCanvas (1000)
                            // so right-half FieldTouchInteractionArea does not swallow taps.
                            screen.Canvas.sortingOrder = WolfOverlaySortingOrder;
                            screen.Status.text = "六十秒内追上同伴 · 方向键 / 摇杆移动";
                            screen.Button("返回标题", new Vector2(285, -260), () => Cancel());
                            screen.Cancel = () => Cancel();
                            screen.Tick = _ => CompleteWolfSetup();
                        });
                        _states.TryGoToState(GameState.Cutscene);
                        _challenge.StartWolf(() => Cancel());
                        break;
                }
                _returned = returned;
                Runtime.Closed = (_, _, _) => Cancel();
                return true;
            }
            catch
            {
                Cancel(returnToMenu: false);
                throw;
            }
        }

        private void CompleteWolfSetup()
        {
            if (!_waitingForWolf || _scripts.GetNumberOfRunningScripts() != 0)
                return;
            _waitingForWolf = false;
            if (_scenes.GetCurrentScene()?.GetSceneInfo().Is("m18", "_b") != true)
            {
                Cancel();
                return;
            }
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(1));
            Pal3.Instance.Execute(new CameraFadeInCommand());
            _states.TryGoToState(GameState.Gameplay);
        }

        internal void Cancel(bool returnToMenu = true) => Stop(returnToMenu, resetWorld: true);

        private void Stop(bool returnToMenu, bool resetWorld)
        {
            if (Active == null)
                return;
            bool wolf = Active == TitleMiniGame.Wolf;
            Action returned = _returned;
            Active = null;
            _returned = null;
            _waitingForWolf = false;
            MiniGameRuntimeHost host = Runtime;
            Runtime = null;
            try
            {
                host?.Dispose();
            }
            finally
            {
                _data?.Dispose();
                _data = null;
                _gameplay.IsTitleReplay = false;
                _saves.IsTitleReplayActive = false;
                if (wolf && resetWorld)
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                if (returnToMenu)
                    returned?.Invoke();
            }
        }

        public void Execute(ResetGameStateCommand command) => Stop(returnToMenu: false, resetWorld: false);

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try
            {
                Stop(returnToMenu: false, resetWorld: false);
            }
            finally { CommandExecutorRegistry<ICommand>.Instance.UnRegister(this); }
        }
    }
}
#endif

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Presentation
{
    using System;
    using Battle;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Dev;
    using Engine.Logging;
    using Engine.Services;
    using MiniGames;
    using Special;
    using State;
    using Trading;
    using WorldMap;

    internal enum ScriptViewKind
    {
        Invalid, Scene, Trade, Smelting, Title, Party, Battle, Pawnshop, Appraisal, Fly, Encamp, Ski,
        Sailing, Ghost, WorldMap, Loading, GameOver, Catalogue,
    }

    internal sealed class ScriptViewManager : IDisposable, ICommandExecutor<GameSwitchRenderingStateCommand>,
        ICommandExecutor<ResetGameStateCommand>, ICommandExecutor<SceneLeavingCurrentSceneNotification>
    {
        private readonly GameStateManager _states;
        private readonly MainMenu _menu;
        private readonly WorldMapManager _map;
        private readonly MiniGameHost _games;
        private int? _frame;
        private object _frameGame;

        internal ScriptViewManager(GameStateManager states, MainMenu menu, WorldMapManager map, MiniGameHost games)
        {
            _states = states;
            _menu = menu;
            _map = map;
            _games = games;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

        internal static ScriptViewKind ViewForFrame(int frame) => frame switch
        {
            0 => ScriptViewKind.Scene,
            2 => ScriptViewKind.Trade,
#if PAL3
            3 => ScriptViewKind.Smelting,
            4 => ScriptViewKind.Title,
            5 => ScriptViewKind.Party,
            6 => ScriptViewKind.Battle,
            7 => ScriptViewKind.Pawnshop,
            8 => ScriptViewKind.Appraisal,
            9 => ScriptViewKind.Fly,
            10 => ScriptViewKind.Encamp,
            11 => ScriptViewKind.Ski,
            12 => ScriptViewKind.Sailing,
#elif PAL3A
            3 => ScriptViewKind.Title,
            4 => ScriptViewKind.Party,
            5 => ScriptViewKind.Battle,
            6 => ScriptViewKind.Ghost,
#endif
            13 => ScriptViewKind.WorldMap,
            14 => ScriptViewKind.Loading,
            15 => ScriptViewKind.GameOver,
            17 => ScriptViewKind.Catalogue, // PAL3 retains the existing remake extension.
            _ => ScriptViewKind.Invalid,
        };

        public void Execute(GameSwitchRenderingStateCommand command)
        {
            ScriptViewKind view = ViewForFrame(command.State);
            if (view == ScriptViewKind.Invalid)
            {
                MissingContext(command.State);
                return;
            }
            if (_frame == command.State && _games.Current != null && ReferenceEquals(_frameGame, _games.Current))
                return;
#if PAL3A
            // Native frame4 is already active across all main-menu tabs.
            // Re-entering it must not reset the selected page or re-run the
            // status window's title evaluation, including hotkey-opened menus.
            if (view == ScriptViewKind.Party && _menu.IsOpen && _menu.HasNativeToolbarSession && !_menu.IsInInitView)
                return;
#endif
            if (view == ScriptViewKind.Trade && !ServiceLocator.Instance.Get<TradingManager>().HasCurrentDealer ||
                view == ScriptViewKind.Battle && ServiceLocator.Instance.Get<BattleManager>().Session == null)
            {
                MissingContext(command.State);
                return;
            }
#if PAL3A
            if (view == ScriptViewKind.Ghost)
            {
                if (_games.Current?.Canvas.name != "永安当捉鬼")
                    MissingContext(command.State);
                else
                {
                    _map.CloseScriptView();
                    _menu.HideMenu();
                }
                return;
            }
#elif PAL3
            if (view == ScriptViewKind.Catalogue && !ServiceLocator.Instance.Get<CraftingManager>().Capture().JusticeBookEnabled)
                return;
            if (view == ScriptViewKind.Sailing)
            {
                if (!ServiceLocator.Instance.Get<SailingMiniGame>().IsRunning)
                    MissingContext(command.State);
                else
                {
                    CloseViews();
                    _states.TryGoToState(GameState.Gameplay);
                }
                return;
            }
#endif
            CloseViews();
            _frame = command.State;
            switch (view)
            {
                case ScriptViewKind.Scene:
                    if (!_states.TryGoToState(GameState.Gameplay))
                        _states.TryGoToState(GameState.Cutscene);
                    break;
                case ScriptViewKind.Trade:
                    ServiceLocator.Instance.Get<TradingManager>().OpenCurrentDealer();
                    break;
                case ScriptViewKind.Title:
                    _menu.OpenNativeTitleView();
                    break;
                case ScriptViewKind.Party:
                    _menu.OpenNativePartyView();
                    break;
                case ScriptViewKind.Battle:
                    _states.TryGoToState(GameState.Combat);
                    break;
                case ScriptViewKind.WorldMap:
                    _map.ShowScriptView();
                    break;
                case ScriptViewKind.Loading:
                    _menu.OpenNativeLoadingView();
                    break;
                case ScriptViewKind.GameOver:
                    _menu.OpenNativeGameOverView();
                    break;
                case ScriptViewKind.Catalogue:
                    ServiceLocator.Instance.Get<CraftingManager>().OpenCatalogue(waitForScript: false);
                    break;
#if PAL3
                case ScriptViewKind.Smelting:
                    ServiceLocator.Instance.Get<CraftingManager>().OpenNativeSmeltingView();
                    break;
                case ScriptViewKind.Pawnshop:
                    ServiceLocator.Instance.Get<PawnshopManager>().OpenCurrentView();
                    break;
                case ScriptViewKind.Appraisal:
                    _games.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
                    break;
                case ScriptViewKind.Fly:
                    _games.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartSwatAFlyCommand()));
                    break;
                case ScriptViewKind.Encamp:
                    _games.OpenNativeFrame(() => ServiceLocator.Instance.Get<EncampMiniGame>().OpenCurrentView());
                    break;
                case ScriptViewKind.Ski:
                    _games.OpenNativeFrame(() => ServiceLocator.Instance.Get<SkiMiniGame>().OpenCurrentView());
                    break;
#endif
            }
            _frameGame = _games.Current;
        }

        private static void MissingContext(int frame) =>
            EngineLogger.LogWarning($"Script frame {frame} has no valid view or initialized context; keeping the current view.");

        private void CloseViews()
        {
            _map.CloseScriptView();
            _menu.HideMenu();
            _games.Current?.Dispose();
            _frame = null;
            _frameGame = null;
            if (_states.GetCurrentState() == GameState.UI)
            {
                if (!_states.TryGoToState(GameState.Gameplay))
                    _states.TryGoToState(GameState.Cutscene);
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            _frame = null;
            _frameGame = null;
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _map.CloseScriptView();
            _frame = null;
            _frameGame = null;
        }
    }
}

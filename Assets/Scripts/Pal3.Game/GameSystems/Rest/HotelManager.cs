// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Rest
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Dev;
#if PAL3A
    using System.Linq;
    using Engine.Services;
    using Special;
#endif
    using Inventory;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using Team;
    using Trading;
    using UI.NativeMenus;

    public sealed class HotelManager : IDisposable,
        ICommandExecutor<UIShowHotelMenuCommand>,
        ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>
    {
        private readonly IUserVariableStore<ushort, int> _variables;
        private readonly ScriptManager _scripts;
        private readonly SceneManager _scenes;
        private readonly GameResourceProvider _resources;
        private readonly InventoryManager _inventory;
        private readonly TeamManager _team;
        private readonly PlayerProgressManager _progress;
        private readonly GameStateManager _state;
        private readonly CameraManager _camera;
        private readonly Func<MainMenu> _menu;
        private readonly Guid _restLocker = Guid.NewGuid();

        private int _generation;
        private WaitUntilCanceled _restWaiter;
        private PalScriptRunner _restCallback;
        private bool _loadingRestRoom;

        public HotelManager(IUserVariableStore<ushort, int> variables, ScriptManager scripts, SceneManager scenes,
            GameResourceProvider resources, InventoryManager inventory, TeamManager team, PlayerProgressManager progress,
            GameStateManager state, CameraManager camera, Func<MainMenu> menu)
        {
            _variables = variables;
            _scripts = scripts;
            _scenes = scenes;
            _resources = resources;
            _inventory = inventory;
            _team = team;
            _progress = progress;
            _state = state;
            _camera = camera;
            _menu = menu;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            ClearRest();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Execute(ResetGameStateCommand command) => ClearRest();

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            if (_scenes.IsDisposing || _restWaiter == null || _loadingRestRoom ||
                _scripts.IsExecutingSceneLoad(_restCallback))
            {
                return;
            }

            try
            {
                _scripts.CancelServiceScripts(_restWaiter, _restCallback);
            }
            finally
            {
                ClearRest();
            }
        }

        public void Execute(UIShowHotelMenuCommand command)
        {
            if (_restWaiter != null)
                return;

            ServiceScript hotel = ServiceScript.Read(_resources, command.HotelScriptName);
            if (hotel == null || !hotel.TryGetNumber("M_RestPrice", out int price) || price < 0)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("未能读取客栈信息"));
                return;
            }

            MainMenu menu = _menu();
            void Leave() => menu.CloseServiceMenu();

            void Confirm()
            {
                WaitUntilCanceled waiter = menu.CloseServiceMenu(keepWaiting: true, resume: false);
                if (waiter == null)
                    return;

                _restWaiter = waiter;
                Pal3.Instance.StartCoroutine(Stay(command, hotel, price, waiter));
            }

            void Home()
            {
                Action talk = hotel.TalkScript != 0 ? () => menu.TalkToServiceNpc(hotel.TalkScript) : null;
                menu.NativeRenderHotelHome(
                    hotel.Name,
                    price,
                    _inventory.GetTotalMoney(),
                    hotel.Get("BeginTalk"),
                    () => menu.NativeRenderHotelConfirm(
                        hotel.Name,
                        price,
                        _inventory.GetTotalMoney(),
                        hotel.Get("M_Rest"),
                        Confirm,
                        Home),
                    talk,
                    Leave);
            }

            menu.TryOpenServiceMenu(Home, waitForScript: true, page: NativeMenuPage.Hotel);
        }

        private IEnumerator Stay(UIShowHotelMenuCommand command, ServiceScript hotel, int price, WaitUntilCanceled waiter)
        {
            int generation = _generation;
            GameScene origin = _scenes.GetCurrentScene();
            bool OwnsRest() => generation == _generation && ReferenceEquals(origin, _scenes.GetCurrentScene());
            _state.AddGamePlayStateLocker(_restLocker);
            try
            {
                if (_inventory.GetTotalMoney() < price)
                {
                    yield return RunCallback(waiter, command.CannotRestScriptId, hotel.Get("M_NoEnough"));
                    yield break;
                }

                yield return RunCallback(waiter, command.CanRestScriptId, hotel.Get("M_Enough"));
                if (!OwnsRest())
                    yield break;

                int after = command.AfterRestScriptId;
                bool scriptedStay = TryGetScriptedStay(command.HotelScriptName, ref after);
                CancellationToken fade = default;
                if (!scriptedStay)
                {
#if PAL3A
                    if (_variables.Get(ScriptConstants.MainStoryVariableId) >= 60100 &&
                        _team.GetActorsInTeam().Any(id => id is >= PlayerActorId.WenHui and <= PlayerActorId.LeiYuanGe))
                    {
                        // The hotel already owns the script waiter. Resume this stay
                        // after the player leaves the donation and crafting page.
                        var menu = _menu();
                        var crafting = ServiceLocator.Instance.Get<CraftingManager>();
                        bool closed = false;
                        if (menu.TryOpenServiceMenu(() => crafting.ShowCrafting(0, () => menu.CloseServiceMenu(resume: false)),
                                waitForScript: false, page: NativeMenuPage.Crafting, onClosed: () => closed = true))
                        {
                            while (!closed && OwnsRest())
                                yield return null;
                            if (!OwnsRest())
                                yield break;
                        }
                    }
#endif
                    yield return _camera.FadeForRest(fadeIn: false, out fade);
                    if (!OwnsRest() || fade.IsCancellationRequested)
                        yield break;
                }

                if (!_inventory.TrySpendMoney(price))
                {
                    if (!scriptedStay)
                        yield return _camera.FadeForRest(fadeIn: true, out fade);
                    if (OwnsRest() && !fade.IsCancellationRequested)
                        yield return RunCallback(waiter, command.CannotRestScriptId, hotel.Get("M_NoEnough"));
                    yield break;
                }

                foreach (PlayerActorId actor in _team.GetActorsInTeam())
                {
                    _progress.Execute(new ActorSetAttributeToFullCommand((int)actor, (int)ActorAttributeType.Hp));
                    _progress.Execute(new ActorSetAttributeToFullCommand((int)actor, (int)ActorAttributeType.Mp));
                }

                if (!scriptedStay)
                {
                    origin = ApplyStoryRest(command.HotelScriptName, origin);
                    if (OwnsRest() && !fade.IsCancellationRequested)
                        yield return _camera.FadeForRest(fadeIn: true, out fade);
                }
                if (OwnsRest() && !fade.IsCancellationRequested)
                    yield return RunCallback(waiter, after, hotel.Get("M_RestEnd"));
            }
            finally
            {
                waiter.CancelWait();
                if (generation == _generation)
                {
                    _restWaiter = null;
                    _camera.CancelRestFade();
                    _state.RemoveGamePlayStateLocker(_restLocker);
                    if (_state.GetCurrentState() == GameState.Cutscene)
                        _state.TryGoToState(GameState.Gameplay);
                }
            }
        }

        private IEnumerator RunCallback(WaitUntilCanceled waiter, int id, string fallback)
        {
            if (!ReferenceEquals(_restWaiter, waiter))
                yield break;

            if (id <= 0 || id == ScriptConstants.InvalidScriptId ||
                !_scripts.TryAddScript((uint)id, false, out PalScriptRunner callback))
            {
                if (!string.IsNullOrEmpty(fallback))
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(fallback));
                yield break;
            }

            _restCallback = callback;
            try
            {
                using var completion = new WaitUntilScriptFinished(callback);
                yield return completion;
            }
            finally
            {
                if (ReferenceEquals(_restCallback, callback))
                    _restCallback = null;
            }
        }

        private bool TryGetScriptedStay(string file, ref int after)
        {
#if PAL3A
            if (_variables.Get(ScriptConstants.MainStoryVariableId) == 140300 && IsHotel(file, "q10rest.txt"))
            {
                // Script 2007 owns the fade, room load and actor staging for this night.
                after = 2007;
                return true;
            }
#endif
            return false;
        }

        private GameScene ApplyStoryRest(string file, GameScene scene)
        {
#if PAL3
            int story = _variables.Get(ScriptConstants.MainStoryVariableId);
            _loadingRestRoom = true;
            try
            {
                if (story == 11101 && IsHotel(file, "q01rest.txt"))
                {
                    _variables.Set(ScriptConstants.MainStoryVariableId, 11200);
                    return _scenes.LoadScene("q01", "xn01");
                }
                if (story == 120301 && IsHotel(file, "q13rest.txt"))
                {
                    _variables.Set(ScriptConstants.MainStoryVariableId, 120302);
                    GameScene room = _scenes.LoadScene("q13", "n06");
                    Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(2));
                    return room;
                }
            }
            finally
            {
                _loadingRestRoom = false;
            }
#endif
            return scene;
        }

        private static bool IsHotel(string file, string name) =>
            string.Equals(file, "DealScript\\rest\\" + name, StringComparison.OrdinalIgnoreCase);

        private void ClearRest()
        {
            _generation++;
            _restWaiter?.CancelWait();
            _restWaiter = null;
            _restCallback = null;
            _camera.CancelRestFade();
            _state.RemoveGamePlayStateLocker(_restLocker);
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Script
{
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Data;
    using UI;
    using Engine.Extensions;
    using Scene;
    using State;

    internal sealed partial class Pal3ALegacyCommandExecutor : ICommandExecutor<SceneInitDivineTreeFlowerCommand>,
        ICommandExecutor<ActorActivatePetCommand>, ICommandExecutor<SceneActivateLegacyPetActorsCommand>,
        ICommandExecutor<UIShowSystemMenuCommand>
    {
        private readonly GameResourceProvider _resources;
        private readonly SceneManager _scenes;
        private readonly SceneStateManager _sceneStates;
        private readonly MainMenu _menu;

        internal bool FlowerToggled
        {
            get; set;
        }

        public void Execute(SceneInitDivineTreeFlowerCommand command) => ToggleDivineTreeFlower(useLiveScene: true);

        internal void ToggleNativeFrameDivineTreeFlower() => ToggleDivineTreeFlower(useLiveScene: false);

        private void ToggleDivineTreeFlower(bool useLiveScene)
        {
            if (FlowerToggled)
                return;
            // The native Ghost scene is y01, even if modern rendering retains
            // a frozen overworld allocation. Its flower write is off-scene.
            var scene = useLiveScene ? _scenes.GetCurrentScene() : null;
            var master = Scene.ScenePatch.DivineTreeMaster;
            var live = scene?.GetSceneInfo().Is(master.City, master.Room) == true ? scene.GetSceneObject(master.Id) : null;
            ScnObjectInfo info;
            if (live != null)
                info = live.ObjectInfo;
            else
            {
                string path = FileConstants.GetScnFileVirtualPath(master.City, master.Room);
                if (!_resources.FileExists(path))
                    return;
                var objects = _resources.GetGameResourceFile<ScnFile>(path).ObjectInfos.Where(item => item.Id == master.Id).ToArray();
                if (objects.Length == 0)
                    return;
                info = objects[0];
                if (_sceneStates.TryGetSceneObjectStateOverride(master.City, master.Room, master.Id, out var saved))
                    info = saved.ApplyOverrides(info);
            }
            byte state = info.SwitchState == 0 ? (byte)1 : (byte)0;
            if (live != null)
            {
                var updatedInfo = live.ObjectInfo;
                updatedInfo.SwitchState = state;
                live.ObjectInfo = updatedInfo;
            }
            _sceneStates.Execute(new SceneSaveGlobalObjectSwitchStateCommand(master.City, master.Room, master.Id, state));
            FlowerToggled = true;
        }

        public void Execute(ActorActivatePetCommand command)
        {
            var scene = _scenes.GetCurrentScene();
            var entity = scene?.GetActorGameEntity(5);
            if (entity.IsNullOrDisposed())
                return;
            bool active = command.Active != 0;
            entity.GetComponent<ActorController>().IsActive = active;
            if (active)
            {
                var action = entity.GetComponent<ActorActionController>();
                action.PerformAction(action.GetCurrentAction() ?? scene.GetActor(5).GetIdleAction(),
                    overwrite: true, loopCount: action.CurrentActionLoopCount);
            }
        }

        public void Execute(SceneActivateLegacyPetActorsCommand command)
        {
            var scene = _scenes.GetCurrentScene();
            if (scene == null || command.Selector == 0 || command.Selector > 4)
                return;
            foreach (var actor in scene.GetAllActors().Values.OrderBy(actor => actor.Id))
            {
                if ((int)actor.Info.Type != 5 || (command.Selector > 0 && actor.Name != $"10{command.Selector + 1}"))
                    continue;
                var entity = scene.GetActorGameEntity(actor.Id);
                if (!entity.IsNullOrDisposed())
                    entity.GetComponent<ActorController>().IsActive = command.Enable > 0;
                if (command.Selector > 0)
                    break;
            }
        }

        public void Execute(UIShowSystemMenuCommand command)
        {
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            _menu.OpenSystemMenu();
        }
    }
}
#endif

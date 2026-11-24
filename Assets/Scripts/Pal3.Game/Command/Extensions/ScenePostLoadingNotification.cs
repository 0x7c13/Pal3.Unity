// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;
    using Core.DataReader.Scn;
    using Script;

    public sealed class ScenePostLoadingNotification : ICommand
    {
        public ScenePostLoadingNotification(ScnSceneInfo sceneInfo, uint sceneScriptId, PalScriptRunner sceneScript = null)
        {
            NewSceneInfo = sceneInfo;
            SceneScriptId = sceneScriptId;
            SceneScript = sceneScript;
        }

        public ScnSceneInfo NewSceneInfo { get; }
        public uint SceneScriptId { get; }

        internal PalScriptRunner SceneScript
        {
            get;
        }
    }
}

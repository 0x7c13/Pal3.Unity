// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(204, "设置玩家控制哪个主角，" +
                    "参数：主角ID")]
    public sealed class ActorEnablePlayerControlCommand : ICommand
    {
        public ActorEnablePlayerControlCommand(int actorId)
        {
            ActorId = actorId;
        }

        // A decoded 204 calls SetCtrl. Rebinding a scene or save only
        // attaches the actor and preserves the current field poison timer.
        private bool _copyNativePose = true;

        // Methods/private fields do not add SCE constructor parameters.
        public bool CopiesNativePose() => _copyNativePose;

        public static ActorEnablePlayerControlCommand ForBindingOnly(int actorId) =>
            new ActorEnablePlayerControlCommand(actorId) { _copyNativePose = false };

        [SceActorId]
        public int ActorId
        {
            get; set;
        }
    }
}

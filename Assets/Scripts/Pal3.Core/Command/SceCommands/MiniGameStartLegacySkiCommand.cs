// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(129, "滑雪旧入口，参数：结束回调脚本ID")]
    public sealed class MiniGameStartLegacySkiCommand : ICommand
    {
        public MiniGameStartLegacySkiCommand(int endGameScriptId)
        {
            EndGameScriptId = endGameScriptId;
        }

        public int EndGameScriptId
        {
            get;
        }
    }
}
#endif

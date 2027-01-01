// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Script.Patcher
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Services;
    using Scene;
    using GameCamera = UnityEngine.Camera;
    using Mathf = UnityEngine.Mathf;

    public sealed class PalScriptPatcher : IPalScriptPatcher
    {
        public Dictionary<string, ICommand> PatchedCommands
        {
            get;
        } = new()
        {
            {
                $"{936}_{PalScriptType.Scene}_{4036}_ 蜀中第一丐_{0}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand($"知道吗？您现在玩的{GameConstants.AppNameCNFull}是由\\i柒才\\r使用C#/Unity开发(完全重写)的复刻版，" +
                                              "免费开源且支持全平台(Win/Mac/Linux/iOS/Android)。" +
                                              "如果您是花钱得到的，那么恭喜您成为盗版游戏的受害者。" +
                                              "当前仍在进行完整流程和多平台验收，欢迎反馈遇到的问题。" +
                                              "也欢迎加入Q群与作者联系或下载最新版：\\i252315306\\r，" +
                                              "您也可以在B站关注Up主\\i@柒才\\r获取最新开发信息！另外，全平台都支持手柄哦~")
            },
            {
                $"{950}_{PalScriptType.Scene}_{4036}_ 蜀中第一丐_{0}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand($"知道嗎？您現在玩的{GameConstants.AppNameCNFull}是由\\i柒才\\r使用C#/Unity開發（完全重寫）的復刻版，" +
                                              "免費開源且支持全平台(Win/Mac/Linux/iOS/Android)。" +
                                              "如果您是花錢得到的，那麼恭喜您成為盜版遊戲的受害者。" +
                                              "目前仍在進行完整流程和多平台驗收，歡迎回饋遇到的問題。" +
                                              "也歡迎加入Q群與作者聯絡或下載最新版：\\i252315306\\r，" +
                                              "您也可以在B站關注Up主\\i@柒才\\r獲取最新開發信息！另外，全平台都支持摇杆哦~")
            },
            {
                $"{936}_{PalScriptType.Scene}_{2002}_王蓬絮_{3648}_{typeof(PlaySfxCommand)}",
                new PlaySfxCommand("wd347", 1)
            },
            {
                $"{950}_{PalScriptType.Scene}_{2002}_王蓬絮_{3648}_{typeof(PlaySfxCommand)}",
                new PlaySfxCommand("wd347", 1)
            }
        };

        public bool TryPatchCommandInScript(PalScriptType scriptType, uint scriptId, string scriptDescription,
            long positionInScript, int codepage, ICommand command, out ICommand fixedCommand, string scriptFile = null)
        {
            // PAL3A Q02/2033 has a typo in Nangong's line about the poison.
            // Leave other editions and already corrected dialogue intact.
            if (scriptType == PalScriptType.Scene && scriptId == 2033 && positionInScript == 534 && codepage == 936 &&
                string.Equals(scriptFile, "q02.sce", StringComparison.OrdinalIgnoreCase) &&
                command is DialogueRenderTextCommand line && line.DialogueText.Contains("没什幺大碍"))
            {
                fixedCommand = new DialogueRenderTextCommand(line.DialogueText.Replace("没什幺大碍", "没什么大碍"));
                return true;
            }

            // M05/2001 advances the story to 50500 after teaching 摄灵法阵. M05/1 still lets
            // the party walk back to 里蜀山, but the original < 50400 check leaves them stranded.
            // Keep thunder portal 46 open until arrival in 胜州 (Q05/2001 sets 50600).
            // This entry script also runs on load, so stranded saves recover without rewriting them.
            if (scriptType == PalScriptType.Scene && scriptId == 6002 && scriptDescription == "_q04_wn" &&
                string.Equals(scriptFile, "q04.sce", StringComparison.OrdinalIgnoreCase) &&
                positionInScript == 156 && command is ScriptEvaluateVarIsLessThanCommand
                { Variable: ScriptConstants.MainStoryVariableId, Value: 50400 })
            {
                fixedCommand = new ScriptEvaluateVarIsLessThanCommand(ScriptConstants.MainStoryVariableId, 50600);
                return true;
            }

            // Q04/1027 uses story stage 160700 for both dinner and the next morning.
            // During j04 the entry script would undo 1027's hide and restore dinner dialogue 2013.
            if (scriptType == PalScriptType.Scene && scriptId == 6004 && scriptDescription == "_q04_wnn09" &&
                string.Equals(scriptFile, "q04.sce", StringComparison.OrdinalIgnoreCase) &&
                positionInScript == 464 && command is ScriptRunnerChangeExecutionModeCommand { Mode: 2 } &&
                ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene()?.GetActorGameEntity((int)PlayerActorId.NanGongHuang)
                    ?.GetComponent<ActorActionController>().GetCurrentAction() == "j04")
            {
                fixedCommand = new ScriptRunnerGotoCommand(568);
                return true;
            }

            // M11/6: Lei Yuange waits off the left of the shot after picking up
            // the mirror. The original stop is visible beyond 16:10. At this
            // camera angle each extra unit of aspect exposes about 12 tiles.
            if (scriptType == PalScriptType.Scene && scriptId == 2001 && scriptDescription == "失足" &&
                positionInScript == 2724 && command is ActorPathToCommand
                { ActorId: 4, TileXPosition: 85, TileYPosition: 170, Mode: 1 } &&
                GameCamera.main is { } towerCamera && towerCamera.aspect > 16f / 10f)
            {
                int extraTiles = Mathf.CeilToInt((towerCamera.aspect - 16f / 10f) * 12f);
                fixedCommand = new ActorPathToCommand(4, Mathf.Max(65, 85 - extraTiles), 170, 1);
                return true;
            }

            // M08: Wen Hui is staged just outside the right edge while the
            // banana tree moves. Extend this shot to the left on wide displays.
            if (scriptType == PalScriptType.Scene && scriptId == 2002 && scriptDescription == "出浴" &&
                positionInScript == 556 && command is CameraSetTransformCommand shot &&
                GameCamera.main is { } camera && camera.aspect > 4f / 3f)
            {
                // Anchor the lower right ray, where the actor stands. At this
                // pitch the horizontal FOV at the bottom exceeds the center's.
                float slope = Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
                float pitch = shot.Pitch * Mathf.Deg2Rad;
                float depth = Mathf.Cos(pitch) + slope * Mathf.Sin(pitch);
                float extraYaw = (Mathf.Atan2(slope * camera.aspect, depth) -
                    Mathf.Atan2(slope * (4f / 3f), depth)) * Mathf.Rad2Deg;
                // Allow for Wen Hui's idle pose extending past her feet at the right edge.
                const float poseMargin = .5f;
                fixedCommand = new CameraSetTransformCommand(shot.Yaw - extraYaw - poseMargin, shot.Pitch, shot.GameBoxDistance,
                    shot.GameBoxXPosition, shot.GameBoxYPosition, shot.GameBoxZPosition);
                return true;
            }

            return IPalScriptPatcher.TryGetCommand(PatchedCommands, scriptType, scriptId, scriptDescription,
                positionInScript, codepage, command, out fixedCommand);
        }
    }
}

#endif
// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Script.Patcher
{
    using System;
    using System.Collections.Generic;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Scene;

    public sealed class PalScriptPatcher : IPalScriptPatcher
    {
        public Dictionary<string, ICommand> PatchedCommands
        {
            get;
        } = new()
        {
            {
                $"{936}_{PalScriptType.Scene}_{1284}_韩用－小四_{56}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand($"知道吗？您现在玩的{GameConstants.AppNameCNFull}是由\\i柒才\\r使用C#/Unity开发(完全重写)的复刻版，" +
                                              "免费开源且支持全平台(Win/Mac/Linux/iOS/Android)。" +
                                              "如果您是花钱得到的，那么恭喜您成为盗版游戏的受害者。" +
                                              "当前仍在进行完整流程和多平台验收，欢迎反馈遇到的问题。" +
                                              "也欢迎加入Q群与作者联系或下载最新版：\\i252315306\\r，" +
                                              "您也可以在B站关注Up主\\i@柒才\\r获取最新开发信息！另外，全平台都支持手柄哦~")
            },
            {
                $"{950}_{PalScriptType.Scene}_{1284}_韓用－小四_{56}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand($"知道嗎？您現在玩的{GameConstants.AppNameCNFull}是由\\i柒才\\r使用C#/Unity開發（完全重寫）的復刻版，" +
                                              "免費開源且支持全平台(Win/Mac/Linux/iOS/Android)。" +
                                              "如果您是花錢得到的，那麼恭喜您成為盜版遊戲的受害者。" +
                                              "目前仍在進行完整流程和多平台驗收，歡迎回饋遇到的問題。" +
                                              "也歡迎加入Q群與作者聯絡或下載最新版：\\i252315306\\r，" +
                                              "您也可以在B站關注Up主\\i@柒才\\r獲取最新開發信息！另外，全平台都支持摇杆哦~")
            },
            {
                $"{936}_{PalScriptType.Scene}_{1285}_小四_{80}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand("小四：\\n看见没？\\i左上角\\r那东西叫作\\i“司南”\\r，只要点一下，就能看到地图，认清方向了。")
            },
            {
                $"{936}_{PalScriptType.Scene}_{1318}_任从容_{828}_{typeof(DialogueRenderTextCommand)}",
                new DialogueRenderTextCommand("任从容：\\n地图是行走江湖所必备的东西！有了它，你在野外迷了路也不要紧。看见没？左上角那东西叫“司南”，只要点一下，就能看到地图，认清方向了，这可是救人命的好东西。")
            },
            {
                $"{936}_{PalScriptType.Scene}_{1005}_龙葵苏醒2_{3891}_{typeof(ActorPathToCommand)}",
                new ActorPathToCommand(ActorConstants.PlayerActorVirtualID, 288, 20, 0)
            },
            {
                $"{950}_{PalScriptType.Scene}_{1005}_龍葵甦醒2_{3891}_{typeof(ActorPathToCommand)}",
                new ActorPathToCommand(ActorConstants.PlayerActorVirtualID, 288, 20, 0)
            },
            {
                $"{936}_{PalScriptType.Scene}_{1001}_初到镇江_{392}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(1, 318, 142, 0)
            },
            {
                $"{950}_{PalScriptType.Scene}_{1001}_初到鎮江_{392}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(1, 318, 142, 0)
            },
            {
                $"{936}_{PalScriptType.Scene}_{1001}_初到镇江_{688}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(3, 327, 140, 0)
            },
            {
                $"{950}_{PalScriptType.Scene}_{1001}_初到鎮江_{688}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(3, 327, 140, 0)
            },
            {
                $"{936}_{PalScriptType.Scene}_{1001}_初到镇江_{930}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(4, 346, 137, 0)
            },
            {
                $"{950}_{PalScriptType.Scene}_{1001}_初到鎮江_{930}_{typeof(ActorMoveToCommand)}",
                new ActorPathToCommand(4, 346, 137, 0)
            }
        };

        public bool TryPatchCommandInScript(PalScriptType scriptType,
            uint scriptId,
            string scriptDescription,
            long positionInScript,
            int codepage,
            ICommand command,
            out ICommand fixedCommand,
            string scriptFile = null)
        {
            if (IPalScriptPatcher.TryGetCommand(PatchedCommands, scriptType, scriptId, scriptDescription,
                    positionInScript, codepage, command, out fixedCommand))
                return true;

            // Both M17/3 key doors stage the player on just one side, even for the
            // locked response. Mirror only the approach and turn from the other side.
            if (scriptType == PalScriptType.Scene && scriptId is 500 or 501 &&
                string.Equals(scriptFile, "m17.sce", StringComparison.OrdinalIgnoreCase) &&
                command is ActorPathToCommand or ActorRotateFacingDirectionCommand &&
                IsInsideTowerRoom(scriptId))
            {
                const int player = ActorConstants.PlayerActorVirtualID;
                fixedCommand = (scriptId, command) switch
                {
                    (500, ActorPathToCommand { ActorId: player, TileXPosition: 146, TileYPosition: 159, Mode: 0 }) =>
                        new ActorPathToCommand(player, 157, 159, 0),
                    (500, ActorPathToCommand { ActorId: player, TileXPosition: 148, TileYPosition: 159, Mode: 0 }) =>
                        new ActorPathToCommand(player, 155, 159, 0),
                    (501, ActorPathToCommand { ActorId: player, TileXPosition: 27, TileYPosition: 13, Mode: 0 }) =>
                        new ActorPathToCommand(player, 17, 13, 0),
                    (500, ActorRotateFacingDirectionCommand { ActorId: player, Direction: 2 }) =>
                        new ActorRotateFacingDirectionCommand(player, 6),
                    (501, ActorRotateFacingDirectionCommand { ActorId: player, Direction: 6 }) =>
                        new ActorRotateFacingDirectionCommand(player, 2),
                    _ => command
                };
                return !ReferenceEquals(fixedCommand, command);
            }

            // Keep Tang Heng and Xuejian facing each other. Skip the player's walk and
            // turn, resuming at the mode change before the rest of the entry script.
            // Object 59 starts the Poison Dragon Gall scene (1302) on approach.
            if (scriptType == PalScriptType.Scene && scriptId == 1501 && positionInScript == 1144 &&
                string.Equals(scriptFile, "q05.sce", StringComparison.OrdinalIgnoreCase) &&
                command is ActorPathToCommand
                {
                    ActorId: ActorConstants.PlayerActorVirtualID, TileXPosition: 28, TileYPosition: 130, Mode: 0
                })
            {
                fixedCommand = new ScriptRunnerGotoCommand(1176);
                return true;
            }

            // Penglai stages the boat offshore under the curtain. A long loading frame can
            // expire the 0.2 s timer before the next movement tick, so finish staging on
            // the first tick. The visible 8 s trip still starts after the original wait.
            if (scriptType == PalScriptType.Scene && scriptId == 1601 &&
                string.Equals(scriptFile, "m06.sce", StringComparison.OrdinalIgnoreCase) &&
                command is SceneMoveObjectCommand
                {
                    ObjectId: 10, GameBoxXOffset: -500f, GameBoxYOffset: 0f, GameBoxZOffset: 0f, Duration: .1f
                } boat)
            {
                fixedCommand = new SceneMoveObjectCommand(boat.ObjectId, boat.GameBoxXOffset,
                    boat.GameBoxYOffset, boat.GameBoxZOffset, 0f);
                return true;
            }

            if (scriptType == PalScriptType.Scene && scriptId == 1002 &&
                string.Equals(scriptFile, "m25.sce", StringComparison.OrdinalIgnoreCase) &&
                command is DialogueRenderTextCommand line &&
                line.DialogueText.Contains("选择象现在这样", StringComparison.Ordinal))
            {
                fixedCommand = new DialogueRenderTextCommand(
                    line.DialogueText.Replace("选择象现在这样", "选择像现在这样", StringComparison.Ordinal));
                return true;
            }

            // M24 first stores the other sword as a plot item. Only the subsequent
            // equipment grant (6602/6603) should announce the player's choice.
            if (scriptType == PalScriptType.Scene &&
                string.Equals(scriptFile, "m24.sce", StringComparison.OrdinalIgnoreCase) &&
                command is InventoryAddItemCommand { Count: 1 } grant &&
                (scriptId, grant.ItemId) is (1005, 6324) or (1006, 6323))
            {
                fixedCommand = new InventoryGrantRewardCommand(grant.ItemId, grant.Count, -1, -1, Array.Empty<int>())
                {
                    SuppressPrimaryNotification = true
                };
                return true;
            }

            // Preserve Traditional Chinese phrasing/formatting for the two PAL3 q01 compass tutorial scripts
            // without assuming unverified CP950 byte offsets.
            if (codepage == 950 &&
                scriptType == PalScriptType.Scene &&
                (string.IsNullOrEmpty(scriptFile) || scriptFile.Equals("q01.sce", StringComparison.OrdinalIgnoreCase)) &&
                ((scriptId == 1285 && scriptDescription == "小四") ||
                 (scriptId == 1318 && scriptDescription == "任從容")) &&
                command is DialogueRenderTextCommand dialogue &&
                dialogue.DialogueText.Contains("司南", StringComparison.Ordinal) &&
                dialogue.DialogueText.Contains("左下角", StringComparison.Ordinal))
            {
                fixedCommand = new DialogueRenderTextCommand(
                    dialogue.DialogueText.Replace("左下角", "左上角", StringComparison.Ordinal));
                return true;
            }

            return false;
        }

        private static bool IsInsideTowerRoom(uint scriptId)
        {
            var scene = ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            if (scene == null || !scene.GetSceneInfo().Is("m17", "3"))
                return false;

            var door = scene.GetSceneObject(scriptId == 500 ? 3 : 4);
            var players = ServiceLocator.GetExisting<PlayerActorManager>();
            if (door?.ObjectInfo.ScriptId != scriptId || players == null ||
                scene.GetActorGameEntity(players.GetPlayerActorId()) is not { } player)
                return false;

            float x = player.Transform.Position.ToGameBoxPosition().X;
            float doorX = door.ObjectInfo.GameBoxPosition.X;
            return scriptId == 500 ? x > doorX : x < doorX;
        }
    }
}

#endif

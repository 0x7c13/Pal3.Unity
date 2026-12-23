// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.IO;
    using Newtonsoft.Json.Linq;

    internal sealed partial class ScenePack
    {
        internal const string DialogueAddress = "scene:/current/dialogue";

        // The player ships the renderer, and the artwork comes from the user's own game data.
        // A pack only selects the style. Without an enabled one, the default window stays in use.
        private static void DecodeDialogue(ScenePackRule rule, JObject data)
        {
            Fields(data, "style");
            if (Text(data["style"]) != "original")
            {
                throw new InvalidDataException("不支持的对话框样式 " + data["style"]);
            }
            rule.accepts = _ => false; // Read by DialogueManager. Never part of a scene.
        }
    }
}

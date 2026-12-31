// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using UnityEditor.Build;

    internal static class UiBuildAssets
    {
        // UI loads artwork by computed paths and creates materials at runtime.
        // Check the actual player contents, including shaders supplied by the renderer.
        internal static void Validate(IEnumerable<string> packedPaths)
        {
            var required = Directory.EnumerateFiles("Assets/Resources/UI", "*", SearchOption.AllDirectories)
                .Where(path => Path.GetExtension(path) is ".png" or ".jpg" or ".svg" or ".wav" or ".shader" or
                    ".mat" or ".uxml" or ".uss" or ".tss")
                .Select(path => path.Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
            foreach (string cue in Enum.GetNames(typeof(UiCue)).Concat(Enum.GetNames(typeof(UiEffect))))
                required.Add($"Assets/Resources/UI/Bamboo/{cue}.wav");

            required.UnionWith(new[]
            {
                "Assets/Resources/Fonts/LXGWWenKai-Regular.ttf",
                "Assets/Resources/Fonts/LXGWWenKai-Regular SDF.asset",
                "Assets/Resources/UI/Toolkit/GamePanel.asset",
                "Assets/Resources/Shaders/Pal3Panorama.shader",
                "Assets/Resources/Shaders/Pal3WorldMap.shader",
                "Assets/Resources/Shaders/Pal3BinkVideo.shader",
                "Assets/Resources/Shaders/Pal3VideoDisplay.shader",
                "Assets/Resources/Shaders/Pal3VideoMargins.shader",
                "Assets/Rendering/ScreenEffects/Pal3DepthOfField.shader",
                "Assets/Rendering/ScreenEffects/Pal3RoundedFrostedGlass.shader",
                "Assets/Rendering/ScreenEffects/Pal3PostEffectDistortion.shader"
            });

            required.ExceptWith(packedPaths.Where(path => !string.IsNullOrEmpty(path)).Select(path => path.Replace('\\', '/')));
            if (required.Count != 0)
                throw new BuildFailedException("构建产物缺少 UI 资源 " + string.Join(", ", required));
        }
    }
}
#endif

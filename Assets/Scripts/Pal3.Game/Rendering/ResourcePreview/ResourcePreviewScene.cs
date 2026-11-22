// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    internal static class ResourcePreviewScene
    {
        internal static Scene Create(string name)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                return UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
#endif
            return SceneManager.CreateScene($"{name} {Guid.NewGuid():N}");
        }

        internal static void Close(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return;

#if UNITY_EDITOR
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(scene))
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                return;
            }
#endif
            if (SceneManager.loadedSceneCount > 1)
                SceneManager.UnloadSceneAsync(scene);
        }
    }
}

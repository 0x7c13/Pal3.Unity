// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System.Linq;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEngine.Rendering;

    // Unity 6.7 exposes Fast Build in Graphics Settings, but not on the public ShaderBuildSettings API.
    internal sealed class DevelopmentShaderBuild : AssetModificationProcessor, IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string ModePath = "m_ShaderBuildSettings.fastBuildMode";
        private const string SavedMode = "Pal3.DevelopmentShaderBuild.SavedMode";

        // Other preprocessors (including Android icon repair) can save the project
        // before a build fails. Batch mode may exit without another editor update.
        private static string[] OnWillSaveAssets(string[] paths)
        {
            if (SessionState.GetInt(SavedMode, -1) < 0)
            {
                return paths;
            }

            return paths.Where(path => path != "ProjectSettings/GraphicsSettings.asset").ToArray();
        }

        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            Restore();
            bool development = (report.summary.options & BuildOptions.Development) != 0;
            using var settings = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
            SerializedProperty mode = settings.FindProperty(ModePath);
            if (mode == null)
            {
                throw new BuildFailedException("Unity Shader Fast Build setting was not found.");
            }

            int requested = development ? 1 : 0;
            if (mode.intValue == requested)
            {
                return;
            }

            SessionState.SetInt(SavedMode, mode.intValue);
            WatchForCancelledBuild();
            mode.intValue = requested;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            Restore();
        }

        // A failed or cancelled build can skip OnPostprocessBuild or reload the editor domain.
        [InitializeOnLoadMethod]
        private static void WatchForCancelledBuild()
        {
            if (SessionState.GetInt(SavedMode, -1) >= 0)
            {
                EditorApplication.update -= RestoreWhenIdle;
                EditorApplication.update += RestoreWhenIdle;
            }
        }

        private static void RestoreWhenIdle()
        {
            if (!BuildPipeline.isBuildingPlayer)
            {
                Restore();
            }
        }

        private static void Restore()
        {
            EditorApplication.update -= RestoreWhenIdle;
            int previous = SessionState.GetInt(SavedMode, -1);
            if (previous < 0)
            {
                return;
            }

            using var settings = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
            settings.FindProperty(ModePath).intValue = previous;
            settings.ApplyModifiedPropertiesWithoutUndo();
            SessionState.EraseInt(SavedMode);
        }
    }
}

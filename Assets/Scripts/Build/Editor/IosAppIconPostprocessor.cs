// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR && (UNITY_EDITOR_OSX || UNITY_IOS)

namespace Build.Editor
{
    using System.IO;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Callbacks;
    using UnityEditor.iOS.Xcode;
    using UnityEngine;

    public static class IosAppIconPostprocessor
    {
        private const string IconPath = "PAL3Branding/AppIcon.icon";

        [PostProcessBuild(100)]
        public static void AddAppIcon(BuildTarget target, string exportPath)
        {
            if (target != BuildTarget.iOS) return;

            string source = Path.Combine(Application.dataPath, "Settings", "iOSIcons~", GameConstants.AppName + ".icon");
            if (!File.Exists(Path.Combine(source, "icon.json")))
            {
                throw new BuildFailedException($"Missing Icon Composer manifest for {GameConstants.AppName} in {source}");
            }

            string destination = Path.Combine(exportPath, IconPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            FileUtil.ReplaceDirectory(source, destination);

            string projectPath = PBXProject.GetPBXProjectPath(exportPath);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string app = project.GetUnityMainTargetGuid();
            string icon = project.FindFileGuidByProjectPath(IconPath);
            if (string.IsNullOrEmpty(icon))
            {
                icon = project.AddFile(IconPath, IconPath, PBXSourceTree.Source);
                project.AddFileToBuildSection(app, project.GetResourcesBuildPhaseByTarget(app), icon);
            }
            project.SetBuildProperty(app, "ASSETCATALOG_COMPILER_APPICON_NAME", "AppIcon");

            // Unity 6.7 writes .icon as a generic file and exposes no file type setter.
            // Only change this package's reference so Xcode compiles it as an app icon.
            string reference = icon + " /* AppIcon.icon */ = {isa = PBXFileReference; lastKnownFileType = ";
            string iconReference = reference + "folder.iconcomposer.icon;";
            string contents = project.WriteToString().Replace(reference + "file;", iconReference);
            if (!contents.Contains(iconReference))
            {
                throw new BuildFailedException($"Could not register {IconPath} as an Icon Composer resource in {projectPath}");
            }

            File.WriteAllText(projectPath, contents);
        }
    }
}

#endif

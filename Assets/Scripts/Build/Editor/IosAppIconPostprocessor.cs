#if UNITY_IOS

namespace Build.Editor
{
    using System.IO;
    using Pal3.Game.Constants;
    using UnityEditor;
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

            // Unity 6 exports an unknown extension as "file". Xcode needs the
            // Icon Composer type to pass this package to its asset compiler.
            string reference = icon + " /* AppIcon.icon */ = {isa = PBXFileReference; lastKnownFileType = ";
            string contents = project.WriteToString().Replace(reference + "file;", reference + "folder.iconcomposer.icon;");
            File.WriteAllText(projectPath, contents);
        }
    }
}

#endif

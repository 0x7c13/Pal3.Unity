// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX

namespace Build.Editor
{
    using System.IO;
    using System.Linq;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEditor.Callbacks;
    using UnityEditor.iOS.Xcode;
    using UnityEngine;

    /// <summary>
    /// Apply the display name and safe area settings to the macOS app or Xcode export.
    /// </summary>
    public static class SetDisplaySafeAreaCompatibilityModeProcessor
    {
        [PostProcessBuild]
        public static void ChangeXcodePlist(BuildTarget buildTarget, string pathToBuiltProject)
        {
            if (buildTarget != BuildTarget.StandaloneOSX) return;

            // Unity also accepts a directory ending in .app when exporting an Xcode project.
            // IL2CPP exports the GameAssembly dependency alongside the app project.
            string xcode = Directory.EnumerateDirectories(pathToBuiltProject, "*.xcodeproj")
                .SingleOrDefault(path => Path.GetFileName(path) != "GameAssembly.xcodeproj");
            string folder = xcode == null ? "Contents" : PlayerSettings.productName;
            string plistPath = Path.Combine(pathToBuiltProject, folder, "Info.plist");
            PlistDocument plist = new PlistDocument();
            plist.ReadFromString(File.ReadAllText(plistPath));

            PlistElementDict rootDict = plist.root;

            // Finder only uses the localized name when the base name matches the .app on disk.
            rootDict.SetString("CFBundleDisplayName", xcode == null ? Path.GetFileNameWithoutExtension(pathToBuiltProject) : folder);
            rootDict.SetString("CFBundleName", GameConstants.AppNameCNShort);
            rootDict.SetBoolean("NSPrefersDisplaySafeAreaCompatibilityMode", false);

            File.WriteAllText(plistPath, plist.WriteToString());

            string strings = $"{folder}/Resources/InfoPlist.strings";
            File.WriteAllText(Path.Combine(pathToBuiltProject, strings), $"\"CFBundleDisplayName\" = \"{GameConstants.AppNameCNShort}\";\n");
            if (xcode != null)
            {
                string projectPath = Path.Combine(xcode, "project.pbxproj");
                var project = new PBXProject();
                project.ReadFromFile(projectPath);
                if (string.IsNullOrEmpty(project.FindFileGuidByProjectPath(strings)))
                {
                    string app = project.TargetGuidByName(folder);
                    string file = project.AddFile(strings, strings, PBXSourceTree.Source);
                    project.AddFileToBuildSection(app, project.GetResourcesBuildPhaseByTarget(app), file);
                    project.WriteToFile(projectPath);
                }
            }
            Debug.Log("NSPrefersDisplaySafeAreaCompatibilityMode set to NO.");
        }
    }

#if UNITY_EDITOR_OSX
    public class MyPostprocessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => int.MaxValue;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneOSX) return;
            if (!Directory.Exists(Path.Combine(report.summary.outputPath, "Contents"))) return;

            UnityEditor.OSXStandalone.MacOSCodeSigning.CodeSignAppBundle(report.summary.outputPath);
            Debug.Log($"Code re-signed for macOS app: {report.summary.outputPath}");
        }
    }
#endif
}

#endif
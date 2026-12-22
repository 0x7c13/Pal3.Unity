// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR && (UNITY_EDITOR_OSX || UNITY_IOS)

namespace Build.Editor
{
    using System.IO;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Callbacks;
    using UnityEditor.iOS.Xcode;
    using UnityEngine;

    /// <summary>
    /// Enable iOS UIFileSharing in XCode project settings (Info.plist)
    /// </summary>
    public static class EnableFileSharingPostBuildProcessor
    {
        [PostProcessBuild]
        public static void ChangeXcodePlist(BuildTarget buildTarget, string pathToBuiltProject)
        {
            if (buildTarget != BuildTarget.iOS) return; // Only for iOS

            // Get plist
            string plistPath = pathToBuiltProject + "/Info.plist";
            PlistDocument plist = new PlistDocument();
            plist.ReadFromString(File.ReadAllText(plistPath));

            // Get root
            PlistElementDict rootDict = plist.root;

            rootDict.SetString("CFBundleDisplayName", GameConstants.AppNameCNShort);
            rootDict.SetBoolean("UIFileSharingEnabled", true);
            rootDict.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
            // Modern Game Mode declaration, plus the original iOS 18 key for older systems.
            rootDict.SetBoolean("LSSupportsGameMode", true);
            rootDict.SetBoolean("GCSupportsGameMode", true);

            string projectPath = PBXProject.GetPBXProjectPath(pathToBuiltProject);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            project.AddFrameworkToProject(framework, "UIKit.framework", false);
            project.AddFrameworkToProject(framework, "Foundation.framework", false);
            project.AddFrameworkToProject(framework, "UniformTypeIdentifiers.framework", false);
            project.WriteToFile(projectPath);

            // Write to file
            File.WriteAllText(plistPath, plist.WriteToString());

            Debug.Log("UIFileSharingEnabled set to YES.");
        }
    }
}

#endif

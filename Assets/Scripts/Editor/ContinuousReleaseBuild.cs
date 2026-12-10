// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using System.Globalization;
    using System.IO;
    using Pal3.Game.Constants;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEngine;

    public static class ContinuousReleaseBuild
    {
        public static void Build()
        {
            string game = GetArgument("-customBuildName");
            string platform = GetArgument("-pal3ReleasePlatform");
            string version = GetArgument("-pal3ReleaseVersion");
            string outputDirectory = Path.GetDirectoryName(Path.GetFullPath(GetArgument("-customBuildPath")));
            string streamingAssets = Application.streamingAssetsPath;
            if (Directory.Exists(streamingAssets) &&
                Directory.GetFiles(streamingAssets, "*", SearchOption.AllDirectories).Length != 0)
            {
                throw new InvalidOperationException("Release builds require an empty StreamingAssets directory.");
            }

            BuildTarget target;
            NamedBuildTarget namedTarget = NamedBuildTarget.Standalone;
            ScriptingImplementation backend = ScriptingImplementation.Mono2x;
            string executable = game;

            switch (platform)
            {
                case "Windows_x64":
                    target = BuildTarget.StandaloneWindows64;
                    executable += ".exe";
                    break;
                case "Windows_arm64":
#if UNITY_EDITOR_WIN
                    target = BuildTarget.StandaloneWindows64;
                    UnityEditor.WindowsStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
                    backend = ScriptingImplementation.IL2CPP;
                    executable += ".exe";
                    break;
#else
                    throw new PlatformNotSupportedException("Windows ARM64 builds require a Windows editor.");
#endif
                case "Linux_x86_x64":
                    target = BuildTarget.StandaloneLinux64;
                    executable += ".x86_64";
                    break;
                case "macOS_universal":
#if UNITY_EDITOR_OSX
                    target = BuildTarget.StandaloneOSX;
                    UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.x64ARM64;
                    UnityEditor.OSXStandalone.UserBuildSettings.createXcodeProject = false;
                    backend = ScriptingImplementation.IL2CPP;
                    PlayerSettings.macOS.buildNumber = version;
                    executable += ".app";
                    break;
#else
                    throw new PlatformNotSupportedException("macOS Universal builds require a macOS editor.");
#endif
                case "Android":
                    target = BuildTarget.Android;
                    namedTarget = NamedBuildTarget.Android;
                    backend = ScriptingImplementation.IL2CPP;
                    EditorUserBuildSettings.buildAppBundle = false;
                    PlayerSettings.Android.buildApkPerCpuArchitecture = false;
                    PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
                    PlayerSettings.Android.bundleVersionCode = int.Parse(GetArgument("-pal3AndroidVersionCode"),
                        CultureInfo.InvariantCulture);
                    // The runner applies and verifies the distribution signature after the build.
                    PlayerSettings.Android.useCustomKeystore = false;
                    AndroidAppIconPipeline.EnsureAndValidateForBuild(game);
                    executable += ".apk";
                    break;
                default:
                    throw new ArgumentException($"Unsupported release platform: {platform}");
            }

            if (GameConstants.AppName != game || PlayerSettings.productName != game ||
                PlayerSettings.GetApplicationIdentifier(namedTarget) != $"{GameConstants.AppIdentifierPrefix}.{game}")
            {
                throw new InvalidOperationException($"Release checkout has the wrong variant for {game}.");
            }

            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                throw new InvalidOperationException($"Start Unity with -buildTarget {target} for this release.");
            }

            PlayerSettings.bundleVersion = version;
            PlayerSettings.SetScriptingBackend(namedTarget, backend);
            EditorUserBuildSettings.development = false;
            EditorUserBuildSettings.allowDebugging = false;
            EditorUserBuildSettings.connectProfiler = false;

            // Isolate the player from GameCI logs and provenance files in the parent directory.
            string playerDirectory = Path.Combine(outputDirectory, "player");
            Directory.CreateDirectory(playerDirectory);
            BuildReport report = BuildPipeline.BuildPlayer(ReleaseBuildPipeline.BuildLevels,
                Path.Combine(playerDirectory, executable), target, BuildOptions.None);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException($"{game} for {platform} failed: {report.summary.result}.");
            }

            // GameCI checks the same success message as its built-in build method.
            Console.WriteLine("Build succeeded!");
        }

        private static string GetArgument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
            {
                throw new ArgumentException($"Missing build argument: {name}");
            }

            return args[index + 1];
        }
    }
}

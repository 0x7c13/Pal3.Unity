// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR_OSX && UNITY_6000_7
namespace Editor
{
    using System;
    using System.ComponentModel;
    using System.Diagnostics;
    using UnityEditor;
    using UnityEngine;

    // Unity 6.7 on macOS sends SIGTERM to its UPM child on -quit. Direct exits (including the
    // test runner) can close the IPC pipe first, leaving UPM to fail with EPIPE and exit 101.
    internal static class BatchPackageManagerShutdown
    {
        [InitializeOnLoadMethod]
        private static void Register()
        {
            if (Application.isBatchMode && !Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "-quit"))
                EditorApplication.quitting += StopChild;
        }

        private static void StopChild()
        {
            try
            {
                using var editor = Process.GetCurrentProcess();
                // Both the parent PID and the exact process name must match.
                using var request = Process.Start(new ProcessStartInfo("/usr/bin/pkill",
                    $"-TERM -P {editor.Id} -x UnityPackageManager") { UseShellExecute = false });
                request?.WaitForExit(1000);
            }
            catch (Win32Exception error)
            {
                UnityEngine.Debug.LogWarning($"Unable to request Package Manager shutdown: {error.Message}");
            }
        }
    }
}
#endif

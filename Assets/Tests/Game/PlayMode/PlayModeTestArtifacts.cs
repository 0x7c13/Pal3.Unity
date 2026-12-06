// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;

    internal static class PlayModeTestArtifacts
    {
        internal static string CreateTempDirectory(string prefix)
        {
            string root = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetTempPath();
            }

            string directory = Path.GetFullPath(Path.Combine(root, prefix + "-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(directory);
            return directory;
        }

        internal static bool TryGetOptionalRoot(out string root)
        {
            string configured = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrWhiteSpace(configured))
            {
                root = null;
                return false;
            }

            root = Path.GetFullPath(configured);
            Directory.CreateDirectory(root);
            return true;
        }

        internal static bool TryGetOptionalDirectory(out string directory, params string[] segments)
        {
            if (!TryGetOptionalRoot(out string root))
            {
                directory = null;
                return false;
            }

            string path = root;
            for (int i = 0; i < segments.Length; i++)
            {
                path = Path.Combine(path, segments[i]);
            }

            Directory.CreateDirectory(path);
            directory = path;
            return true;
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;

    internal static class EditorTestArtifacts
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
    }
}

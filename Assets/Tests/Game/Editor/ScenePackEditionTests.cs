// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene.Details;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEngine;

    public sealed class ScenePackEditionTests
    {
        [Test]
        public void PlayerReportRequiresExactEditionAndRenderingResources()
        {
            var bundle = ScenePackBundle.FromResources();
            var files = Directory.GetFiles("Assets/Resources/Pal3Packs")
                .Where(path => Path.GetExtension(path) is ".bytes" or ".json")
                .Concat(Directory.GetFiles("Assets/Resources/SceneDetails", "*.shader"))
                .Append("Assets/Resources/SceneDetails/Sprigs.png").ToArray();
            ScenePackEdition.ValidatePackedAssets(files.Select(path => path.Replace('/', '\\')), bundle);
            foreach (string missing in files)
            {
                Assert.Throws<BuildFailedException>(() =>
                    ScenePackEdition.ValidatePackedAssets(files.Where(path => path != missing), bundle), missing);
            }
            Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidatePackedAssets(
                files.Append("Assets/Resources/Pal3Packs/stale.bytes"), bundle));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BuildValidatesDeferredScenePages(bool corrupt)
        {
            byte[] page = { 1, 2, 3 };
            var manifest = new
            {
                formatVersion = 1,
                id = "deferred",
                version = "1.0.0",
                games = new[] { Constants.GameConstants.AppName },
                entries = new[] { new { target = "scene:/current/trees", mode = "disable" } },
                load = new
                {
                    scene = new[] { "page" }
                },
                sha256 = new
                {
                    page = ScenePack.Digest(page)
                }
            };
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                {
                    writer.Write(JsonConvert.SerializeObject(manifest));
                }
                if (corrupt)
                {
                    page[0]++;
                }
                using var output = zip.CreateEntry("page").Open();
                output.Write(page, 0, page.Length);
            }
            var bytes = buffer.ToArray();
            Assert.IsTrue(ScenePack.Parse(bytes, preview: false).HasSceneFiles);
            if (corrupt)
            {
                Assert.Throws<InvalidDataException>(() => ScenePack.ReadForBuild(bytes));
            }
            else
            {
                Assert.IsTrue(ScenePack.ReadForBuild(bytes).HasSceneFiles);
            }
        }

        [Test]
        public void CorruptSourceFailsEvenWithCachedResources()
        {
            var bundle = ScenePackBundle.FromResources();
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string first = bundle.Ids.First();
                File.WriteAllBytes(Path.Combine(root, first + ScenePackTarget.Suffix), new byte[] { 1 });
                Assert.Throws<InvalidDataException>(() => ScenePackEdition.ValidateLibrary(root, bundle));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void CurrentEditionLoadsEveryBuiltInWithDefaultSettings()
        {
            new ScenePackEdition().OnPreprocessBuild(null);
            var bundle = ScenePackBundle.FromResources();
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            try
            {
                var store = new ScenePackStore(root, bundle: bundle);
                Assert.IsTrue(store.HasCapabilities);
                Assert.IsNotEmpty(bundle.Ids);
                CollectionAssert.AreEquivalent(bundle.Ids, store.Active().Select(pack => pack.Target.Id));
                Assert.IsTrue(store.Installed().All(row => store.IsBuiltIn(row.Target) && row.Enabled));
                var shaders = Resources.LoadAll<Shader>("SceneDetails");
                Assert.IsNotEmpty(shaders);
                foreach (var shader in shaders)
                {
                    Assert.IsFalse(ShaderUtil.ShaderHasError(shader), shader.name);
                }
                Assert.IsNotNull(Resources.Load<Texture2D>("SceneDetails/Sprigs"));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }
    }
}

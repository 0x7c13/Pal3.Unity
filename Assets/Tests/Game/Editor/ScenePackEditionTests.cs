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
        public void SnowRefreshInvalidatesCachedMapsAndContacts()
        {
            var maps = SnowCatalog.Maps;
            var contacts = SnowCatalog.Contacts;
            ScenePackEdition.RefreshSnow();
            Assert.That(SnowCatalog.Maps, Is.Not.SameAs(maps));
            Assert.That(SnowCatalog.Contacts, Is.Not.SameAs(contacts));
        }

        [Test]
        public void SnowContactsMustIncludeThisGamesPlayerClips()
        {
            var contacts = SnowCatalog.LoadContacts();
            ScenePackEdition.ValidateSnowContacts(contacts);
            Assert.That(contacts["101"].Remove("c03"), Is.True);
            var missing = Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidateSnowContacts(contacts));
            StringAssert.Contains("101/c03", missing.Message);
#if PAL3
            const string other = "PAL3A";
#elif PAL3A
            const string other = "PAL3";
#endif
            var json = File.ReadAllText($"Assets/SnowData/{other}/Contacts.json");
            var wrongGame = SnowGait.Decode(Newtonsoft.Json.Linq.JObject.Parse(json));
            Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidateSnowContacts(wrongGame));
        }

        [Test]
        public void SnowIndexMustMatchEveryWeatherScene()
        {
            var scenes = SnowCatalog.Scenes.ToArray();
            Assert.That(scenes, Is.Not.Empty);
            ScenePackEdition.ValidateSnowScenes(scenes);
            Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidateSnowScenes(scenes.Skip(1)));
            Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidateSnowScenes(scenes.Append("test/extra")));
            Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidateSnowScenes(scenes.Skip(1).Append("test/renamed")));
        }

        [Test]
        public void SnowPageRequiresWalkableCoverageInTheMaskChannel()
        {
            Assert.That(SnowCatalog.HasFootprintCoverage(new byte[8]), Is.False);
            Assert.That(SnowCatalog.HasFootprintCoverage(new byte[] { 0, 255, 47, 255 }), Is.False);
            Assert.That(SnowCatalog.HasFootprintCoverage(new byte[] { 0, 0, 48, 1 }), Is.True);
        }

        [Test]
        public void PlayerReportRequiresExactEditionAndRenderingResources()
        {
            ScenePackEdition.ValidateSnowResources();
            var bundle = ScenePackBundle.FromResources();
            var files = Directory.GetFiles("Assets/Resources/Pal3Packs")
                .Where(path => Path.GetExtension(path) is ".bytes" or ".json")
                .Concat(Directory.GetFiles("Assets/Resources/SceneDetails", "*.shader"))
                .Append("Assets/Resources/SceneDetails/Sprigs.png")
                .Append("Assets/Resources/Shaders/Pal3SnowParticles.shader")
                .Append("Assets/Resources/Snow/Powder.bytes")
                .Concat(Directory.GetFiles(ScenePackEdition.SnowResources + SnowCatalog.Root)
                    .Where(path => Path.GetExtension(path) is ".bytes" or ".json")).ToArray();
            foreach (string stale in new[]
            {
                ScenePackEdition.SnowResources + "Snow/other/Maps.json",
                "Assets/Resources/Snow/other/Contacts.json",
                @"Assets\Legacy\Resources\snow\other\Maps.json",
                "Assets/SnowData/other/Maps.json"
            })
            {
                Assert.Throws<BuildFailedException>(() => ScenePackEdition.ValidatePackedAssets(files.Append(stale), bundle), stale);
            }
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
                var detail = Resources.Load<Shader>("SceneDetails/SceneSurfaceDetail");
                Assert.That(detail, Is.Not.Null);
                Assert.That(detail.name, Is.EqualTo("Hidden/Pal3/SceneSurfaceDetail"));
                Assert.That(detail.FindPropertyIndex("_ArtAtlas"), Is.GreaterThanOrEqualTo(0));
                Assert.That(detail.FindPropertyIndex("_SnowField"), Is.GreaterThanOrEqualTo(0));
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

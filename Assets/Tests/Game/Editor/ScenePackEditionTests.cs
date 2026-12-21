// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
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

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Linq;
    using BattleEditor;
    using NUnit.Framework;
    using TMPro;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed class BundledFontTests
    {
        [Test]
        public void DefaultAtlasAlreadyContainsTheGameCharset()
        {
            TMP_FontAsset atlas = Resources.Load<TMP_FontAsset>("Fonts/LXGWWenKai-Regular SDF");
            Assert.That(atlas, Is.Not.Null);
            Assert.That(TMP_Settings.defaultFontAsset, Is.SameAs(atlas));
            Assert.That(BattleGui.GameFont, Is.Not.Null);
            Assert.That(atlas.sourceFontFile, Is.SameAs(BattleGui.GameFont));
            Assert.That(atlas.atlasTexture.width, Is.EqualTo(atlas.atlasWidth));
            Assert.That(atlas.material.GetFloat("_TextureWidth"), Is.EqualTo(atlas.atlasWidth));

            // Inspect the serialized table without requesting dynamic glyphs or fallback fonts.
            var available = atlas.characterTable.Select(character => character.unicode).ToHashSet();
            string characters = Resources.Load<TextAsset>("Fonts/charset").text;
            char[] missing = characters.Where(c => c != '\r' && c != '\n' && !available.Contains(c)).ToArray();
            Assert.That(missing, Is.Empty, new string(missing));
        }

        [TestCase("IngameDebugConsole")]
        [TestCase("SimpleFileBrowser")]
        public void PluginTextUsesTheBundledFont(string plugin)
        {
            string[] paths = { "Assets/Plugins/" + plugin };
            Text[] labels = AssetDatabase.FindAssets("t:Prefab", paths)
                .Select(id => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id)))
                .SelectMany(prefab => prefab.GetComponentsInChildren<Text>(true))
                .ToArray();
            Assert.That(labels, Is.Not.Empty);
            foreach (Text label in labels)
                Assert.That(label.font, Is.SameAs(BattleGui.GameFont), label.name);
        }

        [TestCase("LightSkin")]
        [TestCase("DarkSkin")]
        public void FileBrowserSkinKeepsTheBundledFont(string skin)
        {
            string path = $"Assets/Plugins/SimpleFileBrowser/Skins/{skin}.asset";
            using var serialized = new SerializedObject(AssetDatabase.LoadMainAssetAtPath(path));
            Assert.That(serialized.FindProperty("m_font").objectReferenceValue, Is.SameAs(BattleGui.GameFont));
        }
    }
}

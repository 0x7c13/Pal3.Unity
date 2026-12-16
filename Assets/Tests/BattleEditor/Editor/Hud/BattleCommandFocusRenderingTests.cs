// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using ResourceBrowser;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleCommandFocusRenderingTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator NavigationFocusDoesNotRevealBackdropThroughNativeCommandGlyphs()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Original game data is required for native command glyph verification.");
            using var data = new BattleData(root, 936);
            using var resources = new ResourceModelPreview(data.Resources, false);
            var view = new BattleHudView();
            var textures = (Dictionary<string, Texture2D>)typeof(BattleHudView).GetField("_spriteTextures", Private).GetValue(view);
            foreach (string name in new[] { "attack", "magic" })
                foreach (int frame in new[] { 0, 1, 3 })
                    textures.Add("control/" + name + frame,
                        resources.GetTexture("basedata.cpk\\ui\\combat\\control\\" + name + frame + ".tga"));
            typeof(BattleHudView).GetField("_navigationInput", Private).SetValue(view, true);
            MethodInfo button = typeof(BattleHudView).GetMethod("SpriteButton", Private);
            Vector2 size = new(200, 150);
            float paintedSine = 1f;
            using var gui = new OffscreenGui(() =>
            {
                if (Event.current.type == EventType.Repaint)
                    paintedSine = Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f);
                for (int row = 0; row < 2; row++)
                {
                    string id = row == 0 ? "attack" : "magic";
                    typeof(BattleHudView).GetField("_renderFocusedId", Private).SetValue(view, id);
                    typeof(BattleHudView).GetField("_renderFocus", Private).SetValue(view, new[] { new BattleHudFocus(id, id) });
                    for (int col = 0; col < 2; col++)
                    {
                        var rect = new Rect(20 + col * 90, 20 + row * 60, 46, 46);
                        EditorGUI.DrawRect(rect, col == 0 ? Color.red : Color.blue);
                        button.Invoke(view, new object[] { "control/" + id, rect, null, false, true, -1 });
                    }
                }
            });
            // Exercise the pulse trough, where the previous implementation
            // revealed at least 60% of the background under the native glyph.
            double deadline = BattleGui.TimeSeconds + 3d;
            do
            {
                while (Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f) > -.95f && BattleGui.TimeSeconds < deadline)
                    yield return null;
                gui.Paint(size);
                if (paintedSine <= -.8f)
                    break;
                yield return null;
            }
            while (BattleGui.TimeSeconds < deadline);
            Assert.That(paintedSine, Is.LessThanOrEqualTo(-.8f), "Capture the actual low-opacity pulse phase within the bounded retry window.");
            var pixels = new Texture2D(gui.RenderTarget.width, gui.RenderTarget.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = gui.RenderTarget;
                pixels.ReadPixels(new Rect(0, 0, pixels.width, pixels.height), 0, 0);
                pixels.Apply();
                for (int row = 0; row < 2; row++)
                    for (int y = 16; y < 30; y++)
                        for (int x = 16; x < 30; x++)
                        {
                            Color a = Sample(pixels, size, 20 + x, 20 + row * 60 + y);
                            Color b = Sample(pixels, size, 110 + x, 20 + row * 60 + y);
                            Assert.That(Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b), Is.LessThan(.04f),
                                $"Native command glyph changed with the backdrop at row {row}, pixel {x}/{y}.");
                        }
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels);
            }
            LogAssert.NoUnexpectedReceived();
        }

        private static Color Sample(Texture2D image, Vector2 size, float x, float y) =>
            image.GetPixel(Mathf.FloorToInt(x * image.width / size.x), Mathf.FloorToInt((size.y - y) * image.height / size.y));
    }
}

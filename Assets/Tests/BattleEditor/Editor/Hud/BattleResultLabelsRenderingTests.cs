// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using UnityEngine;
    using UnityEngine.TestTools;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleResultLabelsRenderingTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void ResultVitalLabelsRemainAboveNativeTracksWithEmptyAndFullBars()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Original data is required to verify result label ink.");
            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
            };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemyId = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            BattleActorSnapshot actor = editor.Battle.Actors.First(a => a.Side == BattleSide.Ally);
            MethodInfo draw = typeof(BattlePreview).GetMethod("DrawResultVitals", Private);
            Texture2D label = editor.Preview.View.GetTexture("basedata.cpk\\ui\\combat\\result\\face\\HP-GP-MP.tga");
            Texture2D slot = editor.Preview.View.GetTexture("basedata.cpk\\ui\\combat\\result\\face\\SLOT.tga");
            Color32[] labelInk = label.GetPixels32();
            Color32[] slotInk = slot.GetPixels32();
            var points = new List<Vector2>();
            // The oracle is actual opaque label ink that also intersects an
            // opaque native track texel, not just overlapping rectangles.
            foreach (Vector2 track in new[] { new Vector2(83, 46), new Vector2(86, 71), new Vector2(84, 97) })
                for (int y = 0; y < 12; y++)
                    for (int x = 0; x < 18; x++)
                    {
                        int lx = (int)track.x + x - 66;
                        // GetPixels32 rows are bottom-up within the lower-UV crop.
                        int ly = 66 - ((int)track.y + y - 42);
                        int sy = 11 - y;
                        if (OpaqueInterior(labelInk, label.width, label.height, lx, ly) && slotInk[sy * slot.width + x].a > 250)
                            points.Add(track + new Vector2(x + .5f, y + .5f));
                    }
            Assert.That(points.Count, Is.GreaterThan(5), "Native labels must exercise actual track/ink overlap.");
            foreach (float scale in new[] { 1f, 1.5f })
                foreach (bool full in new[] { false, true })
                {
                    foreach (string vital in new[] { "Hp", "Sp", "Mp" })
                    {
                        typeof(BattleActorSnapshot).GetProperty("Max" + vital).SetValue(actor, 999);
                        typeof(BattleActorSnapshot).GetProperty(vital).SetValue(actor, full ? 999 : 0);
                    }
                    Vector2 size = new(400 * scale, 150 * scale);
                    using var gui = new OffscreenGui(() =>
                    {
                        draw.Invoke(editor.Preview, new object[] { actor, scale });
                        using (new GUI.GroupScope(new Rect(200 * scale, 0, 200 * scale, 150 * scale)))
                            GUI.DrawTextureWithTexCoords(new Rect(66 * scale, 42 * scale, 64 * scale, 67 * scale), label,
                                BattleHudCanvas.SpriteUv(label, new Vector2(64, 67)), true);
                    });
                    gui.Paint(size);
                    var pixels = new Texture2D(gui.RenderTarget.width, gui.RenderTarget.height, TextureFormat.RGBA32, false);
                    RenderTexture previous = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = gui.RenderTarget;
                        pixels.ReadPixels(new Rect(0, 0, pixels.width, pixels.height), 0, 0);
                        pixels.Apply();
                        int matched = points.Count(p => Difference(Sample(pixels, size, p * scale),
                            Sample(pixels, size, (p + Vector2.right * 200) * scale)) < .08f);
                        Assert.That(matched / (float)points.Count, Is.GreaterThan(.9f),
                            $"Result track covered label ink (full={full}, scale={scale}).");
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        UnityEngine.Object.DestroyImmediate(pixels);
                    }
                }
            LogAssert.NoUnexpectedReceived();
        }

        private static bool OpaqueInterior(Color32[] ink, int width, int height, int x, int y)
        {
            if (x <= 0 || x >= width - 1 || y <= 0 || y >= height - 1)
                return false;
            // Bilinear sampling at fractional display scales blends neighboring
            // texels. Edge ink legitimately shows the track beneath it; only
            // fully opaque interiors must match a label-only reference.
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (ink[(y + dy) * width + x + dx].a != 255)
                        return false;
            return true;
        }

        private static Color Sample(Texture2D image, Vector2 size, Vector2 p) =>
            image.GetPixel(Mathf.FloorToInt(p.x * image.width / size.x), image.height - 1 - Mathf.FloorToInt(p.y * image.height / size.y));

        private static float Difference(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
    }
}

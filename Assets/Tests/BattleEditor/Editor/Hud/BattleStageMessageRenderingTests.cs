// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using Battle;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleStageMessageRenderingTests
    {
        private sealed class Canvas : IDisposable
        {
            public static readonly Vector2 Size = new(1680, 1000);
            private readonly OffscreenGui _gui;

            public readonly BattleEditorSession Editor;
            public Rect Area;
            public int Repaints;
            public bool Restored;

            public Canvas(BattleEditorSession editor)
            {
                Editor = editor;
                _gui = new OffscreenGui(Draw);
            }

            public RenderTexture RenderTarget => _gui.RenderTarget;

            public void Paint()
            {
                int before = Repaints;
                _gui.Paint(Size);
                Assert.That(Repaints, Is.GreaterThan(before));
            }

            public void Dispose() => _gui.Dispose();

            private void Draw()
            {
                if (Editor?.Battle == null)
                    return;
                EditorGUI.DrawRect(Area, Color.black);
                Color color = GUI.color;
                Matrix4x4 matrix = GUI.matrix;
                Editor.Preview.DrawBattleMessages(Editor.Battle, Area, new Vector4(13, 9, 17, 11));
                Restored = color == GUI.color && matrix == GUI.matrix;
                if (Event.current.type == EventType.Repaint)
                    Repaints++;
            }
        }

        [Test]
        public void OriginalTitleBackgroundAndVectorTextReachTheViewportBuffers()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                MotionBlur = false
            };
            scenario.Participants.Add(editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;
            editor.StepBattle();
            Assert.That(editor.Preview.BattleMessageText(editor.Battle.StageMessages.Single()), Is.EqualTo("我方偷袭成功"));
            using var canvas = new Canvas(editor);
            foreach (Vector2 size in new[]
            {
                new Vector2(1050, 450), new Vector2(800, 600), new Vector2(1200, 600), new Vector2(800, 800),
                new Vector2(1600, 570), new Vector2(1600, 900)
            })
            {
                canvas.Area = new Rect(new Vector2(30, 60), size);
                canvas.Paint();
                Assert.That(canvas.Restored, Is.True);
                AssertMessagePixels(canvas);
            }
            LogAssert.NoUnexpectedReceived();
        }

        private static void AssertMessagePixels(Canvas canvas)
        {
            RenderTexture buffer = canvas.RenderTarget;
            Assert.That(buffer, Is.Not.Null);
            Vector2 density = new(buffer.width / Canvas.Size.x, buffer.height / Canvas.Size.y);
            var context = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            float nativeX = BattleData.Variant == "PAL3A" ? ((int)context.CanvasSize.x - 161) / 2 : 300 + (context.CanvasSize.x - 800) / 2;
            Vector2 location = context.ToViewport(new Vector2(nativeX + 14, 46));
            Rect text = new(Vector2.Scale(location, density), Vector2.Scale(new Vector2(133, 25) * context.Scale, density));
            Vector2 panelLocation = context.ToViewport(new Vector2(nativeX, 30));
            Rect panel = new(Vector2.Scale(panelLocation, density), Vector2.Scale(new Vector2(161, 57) * context.Scale, density));
            var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                image.Apply();
                Color32[] pixels = image.GetPixels32();
                int ink = 0, background = 0;
                for (int y = Math.Max(0, (int)panel.yMin); y < Math.Min(buffer.height, (int)panel.yMax); y++)
                    for (int x = Math.Max(0, (int)panel.xMin); x < Math.Min(buffer.width, (int)panel.xMax); x++)
                    {
                        Color32 pixel = pixels[(buffer.height - 1 - y) * buffer.width + x];
                        int brightest = Math.Max(pixel.r, Math.Max(pixel.g, pixel.b));
                        int darkest = Math.Min(pixel.r, Math.Min(pixel.g, pixel.b));
                        if (text.Contains(new Vector2(x, y)) && darkest > 145 && brightest - darkest < 32)
                            ink++;
                        if (!text.Contains(new Vector2(x, y)) && brightest > 35)
                            background++;
                    }
                Assert.That(ink, Is.GreaterThan(40), "The antialiased title must reach the expected text rectangle.");
                Assert.That(background, Is.GreaterThan(30), "The original padded title background must also be rendered.");
                string output = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
                if (!string.IsNullOrEmpty(output))
                    File.WriteAllBytes(Path.Combine(output, BattleData.Variant + "-stage-title-" + canvas.Area.width + "x" + canvas.Area.height + ".png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        [Test]
        public void StealResultPanelRendersOnOriginalGetItemBackgroundWithoutClippingOrResidue()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");

            using var editor = new BattleEditorSession();
            editor.Load(root, 936);

            var candidates = editor.Data.Database.CombatActorInfos
                .Where(pair => BattleAnimationCatalog.IsBasicEnemy(editor.Data, pair.Key) &&
                    (pair.Value.StealableMoneyAmount > 0 ||
                        pair.Value.StealableItemCount > 0 &&
                        editor.Data.Database.GameItemInfos.ContainsKey(checked((int)pair.Value.StealableItemId))))
                .OrderByDescending(pair => pair.Value.StealableItemCount > 0 &&
                    editor.Data.Database.GameItemInfos.TryGetValue(checked((int)pair.Value.StealableItemId), out var item)
                        ? item.Name.Length : 0)
                .ThenBy(pair => pair.Key)
                .ToArray();
            Assert.That(candidates, Is.Not.Empty, "Expected a real basic enemy with stealable loot in " + BattleData.Variant + ".");

            int enemyId = candidates[0].Key;
            CombatActorInfo enemyInfo = candidates[0].Value;
            string expectedItemName = enemyInfo.StealableItemCount > 0 &&
                editor.Data.Database.GameItemInfos.TryGetValue(checked((int)enemyInfo.StealableItemId), out var expectedItem)
                ? expectedItem.Name : null;

            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                MotionBlur = false,
                Seed = 7
            };
            BattleParticipant ally = editor.Data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water);
            ally.InstanceId = "A";
            ally.Attributes[6] = 999;
            if (ally.Skills.All(skill => skill.Id != 4101))
                ally.Skills.Add(new BattleSkill { Id = 4101, Level = 4, Mastered = true });
            scenario.Participants.Add(ally);

            BattleParticipant enemy = editor.Data.CreateParticipant(enemyId, BattleSide.Enemy, BattleSlot.Water);
            enemy.InstanceId = "E";
            scenario.Participants.Add(enemy);

            editor.StartBattle(scenario, autoAllies: false, autoEnemies: false);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;

            for (int tick = 0; tick < 600 && editor.Battle.WaitingActor != "A"; tick++)
                editor.StepBattle();
            Assert.That(editor.Battle.WaitingActor, Is.EqualTo("A"));

            Assert.That(editor.Battle.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4101)), Is.True);
            for (int tick = 0; tick < 1000 && !editor.Battle.StageMessages.Any(message => message.Kind == BattleStageMessageKind.ResultGetItem); tick++)
                editor.StepBattle();

            BattleStageMessageSnapshot resultMessage = editor.Battle.StageMessages.Single(message => message.Kind == BattleStageMessageKind.ResultGetItem);
            Assert.That(resultMessage.Text, Does.Contain("得到"));
            if (enemyInfo.StealableMoneyAmount > 0)
                Assert.That(resultMessage.Text, Does.Contain("文钱"));
            if (expectedItemName != null)
                Assert.That(resultMessage.Text, Does.Contain(expectedItemName));
            Assert.That(editor.Preview.ActiveResultMessage?.Text, Is.EqualTo(resultMessage.Text));

            using var canvas = new Canvas(editor);
            foreach (Vector2 size in new[] { new Vector2(800, 600), new Vector2(1200, 600), new Vector2(1600, 900) })
            {
                canvas.Area = new Rect(new Vector2(30, 60), size);
                canvas.Paint();
                Assert.That(canvas.Restored, Is.True);
                AssertResultPanelPixels(canvas, expectVisible: true);
            }

            // Verify long dual-result strings fit inside the panel inner bounds without clipping.
            var style = new GUIStyle
            {
                font = BattleGui.GameFont,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                clipping = TextClipping.Clip
            };
            string longDualText = "得到 999999 文钱（已达上限）\n得到 非常长名字的珍稀装备物品测试 99（已达上限）";
            var innerSize = new Vector2(311f, 67f);
            int fittedSize = BattlePreview.FitMessageFontSize(style, longDualText, innerSize, 16);
            style.fontSize = fittedSize;
            Vector2 measured = style.CalcSize(new GUIContent(longDualText));
            Assert.That(measured.x, Is.LessThanOrEqualTo(innerSize.x + 1f));
            Assert.That(measured.y, Is.LessThanOrEqualTo(innerSize.y + 1f));

            // Advance strictly past the 3.0s window and confirm zero residual pixels remain.
            for (int tick = 0; tick < 155; tick++)
                editor.StepBattle();
            Assert.That(editor.Battle.StageMessages.Any(message => message.Kind == BattleStageMessageKind.ResultGetItem), Is.False);
            canvas.Area = new Rect(new Vector2(30, 60), new Vector2(1200, 600));
            canvas.Paint();
            Assert.That(canvas.Restored, Is.True);
            AssertResultPanelPixels(canvas, expectVisible: false);
            LogAssert.NoUnexpectedReceived();
        }

        private static void AssertResultPanelPixels(Canvas canvas, bool expectVisible)
        {
            RenderTexture buffer = canvas.RenderTarget;
            Assert.That(buffer, Is.Not.Null);
            Vector2 density = new(buffer.width / Canvas.Size.x, buffer.height / Canvas.Size.y);
            var context = new BattleHudViewport(canvas.Area, new Vector4(13, 9, 17, 11));
            Rect nativePanel = BattlePreview.BattleResultMessageBounds(context.CanvasSize);
            Rect panel = new(
                Vector2.Scale(context.ToViewport(nativePanel.position), density),
                Vector2.Scale(nativePanel.size * context.Scale, density));
            Rect text = new(
                Vector2.Scale(context.ToViewport(new Vector2(nativePanel.x + 24f, nativePanel.y + 12f)), density),
                Vector2.Scale(new Vector2(nativePanel.width - 48f, nativePanel.height - 24f) * context.Scale, density));

            var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                image.Apply();
                Color32[] pixels = image.GetPixels32();
                int ink = 0, background = 0;
                for (int y = Math.Max(0, (int)panel.yMin); y < Math.Min(buffer.height, (int)panel.yMax); y++)
                    for (int x = Math.Max(0, (int)panel.xMin); x < Math.Min(buffer.width, (int)panel.xMax); x++)
                    {
                        Color32 pixel = pixels[(buffer.height - 1 - y) * buffer.width + x];
                        int brightest = Math.Max(pixel.r, Math.Max(pixel.g, pixel.b));
                        int darkest = Math.Min(pixel.r, Math.Min(pixel.g, pixel.b));
                        if (text.Contains(new Vector2(x, y)) && darkest > 145 && brightest - darkest < 32)
                            ink++;
                        if (!text.Contains(new Vector2(x, y)) && brightest > 35)
                            background++;
                    }

                if (expectVisible)
                {
                    Assert.That(ink, Is.GreaterThan(40), "The steal result text must render inside m_pResultGetItem.");
                    Assert.That(background, Is.GreaterThan(30), "The original panel/getitem.tga frame must render.");
                    string output = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
                    if (!string.IsNullOrEmpty(output))
                    {
                        Directory.CreateDirectory(output);
                        File.WriteAllBytes(Path.Combine(output,
                            BattleData.Variant + "-F02-steal-result-" + canvas.Area.width + "x" + canvas.Area.height + ".png"),
                            CaptureResultViewport(buffer, canvas.Area, density));
                    }
                }
                else
                {
                    Assert.That(ink, Is.Zero, "Expired steal result text must not linger.");
                    Assert.That(background, Is.Zero, "Expired panel/getitem.tga background must not linger.");
                }
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static byte[] CaptureResultViewport(RenderTexture buffer, Rect area, Vector2 density)
        {
            int width = Mathf.RoundToInt(area.width * density.x);
            int height = Mathf.RoundToInt(area.height * density.y);
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                image.ReadPixels(new Rect(
                    Mathf.RoundToInt(area.x * density.x),
                    buffer.height - Mathf.RoundToInt(area.yMax * density.y), width, height), 0, 0);
                image.Apply();
                return image.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}

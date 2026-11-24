// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGameEditor.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Game.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.SceneManagement;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed class MiniGameEditorTests
    {
        private static string DataRoot
        {
            get
            {
#if PAL3A
                string variant = "PAL3A";
#elif PAL3
                string variant = "PAL3";
#endif
                string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    Assert.Ignore("Set " + variant + "_TEST_DATA_ROOT to run native-resource tests.");
                return root;
            }
        }

        private static MiniGameEditorSession Open(MiniGameKind kind, MiniGameOptions options = null) =>
            new(DataRoot, 936, kind, options ?? new MiniGameOptions { UseFixedSeed = true });

#if PAL3
        [TestCase(MiniGameKind.Appraisal)]
        [TestCase(MiniGameKind.Fly)]
        [TestCase(MiniGameKind.Encamp)]
        [TestCase(MiniGameKind.Ski)]
        [TestCase(MiniGameKind.Sailing)]
#elif PAL3A
        [TestCase(MiniGameKind.GhostHunt)]
#endif
        [Category("LocalGameData")]
        public void EachGameOpensTicksRendersAndClosesOutsidePlayWithoutChangingMainScene(MiniGameKind kind)
        {
            Assert.That(Application.isPlaying, Is.False);
            Scene active = SceneManager.GetActiveScene();
            bool dirty = active.isDirty;
            int sceneCount = SceneManager.sceneCount;
            EventSystem events = EventSystem.current;
            GameObject selected = events?.currentSelectedGameObject;
            UnityEngine.Random.State random = UnityEngine.Random.state;
            int previews = EditorSceneManager.previewSceneCount;
            using (var session = Open(kind))
            {
                Assert.That(session.Screen.IsReady, Is.True);
                for (int step = 0; step < 10; step++)
                    session.Advance(1f / 60, default);
                session.Render();
                Capture(session, kind.ToString());
                Assert.That(session.Texture.IsCreated(), Is.True);
                Assert.That(session.State.GetTotalMoney(), Is.EqualTo(500000));
                Assert.That(EventSystem.current, Is.SameAs(events));
                Assert.That(events?.currentSelectedGameObject, Is.SameAs(selected));
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(active));
                Assert.That(SceneManager.sceneCount, Is.EqualTo(sceneCount));
                Assert.That(active.isDirty, Is.EqualTo(dirty));
                Assert.That(UnityEngine.Random.state, Is.EqualTo(random));
                Assert.That(Object.FindAnyObjectByType<Game.Pal3>(), Is.Null);
            }
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previews));
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(active));
        }

#if PAL3
        [Test, Category("LocalGameData")]
        public void EncampPointerButtonsSettleOnlyTheSandboxAndRestartReproducesRandomness()
        {
            var options = new MiniGameOptions { UseFixedSeed = true, Seed = 1977 };
            int[][] outcomes = new int[2][];
            for (int run = 0; run < 2; run++)
            {
                using var session = Open(MiniGameKind.Encamp, options);
                for (int step = 0; step < 20; step++)
                    session.Advance(.05f, default);
                // The visible confirm control is a real GraphicRaycaster + Button route.
                session.Render();
                session.Pointer(new Vector2(400, 75), true, false);
                session.Pointer(new Vector2(400, 75), false, true);
                for (int step = 0; step < 30; step++)
                    session.Advance(.05f, default);
                Assert.That(session.Screen.Status.text, Does.Contain("全队恢复"));
                outcomes[run] = session.State.Members.SelectMany(session.State.GetCurrentAttributes).ToArray();
                Assert.That(outcomes[run].Any(value => value > 50), Is.True);
            }
            Assert.That(outcomes[1], Is.EqualTo(outcomes[0]));
        }

        [Test, Category("LocalGameData")]
        public void SailingReloadOwnsExactlyOneVisibleBoardAndExplicitStepMovesTheBoat()
        {
            using var session = Open(MiniGameKind.Sailing);
            var round = (SailingPreviewSession)session.Screen.Tick.Target;
            float before = round.State.Z;
            session.Advance(.1f, default);
            Assert.That(round.State.Z, Is.GreaterThan(before));
            MethodInfo load = typeof(SailingPreviewSession).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (int section in new[] { 1, 2, 3, 4, 0, 0 })
            {
                load.Invoke(round, new object[] { section });
                var views = session.Screen.Board.GetComponentsInChildren<RawImage>().Where(image => image.name == "Game view").ToArray();
                Assert.That(views.Length, Is.EqualTo(1));
                Assert.That(views[0].gameObject.layer, Is.EqualTo(30));
                session.Advance(1f / 60, default);
                Assert.That(views[0].texture, Is.Not.Null);
            }
            session.Render();
        }
#elif PAL3A
        [Test, Category("LocalGameData")]
        public void GhostTransientUiAndRoundRestartWorkOutsidePlay()
        {
            using var session = Open(MiniGameKind.GhostHunt);
            var round = (GhostHuntRound)session.Screen.Tick.Target;
            MethodInfo spawn = typeof(GhostHuntRound).GetMethod("SpawnBait", BindingFlags.NonPublic | BindingFlags.Instance);
            spawn.Invoke(round, new object[] { 1, Vector3.zero });
            var bait = (IList)typeof(GhostHuntRound).GetField("_bait", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(round);
            Assert.That(bait.Count, Is.EqualTo(1));
            var label = (TMPro.TextMeshProUGUI)bait[0].GetType().GetField("Label", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).GetValue(bait[0]);
            Assert.That(label.gameObject.layer, Is.EqualTo(30));
            typeof(GhostHuntRound).GetMethod("Begin", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(round, new object[] { 1 });
            Assert.That(label == null, Is.True);
            Assert.That(bait.Count, Is.Zero);
            session.Render();
        }
#endif

        [Test, Category("LocalGameData")]
        public void FailedInitializationReleasesTheRoundAndAllowsTheHostToOpenAgain()
        {
#if PAL3
            using var session = Open(MiniGameKind.Encamp);
#elif PAL3A
            using var session = Open(MiniGameKind.GhostHunt);
#endif
            session.Screen.Close();
            int disposed = 0, closing = 0;
            Assert.Throws<InvalidOperationException>(() => session.Host.Open("Initialization failure", screen =>
            {
                screen.Own(new DisposableAction(() => disposed++));
                screen.Closing = _ => closing++;
                throw new InvalidOperationException("Native resource unavailable");
            }));
            Assert.That(disposed, Is.EqualTo(1));
            Assert.That(closing, Is.EqualTo(1));
            Assert.That(session.Host.Current, Is.Null);
            Assert.That(session.Result, Is.EqualTo("已中断"));
            MiniGameScreen next = session.Host.Open("Next round");
            next.Close();
            next.Dispose();
            Assert.That(session.Host.Current, Is.Null);
            Assert.That(disposed, Is.EqualTo(1));
        }

        private sealed class DisposableAction : IDisposable
        {
            private readonly Action _dispose;

            internal DisposableAction(Action dispose) => _dispose = dispose;

            public void Dispose() => _dispose();
        }

        private static void Capture(MiniGameEditorSession session, string name)
        {
            string directory = Environment.GetEnvironmentVariable("PAL3_MINIGAME_CAPTURE_ROOT");
            if (string.IsNullOrEmpty(directory))
                return;
            Directory.CreateDirectory(directory);
            RenderTexture previous = RenderTexture.active;
            var texture = new Texture2D(800, 600, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = session.Texture;
                texture.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
                texture.Apply();
                Assert.That(texture.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Take(20).Count(), Is.GreaterThan(10), "preview must contain rendered content");
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), texture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void EditorKeyboardAndPadUseEdgesAndPreserveHeldAxesWithoutAccumulation()
        {
            var input = new MiniGameEditorInput();
            input.Key(KeyCode.Space, true);
            input.Key(KeyCode.Space, true);
            input.Key(KeyCode.W, true);
            Assert.That(input.Consume().Primary, Is.True);
            MiniGameInput next = input.Consume();
            Assert.That(next.Primary, Is.False);
            Assert.That(next.Direction, Is.EqualTo(Vector2.up));
            input.Reset();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            Gamepad idle = InputSystem.AddDevice<Gamepad>();
            void Receive(InputEventPtr evt, InputDevice device) => input.Pad(evt, device);
            InputSystem.onEvent += Receive;
            try
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.4f, .2f) }.WithButton(GamepadButton.South));
                InputSystem.Update();
                InputSystem.QueueStateEvent(idle, new GamepadState());
                InputSystem.Update();
                MiniGameInput first = input.Consume();
                Assert.That(first.Primary, Is.True);
                Assert.That(first.Direction.x, Is.GreaterThan(0));
                Assert.That(input.Consume().Primary, Is.False);
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.4f, .2f) }.WithButton(GamepadButton.South));
                InputSystem.Update();
                MiniGameInput second = input.Consume();
                Assert.That(second.Primary, Is.False);
                Assert.That(second.Direction, Is.EqualTo(first.Direction));
                Assert.That(second.Direction, Is.EqualTo(pad.leftStick.ReadValue()));
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.05f, .04f), rightStick = new Vector2(.02f, -.03f) });
                InputSystem.Update();
                MiniGameInput centered = input.Consume();
                Assert.That(centered.Direction, Is.EqualTo(Vector2.zero), "native stick deadzone must also apply to merged editor events");
                Assert.That(centered.Aim, Is.EqualTo(Vector2.zero));
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.4f, .2f) });
                InputSystem.Update();
                input.Consume();
                InputSystem.QueueDeltaStateEvent(pad.leftStick.x, 0f);
                InputSystem.Update();
                Assert.That(input.Consume().Direction.x, Is.Zero);
                InputSystem.QueueDeltaStateEvent(pad.leftStick.y, 0f);
                InputSystem.Update();
                Assert.That(input.Consume().Direction, Is.EqualTo(Vector2.zero));
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.right });
                InputSystem.Update();
                Assert.That(input.Consume().Direction.x, Is.GreaterThan(0));
                input.DeviceChanged(pad, InputDeviceChange.Disconnected);
                Assert.That(input.Consume().Direction, Is.EqualTo(Vector2.zero));
                InputSystem.QueueStateEvent(idle, new GamepadState());
                InputSystem.Update();
                InputSystem.QueueDeltaStateEvent(pad.leftStick.x, 0f);
                InputSystem.Update();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                InputSystem.Update();
                Assert.That(input.Consume().Primary, Is.False, "held button must release after focus/device reset");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                input.Consume();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                InputSystem.Update();
                Assert.That(input.Consume().Primary, Is.True);
                input.Reset();
                InputSystem.QueueStateEvent(idle, new GamepadState());
                InputSystem.Update();
                input.DeviceChanged(idle, InputDeviceChange.SoftReset);
                InputSystem.QueueStateEvent(idle, new GamepadState().WithButton(GamepadButton.South));
                InputSystem.Update();
                Assert.That(input.Consume().Primary, Is.False, "unowned devices also require a fresh release after reset");
            }
            finally
            {
                InputSystem.onEvent -= Receive;
                InputSystem.RemoveDevice(pad);
                InputSystem.RemoveDevice(idle);
            }
        }

        [Test]
        public void SharedRuntimeHasNoFormalServiceDependencies()
        {
            string[] forbidden = { "Pal3.Instance", "ServiceLocator", "CommandExecutorRegistry", "GameStateManager", "ScriptManager", "InventoryManager", "PlayerPrefs", "GameResourceProvider" };
            string root = Path.Combine(Application.dataPath, "Scripts/Pal3.Game/MiniGames");
            foreach (string area in new[] { "Runtime", "Data", "Presentation" })
                foreach (string file in Directory.EnumerateFiles(Path.Combine(root, area), "*.cs", SearchOption.AllDirectories))
                    foreach (string dependency in forbidden)
                        Assert.That(File.ReadAllText(file), Does.Not.Contain(dependency), file + ": " + dependency);
            Assert.That(typeof(MiniGameSandboxState).Assembly.GetReferencedAssemblies().Any(name => name.Name.StartsWith("UnityEngine")), Is.False);
        }
    }
}

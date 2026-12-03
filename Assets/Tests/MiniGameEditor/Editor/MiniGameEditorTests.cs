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
            EventSystem events = EventSystem.current;
            GameObject selected = events?.currentSelectedGameObject;
            int[][] outcomes = new int[2][];
            for (int run = 0; run < 2; run++)
            {
                using var session = Open(MiniGameKind.Encamp, options);
                var round = (EncampSession)session.Screen.Tick.Target;
                uint random = Game.Scene.SceneObjects.NativeType17Random.State;
                int[] before = session.State.Members.SelectMany(session.State.GetCurrentAttributes).ToArray();
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Instructions));
                // Real GraphicRaycaster + Button routes through each native phase.
                session.Render();
                Capture(session, "EncampInstructions" + run);
                Click(new Vector2(400, 300));
                session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Prompt));
                Click(new Vector2(400, 300));
                session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Prompt), "The early click cannot dismiss the timed prompt.");
                session.Pointer(new Vector2(400, 300), true, false);
                AssertSelectionUnchanged();
                for (int step = 0; step < 14; step++)
                    session.Advance(.05f, default);
                session.Render();
                Capture(session, "EncampPrompt" + run);
                session.Pointer(new Vector2(400, 300), false, true);
                AssertSelectionUnchanged();
                session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Prompt), "A rejected early press cannot become an accepted release after the gate opens.");
                Click(new Vector2(400, 300));
                session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Wheel));
                for (int step = 0; step < 40; step++)
                    session.Advance(.05f, default);
                session.Render();
                Capture(session, "EncampWheel" + run);
                Click(new Vector2(410, 250));
                for (int step = 0; step < 100 && round.State.Phase == EncampPhase.Wheel; step++)
                    session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Result));
                Assert.That(round.State.SettlementCount, Is.EqualTo(1));
                Assert.That(round.Display.ResultText, Does.Contain("%"));
                session.Render();
                Capture(session, "EncampResult" + run);
                outcomes[run] = session.State.Members.SelectMany(session.State.GetCurrentAttributes).ToArray();
                Assert.That(outcomes[run].Zip(before, (after, old) => after >= old).All(value => value), Is.True);
                for (int step = 0; step < 15; step++)
                    session.Advance(.05f, default);
                session.Render();
                Click(new Vector2(400, 265));
                session.Advance(.05f, default);
                Assert.That(round.State.Phase, Is.EqualTo(EncampPhase.Statistics));
                session.Render();
                Capture(session, "EncampStatistics" + run);
                for (int step = 0; step < 60 && !round.State.CanExitStatistics; step++)
                    session.Advance(.05f, default);
                Assert.That(round.State.CanExitStatistics, Is.True);
                Assert.That(round.State.SettlementCount, Is.EqualTo(1));
                Assert.That(session.State.Members.SelectMany(session.State.GetCurrentAttributes), Is.EqualTo(outcomes[run]));
                Assert.That(Game.Scene.SceneObjects.NativeType17Random.State, Is.EqualTo(random), "The sandbox must not reseed the live game's CRT stream.");
                session.Render();
                Click(new Vector2(410, 250));
                session.Advance(.05f, default);
                Assert.That(session.Running, Is.False);

                void Click(Vector2 point)
                {
                    session.Pointer(point, true, false);
                    AssertSelectionUnchanged();
                    session.Pointer(point, false, true);
                    AssertSelectionUnchanged();
                }

                void AssertSelectionUnchanged()
                {
                    Assert.That(EventSystem.current, Is.SameAs(events));
                    Assert.That(events?.currentSelectedGameObject, Is.SameAs(selected));
                }
            }
            Assert.That(outcomes[1], Is.EqualTo(outcomes[0]));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [Category("LocalGameData")]
        public void EncampOriginalCampFlagsSeatsCameraAndFireRenderAndReleaseTheirPrivateOwners(int direction)
        {
            int previews = EditorSceneManager.previewSceneCount;
            GameObject fire = null;
            Material fireMaterial = null;
            Mesh fireMesh = null;
            Texture2D fireTexture = null;
            using (var session = Open(MiniGameKind.Encamp, new MiniGameOptions { UseFixedSeed = true, EncampDirection = direction }))
            {
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                object Read(object owner, string field) => owner.GetType().GetField(field, fields).GetValue(owner);
                var round = (EncampSession)session.Screen.Tick.Target;
                var stage = (EncampStage)Read(round, "_stage");
                var models = (MiniGameModelStage)Read(stage, "_stage");
                var actors = (MiniGameModelStage.Character[])Read(stage, "_actors");
                Vector3[] seats = { new(-5.3f, 0, -10.2f), new(-.2f, 0, -8.35f), new(4.45f, 0, -9.8f), new(4.3f, 0, -13.8f), new(-4.45f, 0, -13.5f) };
                for (int actor = 0; actor < actors.Length; actor++)
                {
                    Assert.That(Vector3.Distance(actors[actor].Root.transform.localPosition, seats[actor]), Is.LessThan(.00001f));
                    Assert.That(actors[actor].Root.GetComponentsInChildren<Renderer>(true).All(renderer => renderer.enabled == session.State.Members.Contains(actor)), Is.True);
                    Assert.That(actors[actor].Action, Is.EqualTo("c09"));
                }
                var flag = (GameObject)Read(models, "_encampFlag");
                Assert.That(flag.name, Does.Contain("WZ" + (direction + 7).ToString("00")));
                Assert.That(flag.GetComponentsInChildren<MeshFilter>(true).Length, Is.GreaterThanOrEqualTo(new[] { 2, 2, 1, 3 }[direction]));
                var preview = (ResourceBrowser.ResourceModelPreview)Read(models, "_preview");
                preview.GetCamera(out Vector3 eye, out _, out float fieldOfView);
                Assert.That(Vector3.Distance(eye, new Vector3(-30.5037563f, 8.2769092f, -15.5424401f)), Is.LessThan(.0001f));
                Assert.That(fieldOfView, Is.EqualTo(38.5526028f).Within(.0001f));
                var camera = (Camera)Read(preview, "_camera");
                Assert.That(camera.nearClipPlane, Is.EqualTo(2.5f));
                Assert.That(camera.farClipPlane, Is.EqualTo(300));
                fire = (GameObject)Read(models, "_encampFireRoot");
                fireMesh = fire.GetComponent<MeshFilter>().sharedMesh;
                fireMaterial = fire.GetComponent<MeshRenderer>().sharedMaterial;
                fireTexture = (Texture2D)fireMaterial.mainTexture;
                Assert.That(Vector3.Distance(fire.transform.localPosition, new Vector3(.13f, .39f, -11.85f)), Is.LessThan(.00001f));
                Assert.That(fireTexture.width, Is.EqualTo(64));
                Assert.That(fireTexture.height, Is.EqualTo(64));
                var image = (RawImage)Read(models, "_image");
                int frame = (int)Read(models, "_encampFireIndex");
                float debt = (float)Read(models, "_encampFireTime");
                Color32[] visible = Pixels((RenderTexture)image.texture);
                Assert.That(visible.Select(color => (color.r, color.g, color.b)).Distinct().Take(20).Count(), Is.GreaterThan(10));
                fire.GetComponent<MeshRenderer>().enabled = false;
                stage.Render();
                Color32[] hidden = Pixels((RenderTexture)image.texture);
                int changed = visible.Zip(hidden, (a, b) => a.r != b.r || a.g != b.g || a.b != b.b).Count(value => value);
                Assert.That(changed, Is.GreaterThan(100), "Disabling the actual fire renderer must change real GPU pixels, independently of texture/header checks.");
                fire.GetComponent<MeshRenderer>().enabled = true;
                stage.Render();
                stage.Render();
                Assert.That(Read(models, "_encampFireIndex"), Is.EqualTo(frame));
                Assert.That(Read(models, "_encampFireTime"), Is.EqualTo(debt), "Drawing cannot advance native callbacks.");
                session.Render();
                Capture(session, "EncampDirection" + direction);
            }
            Assert.That(fire == null && fireMaterial == null && fireMesh == null && fireTexture == null, Is.True);
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previews));

            static Color32[] Pixels(RenderTexture target)
            {
                RenderTexture previous = RenderTexture.active;
                var texture = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = target;
                    texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    texture.Apply();
                    return texture.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(texture);
                }
            }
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

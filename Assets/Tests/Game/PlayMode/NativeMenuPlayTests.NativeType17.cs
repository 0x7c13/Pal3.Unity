// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Core.DataReader.Nav;
    using GameSystems.Minimap;
    using Core.Primitives;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Rendering.Renderer;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        // These component vectors use the installed real SCN/NAV/models and
        // production command/coordinator/driver. ObjectMovementLoad explicitly
        // clears unrelated entry scripts; this helper is not a story route.
        private static (GameScene Scene, StaticOrAnimatedObject Object) Native17Load(bool story = false)
        {
#if PAL3
            GameScene scene = story ? ObjectMovementLoad("m08", "3") : ObjectMovementLoad("q04", "n01");
            int id = story ? 18 : 3;
#elif PAL3A
            GameScene scene = story ? ObjectMovementLoad("q11", "q11") : ObjectMovementLoad("q09", "b");
            int id = story ? 4 : 26;
#endif
            var target = scene.GetSceneObject(id) as StaticOrAnimatedObject;
            Assert.That(target, Is.Not.Null);
            Assert.That(target.UsesNativeType17, Is.True);
            if (!target.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(target.GetCvdModelRenderer(), Is.Not.Null);
            Assert.That(target.NativeType17Playback, Is.Not.Null);
            AssertQaAudioMuted();
            return (scene, target);
        }

        private sealed class Native17ProcessScope : IDisposable
        {
            private readonly uint _state = NativeType17Random.State;
            private readonly uint _battleState = NativeBattleRandom.State;
            private readonly uint _battleCalls = NativeBattleRandom.CallCount;

            public void Dispose()
            {
                NativeType17Random.Restore(_state);
                NativeBattleRandom.Restore(_battleState, _battleCalls);
            }
        }

        private sealed class Native17PausedWorld : IDisposable
        {
            private readonly Func<bool> _pause = GameTimeProvider.Instance.PauseRequested;

            internal Native17PausedWorld() => GameTimeProvider.Instance.PauseRequested = () => true;

            public void Dispose() => GameTimeProvider.Instance.PauseRequested = _pause;
        }

        private const ushort Native17Marker = 0xF7B1;

        private sealed class Native17ScriptProbe : IDisposable,
            ICommandExecutor<ScriptVarSetValueCommand>, ICommandExecutor<PlayerInteractWithObjectCommand>
        {
            internal bool Marked;
            internal int Touches;

            internal Native17ScriptProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScriptVarSetValueCommand command)
            {
                if (command.Variable == Native17Marker && command.Value == 20)
                    Marked = true;
            }

            public void Execute(PlayerInteractWithObjectCommand command) => Touches++;

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class Native17ScriptScope : IDisposable
        {
            private const uint Id = 60003;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;

            internal Native17ScriptScope(ushort opcode, int objectId, int repetitions = 1)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                for (int index = 0; index < repetitions; index++)
                {
                    writer.Write(opcode);
                    writer.Write((ushort)0);
                    writer.Write(objectId);
                }
                writer.Write((ushort)13);
                writer.Write((ushort)1);
                writer.Write(20);
                writer.Write(Native17Marker);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled native type17 command/poll integration",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_scripts.AddScript(Id), Is.True);
            }

            internal void Poll()
            {
                // Only this explicit ScriptManager callback bypasses the test
                // pause. No automatic world callback can occur between polls.
                Func<bool> previous = _scripts.SuspendUpdates;
                try
                {
                    _scripts.SuspendUpdates = () => false;
                    _scripts.Update(0);
                }
                finally { _scripts.SuspendUpdates = previous; }
            }

            public void Dispose()
            {
                Call(_scripts, "ClearScripts");
                _file.ScriptBlocks.Remove(Id);
            }
        }

        private static int Native17CommonCount(StaticOrAnimatedObject target) =>
            target.HasPendingScriptMovement ? ((ICollection)Field(typeof(SceneObject).GetField("_scriptMovement", Members).GetValue(target), "_states")).Count : 0;

        private static void Native17Save99()
        {
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17RealAllocationConsumesOneProcessDrawPerCreateAndVisibilityDoesNotReseed()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            NativeType17Random.Seed(123u);
            var (scene, target) = Native17Load();
            uint expected = 123;
            foreach (var info in Get<Data.GameResourceProvider>().GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                         Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos)
            {
                if (scene.GetSceneObject(info.Id) is not StaticOrAnimatedObject current || string.IsNullOrEmpty(info.Name))
                    continue;
                expected = unchecked(expected * 214013u + 2531011u);
                Assert.That(current.NativeType17Record.SubVelocity.Y, Is.EqualTo((float)(((expected >> 16) & 32767u) % 10u)));
            }
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            var playback = target.NativeType17Playback;
            byte box = target.NativeType17Record.SubBoxState;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            Assert.That(target.NativeType17Playback, Is.SameAs(playback));
            Assert.That(target.NativeType17Record.SubBoxState, Is.EqualTo(box));
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(NativeType17Random.State, Is.EqualTo(expected), "Reset/new story is not a process seed reset.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ControlledBodyAndNinetyUseSixGbLocalPhaseWithoutChangingTheLogicalBobAnchor()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            using var pause = new Native17PausedWorld();
            // A's installed17 objects all have mode0. This is an explicit
            // controlled mode1/2 vector on its real model, not a natural A bob.
            var info = target.ObjectInfo;
            info.Parameters = (int[])info.Parameters.Clone();
#if PAL3A
            info.RawParameters = (float[])info.RawParameters.Clone();
            info.RawParameters[2] = 1;
#endif
            info.Parameters[2] = 1;
            target.ObjectInfo = info;
            target.NativeType17Record.SubTime = 0;
            target.NativeType17Record.SubVelocity = new GameBoxVector3(0, 1000, 0);
            target.NativeType17Record.SubBoxState = 0;
            Vector3 original = info.GameBoxPosition.ToUnityPosition();
            string[] originalOwners = ObjectMovementOwnedCells(scene, info.Id);
            scene.TickScriptObjectMovements(Mathf.PI * .5f, 0);
            Assert.That(target.NativeType17Record.SubTime, Is.EqualTo(Mathf.PI * .5f));
            Assert.That(target.ScriptMovementPosition.y, Is.EqualTo(original.y + .3f).Within(.0001f));
            Assert.That(target.ObjectInfo.GameBoxPosition, Is.EqualTo(info.GameBoxPosition), "Bob is render-only.");
            CollectionAssert.AreEqual(originalOwners, ObjectMovementOwnedCells(scene, info.Id));
            Pal3.Instance.Execute(new SceneMoveObjectCommand(info.Id, 0, 40, 0, 1f));
            scene.TickScriptObjectMovements(.5f, 0);
            float expectedAnchor = original.y + .3f + 1f;
            Assert.That(target.ObjectInfo.GameBoxPosition.Y / 20f, Is.EqualTo(expectedAnchor).Within(.0001f),
                "90 captures the actual bobbed render pose at issue, then writes its own current logical position.");
            Assert.That(target.ScriptMovementPosition.y,
                Is.EqualTo(expectedAnchor + Mathf.Sin(Mathf.PI * .5f + .5f) * .3f).Within(.0001f));
            float phase = target.NativeType17Record.SubTime;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(info.Id, 0));
            scene.TickScriptObjectMovements(10f, 10d);
            Assert.That(target.NativeType17Record.SubTime, Is.EqualTo(phase));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(info.Id, 1));
            scene.TickScriptObjectMovements(0, 0);
            Assert.That(target.NativeType17Record.SubTime, Is.EqualTo(phase));
            info = target.ObjectInfo;
            info.Parameters[2] = 2;
#if PAL3A
            info.RawParameters[2] = 2;
#endif
            info.GameBoxYRotation = 710f;
            target.ObjectInfo = info;
            scene.TickScriptObjectMovements(1f, 0);
            Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(790f), "Do not normalize the saved Info angle.");
            Quaternion expectedRotation = new GameBoxVector3(info.GameBoxXRotation, 790f,
#if PAL3
                0f
#elif PAL3A
                info.GameBoxZRotation
#endif
                ).ToUnityQuaternion();
            Assert.That(Quaternion.Angle(target.GetGameEntity().Transform.Rotation, expectedRotation), Is.LessThan(.001f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17RandomZeroThresholdStartsWithoutResetAndUsesSharedModelCompletion()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            using var pause = new Native17PausedWorld();
            var model = target.NativeType17Playback;
            Assert.That(model.TimeScale, Is.EqualTo(1f), "Fresh random waiting inherits MyMdl.Load scale1.");
            model.Update(.125d);
            double oldTime = model.RootTime;
            Assert.That(oldTime, Is.GreaterThan(0));
            target.NativeType17Record.SubVelocity = default;
            target.NativeType17Record.SubBoxState = 0;
            // The process stream is shared. Another peer may have an initial
            // threshold0 even in the first zero-delta callback, and the later
            //100-second callback starts every waiting peer. Isolate both polls
            // with real85 visibility, preserving the production scene driver.
            var peers = scene.GetAllSceneObjects().Values.OfType<StaticOrAnimatedObject>()
                .Where(value => value != target && value.UsesNativeType17 && value.IsActivated).ToArray();
            try
            {
                uint before = NativeType17Random.State;
                foreach (var peer in peers)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 0));
                Assert.That(NativeType17Random.State, Is.EqualTo(before), "Hiding peers itself does not consume the process stream.");
                scene.TickScriptObjectMovements(0, 0);
                Assert.That(target.NativeType17Record.SubBoxState, Is.EqualTo(1));
                Assert.That(model.TimeScale, Is.EqualTo(2f));
                Assert.That(model.RootTime, Is.EqualTo(oldTime), "Starting random play does not Reset.");
                uint expected = unchecked(before * 214013u + 2531011u);
                Assert.That(NativeType17Random.State, Is.EqualTo(expected));
                Assert.That(target.NativeType17Record.SubVelocity.Y, Is.EqualTo((float)(((expected >> 16) & 32767u) % 10u + 1u)));
                scene.TickScriptObjectMovements(100f, model.Timing.RootMaximumTime + 1d);
                Assert.That(target.NativeType17Record.SubBoxState, Is.Zero);
                Assert.That(model.RootTime, Is.Zero);
                Assert.That(model.TimeScale, Is.Zero);
                Assert.That(target.NativeType17Record.SubVelocity.X, Is.Zero,
                    "The completion callback does not spend its incoming100 seconds in the next waiting state.");
                Assert.That(NativeType17Random.State, Is.EqualTo(expected), "The isolated target completion does not draw a new wait threshold.");
            }
            finally
            {
                foreach (var peer in peers)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 1));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17HiddenKeepsBodyModelMessagesAndFifoWithoutASecondCreate()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(target.ObjectInfo.Id));
            scene.TickScriptObjectMovements(.1f, .1d);
            var model = target.NativeType17Playback;
            double time = model.RootTime;
            byte state = target.NativeType17Record.SubState;
            uint random = NativeType17Random.State;
            model.PushRootMessage(false);
            model.PushRootMessage(true);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            scene.TickScriptObjectMovements(50f, 50d);
            Assert.That(target.HasPendingScriptMovement, Is.True);
            Assert.That(model.RootTime, Is.EqualTo(time));
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(state));
            Assert.That(NativeType17Random.State, Is.EqualTo(random));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            Assert.That(target.NativeType17Playback, Is.SameAs(model));
            Assert.That(target.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo((float)time));
            scene.TickScriptObjectMovements(0, 0);
            Assert.That(target.HasPendingScriptMovement, Is.False, "Common consumes the retained root message through the shared IsOver.");
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1), "Common7 completion does not clear Sub.state.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17CommonSevenThenNinetyKeepsIssuePoseAndDoesNotTransferRemainingDelta()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(target.ObjectInfo.Id));
            scene.TickScriptObjectMovements(0, .1d);
            Assert.That(target.NativeType17Playback.RootTime, Is.GreaterThan(0));
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 40, 0, 0, 1f));
            Assert.That(target.NativeType17Playback.RootTime, Is.Zero,
                "90's explicit OnSwitch re-enters an existing animation head.");
            scene.TickScriptObjectMovements(5f, target.NativeType17Playback.Timing.RootMaximumTime + 1d);
            ObjectMovementAssertPosition(target, start, "Finishing7 only enters the pending position; it consumes no remainder.");
            scene.TickScriptObjectMovements(.5f, 0);
            ObjectMovementAssertPosition(target, start + new GameBoxVector3(20, 0, 0).ToUnityPosition());
            scene.TickScriptObjectMovements(.5f, 0);
            Assert.That(target.HasPendingScriptMovement, Is.False);
            ObjectMovementAssertPosition(target, start + new GameBoxVector3(40, 0, 0).ToUnityPosition());
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17NinetyThenTouchUsesEachVariantNullPredicateAndDoesNotResetPositionProgress()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 40, 0, 0, 1f));
            scene.TickScriptObjectMovements(.25f, 0);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(target.ObjectInfo.Id));
            scene.TickScriptObjectMovements(.25f, 0);
            ObjectMovementAssertPosition(target, start + new GameBoxVector3(20, 0, 0).ToUnityPosition(),
                "Explicit OnSwitch of an old Position head is a no-op, not elapsed reset.");
            scene.TickScriptObjectMovements(.5f, 0);
#if PAL3
            Assert.That(target.HasPendingScriptMovement, Is.False, "P rejects touch2 while its Common queue is nonempty.");
            Assert.That(target.NativeType17Record.SubState, Is.Zero);
#elif PAL3A
            Assert.That(target.HasPendingScriptMovement, Is.True, "A busy154=0 admits7 behind the position.");
            Assert.That(target.NativeType17Playback.TimeScale, Is.EqualTo(2f));
            Assert.That(target.NativeType17Playback.RootTime, Is.Zero, "Enter7 happens now, its IsOver poll waits for the next callback.");
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ControlledActualSce124DoesNotWaitOrLockAndKeepsVariantRepeatSemantics()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            bool control = Get<PlayerActorManager>().IsPlayerActorControlEnabled();
            byte times = target.ObjectInfo.Times;
            using var probe = new Native17ScriptProbe();
            using var script = new Native17ScriptScope(124, target.ObjectInfo.Id, 5);
            script.Poll();
            Assert.That(probe.Marked, Is.True, "The real SCE marker after all124 commands executes in their initial decoder callback.");
            Assert.That(probe.Touches, Is.EqualTo(5));
#if PAL3
            Assert.That(Native17CommonCount(target), Is.EqualTo(1));
#elif PAL3A
            Assert.That(Native17CommonCount(target), Is.EqualTo(5));
#endif
            Assert.That(target.ObjectInfo.Times, Is.EqualTo(times));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.EqualTo(control));
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17Hidden87UsesNativeScePollBoundaryWithoutResettingRandomOrBodyFields()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            target.NativeType17Record.SubTime = 2f;
            target.NativeType17Record.SubVelocity = new GameBoxVector3(.25f, 9f, 3f);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            using var probe = new Native17ScriptProbe();
            using var script = new Native17ScriptScope(87, target.ObjectInfo.Id);
            script.Poll();
            Assert.That(probe.Marked, Is.False);
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(2));
            Assert.That(target.NativeType17Record.SubTime, Is.EqualTo(2f));
            Assert.That(target.NativeType17Record.SubVelocity, Is.EqualTo(new GameBoxVector3(.25f, 9f, 3f)));
            script.Poll();
            Assert.That(probe.Marked, Is.False, "This native poll only removes the false state query.");
            script.Poll();
            Assert.That(probe.Marked, Is.True, "Only the following ScriptManager update resumes decoding.");
            scene.TickScriptObjectMovements(3f, 3d);
            Assert.That(target.NativeType17Playback.RootTime, Is.Zero, "Hidden87 changes model state but does not run its normal model clock.");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
#if PAL3A
            Pal3.Instance.Execute(new SceneCloseDoorCommand(target.ObjectInfo.Id));
            Assert.That(target.NativeType17Playback.TimeScale, Is.EqualTo(2f), "187 is type14-only and is a no-op for17.");
#endif
            scene.TickScriptObjectMovements(0, target.NativeType17Playback.Timing.RootMaximumTime + 1d);
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(2), "Do not import the door state2-to0 tail into17.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualRendererKeepsResetMeshAndCachedTransformTimesSeparateUntilModelUpdate()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            using var pause = new Native17PausedWorld();
            var model = target.NativeType17Playback;
            int node = Enumerable.Range(0, model.Timing.Nodes.Count).First(index => model.Timing.Nodes[index].MaximumTime > 0);
            double delta = Math.Min(.125d, model.Timing.Nodes[node].MaximumTime * .25d);
            model.SetTimeScale(1f);
            scene.TickScriptObjectMovements(0, delta);
            float cached = model.GetNodeSample(node).CachedTransformTime;
            Assert.That(cached, Is.GreaterThan(0));
            model.Reset(0);
            model.SetTimeScale(0);
            target.SynchronizeNativeType17Pose();
            Assert.That(model.GetNodeSample(node).MeshTime, Is.Zero);
            Assert.That(model.GetNodeSample(node).CachedTransformTime, Is.EqualTo(cached));
            var renderer = target.GetCvdModelRenderer();
            Assert.That(renderer.GetCurrentAnimationTime(), Is.Zero);
            var renderState = ((IEnumerable)Field(renderer, "_renderers")).Cast<object>()
                .Single(value => (int)Field(value, "NativeNodeIndex") == node);
            var pose = ((Matrix4x4 matrix, int frameIndex, float influence))Field(renderState, "Pose");
            var expected = CvdModelRenderer.SampleNativePose(model.Timing.Nodes[node], model.GetNodeSample(node));
            Assert.That(pose.matrix, Is.EqualTo(expected.matrix), "The real initialized renderer receives retained cached-transform sampling.");
            scene.TickScriptObjectMovements(0, 0);
            Assert.That(model.GetNodeSample(node).CachedTransformTime, Is.Zero, "The next actual model Update refreshes the cache.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualGameCameraRecordsRenderBoundariesButAnOffscreenCameraDoesNot()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Native17Load();
            var manager = Get<CameraManager>();
            int first = manager.NativeCvdRenderFrameCount;
            yield return Native17WaitForRendered(() => manager.NativeCvdRenderFrameCount > first + 1, "real built-in/SRP game-camera render callbacks");
            Assert.That(manager.NativeCvdFrameDelta, Is.GreaterThan(0d));
            var main = (UnityEngine.Camera)Field(manager, "_camera");
            var host = new GameObject("[Test] unrelated CVD preview camera");
            var other = host.AddComponent<UnityEngine.Camera>();
            var texture = new RenderTexture(16, 16, 16);
            bool oldEnabled = main.enabled;
            int previewCallbacks = 0;
            void Preview(UnityEngine.Camera camera)
            {
                if (camera == other)
                    previewCallbacks++;
            }
            void PreviewSrp(ScriptableRenderContext context, UnityEngine.Camera camera) => Preview(camera);
            try
            {
                other.targetTexture = texture;
                other.cullingMask = 0;
                main.enabled = false;
                UnityEngine.Camera.onPreCull += Preview;
                RenderPipelineManager.beginCameraRendering += PreviewSrp;
                int beforePreview = manager.NativeCvdRenderFrameCount;
                yield return Native17WaitForRendered(() => previewCallbacks > 1, "actual offscreen camera callbacks");
                Assert.That(manager.NativeCvdRenderFrameCount, Is.EqualTo(beforePreview));
            }
            finally
            {
                UnityEngine.Camera.onPreCull -= Preview;
                RenderPipelineManager.beginCameraRendering -= PreviewSrp;
                main.enabled = oldEnabled;
                other.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(texture);
            }
            int restored = manager.NativeCvdRenderFrameCount;
            yield return Native17WaitForRendered(() => manager.NativeCvdRenderFrameCount > restored, "game-camera render resumes");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualWorldFramesUseIndependentRenderAndBodyClocksOnRealRandomModels()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            target.NativeType17Record.SubVelocity = new GameBoxVector3(0, 1000, 0);
            var model = target.NativeType17Playback;
            double before = model.RootTime;
            float waiting = target.NativeType17Record.SubVelocity.X;
            int frame = Get<CameraManager>().NativeCvdRenderFrameCount;
            yield return Native17WaitForRendered(() => model.RootTime != before && target.NativeType17Record.SubVelocity.X > waiting &&
                                   Get<CameraManager>().NativeCvdRenderFrameCount > frame,
                "actual Pal3 world callbacks and actual render callbacks independently progress the real model and body");
            Assert.That(model.TimeScale, Is.EqualTo(1f));
            Assert.That(target.NativeType17Record.SubBoxState, Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualCaptureKeepsRandomObjectsUnarchivedUntilTheirVariantFlagsQualify()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            using var pause = new Native17PausedWorld();
            Assert.That(target.ObjectInfo.GetParameterValue(1), Is.Zero);
            Assert.That(target.ObjectInfo.ScriptMoved, Is.Zero);
            Assert.That(target.ObjectInfo.ScriptActivated, Is.Zero);
            scene.TickScriptObjectMovements(1f, 0);
            scene.CaptureNativeType17States();
            var states = Get<SceneStateManager>();
            bool HasRecord() => states.TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName,
                scene.GetSceneInfo().SceneName, target.ObjectInfo.Id, out _);
            Assert.That(HasRecord(), Is.False, "Running a random/bob body does not invent archive eligibility.");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            scene.CaptureNativeType17States();
#if PAL3
            Assert.That(HasRecord(), Is.True, "P's actual85 ActiveChanged flag qualifies17.");
#elif PAL3A
            Assert.That(HasRecord(), Is.False, "A IfNeedSave does not use the ActiveChanged shortcut.");
#endif
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 0, 0, 0, .01f));
            scene.CaptureNativeType17States();
            Assert.That(HasRecord(), Is.True, "Actual90 qualifies the original Info flag even while hidden.");
            var saved = ObjectMovementSaved(scene, target.ObjectInfo.Id);
            Assert.That(saved.NativeType17Record, Is.Not.Null);
            Assert.That(saved.ScriptMoved, Is.Not.Zero);
            Assert.That(saved.IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualInstalledSceReturnRouteCreatesItsRealRandomModels()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (before, initial) = Native17Load();
            // Controlled starting room; the transition itself is the actual
            // installed SCE block/63, not a synthetic SceneLoad replacement.
#if PAL3
            Assert.That(Get<ScriptManager>().AddScript(101, isWorldMapScript: true), Is.True);
            const string city = "q16", room = "q16";
#elif PAL3A
            Assert.That(Get<ScriptManager>().AddScript(1002), Is.True);
            const string city = "q09", room = "b";
#endif
            yield return Wait(() => !ReferenceEquals(Get<SceneManager>().GetCurrentScene(), before), "actual installed route opcode63 loads the target");
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is(city, room), Is.True);
            var random = scene.GetAllSceneObjects().Values.OfType<StaticOrAnimatedObject>()
                .Where(value => value.UsesNativeType17 && value.ObjectInfo.GetParameterValue(1) == 0f && value.NativeType17Playback != null).ToArray();
#if PAL3
            Assert.That(random.Length, Is.EqualTo(14));
#elif PAL3A
            Assert.That(random.Length, Is.EqualTo(8));
#endif
            Assert.That(random.All(value => value.IsActivated && value.GetCvdModelRenderer() != null), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualRenderClockContinuesThroughFormalBattleDisplayAndReturn()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.Where(value => value.Info.Type == Core.Contract.Enums.ActorType.CombatNpc &&
                value.Info.MonsterIds[0] != 0).OrderBy(value => value.Id).FirstOrDefault();
            Assert.That(enemy, Is.Not.Null);
            var settings = Get<Settings.GameSettings>();
            bool oldEnabled = settings.IsTurnBasedCombatEnabled;
            var camera = Get<CameraManager>();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.MusicVolume = settings.SfxVolume = 0;
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(Get<GameSystems.Battle.BattleCoordinator>().HasActiveBattle, Is.True);
                Assert.That(Get<SceneManager>().IsOverworldSuspendedForBattle, Is.True);
                int battleFrame = camera.NativeCvdRenderFrameCount;
                yield return Native17WaitForRendered(() => camera.NativeCvdRenderFrameCount > battleFrame + 1, "actual battle display camera continues the process render clock");
                Assert.That(camera.NativeCvdFrameDelta, Is.GreaterThan(0d));
                Call(Get<GameSystems.Battle.BattleCoordinator>(), "CancelActiveBattle", true, false);
                Get<GameSystems.Battle.BattleManager>().ExitBattle();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                int returned = camera.NativeCvdRenderFrameCount;
                yield return Native17WaitForRendered(() => camera.NativeCvdRenderFrameCount > returned, "world render resumes without a new process clock");
                Assert.That(Get<SceneManager>().IsOverworldSuspendedForBattle, Is.False);
            }
            finally
            {
                Call(Get<GameSystems.Battle.BattleCoordinator>(), "CancelActiveBattle", true, false);
                Get<GameSystems.Battle.BattleManager>().ExitBattle();
                settings.IsTurnBasedCombatEnabled = oldEnabled;
                settings.MusicVolume = settings.SfxVolume = 0;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualSaveAndRestorePreserveLogicalSubButDoNotSerializeModelClockOrCommonQueue()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            int id = target.ObjectInfo.Id;
            using (var pause = new Native17PausedWorld())
            {
                Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 0, 0, 0, .01f));
                scene.TickScriptObjectMovements(.01f, 0);
                target.NativeType17Record.SubPosition = new GameBoxVector3(1, 2, 3);
                target.NativeType17Record.SubVelocity = new GameBoxVector3(.75f, 9f, 3f);
                target.NativeType17Record.SubTime = 1.25f;
                target.NativeType17Record.SubBoxState = 1;
                target.NativeType17Playback.Update(.125d);
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
                Native17Save99();
            }
            GameSaveSnapshot captured = ObjectMovementRead99();
            Assert.That(captured.NativeType17Semantics, Is.True);
            var saved = captured.World.Single(value => value.Id == id && value.City.Equals(scene.GetSceneInfo().CityName, StringComparison.OrdinalIgnoreCase) &&
                value.Scene.Equals(scene.GetSceneInfo().SceneName, StringComparison.OrdinalIgnoreCase)).State;
            Assert.That(saved.NativeType17Record.SubTime, Is.EqualTo(1.25f));
            Assert.That(saved.NativeType17Record.SubVelocity, Is.EqualTo(new GameBoxVector3(.75f, 9f, 3f)));
            Assert.That(saved.NativeType17Record.SubPosition, Is.EqualTo(new GameBoxVector3(1, 2, 3)));
            yield return ObjectMovementRestore99();
            target = (StaticOrAnimatedObject)Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
            Assert.That(target.UsesNativeType17, Is.True);
            Assert.That(target.IsActivated, Is.False);
            Assert.That(target.NativeType17Record.SubTime, Is.EqualTo(1.25f));
            Assert.That(target.NativeType17Record.SubBoxState, Is.EqualTo(1));
            Assert.That(target.NativeType17Playback.RootTime, Is.Zero, "Original records contain logical Sub, not the old model clock.");
            Assert.That(target.HasPendingScriptMovement, Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(target.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17LegacyNullLoadResaveReloadStaysLegacyAndDoesNotRewindProcessRandom()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load();
            Native17Save99();
            var legacy = ObjectMovementRead99();
            legacy.NativeType17Semantics = null;
            foreach (var entry in legacy.World)
                entry.State.NativeType17Record = null;
            var saves = Get<SaveManager>();
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, legacy,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            uint before = NativeType17Random.State;
            yield return ObjectMovementRestore99();
            Assert.That(Get<SceneStateManager>().UseNativeType17, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetAllSceneObjects().Values.OfType<StaticOrAnimatedObject>().All(value => !value.UsesNativeType17), Is.True);
            Assert.That(NativeType17Random.State, Is.EqualTo(before), "Legacy renderer creation does not reset or consume the new native stream.");
            Native17Save99();
            Assert.That(ObjectMovementRead99().NativeType17Semantics, Is.Null);
            Assert.That(ObjectMovementRead99().World.All(value => value.State.NativeType17Record == null), Is.True);
            yield return ObjectMovementRestore99();
            Assert.That(Get<SceneStateManager>().UseNativeType17, Is.False);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<SceneStateManager>().UseNativeType17, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ResetDiscardsPendingCommonAndOldContextsCannotPublishIntoTheReplacementScene()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (oldScene, oldTarget) = Native17Load(story: true);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(oldTarget.ObjectInfo.Id));
            Assert.That(oldTarget.HasPendingScriptMovement, Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            Assert.That(target, Is.Not.SameAs(oldTarget));
            Assert.That(target.NativeType17Record.SubState, Is.Zero);
            Assert.That(oldTarget.HasPendingScriptMovement, Is.False);
            Assert.That(oldTarget.EnqueueNativeType17Interaction(new InteractionContext
            {
                CurrentScene = oldScene,
                InitObjectId = oldTarget.ObjectInfo.Id,
                StartedByPlayer = false,
            }), Is.False);
            oldScene.TickScriptObjectMovements(100f, 100d);
            oldScene.CaptureNativeType17States();
            Assert.That(target.NativeType17Record.SubState, Is.Zero);
            Assert.That(target.HasPendingScriptMovement, Is.False);
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17InvalidNativePoliciesAndLogicalBundleCannotReplaceARealSlot()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            Native17Save99();
            var snapshot = ObjectMovementRead99();
            Assert.That(snapshot.NativeType17Semantics, Is.True);
#if PAL3A
            // There are no54/55 children in these real rooms. Remove only the
            // independent three-phase mode to isolate the17 Keep policy guard.
            Assert.That(snapshot.World.All(value => value.State.NativeThreePhaseRecord == null), Is.True);
            snapshot.NativeThreePhaseCycle = null;
#endif
            var saved = snapshot.World.Single(value => value.Id == target.ObjectInfo.Id &&
                value.City.Equals(scene.GetSceneInfo().CityName, StringComparison.OrdinalIgnoreCase) &&
                value.Scene.Equals(scene.GetSceneInfo().SceneName, StringComparison.OrdinalIgnoreCase)).State;
            Assert.That(saved.NativeType17Record, Is.Not.Null);
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(store.Write(99, snapshot, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            var revision = saves.GetSlotCardData(99).Revision;
            string path = store.GetSlotPath(99);
            byte[] primary = File.ReadAllBytes(path);
            bool hasBackup = File.Exists(path + ".bak");
            byte[] backup = hasBackup ? File.ReadAllBytes(path + ".bak") : null;
            float time = saved.NativeType17Record.SubTime;
            foreach (int invalid in Enumerable.Range(0, 5))
            {
                snapshot.NativeType17Semantics = invalid == 0 ? false : invalid == 1 ? null : true;
                snapshot.KeepSceneEntryObjectChanges = invalid == 2 ? false : invalid == 3 ? null : true;
                saved.NativeType17Record.SubTime = invalid == 4 ? float.NaN : time;
                bool? accepted = null;
                Assert.Throws<InvalidDataException>(() => store.Write(99, snapshot, candidate =>
                {
                    accepted = (bool)Call(saves, "ValidateSnapshot", candidate);
                    return accepted == true;
                }));
                Assert.That(accepted, Is.False);
                Assert.That(revision.Matches(saves.GetSlotCardData(99).Revision), Is.True);
                CollectionAssert.AreEqual(primary, File.ReadAllBytes(path));
                Assert.That(File.Exists(path + ".bak"), Is.EqualTo(hasBackup));
                if (hasBackup)
                    CollectionAssert.AreEqual(backup, File.ReadAllBytes(path + ".bak"));
            }
            snapshot.NativeType17Semantics = true;
            snapshot.KeepSceneEntryObjectChanges = true;
            saved.NativeType17Record.SubTime = time;
            Assert.That(store.Write(99, snapshot, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ControlledTypedLayerCopyKeepsItsOriginalMapPointerForLaterFormalNinety()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
#if PAL3
            var (scene, initial) = Native17Load(story: true);
#elif PAL3A
            // The q11 fixture had no active layer0 model owning a map cell.
            // Use installed q07 building models and require actual ownership.
            GameScene scene = ObjectMovementLoad("q07", "q07");
#endif
            using var pause = new Native17PausedWorld();
            var target = scene.GetAllSceneObjects().Values.OfType<StaticOrAnimatedObject>()
                .FirstOrDefault(value => value.UsesNativeType17 && value.IsActivated && value.NativeMapLayer == 0 &&
                    ObjectMovementOwnedCells(scene, value.ObjectInfo.Id).Length != 0);
            Assert.That(target, Is.Not.Null, "Select a real actual owner, not a visual object hidden by later allocation writes.");
            var manager = Get<MinimapManager>();
            Tilemap oldTilemap = scene.GetTilemap();
            var oldInfo = target.ObjectInfo;
            var oldRecord = target.NativeType17Record.Copy();
            var oldRestore = target.ScriptMovementRestore;
            Vector3 oldPosition = target.ScriptMovementPosition;
            Quaternion oldRotation = target.GetGameEntity().Transform.Rotation;
#if PAL3
            var oldMap = (Pal3SceneNavigationMap)Field(manager, "_navigationMap");
#elif PAL3A
            var creator = (MinimapTextureCreator)Field(manager, "_miniMapTextureCreator");
            var oldMap = creator.ObjectMap;
#endif
            try
            {
                // The real model/allocation builder is retained. Only a second
                // controlled NAV projection is introduced to separate Info.layer
                // from the object's original map pointer. No natural cross-layer
                // type17 archive is claimed by this component vector.
                var layers = new NavLayer[Math.Max(2, oldTilemap.GetLayerCount())];
                for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
                    layers[layerIndex] = oldTilemap.GetLayer(Math.Min(layerIndex, oldTilemap.GetLayerCount() - 1));
                layers[1] = layers[0];
                var minimum = layers[1].GameBoxMinWorldPosition;
                minimum.X += 12f;
                layers[1].GameBoxMinWorldPosition = minimum;
                var maximum = layers[1].GameBoxMaxWorldPosition;
                maximum.X += 12f;
                layers[1].GameBoxMaxWorldPosition = maximum;
                typeof(SceneBase).GetField("Tilemap", Members).SetValue(scene, new Tilemap(new NavFile(layers, Array.Empty<NavMeshData>())));
#if PAL3
                var map = new Pal3SceneNavigationMap(scene, Get<Data.GameResourceProvider>());
                typeof(MinimapManager).GetField("_navigationMap", Members).SetValue(manager, map);
#elif PAL3A
                var map = new NativeMinimapObjectMap(scene, Get<Data.GameResourceProvider>());
                creator.ObjectMap = map;
#endif
                int id = target.ObjectInfo.Id;
                int allocation = Array.FindIndex(Get<Data.GameResourceProvider>().GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                    Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos,
                    value => value.Id == id);
                int[][] before = ((int[][])Field(map, "_owners")).Select(value => (int[])value.Clone()).ToArray();
                var saved = new SceneObjectStateOverride
                {
                    NativeType17Record = oldRecord.Copy(),
                    ScriptMovementRecordEligible = true,
                    ScriptMoved = 0,
                    LayerIndex = 1,
                    IsActivated = true,
                };
                target.ScriptMovementRestore = NativeScriptObjectRestore.Create(ObjectMovementAuthored(scene, id), saved, true);
                Assert.That(target.ScriptMovementRestore, Is.Not.Null);
                Call(scene, "ApplyNativeObjectRecord", target, manager);
                Assert.That(target.ObjectInfo.LayerIndex, Is.EqualTo(1));
                Assert.That(target.NativeMapLayer, Is.Zero, "Info copying does not replace native m_pmap.");
                int[][] copied = (int[][])Field(map, "_owners");
                for (int layerIndex = 0; layerIndex < before.Length; layerIndex++)
                    CollectionAssert.AreEqual(before[layerIndex], copied[layerIndex], "Type17 typed copy is not a map writer.");
                Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 24, 0, 0, .01f));
                scene.TickScriptObjectMovements(.01f, 0);
                map.Refresh();
                int[][] after = (int[][])Field(map, "_owners");
                CollectionAssert.AreEqual(before[1], after[1], "The saved Info projection layer must not receive the Common writer.");
                Assert.That(after[0].Count(owner => owner == allocation), Is.GreaterThan(0), "The actual Common fill remains on the original map pointer.");
            }
            finally
            {
                target.ScriptMovementRestore = oldRestore;
                target.ApplyNativeType17Restore(NativeScriptObjectRestore.Create(oldInfo, new SceneObjectStateOverride
                {
                    NativeType17Record = oldRecord,
                    ScriptMovementRecordEligible = true,
                }, true));
                target.ObjectInfo = oldInfo;
                target.SetRuntimeMovementPosition(oldPosition);
                target.GetGameEntity().Transform.Rotation = oldRotation;
                typeof(SceneBase).GetField("Tilemap", Members).SetValue(scene, oldTilemap);
#if PAL3
                typeof(MinimapManager).GetField("_navigationMap", Members).SetValue(manager, oldMap);
#elif PAL3A
                creator.ObjectMap = oldMap;
#endif
                target.CaptureNativeType17State();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualSavedCangoByteOverridesAuthoredZeroAndSynchronizesItsRealCollider()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
#if PAL3
            var scene = ObjectMovementLoad("q09", "f");
            int id = 22;
#elif PAL3A
            var scene = ObjectMovementLoad("q09", "b");
            int id = 26;
#endif
            var target = (StaticOrAnimatedObject)scene.GetSceneObject(id);
            Assert.That(target.ObjectInfo.Parameters[0], Is.Zero);
            using (var pause = new Native17PausedWorld())
            {
                Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 0, 0, 0, .01f));
                scene.TickScriptObjectMovements(.01f, 0);
                Native17Save99();
            }
            var snapshot = ObjectMovementRead99();
            var entry = snapshot.World.Single(value => value.Id == id && value.City.Equals(scene.GetSceneInfo().CityName, StringComparison.OrdinalIgnoreCase) &&
                value.Scene.Equals(scene.GetSceneInfo().SceneName, StringComparison.OrdinalIgnoreCase));
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            foreach (byte cango in new byte[] { 255, 0 })
            {
                // A controlled valid record changes only the actual saved byte,
                // then passes the public store validator and full load path.
                entry.State.NativeType17Record.NonBlocking = cango;
                Assert.That(store.Write(99, snapshot, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
                yield return ObjectMovementRestore99();
                target = (StaticOrAnimatedObject)Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
                Assert.That(target.ObjectInfo.Parameters[0], Is.Zero);
                Assert.That(target.ObjectInfo.IsNonBlocking, Is.EqualTo(cango));
                Assert.That(target.NativeType17Record.NonBlocking, Is.EqualTo(cango));
                bool blocking = target.GetGameEntity().GetComponentsInChildren<Scene.SceneObjects.Common.SceneObjectMeshCollider>()
                    .Any(value => value.enabled);
                Assert.That(blocking, Is.EqualTo(cango == 0),
                    "The real raw collider must not retain authored p0's blocking state after typed cango255.");
            }
        }

#if PAL3
        private sealed class Native17OwnScriptProbe : IDisposable, ICommandExecutor<DialogueRenderTextCommand>
        {
            internal readonly HashSet<PalScriptRunner> Runners = new();
            internal int Questions;

            internal Native17OwnScriptProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(DialogueRenderTextCommand command)
            {
                var runner = Get<ScriptManager>().ExecutingScript;
                if (runner?.ScriptId == 1602 && command.DialogueText.Contains("要上船", StringComparison.Ordinal))
                {
                    Runners.Add(runner);
                    Questions++;
                }
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private static int Native17Own1602Instances()
        {
            var scripts = Get<ScriptManager>();
            return ((IEnumerable<PalScriptRunner>)Field(scripts, "_pendingScripts"))
                .Concat((IEnumerable<PalScriptRunner>)Field(scripts, "_runningScripts"))
                .Where(runner => runner.ScriptId == 1602 && runner.ScriptType == PalScriptType.Scene).Distinct().Count();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ActualPal3OwnScriptTailRuns1602DialogueOnceAfterSuccessful124()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            // Controlled story precondition. The scene, own ScriptId1602,
            // script bytes and dialogue effect remain the installed originals;
            // this is not a claim of a naturally reached boat interaction.
            Pal3.Instance.Execute(new ScriptVarSetValueCommand(32768, 21000));
            GameScene scene = ObjectMovementLoad("q03", "q03");
            var target = (StaticOrAnimatedObject)scene.GetSceneObject(59);
            Assert.That(target.ObjectInfo.Name, Is.EqualTo("jq38"));
            Assert.That(target.ObjectInfo.ScriptId, Is.EqualTo(1602));
            Assert.That(target.ObjectInfo.Times, Is.Not.Zero, "The installed record admits touch2 with its authored interaction budget.");
            Assert.That(target.UsesNativeType17, Is.True);
            Assert.That(target.NativeType17Record.SubState, Is.Zero);
            using var probe = new Native17OwnScriptProbe();
            try
            {
                byte times = target.ObjectInfo.Times;
                var updatedInfo = target.ObjectInfo;
                updatedInfo.Times = 0;
                target.ObjectInfo = updatedInfo;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(59));
                Assert.That(target.HasPendingScriptMovement, Is.False);
                Assert.That(Native17Own1602Instances(), Is.Zero, "A rejected interaction cannot publish its own script.");
                var updatedInfo2 = target.ObjectInfo;
                updatedInfo2.Times = times;
                target.ObjectInfo = updatedInfo2;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(59));
                Assert.That(target.HasPendingScriptMovement, Is.True);
                Assert.That(Native17Own1602Instances(), Is.EqualTo(1), "The successful native tail submits exactly one real1602 runner.");
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(59));
                Assert.That(Native17Own1602Instances(), Is.EqualTo(1), "P's busy/state1 rejection must not run the own script twice.");
                yield return Wait(() => probe.Questions == 1, "actual installed1602 emits its boat question");
                var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
                var text = (TMPro.TextMeshProUGUI)Field(dialogue, "_dialogueTextDefault");
                var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
                yield return Wait(() => canvas.alpha > .9f && text.isActiveAndEnabled && text.text.Contains("要上船", StringComparison.Ordinal),
                    "the actual1602 question is visibly rendered, not just a synthetic marker");
                Assert.That(probe.Runners.Count, Is.EqualTo(1));
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(59));
                yield return null;
                Assert.That(probe.Questions, Is.EqualTo(1));
                Assert.That(Native17Own1602Instances(), Is.EqualTo(1));
                Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
                Assert.That(target.ObjectInfo.Times, Is.EqualTo(times));
                AssertQaAudioMuted();
            }
            finally
            {
                // Cancel the actual question instead of choosing a boat trip;
                // cleanup uses the production reset/runner/dialogue lifecycle.
                Pal3.Instance.Execute(new ResetGameStateCommand());
            }
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17NonCvdPolTouchProgressesCommonButAuthoredFireNeverFakesCompletion()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            GameScene scene = ObjectMovementLoad("m11", "1");
            var target = (StaticOrAnimatedObject)scene.GetSceneObject(4);
            using var pause = new Native17PausedWorld();
            Assert.That(target.NativeType17Playback, Is.Null);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(4));
            Assert.That(target.HasPendingScriptMovement, Is.True, "NonCVD is not rejected at touch2 entry.");
            scene.TickScriptObjectMovements(0, 0);
            Assert.That(target.HasPendingScriptMovement, Is.False, "Original POL/none release IsOver defaults TRUE.");
            Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            scene = ObjectMovementLoad("m09", "3");
            target = (StaticOrAnimatedObject)scene.GetSceneObject(22);
            Assert.That(target.ObjectInfo.Name, Is.EqualTo("+3"));
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(22));
            Assert.That(target.HasPendingScriptMovement, Is.True);
            scene.TickScriptObjectMovements(100f, 100d);
            Assert.That(target.HasPendingScriptMovement, Is.True, "MXFire's inherited native CurrentState stays0, not-1; visual disposal is not completion.");
        }
#endif
    }
}

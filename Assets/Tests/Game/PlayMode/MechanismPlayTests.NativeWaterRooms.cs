// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MechanismPlayTests : PlayTestBase
    {
        // Observes synchronous command dispatch only. The QA audio device and
        // listener stay disabled; this does not prove asset presence or playback.
        private sealed class NativeWaterSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            internal readonly List<PlaySfxCommand> Commands = new();

            internal NativeWaterSoundProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(PlaySfxCommand command) => Commands.Add(command);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterAllFourRealRoomsProjectTheCurrentProcessAndRunTheirActual124Terminal()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new NativeWaterUnexpectedErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            NativeSceneCounterState counter = Get<SceneStateManager>().NativeWater53;
            var invalid = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            invalid.World = null;
            Assert.That((bool)Call(Get<SaveManager>(), "ValidateSnapshot", invalid), Is.False,
                "Malformed World must be rejected instead of throwing from the water-presence check.");
            string[] rooms = { "1", "2", "3", "4" };
            byte[] ids = { 2, 3, 3, 3 };
            float[] authoredY = { 5.61968994140625f, -7.7989654541015625f, 1.0470428466796875f, 0.2093963623046875f };
            float[] distances = { 23f, 20f, 14f, 22f };

            // Controlled process value and real124 inputs, not a recording of
            // natural chapter traversal. Every actual SCN/POL/NAV is loaded.
            for (int index = 0; index < rooms.Length; index++)
            {
                counter.Restore(2);
                var scene = ObjectMovementLoad("m17", rooms[index]);
                using var sounds = new NativeWaterSoundProbe();
                var water = scene.GetSceneObject(ids[index]) as WaterSurfaceObject;
                Assert.That(water, Is.Not.Null);
                Assert.That(water.UsesNativeWater && water.IsActivated, Is.True);
                Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False);
                Assert.That(water.ObjectInfo.RawParameters[0], Is.EqualTo(-4f));
                Assert.That(water.ObjectInfo.RawParameters[1], Is.EqualTo(distances[index]));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y,
                    Is.EqualTo((float)((double)authoredY[index] - 2d * distances[index])));
                Assert.That(counter.Value, Is.EqualTo(2), "Create and capture must not increment the process count.");
                if (index == 0)
                {
                    var unknown = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                    unknown.NativeWater53Count = null;
                    unknown.World.RemoveAll(item => item.State?.NativeWaterRecord != null);
                    unknown.NativeArchiveQueries.Scenes.RemoveAll(item => item.City == "m17" && item.Room == "1");
                    unknown.NativeArchiveQueries.Scenes.Add(new NativeArchiveQueryScene
                    {
                        City = "m17",
                        Room = "1",
                        Records = new System.Collections.Generic.List<NativeArchiveQueryRecord>
                        {
                            new()
                            {
                                Id = water.ObjectInfo.Id,
                                Type = 53,
                                Switch = water.ObjectInfo.SwitchState,
                                RuntimeRecord = water.CaptureNativeWaterRecord(),
                            },
                        },
                    });
                    Assert.That(unknown.NativeArchiveQueries.IsValid(), Is.True);
                    Assert.That((bool)Call(Get<SaveManager>(), "ValidateSnapshot", unknown), Is.False,
                        "Published water records also require the genuine misc counter even with no World child.");
                }
                Assert.That(water.ObjectInfo.SfxName, Is.EqualTo(index == 0 ? "" : "wg021"));
                if (index == 0)
                {
                    Assert.That(water.ObjectInfo.LinkedObjectGroupId, Is.EqualTo(2));
                    Assert.That(scene.GetSceneObjects().Where(item => item.ObjectInfo.LinkedObjectGroupId == 2).ToArray(),
                        Is.EqualTo(new SceneObject[] { water }), "The actual first-room group is a singleton, not an invented mixed group.");
                }

                float beforeMotion = water.ObjectInfo.GameBoxPosition.Y;
                var updatedInfo = water.ObjectInfo;
                updatedInfo.Times = 0;
                water.ObjectInfo = updatedInfo;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ids[index]));
                Assert.That(water.HasNativeWaterMotion, Is.False);
                Assert.That(counter.Value, Is.EqualTo(2));
                Assert.That(sounds.Commands, Is.Empty, "Rejected Times0 must not dispatch sound.");
                var updatedInfo2 = water.ObjectInfo;
                updatedInfo2.Times = 255;
                water.ObjectInfo = updatedInfo2;
                // Both values are controlled command operands, not a
                // naturally authored high-word m17 script claim.
                int actor = Get<GamePlay.PlayerActorManager>().GetPlayerActorId();
                var context = new InteractionContext
                {
                    CurrentScene = scene,
                    InitObjectId = ids[index],
                    PlayerActorGameEntity = scene.GetActorGameEntity(actor),
                    StartedByPlayer = true,
                };
                IEnumerator direct = water.InteractAsync(context);
                Assert.That(direct.MoveNext(), Is.False);
                Assert.That(water.HasNativeWaterMotion, Is.False, "A direct touch1 must not enqueue type53.");
                // A WORD outside byte-ID range must stay absent, rather
                // than wrapping again into this existing allocation.
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(0x100 + ids[index]));
                Assert.That(water.HasNativeWaterMotion, Is.False);
                Assert.That(counter.Value, Is.EqualTo(2));
                Assert.That(sounds.Commands, Is.Empty, "Direct touch1 and an absent WORD must not dispatch sound.");
                if (index == 0)
                {
                    // The valid highWORD alias reaches exactly this real water.
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(0x10000 + ids[index]));
                }
                else
                {
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ids[index]));
                }
                Assert.That(sounds.Commands.Select(command => command.SfxName).ToArray(),
                    Is.EqualTo(index == 0 ? Array.Empty<string>() : new[] { "wg021" }),
                    "An admitted water touch dispatches its authored sound synchronously before any motion callback.");
                Assert.That(sounds.Commands.All(command => command.LoopCount == 1), Is.True);
                Assert.That(water.NativeInteractionState, Is.EqualTo(1));
                Assert.That(water.HasNativeWaterMotion, Is.True);
                Assert.That(counter.Value, Is.EqualTo(2));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(beforeMotion));
                scene.TickScriptObjectMovements(100f, 0d);
                Assert.That(counter.Value, Is.EqualTo(3));
                Assert.That(water.NativeInteractionState, Is.Zero);
                Assert.That(water.HasNativeWaterMotion, Is.False);
                Assert.That(water.ObjectInfo.Times, Is.EqualTo(255));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y,
                    Is.EqualTo(beforeMotion - distances[index]).Within(0.0001f));
                Assert.That(water.IsActivated, Is.True, "Native completion does not hide the water.");
                scene.TickScriptObjectMovements(0f, 0d);
                Assert.That(counter.Value, Is.EqualTo(3));
                Assert.That(sounds.Commands.Count(command => string.Equals(command.SfxName, "wg021", StringComparison.OrdinalIgnoreCase)),
                    Is.EqualTo(index == 0 ? 0 : 1), "Motion completion must not dispatch the water sound again.");
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterZeroDistanceWaitsForItsFirstCallbackAndZeroSpeedCannotInventCompletion()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new NativeWaterUnexpectedErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            WaterSurfaceObject water = NativeWaterFixture(out var scene);
            NativeSceneCounterState counter = Get<SceneStateManager>().NativeWater53;

            // Both legs use a controlled full child on the real POL allocation.
            // Its owned parameter arrays do not mutate cached original SCN data.
            NativeSceneObjectRecord child = water.CaptureNativeWaterRecord();
            child.Info.RawParameters[0] = 0f;
            child.Info.RawParameters[1] = 0f;
            child.Info.Parameters[0] = 0;
            child.Info.Parameters[1] = 0;
            Get<SceneStateManager>().SetNativeWaterState(scene.GetSceneInfo(), 3, child);
            scene.RestoreObjectState(3, restoreCheckpointObjects: true);
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            float start = water.ObjectInfo.GameBoxPosition.Y;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            Assert.That(counter.Value, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            scene.TickScriptObjectMovements(0f, 0d);
            Assert.That(counter.Value, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start));
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            scene.TickScriptObjectMovements(0f, 0d);
            Assert.That(counter.Value, Is.EqualTo(1));

            counter.Restore(0);
            child = water.CaptureNativeWaterRecord();
            child.Info.RawParameters[1] = 1f;
            child.Info.Parameters[1] = 1;
            Get<SceneStateManager>().SetNativeWaterState(scene.GetSceneInfo(), 3, child);
            scene.RestoreObjectState(3, restoreCheckpointObjects: true);
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            scene.TickScriptObjectMovements(100f, 0d);
            Assert.That(counter.Value, Is.Zero, "Elapsed time cannot finish zero-speed/nonzero-distance motion.");
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start));
            AssertQaAudioMuted();
        }
    }
}
#endif

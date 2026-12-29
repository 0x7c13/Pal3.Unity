// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Primitives;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MechanismPlayTests : PlayTestBase
    {
        private static void NativeWaterCommandsAssertLiveMirror(GameScene scene, WaterSurfaceObject water)
        {
            SceneObjectStateOverride saved = ObjectMovementSaved(scene, water.ObjectInfo.Id);
            Assert.That(saved.NativeWaterRecord, Is.Not.Null);
            Assert.That(saved.GameBoxPosition, Is.EqualTo(water.ObjectInfo.GameBoxPosition));
            Assert.That(saved.NativeWaterRecord.Info.GameBoxPosition, Is.EqualTo(water.ObjectInfo.GameBoxPosition),
                "The later Common position writer must update the complete checkpoint child as well as its scalar cache.");
            Assert.That(saved.ScriptMoved, Is.EqualTo(water.ObjectInfo.ScriptMoved));
            Assert.That(saved.NativeWaterRecord.Info.ScriptMoved, Is.EqualTo(water.ObjectInfo.ScriptMoved));
            Assert.That(saved.ScriptActivated, Is.EqualTo(water.ObjectInfo.ScriptActivated));
            Assert.That(saved.NativeWaterRecord.Info.InitActive, Is.EqualTo(water.ObjectInfo.InitActive));
            Assert.That(saved.IsActivated, Is.EqualTo(water.IsActivated));
            Assert.That(saved.NativeWaterRecord.InteractionState, Is.EqualTo(water.NativeInteractionState));
        }

        private static void NativeWaterCommandsAssertCheckpoint(GameScene scene, WaterSurfaceObject water)
        {
            // Check before CaptureSnapshot: its fresh live sampling must not
            // hide an already divergent Common scalar/complete-child cache.
            NativeWaterCommandsAssertLiveMirror(scene, water);
            SaveManager saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That((bool)Call(saves, "ValidateSnapshot", snapshot), Is.True,
                "A real checkpoint capture of simultaneous water/Common work must pass the actual save validator.");
            SavedSceneObject row = snapshot.World.Single(item => item.Id == water.ObjectInfo.Id &&
                item.City.Equals("m17", StringComparison.OrdinalIgnoreCase) && item.Scene == "2");
            Assert.That(row.State.NativeWaterRecord, Is.Not.Null);
            Assert.That(row.State.NativeWaterRecord.Info.GameBoxPosition, Is.EqualTo(water.ObjectInfo.GameBoxPosition));
            Assert.That(row.State.GameBoxPosition, Is.EqualTo(water.ObjectInfo.GameBoxPosition));
            Assert.That(row.State.NativeWaterRecord.InteractionState, Is.EqualTo(water.NativeInteractionState));
            Assert.That(snapshot.NativeWater53Count, Is.EqualTo(Get<SceneStateManager>().NativeWater53.Value));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterRealPol87WaitsForCanonicalSubStateWhile187DoesNotApply()
        {
            // Includes Boot and remains installed through every scope cleanup.
            using var errors = new NativeWaterUnexpectedErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var globals = new GhostAiFrameGlobals();
            using var world = new NativeChestAllocationWorldScope();
            using var paused = new Native17PausedWorld();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            Assert.That(water.ModelType, Is.EqualTo(SceneObjectModelType.PolModel));
            Assert.That(water.GetPolyModelRenderer(), Is.Not.Null);
            Assert.That(water.GetCvdModelRenderer(), Is.Null);
            Assert.That(water.ScriptMovementSpecialState, Is.Zero);
            GameBoxVector3 start = water.ObjectInfo.GameBoxPosition;

            using (var probe = new Native17ScriptProbe())
            using (var script = new Native17ScriptScope(187, 3))
            {
                script.Poll();
                Assert.That(probe.Marked, Is.True,
                    "Actual SCE187 excludes a type53 POL and reaches the following real SCE13 in the same poll.");
                Assert.That(water.ScriptMovementSpecialState, Is.Zero);
                Assert.That(water.HasNativeWaterMotion, Is.False);
            }

            using (var probe = new Native17ScriptProbe())
            using (var script = new Native17ScriptScope(87, 3))
            {
                script.Poll();
                script.Poll();
                scene.TickScriptObjectMovements(100f, 100d);
                script.Poll();
                Assert.That(probe.Marked, Is.False,
                    "POL87 still owns an actual object-state waiter: elapsed model time cannot complete Sub.state0.");
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.EqualTo(1));
                Assert.That(water.ScriptMovementSpecialState, Is.Zero);
                Assert.That(water.ObjectInfo.GameBoxPosition, Is.EqualTo(start));
                Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Zero);

                // Controlled full native-record restore on the SAME live
                // allocation. Replacing the object would release the waiter
                // through its owner-reference guard and fail to test Sub.
                NativeSceneObjectRecord child = water.CaptureNativeWaterRecord();
                child.SubObject[0x1C] = 7;
                water.RestoreNativeWaterRecord(child);
                Assert.That(scene.GetSceneObject(3), Is.SameAs(water));
                Assert.That(water.ScriptMovementSpecialState, Is.EqualTo(7));
                Assert.That(water.CaptureNativeWaterRecord().SubObject[0x1C], Is.EqualTo(7));
                script.Poll();
                Assert.That(probe.Marked, Is.False, "The first false native query only removes its waiter.");
                script.Poll();
                Assert.That(probe.Marked, Is.True, "The following real script update resumes SCE13.");
                Assert.That(water.GetCvdModelRenderer(), Is.Null, "No synthetic CVD completion was supplied.");
                Assert.That(water.HasNativeWaterMotion, Is.False);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterReal124And90KeepNativeBeforeCommonOrderAndHiddenPauseInValidCheckpoints()
        {
            using var errors = new NativeWaterUnexpectedErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var globals = new GhostAiFrameGlobals();
            using var world = new NativeChestAllocationWorldScope();
            using var paused = new Native17PausedWorld();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            GameBoxVector3 start = water.ObjectInfo.GameBoxPosition;
            byte times = water.ObjectInfo.Times;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(3, 8, 0, 0, 4f));
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            Assert.That(water.HasPendingScriptMovement, Is.True);
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.ScriptMoved, Is.EqualTo(1u));
            Assert.That(water.ObjectInfo.GameBoxPosition, Is.EqualTo(start), "Both commands enqueue without a position callback.");

            scene.TickScriptObjectMovements(2f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.X - start.X, Is.EqualTo(4f).Within(.001f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start.Y).Within(.0001f),
                "Native action first lowers Y by8GB, then half-duration Common overwrites Y with its issue-time anchor.");
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Zero);
            NativeWaterCommandsAssertCheckpoint(scene, water);

            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 0));
            scene.TickScriptObjectMovements(1f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.X - start.X, Is.EqualTo(4f).Within(.001f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start.Y - 4f).Within(.0001f),
                "Hidden native water work advances, but Common does not advance or overwrite this callback.");
            scene.TickScriptObjectMovements(1f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.X - start.X, Is.EqualTo(4f).Within(.001f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start.Y - 8f).Within(.0001f));
            Assert.That(water.IsActivated, Is.False);
            Assert.That(water.HasPendingScriptMovement && water.HasNativeWaterMotion, Is.True);
            Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Zero);
            NativeWaterCommandsAssertCheckpoint(scene, water);

            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 1));
            scene.TickScriptObjectMovements(1f, 0d);
            // Independent cosine endpoint: after2 active seconds +1 resumed
            // second, r=(1-cos(3pi/4))/2=(2+sqrt(2))/4.
            const double resumedX = 6.8284271247461903d;
            Assert.That(water.ObjectInfo.GameBoxPosition.X - start.X, Is.EqualTo(resumedX).Within(.001d),
                "Hidden callbacks cannot consume either of the remaining Common seconds.");
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start.Y).Within(.0001f));
            Assert.That(water.HasPendingScriptMovement, Is.True);
            NativeWaterCommandsAssertCheckpoint(scene, water);

            scene.TickScriptObjectMovements(1f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.X - start.X, Is.EqualTo(8f).Within(.001f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start.Y).Within(.0001f));
            Assert.That(water.HasPendingScriptMovement, Is.False);
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Zero);
            Assert.That(water.ObjectInfo.Times, Is.EqualTo(times));
            Assert.That(water.ObjectInfo.ScriptMoved, Is.EqualTo(1u), "90, not water admission, owns the moved flag.");
            NativeWaterCommandsAssertCheckpoint(scene, water);
            AssertQaAudioMuted();
        }
    }
}
#endif

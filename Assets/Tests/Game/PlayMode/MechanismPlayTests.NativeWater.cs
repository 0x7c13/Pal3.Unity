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
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MechanismPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterRealHiddenLinkAdvancesRawDistanceAndPublishesExactlyAtTheTerminal()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new NativeWaterUnexpectedErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            NativeSceneCounterState counter = Get<SceneStateManager>().NativeWater53;
            float start = water.ObjectInfo.GameBoxPosition.Y;
            byte times = water.ObjectInfo.Times;
            uint moved = water.ObjectInfo.ScriptMoved;

            scene.Execute(new SceneActivateObjectCommand(3, 0));
            Assert.That(water.IsActivated, Is.False);
            NativeWaterDispatchRealLink(scene);
            Assert.That(water.IsActivated, Is.False, "LinkObject must not replace hidden admission with85/show.");
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(counter.Value, Is.Zero, "Admission and sound dispatch are not the completion event.");
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start));

            scene.TickScriptObjectMovements(0f, 0d);
            Assert.That(counter.Value, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.True);
            scene.TickScriptObjectMovements(2f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start - 8f).Within(0.00001f));
            Assert.That(counter.Value, Is.Zero);
            scene.TickScriptObjectMovements(10f, 0d);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start - 20f).Within(0.00001f));
            Assert.That(counter.Value, Is.EqualTo(1));
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(water.IsActivated, Is.False);
            Assert.That(water.ObjectInfo.Times, Is.EqualTo(times), "Native type53 does not decrement Times.");
            Assert.That(water.ObjectInfo.ScriptMoved, Is.EqualTo(moved));
            scene.TickScriptObjectMovements(100f, 0d);
            Assert.That(counter.Value, Is.EqualTo(1), "A finished action cannot publish twice.");
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m17", "2", 3, out var saved), Is.True);
            Assert.That(saved.NativeWaterRecord.InteractionState, Is.Zero);
            Assert.That(saved.NativeWaterRecord.Info.GameBoxPosition.Y, Is.EqualTo(water.ObjectInfo.GameBoxPosition.Y));

            // Controlled process/Times inputs on the same real hidden water;
            // the actual124 adapter and motion terminal must own the wrap.
            counter.Restore(int.MaxValue);
            var updatedInfo = water.ObjectInfo;
            updatedInfo.Times = 1;
            water.ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.HasNativeWaterMotion, Is.True);
            Assert.That(water.IsActivated, Is.False);
            Assert.That(counter.Value, Is.EqualTo(int.MaxValue));
            scene.TickScriptObjectMovements(10f, 0d);
            Assert.That(counter.Value, Is.EqualTo(int.MinValue));
            Assert.That(water.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(start - 40f).Within(0.00001f));
            scene.TickScriptObjectMovements(0f, 0d);
            Assert.That(counter.Value, Is.EqualTo(int.MinValue));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterRealBusyRestoreDoesNotInventAQueueAndRemovedOwnerCannotPublish()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new NativeWaterUnexpectedErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            NativeSceneCounterState counter = Get<SceneStateManager>().NativeWater53;
            NativeWaterDispatchRealLink(scene);
            scene.TickScriptObjectMovements(1f, 0d);
            float pendingY = water.ObjectInfo.GameBoxPosition.Y;
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(counter.Value, Is.Zero);
            WaterSurfaceObject removed = water;

            scene.RestoreObjectState(3, restoreCheckpointObjects: true);
            water = scene.GetSceneObject(3) as WaterSurfaceObject;
            Assert.That(water, Is.Not.Null.And.Not.SameAs(removed));
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.HasNativeWaterMotion, Is.False,
                "An archive stores busy but not the action FIFO; OnLoad does not synthesize continuation.");
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(pendingY));
            scene.TickScriptObjectMovements(100f, 0d);
            removed.TickNativeWaterActions(scene, 100f);
            Assert.That(counter.Value, Is.Zero);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(pendingY));

            // Controlled valid full child on the real POL allocation: test the
            // saved-Info input and fractional p0 sign, not a natural ARC claim.
            NativeSceneObjectRecord child = water.CaptureNativeWaterRecord();
            child.InteractionState = 0;
            child.Info.RawParameters[0] = -0.25f;
            child.Info.RawParameters[1] = 1.25f;
            child.Info.Parameters[0] = 0;
            child.Info.Parameters[1] = 1;
            child.SubObject[0] = 0xEF;
            child.SubObject[1] = 0xBE;
            child.SubObject[2] = 0xAD;
            child.SubObject[3] = 0xDE;
            counter.Restore(3);
            Get<SceneStateManager>().SetNativeWaterState(scene.GetSceneInfo(), 3, child);
            scene.RestoreObjectState(3, restoreCheckpointObjects: true);
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(pendingY - 3.75f));
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(counter.Value, Is.EqualTo(3));
            Assert.That(water.CaptureNativeWaterRecord().SubObject, Is.EqualTo(child.SubObject));
            Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False,
                "Opaque archived geometry bytes must never replace the current actual POL renderer.");
            AssertQaAudioMuted();
        }
    }
}
#endif

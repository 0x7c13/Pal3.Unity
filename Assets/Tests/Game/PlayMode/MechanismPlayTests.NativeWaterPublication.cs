// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MechanismPlayTests : PlayTestBase
    {
        private static GameScene NativeWaterNoSaveTransition(string room)
        {
            GameScene scene = Get<SceneManager>().LoadScene("m17", room, saveCurrentScene: false);
            Call(Get<ScriptManager>(), "ClearScripts");
            return scene;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterNoSaveExitDiscardsTheLiveBusyChildAndPreservesAnyOlderPublishedRecord()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new NativeWaterUnexpectedErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            var state = Get<SceneStateManager>();
            NativeSceneCounterState counter = state.NativeWater53;
            float authoredY = water.ObjectInfo.GameBoxPosition.Y;

            NativeWaterDispatchRealLink(scene);
            scene.TickScriptObjectMovements(1f, 0d);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(authoredY - 4f).Within(0.00001f));
            Assert.That(state.TryGetSceneObjectStateOverride("m17", "2", 3, out var eager), Is.True);
            Assert.That(eager.NativeWaterRecord.InteractionState, Is.EqualTo(1),
                "The live checkpoint cache exists; this negative must not pass merely by deleting its producer.");
            NativeWaterNoSaveTransition("3");
            Assert.That(state.NativeArchiveQueries.Lookup("m17", "2", 3).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(state.TryGetSceneObjectStateOverride("m17", "2", 3, out var discarded), Is.False,
                "A no-save exit must not retain an unpublished off-room water child in later slot World data.");
            scene = NativeWaterNoSaveTransition("2");
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(authoredY));
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(counter.Value, Is.Zero);

            // A real save-enabled transition now publishes the completed child.
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            scene.TickScriptObjectMovements(10f, 0d);
            Assert.That(counter.Value, Is.EqualTo(1));
            float publishedY = water.ObjectInfo.GameBoxPosition.Y;
            Get<SceneManager>().LoadScene("m17", "3", saveCurrentScene: true);
            Call(Get<ScriptManager>(), "ClearScripts");
            NativeArchiveQueryResult published = state.NativeArchiveQueries.Lookup("m17", "2", 3);
            Assert.That(published.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(published.Record.RuntimeRecord, Is.Not.Null);
            Assert.That(published.Record.RuntimeRecord.Info.GameBoxPosition.Y, Is.EqualTo(publishedY));
            Assert.That(published.Record.RuntimeRecord.InteractionState, Is.Zero);

            scene = NativeWaterNoSaveTransition("2");
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            float restoredY = water.ObjectInfo.GameBoxPosition.Y;
            Assert.That(restoredY, Is.EqualTo(publishedY - 20f));
            Assert.That(counter.Value, Is.EqualTo(1));
            scene.RestoreObjectState(3);
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(restoredY),
                "Normal object rebuild reads the published raw Y, not its already projected live checkpoint.");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            scene.TickScriptObjectMovements(1f, 0d);
            Assert.That(water.NativeInteractionState, Is.EqualTo(1));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(restoredY - 4f).Within(0.00001f));
            NativeWaterNoSaveTransition("3");
            Assert.That(state.TryGetSceneObjectStateOverride("m17", "2", 3, out var previousPublished), Is.True);
            Assert.That(previousPublished.NativeWaterRecord.Info.GameBoxPosition.Y, Is.EqualTo(publishedY));
            Assert.That(previousPublished.NativeWaterRecord.InteractionState, Is.Zero);
            scene = NativeWaterNoSaveTransition("2");
            water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(restoredY));
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(counter.Value, Is.EqualTo(1));
            Assert.That(state.NativeArchiveQueries.Lookup("m17", "2", 3).Record.RuntimeRecord.Info.GameBoxPosition.Y,
                Is.EqualTo(publishedY), "Neither reading nor no-save departure republishes the eagerly captured live child.");
            AssertQaAudioMuted();
        }
    }
}
#endif

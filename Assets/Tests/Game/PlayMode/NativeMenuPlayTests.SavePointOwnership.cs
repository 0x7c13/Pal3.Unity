// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
#if PAL3
    using OwnershipMap = GamePlay.Pal3SceneNavigationMap;
    using OwnershipSnapshot = GamePlay.Pal3SceneNavigationMap.ObjectSnapshot;
#elif PAL3A
    using OwnershipMap = GameSystems.Minimap.NativeMinimapObjectMap;
    using OwnershipSnapshot = GameSystems.Minimap.NativeMinimapObjectMap.ObjectSnapshot;
#endif

    public sealed partial class NativeMenuPlayTests
    {
        private static OwnershipMap SavingPointOwnershipMap(GameScene scene)
        {
#if PAL3
            return Get<MinimapManager>().GetInteractionNavigationMap(scene);
#elif PAL3A
            return Get<MinimapManager>().GetInteractionObjectMap(scene);
#endif
        }

        private static OwnershipSnapshot SavingPointOwnerSnapshot(OwnershipMap map, int allocation) =>
            ((OwnershipSnapshot[])Field(map, "_snapshots"))[allocation];

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointOwnershipFormalMoveHideShowRetainsPoseWithAndWithoutAnIntermediateSample()
        {
            yield return BootAndEnter();
            foreach (bool sampleMoveBeforeHide in new[] { false, true })
            {
                GameScene scene = LoadSavingPointScene();
                // Keep this command/capture fixture independent of a nearby
                // authored enemy initiating an unrelated battle while we wait.
                foreach (var actor in scene.GetAllActors().Values.Where(value => value.Info.Type == ActorType.CombatNpc))
                    Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
                OwnershipMap map = SavingPointOwnershipMap(scene);
                Assert.That(map, Is.Not.Null);
                ScnObjectInfo[] authored = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                    Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(
                        scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos;
                SavingPointObject point = scene.GetAllSceneObjects().Values.OfType<SavingPointObject>()
                    .First(value => value.IsActivated &&
                        map.GetOwner(value.ObjectInfo.LayerIndex,
                            scene.GetTilemap().GetTilePosition(value.GetGameEntity().Transform.Position, value.ObjectInfo.LayerIndex).x,
                            scene.GetTilemap().GetTilePosition(value.GetGameEntity().Transform.Position, value.ObjectInfo.LayerIndex).y) ==
                        Array.FindIndex(authored, info => info.Id == value.ObjectInfo.Id));
                int allocation = Array.FindIndex(authored, info => info.Id == point.ObjectInfo.Id);
                int layer = point.ObjectInfo.LayerIndex;
                var nav = scene.GetTilemap().GetLayer(layer);
                Vector3 originalPosition = point.GetGameEntity().Transform.Position;
                Vector2Int originalTile = scene.GetTilemap().GetTilePosition(originalPosition, layer);
                int destination = Enumerable.Range(0, nav.Tiles.Length).First(index =>
                    nav.Tiles[index].DistanceToNearestObstacle > 1 &&
                    map.GetOwner(layer, index % nav.Width, index / nav.Width) == -1 &&
                    (new Vector2Int(index % nav.Width, index / nav.Width) - originalTile).sqrMagnitude > 400);
                Vector2Int destinationTile = new(destination % nav.Width, destination / nav.Width);
                Vector3 target = scene.GetTilemap().GetWorldPosition(destinationTile, layer);
                target.y = originalPosition.y;
                GameBoxVector3 delta = (target - originalPosition).ToGameBoxPosition();
                GameBoxVector3 anchor = authored[allocation].GameBoxPosition;
                // Both branches use the positive duration present in shipped
                // scripts. Only one explicitly samples the map before hiding.
                Pal3.Instance.Execute(new SceneMoveObjectCommand(point.ObjectInfo.Id, delta.X, delta.Y, delta.Z,
                    .04f));
                yield return Wait(() => Vector3.Distance(point.GetGameEntity().Transform.Position, target) < .001f,
                    "formal scene-object move completion");
                Vector3 moved = point.GetGameEntity().Transform.Position;
                Quaternion movedRotation = point.GetGameEntity().Transform.Rotation;
                string movedModel = point.ModelFileVirtualPath;
                Assert.That(Vector3.Distance(moved, target), Is.LessThan(.001f));
                Assert.That(GameBoxVector3.Distance(point.ObjectInfo.GameBoxPosition, target.ToGameBoxPosition()),
                    Is.LessThan(.01f), "The native savepos state follows the moving render position.");
                Assert.That(authored[allocation].GameBoxPosition, Is.EqualTo(anchor),
                    "Moving a runtime object must not mutate the shared SCN resource.");
                int[][] beforeHide = null;
                if (sampleMoveBeforeHide)
                {
                    map.Refresh();
                    beforeHide = ((int[][])Field(map, "_owners")).Select(values => (int[])values.Clone()).ToArray();
                }
                Pal3.Instance.Execute(new SceneActivateObjectCommand(point.ObjectInfo.Id, 0));
                Assert.That(point.IsActivated, Is.False);
                Assert.That(point.GetGameEntity(), Is.Null);
                Assert.That(point.RetainedRuntimePose.HasValue, Is.True);
                Assert.That(Vector3.Distance(point.RetainedRuntimePose.Value.Position, moved), Is.LessThan(.001f));
                map.Refresh();
                OwnershipSnapshot hidden = SavingPointOwnerSnapshot(map, allocation);
                GameBoxVector3 expected = moved.ToGameBoxPosition();
                Assert.That(Vector3.Distance(hidden.Position, new Vector3(expected.X, expected.Y, expected.Z)), Is.LessThan(.01f));
                Assert.That(hidden.Active, Is.False);
                Assert.That(map.GetOwner(layer, destinationTile.x, destinationTile.y), Is.EqualTo(allocation));
                Assert.That(map.GetOwner(layer, originalTile.x, originalTile.y), Is.EqualTo(-1));
                if (beforeHide != null)
                {
                    var afterHide = (int[][])Field(map, "_owners");
                    for (int i = 0; i < beforeHide.Length; i++)
                        CollectionAssert.AreEqual(beforeHide[i], afterHide[i],
                            "Hiding a sampled owner changes active state, not its retained footprint.");
                }
                Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName,
                    scene.GetSceneInfo().SceneName, point.ObjectInfo.Id, out var saved), Is.True);
                Assert.That(saved.GameBoxPosition.HasValue, Is.True);
                Assert.That(GameBoxVector3.Distance(saved.GameBoxPosition.Value, expected), Is.LessThan(.01f));
                Assert.That(saved.IsActivated, Is.False);
#if PAL3
                Assert.That(map.CanGoTile(layer, destinationTile.x, destinationTile.y), Is.True,
                    "PAL3 ordinary movement ignores a hidden owner and keeps NAV passability.");
#elif PAL3A
                byte distance = nav.Tiles[destination].DistanceToNearestObstacle;
                Assert.That(map.CanGoMovementTile(layer, destinationTile.x, destinationTile.y, distance), Is.True);
                Assert.That(map.CanGoTile(layer, destinationTile.x, destinationTile.y, -1, distance), Is.False,
                    "PAL3A's preflight query still considers hidden blocking owners.");
                Assert.That(map.CanGoTile(layer, destinationTile.x, destinationTile.y, point.ObjectInfo.Id, distance), Is.True);
#endif
                int[][] hiddenOwners = ((int[][])Field(map, "_owners")).Select(values => (int[])values.Clone()).ToArray();
                Pal3.Instance.Execute(new SceneActivateObjectCommand(point.ObjectInfo.Id, 1));
                Assert.That(point.IsActivated, Is.True);
                Assert.That(Vector3.Distance(point.GetGameEntity().Transform.Position, moved), Is.LessThan(.001f));
                Assert.That(Quaternion.Angle(point.GetGameEntity().Transform.Rotation, movedRotation), Is.LessThan(.001f));
                Assert.That(point.ModelFileVirtualPath, Is.EqualTo(movedModel));
                map.Refresh();
                var shownOwners = (int[][])Field(map, "_owners");
                for (int i = 0; i < hiddenOwners.Length; i++)
                    CollectionAssert.AreEqual(hiddenOwners[i], shownOwners[i], "Showing retains the same ownership geometry.");
                Assert.That(SavingPointOwnerSnapshot(map, allocation).Active, Is.True);
                Assert.That(GameBoxVector3.Distance(point.ObjectInfo.GameBoxPosition, expected), Is.LessThan(.01f));

                // Repeated show on an already active object must not replay the
                // previous hidden pose after a subsequent legitimate move.
                var shownEntity = point.GetGameEntity();
                Pal3.Instance.Execute(new SceneMoveObjectCommand(point.ObjectInfo.Id, 12f, 0f, 0f, .04f));
                Vector3 nextPosition = moved + new GameBoxVector3(12f, 0f, 0f).ToUnityPosition();
                yield return Wait(() => Vector3.Distance(shownEntity.Transform.Position, nextPosition) < .001f,
                    "second formal scene-object move completion");
                Vector3 latest = shownEntity.Transform.Position;
                map.Refresh();
                Pal3.Instance.Execute(new SceneActivateObjectCommand(point.ObjectInfo.Id, 1));
                Assert.That(point.GetGameEntity(), Is.SameAs(shownEntity));
                Assert.That(Vector3.Distance(shownEntity.Transform.Position, latest), Is.LessThan(.001f));
                Assert.That(Vector3.Distance(shownEntity.Transform.Position, moved), Is.GreaterThan(.1f));
                Assert.That(map.Refresh(), Is.False);
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointOwnershipDisplayRestoresAfterPlatformInitializationButDirectStateRebuildUsesItsAnchor()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m22", "3");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m05", "4");
#endif
            Call(Get<Script.ScriptManager>(), "ClearScripts");
            foreach (var actor in scene.GetAllActors().Values.Where(value => value.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            LiftingPlatformObject platform = scene.GetAllSceneObjects().Values.OfType<LiftingPlatformObject>().First();
            if (!platform.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(platform.ObjectInfo.Id, 1));
            var resources = Get<GameResourceProvider>();
            OwnershipMap map = SavingPointOwnershipMap(scene);
            var authored = (ScnObjectInfo[])Field(map, "_authored");
            int allocation = Array.FindIndex(authored, info => info.Id == platform.ObjectInfo.Id);
            GameBoxVector3 anchor = authored[allocation].GameBoxPosition;
            string model = platform.ModelFileVirtualPath;
            // Controlled completed-upper-state fixture, followed by a real
            // script move. It does not claim a natural full mechanism solution.
#if PAL3
            var updatedInfo = platform.ObjectInfo;
            updatedInfo.SwitchState = 1;
            platform.ObjectInfo = updatedInfo;
#elif PAL3A
            platform.ScriptMovementSpecialState = 2;
#endif
            Call(platform, "MarkNonBlocking");
            Vector3 upper = platform.GetGameEntity().Transform.Position;
            upper.y = ((float)platform.ObjectInfo.Parameters[0]).ToUnityYPosition();
            platform.GetGameEntity().Transform.Position = upper;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(platform.ObjectInfo.Id, 240f, 60f, 240f, .04f));
            Vector3 expected = upper + new GameBoxVector3(240f, 60f, 240f).ToUnityPosition();
            yield return Wait(() => Vector3.Distance(platform.GetGameEntity().Transform.Position, expected) < .001f,
                "platform script move completion");
            Quaternion rotation = Quaternion.Euler(13f, 29f, 7f);
            platform.GetGameEntity().Transform.Rotation = rotation;
            map.Refresh();
            OwnershipSnapshot before = SavingPointOwnerSnapshot(map, allocation);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(platform.ObjectInfo.Id, 0));
            map.Refresh();
            int[][] hiddenOwners = ((int[][])Field(map, "_owners")).Select(values => (int[])values.Clone()).ToArray();
            Pal3.Instance.Execute(new SceneActivateObjectCommand(platform.ObjectInfo.Id, 1));
            Assert.That(Vector3.Distance(platform.GetGameEntity().Transform.Position, expected), Is.LessThan(.001f),
                "The subclass's initial upper Y must not replace a later script-moved display pose.");
            Assert.That(Quaternion.Angle(platform.GetGameEntity().Transform.Rotation, rotation), Is.LessThan(.001f));
            Assert.That(platform.ModelFileVirtualPath, Is.EqualTo(model));
            map.Refresh();
            OwnershipSnapshot shown = SavingPointOwnerSnapshot(map, allocation);
            Assert.That(shown.Position, Is.EqualTo(before.Position));
            Assert.That(shown.Rotation, Is.EqualTo(before.Rotation));
            var shownOwners = (int[][])Field(map, "_owners");
            for (int i = 0; i < hiddenOwners.Length; i++)
                CollectionAssert.AreEqual(hiddenOwners[i], shownOwners[i]);
            GameBoxVector3 movedAnchor = expected.ToGameBoxPosition();
            Assert.That(GameBoxVector3.Distance(platform.ObjectInfo.GameBoxPosition, movedAnchor), Is.LessThan(.01f));
            Assert.That(authored[allocation].GameBoxPosition, Is.EqualTo(anchor));

            // Direct subclass state reconstruction is an explicit action, not
            // opcode85 display restoration, and uses the current saved anchor.
            platform.Deactivate();
            platform.Activate(resources, Core.Primitives.Color.White);
            Vector3 direct = platform.GetGameEntity().Transform.Position;
            Vector3 initial = movedAnchor.ToUnityPosition();
            Assert.That(direct.x, Is.EqualTo(initial.x).Within(.001f));
            Assert.That(direct.z, Is.EqualTo(initial.z).Within(.001f));
#if PAL3
            bool upperState = platform.ObjectInfo.SwitchState == 1;
#elif PAL3A
            bool upperState = platform.ScriptMovementSpecialState == 2;
#endif
            float initialY = upperState
                ? ((float)platform.ObjectInfo.Parameters[0]).ToUnityYPosition() : initial.y;
            Assert.That(direct.y, Is.EqualTo(initialY).Within(.001f));
            Assert.That(GameBoxVector3.Distance(platform.ObjectInfo.GameBoxPosition, movedAnchor), Is.LessThan(.01f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointOwnershipProductionCaptureKeepsLastLiveRotationAndModelAcrossVisibilityToggle()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            OwnershipMap map = SavingPointOwnershipMap(scene);
            var authored = (ScnObjectInfo[])Field(map, "_authored");
            SceneObject target = scene.GetAllSceneObjects().Values.First(value => value.IsActivated &&
                !string.IsNullOrEmpty(value.ModelFileVirtualPath) && value.GetGameEntity() != null);
            int allocation = Array.FindIndex(authored, info => info.Id == target.ObjectInfo.Id);
            Assert.That(allocation, Is.GreaterThanOrEqualTo(0));
            GameBoxVector3 anchor = authored[allocation].GameBoxPosition;
            float originalRotation = target.ObjectInfo.GameBoxYRotation;
            string path = target.ModelFileVirtualPath;
            Vector3 destination = target.GetGameEntity().Transform.Position +
                new GameBoxVector3(240f, 0f, 240f).ToUnityPosition();
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 240f, 0f, 240f, .04f));
            yield return Wait(() => Vector3.Distance(target.GetGameEntity().Transform.Position, destination) < .001f,
                "capture fixture formal scene-object move completion");
            // Controlled live rotation exercises production Capture; it is not
            // represented as a natural original-script rotation or playthrough.
            target.GetGameEntity().Transform.Rotation = Quaternion.Euler(17f, 41f, 9f);
            map.Refresh();
            OwnershipSnapshot before = SavingPointOwnerSnapshot(map, allocation);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            map.Refresh();
            OwnershipSnapshot after = SavingPointOwnerSnapshot(map, allocation);
            Assert.That(after.Position, Is.EqualTo(before.Position));
            Assert.That(after.Rotation, Is.EqualTo(before.Rotation));
            Assert.That(after.ModelPath, Is.EqualTo(path));
            Assert.That(after.Active, Is.False);
            Assert.That(GameBoxVector3.Distance(target.ObjectInfo.GameBoxPosition, destination.ToGameBoxPosition()),
                Is.LessThan(.01f));
            Assert.That(authored[allocation].GameBoxPosition, Is.EqualTo(anchor));
            Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(originalRotation));
            Assert.That(target.RetainedRuntimePose.Value.ModelPath, Is.EqualTo(path));
            Assert.That(map.Refresh(), Is.False, "A hidden retained pose is stable on subsequent samples.");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            map.Refresh();
            OwnershipSnapshot shown = SavingPointOwnerSnapshot(map, allocation);
            Assert.That(shown.Position, Is.EqualTo(before.Position));
            Assert.That(shown.Rotation, Is.EqualTo(before.Rotation));
            Assert.That(shown.ModelPath, Is.EqualTo(path));
            Assert.That(shown.Active, Is.True);
            Assert.That(target.ModelFileVirtualPath, Is.EqualTo(path));
            Assert.That(GameBoxVector3.Distance(target.ObjectInfo.GameBoxPosition, destination.ToGameBoxPosition()),
                Is.LessThan(.01f));
            Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(originalRotation));
            AssertQaAudioMuted();
        }
    }
}

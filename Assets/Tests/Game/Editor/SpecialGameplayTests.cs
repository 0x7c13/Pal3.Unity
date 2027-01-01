// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Constants;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.DataReader.Sce;
    using Core.FileSystem;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;

    public sealed class SpecialGameplayTests
    {
        [Test]
        public void CatalogueKeepsFirstDefeatOrderAndAppendsAfterRemoval()
        {
            var state = new State.SavedBattleProgress();
            state.RecordMonsters(new[] { 7423, 7412, 7401, 7412 });
            Assert.That(state.DefeatedMonsters, Is.EqualTo(new[] { 7423, 7412, 7401 }));
            state.DefeatedMonsters.Remove(7412);
            state.RecordMonster(7412);
            var saved = JsonConvert.DeserializeObject<State.SavedBattleProgress>(JsonConvert.SerializeObject(state.Copy()));
            Assert.That(saved.DefeatedMonsters, Is.EqualTo(new[] { 7423, 7401, 7412 }));
            var actors = new Dictionary<int, CombatActorInfo>
            {
                [7401] = new() { Id = 7401, Type = CombatActorType.Monster },
                [7412] = new() { Id = 7412, Type = CombatActorType.Monster },
                [7423] = new() { Id = 7423, Type = CombatActorType.Monster },
            };
            Assert.That(CraftingManager.CatalogueEntries(saved.DefeatedMonsters, actors).Select(actor => (int)actor.Id),
                Is.EqualTo(new[] { 7423, 7401, 7412 }));
            saved.DefeatedMonsters.Add(7401);
            Assert.That(saved.IsValid(), Is.False);
        }

#if PAL3
        [Test]
        public void ComboRecordsSurviveSlotCopiesAndRequireANewerSaveLayout()
        {
            var battle = JsonConvert.DeserializeObject<State.SavedBattleProgress>("{}");
            var save = new State.GameSaveSnapshot { City = "m01", Scene = "2", Battle = battle };
            Assert.That(battle.CombinedAttackFlags, Is.Zero);
            Assert.That(save.Version, Is.EqualTo(State.GameSaveSnapshot.CurrentVersion));
            Assert.That(JsonConvert.SerializeObject(save), Does.Not.Contain(nameof(battle.CombinedAttackFlags)));

            save.Version = State.GameSaveSnapshot.CatalogueVersion;
            battle.CombinedAttackFlags = 513;
            save.Battle = battle.Copy();
            battle.CombinedAttackFlags = 0;
            var json = JsonConvert.SerializeObject(save);
            Assert.That((int)Newtonsoft.Json.Linq.JObject.Parse(json)[nameof(save.Version)], Is.EqualTo(State.GameSaveSnapshot.ComboVersion));
            var loaded = JsonConvert.DeserializeObject<State.GameSaveSnapshot>(json);
            Assert.That(loaded.Version, Is.EqualTo(State.GameSaveSnapshot.ComboVersion));
            Assert.That(loaded.Battle.CombinedAttackFlags, Is.EqualTo(513u));
        }
#endif

        [Test]
        public void MonsterCatalogueSnapshotsAreIndependentAndOldSnapshotsStartEmpty()
        {
            var state = new State.SavedBattleProgress();
            Assert.That(state.DefeatedMonsters, Is.Empty);
            state.DefeatedMonsters.Add(501);
            var copy = state.Copy();
            copy.DefeatedMonsters.Add(502);
            Assert.That(state.DefeatedMonsters, Is.EquivalentTo(new[] { 501 }));
            Assert.That(copy.IsValid(), Is.True);
            copy.DefeatedMonsters.Add(-1);
            Assert.That(copy.IsValid(), Is.False);
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<State.SavedBattleProgress>("{}");
            Assert.That(old.DefeatedMonsters, Is.Empty);
            Assert.That(old.IsValid(), Is.True);
        }

        [Test]
        public void PreviousV2BattleProgressAcceptsRegularSavesAndRejectsStoryPreviews()
        {
            var settings = new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error };
            var regular = JsonConvert.DeserializeObject<State.SavedBattleProgress>("{\"StoryPreview\":false}", settings);
            var preview = JsonConvert.DeserializeObject<State.SavedBattleProgress>("{\"StoryPreview\":true}", settings);

            Assert.That(regular.IsValid(), Is.True);
            Assert.That(preview.IsValid(), Is.False);
            Assert.That(JsonConvert.SerializeObject(regular.Copy()), Does.Not.Contain("StoryPreview"));
        }

        [Test]
        public void OriginalMonsterCatalogueConsumesOnlyItsCountedDwordTable()
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true))
            {
                writer.Write(3);
                writer.Write(501);
                writer.Write(502);
                writer.Write(501);
                writer.Write(0x12345678);
            }
            ReadOnlySpan<byte> data = bytes.ToArray();
            var monsters = State.OriginalSaveImporter.ReadOriginalMonsterCatalogue(ref data);
            Assert.That(monsters, Is.EquivalentTo(new[] { 501, 502 }));
            Assert.That(data.Length, Is.EqualTo(4));
            Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data), Is.EqualTo(0x12345678));
        }

        [Test]
        public void RepeatedIngredientsRequireTheEntireStackBeforeAnyConsumption()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [6205] = new(),
                [6206] = new(),
                [6208] = new(),
            });
            inventory.TryAdd(6206, 2);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6208), true), Is.False);
            Assert.That(inventory.GetQuantity(6206), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6208), Is.Zero);
            inventory.TryAdd(6206, 1);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6208), true), Is.True);
            Assert.That(inventory.GetQuantity(6206), Is.Zero);
            Assert.That(inventory.GetQuantity(6208), Is.EqualTo(1));
        }

        [Test]
        public void CraftingFailureConsumesMaterialsAndNeverCreatesTheProduct()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6201] = new(), [6202] = new() });
            inventory.TryAdd(6201, 3);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6202), false), Is.True);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6202), Is.Zero);
        }

        [Test]
        public void FullProductStackDoesNotConsumeIngredients()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6201] = new(), [6202] = new() });
            inventory.TryAdd(6201, 2);
            inventory.TryAdd(6202, int.MaxValue);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6202), true), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
        }

        [Test]
        public void ProgressCopiesKeepLearnedRecipesAndDoNotShareMutablePractice()
        {
            var state = new SpecialGameplayState { Compose = new() { [0] = new() { [6202] = 7 } } };
            SpecialGameplayState copy = state.Copy();
            copy.Compose[0][6202] = 9;
            Assert.That(state.Compose[0][6202], Is.EqualTo(7));
            Assert.That(state.IsValid(), Is.True);
            Assert.That(CraftingRules.SuccessChance(0, 6202, 7), Is.EqualTo(67));
            state.Compose[0][6202] = -1;
            Assert.That(state.IsValid(), Is.False);
        }

        [Test]
        public void MinigameControlLockSurvivesInputEnablementAndResetReleasesIt()
        {
            using var player = new GamePlay.PlayerActorManager();
            var owner = Guid.NewGuid();
            player.AddControlLocker(owner);
            player.Execute(new Core.Command.SceCommands.PlayerEnableInputCommand(1));
            player.Execute(new Core.Command.SceCommands.ActorEnablePlayerControlCommand(0));
            Assert.That(player.IsPlayerInputEnabled(), Is.True);
            Assert.That(player.IsPlayerActorControlEnabled(), Is.False);
            player.RemoveControlLocker(owner);
            Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
            player.AddControlLocker(owner);
            player.Execute(new ResetGameStateCommand());
            Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
            Assert.That(player.IsPlayerInputEnabled(), Is.False);
        }

        [Test, Category("LocalGameData")]
        public void RealRecipesConsumeAuthoredMaterialsAndGrantEquippableOrUsableProducts()
        {
            CpkFileSystem files = OpenData();
            using var input = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + GameConstants.AppName + "_Softstar.gdb"));
            GdbFile database = new GdbFileReader().Read(input, 936);
            CraftingRecipe[] recipes = CraftingRules.ReadRecipes(database.GameItemInfos).ToArray();
#if PAL3
            Assert.That(recipes.Length, Is.GreaterThan(10));
#elif PAL3A
            Assert.That(recipes.Length, Is.EqualTo(40));
#endif
            foreach (CraftingRecipe recipe in recipes)
            {
                using var inventory = new InventoryManager(database.GameItemInfos);
                foreach ((int id, int count) in recipe.Materials)
                    inventory.TryAdd(id, count);
                Assert.That(CraftingRules.TryCraft(inventory, recipe, true), Is.True, recipe.Id.ToString());
                Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(1), recipe.Id.ToString());
                foreach (int material in recipe.Materials.Keys)
                    Assert.That(inventory.GetQuantity(material), Is.Zero, recipe.Id.ToString());
            }
        }

#if PAL3
        [TestCase(2, 1, 1, 1)]
        [TestCase(-2, 1, -1, 1)]
        [TestCase(2, -1, 1, -1)]
        [TestCase(1, 2, 1, 1)]
        [TestCase(-1, -2, -1, -1)]
        public void GuardSightChecksNativeHalfIntegerCorners(int x, int y, int blockedX, int blockedY)
        {
            const int size = 5;
            var tiles = new Core.DataReader.Nav.NavTile[size * size];
            Array.Fill(tiles, new Core.DataReader.Nav.NavTile { DistanceToNearestObstacle = 2 });
            var layer = new Core.DataReader.Nav.NavLayer { Width = size, Height = size, Tiles = tiles };
            var map = new Scene.Tilemap(new Core.DataReader.Nav.NavFile(
                new[] { layer }, new[] { default(Core.DataReader.Nav.NavMeshData) }));
            var origin = new UnityEngine.Vector2Int(2, 2);
            var target = origin + new UnityEngine.Vector2Int(x, y);
            Assert.That(map.HasClearSight(0, origin, target, monster: false), Is.True);

            var blocked = origin + new UnityEngine.Vector2Int(blockedX, blockedY);
            tiles[blocked.x + blocked.y * size].DistanceToNearestObstacle = 1;
            Assert.That(map.HasClearSight(0, origin, target, monster: false), Is.False);
        }

        [Test]
        public void GuardPatrolSkipsSubToleranceLeadingWaypointWhilePreservingReverseEndpointsAndVerticalSteps()
        {
            UnityEngine.Vector3 yn15Guard11Init = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                new Core.Primitives.GameBoxVector3(-33.95f, 0f, -356.45f));
            UnityEngine.Vector3 yn15Guard11Wp0 = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                new Core.Primitives.GameBoxVector3(-33.94957f, 0f, -356.45306f));
            UnityEngine.Vector3 yn15Guard11Wp1 = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                new Core.Primitives.GameBoxVector3(-30.520687f, 0f, 8.703564f));

            Assert.That(Actor.Controllers.ActorMovementController.IsWithinWaypointArrivalTolerance(
                yn15Guard11Init, yn15Guard11Wp0), Is.True);
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(
                yn15Guard11Init, yn15Guard11Wp0), Is.True);
            Assert.That(Actor.Controllers.ActorMovementController.IsWithinWaypointArrivalTolerance(
                yn15Guard11Init, yn15Guard11Wp1), Is.False);
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(
                yn15Guard11Init, yn15Guard11Wp1), Is.False);

            // Intentional pure-vertical waypoint steps at the exact same XZ are preserved.
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(
                yn15Guard11Init, yn15Guard11Init + UnityEngine.Vector3.up), Is.False);
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(
                yn15Guard11Init, yn15Guard11Init), Is.True);

            var patrol = new Engine.Navigation.Path();
            patrol.SetPath(new[] { yn15Guard11Wp0, yn15Guard11Wp1 },
                MovementMode.Walk,
                Engine.Navigation.EndOfPathActionType.WaitAndReverse,
                ignoreObstacle: true);
            Assert.That(patrol.HasNextWayPoint(), Is.True);
            Assert.That(patrol.MoveToNextWayPoint(), Is.True);
            Assert.That(patrol.GetCurrentWayPoint(), Is.EqualTo(yn15Guard11Wp1));
            Assert.That(patrol.HasNextWayPoint(), Is.False);
            Assert.That(patrol.GetAllWayPoints(), Is.EqualTo(new[] { yn15Guard11Wp0, yn15Guard11Wp1 }));

            var single = new Engine.Navigation.Path();
            single.SetPath(new[] { yn15Guard11Wp0 },
                MovementMode.Walk,
                Engine.Navigation.EndOfPathActionType.Idle,
                ignoreObstacle: true);
            Assert.That(single.HasNextWayPoint(), Is.False);
        }

        [Test, Category("LocalGameData")]
        public void RealYn15Guard11SkipsLeadingWaypointAndChecksTheWallMarginOnTheWayToTheStairs()
        {
            CpkFileSystem files = OpenData();
            files.Mount(FileConstants.GetSceneCpkFileRelativePath("Q01.cpk"), 936);

            using var scnReader = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.GetScnFileVirtualPath("q01", "yn15")));
            Core.DataReader.Scn.ScnFile scn = new Core.DataReader.Scn.ScnFileReader().Read(scnReader, 936);

            using var navReader = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.GetNavFileVirtualPath("q01", "yn15")));
            Core.DataReader.Nav.NavFile nav = new Core.DataReader.Nav.NavFileReader().Read(navReader, 936);
            var tilemap = new Scene.Tilemap(nav);

            Core.DataReader.Scn.ScnNpcInfo guard11 = scn.NpcInfos.Single(npc =>
                npc.Id == 11 && npc.Type == ActorType.Soldier);
            Assert.That(guard11.InitBehaviour, Is.EqualTo(ActorBehaviourType.PathFollow));
            Assert.That(guard11.Path.NumberOfWaypoints, Is.EqualTo(2));

            UnityEngine.Vector3 initPos = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                new Core.Primitives.GameBoxVector3(
                    guard11.GameBoxXPosition, guard11.GameBoxYPosition, guard11.GameBoxZPosition));
            UnityEngine.Vector3 wp0 = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                guard11.Path.GameBoxWaypoints[0]);
            UnityEngine.Vector3 wp1 = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(
                guard11.Path.GameBoxWaypoints[1]);

            Assert.That(UnityEngine.Vector2.Distance(
                new UnityEngine.Vector2(initPos.x, initPos.z),
                new UnityEngine.Vector2(wp0.x, wp0.z)), Is.GreaterThan(0f));
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(initPos, wp0), Is.True);
            Assert.That(Actor.Controllers.ActorMovementController.ShouldSkipLeadingWayPoint(initPos, wp1), Is.False);

            // The line to Script 139's arrival crosses the first wall ring.
            // Guard 11 still has a clear line along the patrol corridor.
            int layer = guard11.LayerIndex;
            var guardTile = tilemap.GetTilePosition(initPos, layer);
            Assert.That(tilemap.TryGetTile(new UnityEngine.Vector2Int(54, 7), layer, out var margin), Is.True);
            Assert.That(margin.DistanceToNearestObstacle, Is.EqualTo(1));
            Assert.That(tilemap.HasClearSight(layer, guardTile, new UnityEngine.Vector2Int(75, 20), monster: false), Is.False);
            Assert.That(tilemap.HasClearSight(layer, guardTile, new UnityEngine.Vector2Int(48, 12), monster: false), Is.True);
        }

        [Test]
        public void StealthGuardViewTriangleMatchesNativeDimensionsFacingAndTileHeights()
        {
            const int size = 100;
            var tiles = new Core.DataReader.Nav.NavTile[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    tiles[x + y * size] = new Core.DataReader.Nav.NavTile
                    {
                        GameBoxYPosition = x >= size / 2 ? 40f : -20f,
                        DistanceToNearestObstacle = 2
                    };
                }
            }

            var navFile = new Core.DataReader.Nav.NavFile(
                new[]
                {
                    new Core.DataReader.Nav.NavLayer
                    {
                        Portals = Array.Empty<Core.Primitives.GameBoxRect>(),
                        GameBoxMinWorldPosition = new Core.Primitives.GameBoxVector3(-600f, 0f, -600f),
                        GameBoxMaxWorldPosition = new Core.Primitives.GameBoxVector3(600f, 0f, 600f),
                        Width = size,
                        Height = size,
                        Tiles = tiles
                    }
                },
                new[] { default(Core.DataReader.Nav.NavMeshData) });
            var tilemap = new Scene.Tilemap(navFile);

            var origin = new UnityEngine.Vector3(0f, 1.5f, 0f);
            GuardViewTriangle triangle = StealthGuardViewOverlay.BuildTriangle(
                origin, UnityEngine.Vector3.forward, tilemap, 0);

            float expectedCos = 0.87f / UnityEngine.Mathf.Sqrt(0.5f * 0.5f + 0.87f * 0.87f);
            float expectedSin = 0.5f / UnityEngine.Mathf.Sqrt(0.5f * 0.5f + 0.87f * 0.87f);

            Assert.That(triangle.Apex.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(triangle.Apex.y, Is.EqualTo(1.6f).Within(1e-4f));
            Assert.That(triangle.Apex.z, Is.EqualTo(0f).Within(1e-4f));

            UnityEngine.Vector3 leftPlanar = new(triangle.Left.x - origin.x, 0f, triangle.Left.z - origin.z);
            UnityEngine.Vector3 rightPlanar = new(triangle.Right.x - origin.x, 0f, triangle.Right.z - origin.z);
            Assert.That(leftPlanar.magnitude, Is.EqualTo(25f).Within(1e-3f));
            Assert.That(rightPlanar.magnitude, Is.EqualTo(25f).Within(1e-3f));
            Assert.That(UnityEngine.Vector3.Dot(leftPlanar.normalized, UnityEngine.Vector3.forward),
                Is.EqualTo(expectedCos).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Dot(rightPlanar.normalized, UnityEngine.Vector3.forward),
                Is.EqualTo(expectedCos).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Dot(leftPlanar.normalized, UnityEngine.Vector3.right),
                Is.EqualTo(-expectedSin).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Dot(rightPlanar.normalized, UnityEngine.Vector3.right),
                Is.EqualTo(expectedSin).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Cross(triangle.Left - triangle.Apex, triangle.Right - triangle.Apex).y,
                Is.GreaterThan(0f));

            // Left corner lands on Unity x < 0 (GameBox x > 0, tile height 40 -> 2.0 + 0.1).
            // Right corner lands on Unity x > 0 (GameBox x < 0, tile height -20 -> -1.0 + 0.1).
            Assert.That(triangle.Left.y, Is.EqualTo(2.1f).Within(1e-4f));
            Assert.That(triangle.Right.y, Is.EqualTo(-0.9f).Within(1e-4f));

            // Rotated facing follows horizontal yaw and ignores vertical forward pitch.
            UnityEngine.Vector3 diagonalFacing = new UnityEngine.Vector3(1f, 3f, 1f);
            UnityEngine.Vector3 expectedForward = new UnityEngine.Vector3(1f, 0f, 1f).normalized;
            GuardViewTriangle rotated = StealthGuardViewOverlay.BuildTriangle(origin, diagonalFacing, tilemap, 0);
            UnityEngine.Vector3 rotLeft = new(rotated.Left.x - origin.x, 0f, rotated.Left.z - origin.z);
            UnityEngine.Vector3 rotRight = new(rotated.Right.x - origin.x, 0f, rotated.Right.z - origin.z);
            Assert.That(UnityEngine.Vector3.Dot(rotLeft.normalized, expectedForward),
                Is.EqualTo(expectedCos).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Dot(rotRight.normalized, expectedForward),
                Is.EqualTo(expectedCos).Within(1e-4f));

            // Corners outside tilemap bounds or on an invalid layer stay on the guard's ground height.
            var outsideOrigin = new UnityEngine.Vector3(0f, 3f, 25f);
            GuardViewTriangle outside = StealthGuardViewOverlay.BuildTriangle(
                outsideOrigin, UnityEngine.Vector3.forward, tilemap, 0);
            Assert.That(outside.Left.y, Is.EqualTo(3.1f).Within(1e-4f));
            Assert.That(outside.Right.y, Is.EqualTo(3.1f).Within(1e-4f));

            GuardViewTriangle invalidLayer = StealthGuardViewOverlay.BuildTriangle(
                origin, UnityEngine.Vector3.forward, tilemap, 4);
            Assert.That(invalidLayer.Left.y, Is.EqualTo(1.6f).Within(1e-4f));
            Assert.That(invalidLayer.Right.y, Is.EqualTo(1.6f).Within(1e-4f));

            // Degenerate zero horizontal forward falls back to +Z without NaN.
            GuardViewTriangle fallback = StealthGuardViewOverlay.BuildTriangle(
                origin, UnityEngine.Vector3.up, tilemap, 0);
            Assert.That(float.IsFinite(fallback.Left.x) && float.IsFinite(fallback.Right.z), Is.True);
            Assert.That(fallback.Left.z, Is.GreaterThan(origin.z));
        }

        [Test]
        public void StealthGuardViewOverlayManagesRenderingResourcesWithoutInputInterception()
        {
            using var overlay = new StealthGuardViewOverlay();
            Assert.That(overlay.HasResources, Is.False);
            Assert.That(overlay.IsVisible, Is.False);

            GuardViewTriangle first = StealthGuardViewOverlay.BuildTriangle(
                UnityEngine.Vector3.zero, UnityEngine.Vector3.forward, _ => 0f);
            GuardViewTriangle second = StealthGuardViewOverlay.BuildTriangle(
                new UnityEngine.Vector3(5f, 0f, 0f), UnityEngine.Vector3.right, _ => 0f);

            overlay.RenderTriangles(new[] { first, second });
            Assert.That(overlay.HasResources, Is.True);
            Assert.That(overlay.IsVisible, Is.True);
            Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(6));
            Assert.That(overlay.SharedMesh.triangles.Length, Is.EqualTo(6));
            Assert.That(overlay.SharedMesh.colors32, Has.All.EqualTo(new UnityEngine.Color32(5, 200, 5, 128)));

            Assert.That(overlay.SharedMaterial.shader.name, Is.EqualTo("Pal3/Effect"));
            Assert.That(overlay.SharedMaterial.mainTexture, Is.EqualTo(UnityEngine.Texture2D.whiteTexture));
            Assert.That(overlay.SharedMaterial.GetInt("_SrcBlend"),
                Is.EqualTo((int)UnityEngine.Rendering.BlendMode.SrcAlpha));
            Assert.That(overlay.SharedMaterial.GetInt("_DstBlend"),
                Is.EqualTo((int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            Assert.That(overlay.SharedMaterial.GetInt("_Cull"),
                Is.EqualTo((int)UnityEngine.Rendering.CullMode.Off));
            Assert.That(overlay.SharedMaterial.GetInt("_ZTest"),
                Is.EqualTo((int)UnityEngine.Rendering.CompareFunction.LessEqual));

            Assert.That(overlay.Renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
            Assert.That(overlay.Renderer.receiveShadows, Is.False);
            Assert.That(overlay.RootObject.GetComponentsInChildren<UnityEngine.Collider>(true), Is.Empty);
            int ignoreRaycast = UnityEngine.LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreRaycast >= 0)
            {
                Assert.That(overlay.RootObject.layer, Is.EqualTo(ignoreRaycast));
            }

            overlay.RenderTriangles(new[] { first });
            Assert.That(overlay.IsVisible, Is.True);
            Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(3));

            overlay.RenderTriangles(Array.Empty<GuardViewTriangle>());
            Assert.That(overlay.IsVisible, Is.False);
            Assert.That(overlay.SharedMesh.vertexCount, Is.Zero);

            UnityEngine.GameObject releasedRoot = overlay.RootObject;
            UnityEngine.Mesh releasedMesh = overlay.SharedMesh;
            UnityEngine.Material releasedMaterial = overlay.SharedMaterial;
            overlay.Release();

            Assert.That(overlay.HasResources, Is.False);
            Assert.That(overlay.IsVisible, Is.False);
            Assert.That(releasedRoot == null, Is.True);
            Assert.That(releasedMesh == null, Is.True);
            Assert.That(releasedMaterial == null, Is.True);

            // Re-entry after release recreates clean resources and Dispose destroys them idempotently.
            overlay.RenderTriangles(new[] { second });
            Assert.That(overlay.HasResources, Is.True);
            Assert.That(overlay.IsVisible, Is.True);

            UnityEngine.GameObject disposedRoot = overlay.RootObject;
            UnityEngine.Mesh disposedMesh = overlay.SharedMesh;
            UnityEngine.Material disposedMaterial = overlay.SharedMaterial;
            overlay.Dispose();
            overlay.Dispose();

            Assert.That(overlay.HasResources, Is.False);
            Assert.That(disposedRoot == null, Is.True);
            Assert.That(disposedMesh == null, Is.True);
            Assert.That(disposedMaterial == null, Is.True);
        }

        [TestCase(0, State.GameState.Gameplay, false)]
        [TestCase(1, State.GameState.Gameplay, true)]
        [TestCase(1, State.GameState.UI, false)]
        [TestCase(1, State.GameState.Cutscene, false)]
        [TestCase(1, State.GameState.VideoPlaying, false)]
        [TestCase(1, State.GameState.Combat, false)]
        [TestCase(1, State.GameState.Debug, false)]
        [TestCase(2, State.GameState.Gameplay, false)]
        public void StealthViewDisplayGateAllowsOnlyActiveStealthDuringGameplay(int kind, State.GameState state,
            bool expected)
        {
            Assert.That(SceneChallengeManager.ShouldDisplayStealthViews(kind, state), Is.EqualTo(expected));
        }

        [TestCase(6408)]
        [TestCase(6413)]
        [TestCase(6001)]
        [TestCase(6010)]
        [TestCase(6021)]
        [TestCase(6023)]
        [TestCase(6025)]
        [TestCase(6026)]
        [TestCase(6119)]
        [TestCase(6427)]
        public void PawnshopNeverSellsLimitedStoryRewards(int id) => Assert.That(PawnshopManager.IsAllowedStock(id), Is.False);

        [TestCase(6408)]
        [TestCase(6409)]
        [TestCase(6410)]
        [TestCase(6411)]
        [TestCase(6412)]
        [TestCase(6413)]
        [TestCase(6427)]
        [TestCase(6119)]
        [TestCase(6120)]
        [TestCase(6121)]
        [TestCase(6122)]
        [TestCase(6123)]
        [TestCase(6124)]
        [TestCase(6125)]
        [TestCase(6603)]
        public void PawnshopRejectsProtectedSaleItemsEvenWithAPositivePrice(int id) =>
            Assert.That(PawnshopManager.CanSellItem(id, new GameItemInfo { Type = ItemType.Treasure, Price = 5000 }), Is.False);

        [TestCase(ItemType.None, 5000, false)]
        [TestCase(ItemType.Plot, 5000, false)]
        [TestCase(ItemType.Corpse, 5000, true)]
        [TestCase(ItemType.Ore, 5000, true)]
        [TestCase(ItemType.Treasure, 0, false)]
        [TestCase(ItemType.Treasure, 5000, true)]
        [TestCase(ItemType.Healing, 5000, true)]
        [TestCase(ItemType.Weapon, 5000, true)]
        [TestCase(ItemType.Antique, 5000, true)]
        public void PawnshopSalePolicyKeepsOrdinaryPricedItems(ItemType type, int price, bool allowed) =>
            Assert.That(PawnshopManager.CanSellItem(6407, new GameItemInfo { Type = type, Price = price }), Is.EqualTo(allowed));

        [Test]
        public void UnknownLegacySwordHistorySurvivesSerializationWithoutInventingFaces()
        {
            var state = new SpecialGameplayState { SwordFacesKnown = false, SwordPurifyingEnabled = true };
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<SpecialGameplayState>(Newtonsoft.Json.JsonConvert.SerializeObject(state.Copy()));
            Assert.That(copy.SwordFacesKnown, Is.False);
            Assert.That(copy.PurifiedFaces, Is.Zero);
            Assert.That(new SpecialGameplayState().SwordFacesKnown, Is.True);
        }

        [Test]
        public void NativePawnshopImportKeepsEachPolicyAndItsPurchasedEntries()
        {
            const int records = 0xE8, stride = 0x328, tail = records + 200 * stride;
            var bytes = new byte[tail + 32];
            void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
            Int(0, 250000);
            Int(4, 125000);
            Int(tail, 2);
            Int(tail + 4, 1);
            Int(records, 6201);
            bytes[records + 0x320] = 1;
            Int(records + stride, 6202);
            bytes[records + stride + 0x321] = 1;
            Int(records + 50 * stride, 6201);
            Int(tail + 16, 2);
            Int(tail + 20, 1);
            Int(tail + 24, 0);
            Int(tail + 28, 1);
            PawnshopState state = State.OriginalSaveImporter.ReadOriginalPawnshop(bytes);
            Assert.That(state.Level, Is.EqualTo(2));
            Assert.That(state.Copy().LastDividend, Is.EqualTo(125000));
            Assert.That(state.Manage, Is.EqualTo(1));
            Assert.That(state.Period, Is.EqualTo(2));
            Assert.That(state.Purchased[0], Does.Contain(6201));
            Assert.That(state.Purchased[1], Is.Empty);
            Assert.That(state.Visible[0], Is.EqualTo(new[] { 6202 }));
            Assert.That(state.IsValid(), Is.True);
        }

        [Test]
        public void NativePawnshopImportSkipsEmptyRowsWithoutAcceptingDuplicateItems()
        {
            const int records = 0xE8, stride = 0x328, tail = records + 200 * stride;
            var bytes = new byte[tail + 32];
            void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
            Int(0, 134918);
            Int(tail, 4);
            Int(records, 6212);
            bytes[records + 0x321] = 1;
            Int(records + stride, 6209);
            bytes[records + stride + 0x320] = 1;
            PawnshopState state = State.OriginalSaveImporter.ReadOriginalPawnshop(bytes);
            Assert.That(state.Investment, Is.EqualTo(134918));
            Assert.That(state.Stock[0], Is.EqualTo(new[] { 6212, 6209 }));
            Assert.That(state.Visible[0], Is.EqualTo(new[] { 6212 }));
            Assert.That(state.Purchased[0], Is.EquivalentTo(new[] { 6209 }));
            Assert.That(state.IsValid(), Is.True);
            Int(records + stride, 6212);
            Assert.Throws<InvalidDataException>(() => State.OriginalSaveImporter.ReadOriginalPawnshop(bytes));
        }

        [Test]
        public void WolfSteeringAcceleratesAndKeepsMomentumWhenTheTargetReverses()
        {
            var direction = UnityEngine.Vector3.right;
            var first = SceneChallengeManager.SteerEscape(UnityEngine.Vector3.zero, direction, .025f);
            Assert.That(first.x, Is.EqualTo(1f).Within(.00001f));
            var second = SceneChallengeManager.SteerEscape(first, direction, .025f);
            Assert.That(second.x, Is.EqualTo(1.9f).Within(.00001f));
            var reversed = SceneChallengeManager.SteerEscape(second, -direction, .025f);
            Assert.That(reversed.x, Is.EqualTo(.71f).Within(.00001f));
            Assert.That(SceneChallengeManager.SteerEscape(reversed, -direction, 1f).x, Is.EqualTo(-14f).Within(.00001f));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void StarForestDistanceSlowdownRetainsTheSameMomentumAcrossFrameRates(int fps)
        {
            var direction = UnityEngine.Vector3.right;
            var velocity = direction * 4;
            for (int frame = 0; frame < fps / 10; frame++)
                velocity = SceneChallengeManager.SteerStarEscape(velocity, direction, 10.8f, 1f / fps);

            // 10.8 is 1.5 times the evasion radius. At the reference rate
            // UpdateStar halves the post-steering velocity on each step.
            float expected = 4;
            for (int frame = 0; frame < 6; frame++)
                expected = .5f * (expected + (10 - expected) * (4f / 60));
            Assert.That(velocity.x, Is.EqualTo(expected).Within(.00001f));
            Assert.That(SceneChallengeManager.SteerStarEscape(velocity, direction, 15, 1f / fps), Is.EqualTo(UnityEngine.Vector3.zero));
        }

        [Test]
        public void WolfKeepsNativeDistanceHysteresisAndChoosesAnUnblockedEscapeDirection()
        {
            Assert.That(SceneChallengeManager.ShouldWolfRun(7, false), Is.True);
            Assert.That(SceneChallengeManager.ShouldWolfRun(8, false), Is.False);
            Assert.That(SceneChallengeManager.ShouldWolfRun(8, true), Is.True);
            Assert.That(SceneChallengeManager.ShouldWolfRun(11, true), Is.False);
            var player = new UnityEngine.Vector3(-2, 0, 0);
            UnityEngine.Vector3? destination = SceneChallengeManager.FindWolfEscape(UnityEngine.Vector3.zero, player,
                UnityEngine.Vector3.forward, point => point.x <= .1f);
            Assert.That(destination.HasValue, Is.True);
            Assert.That(destination.Value.x, Is.LessThanOrEqualTo(.1f));
            Assert.That((destination.Value - player).sqrMagnitude, Is.GreaterThan(player.sqrMagnitude));
            Assert.That(SceneChallengeManager.FindWolfEscape(UnityEngine.Vector3.zero, player,
                UnityEngine.Vector3.forward, _ => false), Is.Null);
        }

        [Test]
        public void FastGoldFlyReachesItsTargetAtThirtyFramesPerSecond()
        {
            UnityEngine.Vector2 position = UnityEngine.Vector2.zero, target = new(100, 102);
            bool reached = false;
            for (int frame = 0; frame < 30 && !reached; frame++)
                position = global::Pal3.Game.MiniGames.FlySession.StepFly(position, target, 2.08f * 60 / 30, out reached);
            Assert.That(reached, Is.True);
            Assert.That(position.x, Is.InRange(0, 100));
            Assert.That(position.y, Is.InRange(0, 102));
        }

        [Test, Category("LocalGameData")]
        public void SkiRouteUsesTheAuthoredZUpVerticesAndCumulativeDistance()
        {
            CpkFileSystem files = OpenData();
            var route = new global::Pal3.Game.MiniGames.SkiRoute(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\Skee_path.ASE")));
            Assert.That(route.Points.Length, Is.EqualTo(4950));
            Assert.That(route.Points[0].x, Is.EqualTo(511.04f).Within(.01f));
            Assert.That(route.Points[0].y, Is.EqualTo(65.19f).Within(.01f));
            Assert.That(route.Points[0].z, Is.EqualTo(12.655f).Within(.01f));
            Assert.That(route.Length, Is.EqualTo(1345.11f).Within(.1f));
            Assert.That(route.Sample(0), Is.EqualTo(route.Points[0]));
            Assert.That(route.Sample(route.Length), Is.EqualTo(route.Points[^1]));
        }

        [TestCase(0, 0)]
        [TestCase(180, 0)]
        [TestCase(181, 30)]
        [TestCase(270, 30)]
        [TestCase(300, 50)]
        [TestCase(340, 75)]
        [TestCase(355, 100)]
        [TestCase(359.5f, 0)]
        public void EncampmentUsesNativeUnequalRecoverySectors(float angle, int percent) =>
            Assert.That(global::Pal3.Game.MiniGames.EncampSession.RecoveryPercent(angle), Is.EqualTo(percent));

        [TestCase(0, 0)]
        [TestCase(124999, 0)]
        [TestCase(125000, 1)]
        [TestCase(250000, 2)]
        [TestCase(375000, 3)]
        [TestCase(500000, 4)]
        public void PawnshopInvestmentUsesNativeLevelBoundaries(int investment, int level)
        {
            var state = new PawnshopState { Investment = investment };
            Assert.That(state.Level, Is.EqualTo(level));
            Assert.That(state.IsValid(), Is.True);
        }

        [Test, Category("LocalGameData")]
        public void RealPawnshopRulesUseTheAuthoredManagementWeights()
        {
            CpkFileSystem files = OpenData();
            var rules = new PawnshopRules(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\SubGame\HockShop\Data\HockShopLevel.hsl")));
            var state = new PawnshopState { Investment = 125000 };
            Assert.That(rules.Get(1, "BaseDividend"), Is.EqualTo(0.2));
            Assert.That(rules.Dividend(state), Is.EqualTo(25000));
            state.Period = 0;
            Assert.That(rules.Dividend(state), Is.EqualTo(23750));
            state.Investment = 125003;
            state.Period = 1;
            Assert.That(rules.Dividend(state), Is.EqualTo(25001), "Native ftoi rounds the base dividend before applying management weights.");
        }

        [Test, Category("LocalGameData")]
        public void OriginalInvestmentScriptUsesCompactIndexesAndKeepsBothBlocks()
        {
            CpkFileSystem files = OpenData();
            using var input = new SafeBinaryReader(files.ReadAllBytes(@"basedata.cpk\SubGame\HockShop\Data\InvestHS.sce"));
            SceFile file = new SceFileReader().Read(input, 936);
            Assert.That(file.ScriptBlocks.Keys, Is.EquivalentTo(new uint[] { 0, 1001 }));
            Assert.That(file.ScriptBlocks[1001].ScriptData.Length, Is.Positive);
        }

        [TestCase(80, 0, 82)]
        [TestCase(65, 80, 82)]
        public void SwordPurificationRoundsArmorContributionAndFinalAttack(short attack, short defense, int expected)
        {
            var weapon = new GameItemInfo
            {
                Type = ItemType.Weapon,
                AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                {
                    [ActorAttributeType.Attack] = new AttributeImpact { Value = attack },
                },
            };
            var offerings = new List<(GameItemInfo, int)> { (weapon, 1) };
            if (defense > 0)
            {
                offerings.Add((new GameItemInfo
                {
                    Type = ItemType.Hat,
                    AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                    {
                        [ActorAttributeType.Defense] = new AttributeImpact { Value = defense },
                    },
                }, 1));
            }
            var result = CraftingManager.CalculateSword(new global::Pal3.Battle.BattleMagicSword(),
                global::Pal3.Battle.BattleSwordPurificationElement.Water, 0, offerings);
            Assert.That(result.AttackBonus, Is.EqualTo(expected));
        }

        [Test]
        public void SwordOfferingRulesExcludeTheSwordAndZeroValueEquipment()
        {
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 6603, Type = ItemType.Weapon, AncientValue = 1 }), Is.False);
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 1, Type = ItemType.Weapon }), Is.False);
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 1, Type = ItemType.Weapon, AncientValue = 1 }), Is.True);
        }
#endif

#if PAL3A
        [Test]
        public void GhostComboTruncatesTheRemainingHealthLikeTheNativeX87Sequence()
        {
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(360, 15, 1, false), Is.EqualTo(345));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(345, 15, 2, true), Is.EqualTo(326));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(326, 15, 3, true), Is.EqualTo(306));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(9, 50, 8, true), Is.Zero);
        }

        [Test]
        public void CompletedGhostTaskOnlyInfersTheReplayLevelForLegacySaves()
        {
            using var game = new GameSystems.MiniGames.GhostHuntingMiniGame(null);
            game.Restore(new GameSystems.MiniGames.GhostHuntProgress { LastWonLevel = 1 }, taskCompleted: true);
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(1));
            Assert.That(game.Capture().PrizeClaimed, Is.True);
            game.Restore(null, taskCompleted: true);
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(4));
            Assert.That(game.Capture().PrizeClaimed, Is.True);
        }

        [Test]
        public void AClaimedGhostPrizeDoesNotPreventSavingAReplayedLowerLevel()
        {
            var state = new GameSystems.MiniGames.GhostHuntProgress { LastWonLevel = 1, PrizeClaimed = true };
            Assert.That(state.IsValid(), Is.True);
            var copy = state.Copy();
            Assert.That(copy.LastWonLevel, Is.EqualTo(1));
            Assert.That(copy.PrizeClaimed, Is.True);
            state.LastWonLevel = 5;
            Assert.That(state.IsValid(), Is.False);
        }
#endif

        private static CpkFileSystem OpenData()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate authored recipes.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            return files;
        }
    }
}

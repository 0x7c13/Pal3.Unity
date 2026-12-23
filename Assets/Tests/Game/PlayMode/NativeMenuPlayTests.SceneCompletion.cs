// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Primitives;
    using Core.DataReader.Pol;
    using Engine.Core.Abstraction;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Dev;
    using Effect;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.InputSystem;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator M10StumpsMeetTheVisibleFloorWithoutMovingLogBridges()
        {
            yield return BootAndEnter();
            foreach (var (room, expected, logs, mushrooms, adjusted) in new[]
            {
                ("1", 5, 0, 139, 96),
                ("2", 17, 1, 125, 66),
                ("3", 10, 9, 23, 11),
                ("4", 0, 0, 0, 0),
                ("5", 12, 0, 81, 56),
                ("2", 17, 1, 125, 66)
            })
            {
                var scene = SceneStorageLoad("m10", room);
                var (model, _) = ((PolFile, ITextureResourceProvider))Field(scene, "ScenePolyMesh");
                var source = Get<Data.GameResourceProvider>().GetGameResourceFile<PolFile>($@"m10.cpk\{room}\{room}.pol");
                Assert.That(Field(scene, "ScenePlacementSource"), Is.SameAs(source));
                Assert.That(M10Timber.Ground(room, model), Is.SameAs(model), "Already corrected");
                int count = 0;
                int movedLogs = 0;
                int mushroomCount = 0;
                int movedMushrooms = 0;
                for (int i = 0; i < model.Meshes.Length; i++)
                {
                    var mesh = model.Meshes[i];
                    var name = model.NodeDescriptions[i].Name;
                    var part = mesh.Textures.FirstOrDefault();
                    string texture = part.Material.TextureFileNames?.LastOrDefault()?.ToLowerInvariant();
                    bool stump = texture == "shugan2.tga";
                    bool moved = mesh.VertexInfo.GameBoxPositions != source.Meshes[i].VertexInfo.GameBoxPositions;
                    bool mushroom = texture == "mogu.tga" ||
                        (mesh.VertexInfo.GameBoxPositions.Length == 17 && part.GameBoxTriangles.Length == 30 &&
                            texture is "tieshu.tga" or "shugan.tga");
                    if (!stump && !mushroom && !moved)
                    {
                        continue;
                    }

                    string label = $"M10/{room} {name}";
                    var positions = mesh.VertexInfo.GameBoxPositions;
                    Assert.That(positions.Min(p => p.Y), Is.EqualTo(mesh.GameBoxBoundsMin.Y).Within(.001f), label);
                    if (stump)
                    {
                        count++;
                        var center = (mesh.GameBoxBoundsMin + mesh.GameBoxBoundsMax) * .5f;
                        float floor = M10Floor(model, center);
                        Assert.That(floor - mesh.GameBoxBoundsMin.Y, Is.InRange(0f, 8f), label);
                        // Even the downhill side of the root ring needs support.
                        float radius = Mathf.Min(center.X - mesh.GameBoxBoundsMin.X, center.Z - mesh.GameBoxBoundsMin.Z);
                        for (int j = 0; j < 8; j++)
                        {
                            float angle = j * Mathf.PI / 4;
                            var edge = center + new GameBoxVector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
                            Assert.That(M10Floor(model, edge) - mesh.GameBoxBoundsMin.Y, Is.GreaterThan(2f), label);
                        }

                        if (room == "2" && name == "Object115")
                        {
                            Assert.That(source.Meshes[i].GameBoxBoundsMin.Y, Is.EqualTo(27.52f).Within(.01f));
                            Assert.That(M10Floor(model, mesh.GameBoxBoundsMax), Is.EqualTo(floor).Within(.1f), label);
                        }
                    }
                    else if (mushroom)
                    {
                        mushroomCount++;
                        if (moved)
                        {
                            movedMushrooms++;
                        }

                        // Each triangular stem has three side quads with duplicated
                        // vertices. Check all three corners, including tilted stems.
                        Assert.That(positions.Length, Is.EqualTo(room == "3" ? 20 : 17), label);
                        foreach (var foot in new[] { positions[^12], positions[^11], positions[^7] })
                        {
                            float depth = M10Floor(model, foot) - foot.Y;
                            Assert.That(depth, Is.Positive, label);
                            if (moved)
                            {
                                float minimum = room == "2" ? 1.4f : 0f;
                                Assert.That(depth, Is.InRange(minimum, room == "3" ? 10f : 4f), label);
                            }
                        }
                    }
                    else
                    {
                        Assert.That(texture, Is.EqualTo("shugan.tga"), label);
                        Assert.That(positions.Length, Is.EqualTo(133), label);
                        movedLogs++;
                        var foot = positions.OrderBy(p => p.Y).First();
                        Assert.That(foot.Y, Is.LessThanOrEqualTo(M10Floor(model, foot)), label);
                    }
                }
                Assert.That(movedLogs, Is.EqualTo(logs), room);
                Assert.That(mushroomCount, Is.EqualTo(mushrooms), room);
                Assert.That(movedMushrooms, Is.EqualTo(adjusted), room);
                Assert.That(count, Is.EqualTo(expected), room);
                yield return null;
            }
        }

        private static float M10Floor(PolFile model, GameBoxVector3 point)
        {
            foreach (var mesh in model.Meshes)
            {
                if (point.X < mesh.GameBoxBoundsMin.X || point.X > mesh.GameBoxBoundsMax.X ||
                    point.Z < mesh.GameBoxBoundsMin.Z || point.Z > mesh.GameBoxBoundsMax.Z)
                {
                    continue;
                }

                var vertices = mesh.VertexInfo.GameBoxPositions;
                foreach (var part in mesh.Textures)
                {
                    string texture = part.Material.TextureFileNames.LastOrDefault()?.ToLowerInvariant() ?? "";
                    if (!texture.StartsWith("dimian-") && !texture.StartsWith("shidi-") && !texture.StartsWith("po-") &&
                        texture != "shuikeng.tga" && !texture.StartsWith("hudi"))
                    {
                        continue;
                    }

                    var indices = part.GameBoxTriangles;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        var a = vertices[indices[i]];
                        var u = vertices[indices[i + 1]] - a;
                        var v = vertices[indices[i + 2]] - a;
                        float area = GameBoxVector3.Cross(u, v).Y;
                        if (Mathf.Abs(area) < .0001f)
                        {
                            continue;
                        }

                        float x = GameBoxVector3.Cross(point - a, v).Y / area;
                        float z = GameBoxVector3.Cross(u, point - a).Y / area;
                        if (x >= 0 && z >= 0 && x + z <= 1)
                        {
                            return a.Y + x * u.Y + z * v.Y;
                        }
                    }
                }
            }

            Assert.Fail($"No ground beneath {point}");
            return float.NaN;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator M25CorridorRoofJoinsAtTheCrossbeamWithoutChangingCachedGeometry()
        {
            yield return BootAndEnter();
            GameScene scene = LoadMazeWithoutCombatNpcs("m25", "2");
            var (roof, _) = ((PolFile, ITextureResourceProvider))Field(scene, "ScenePolyMesh");
            var source = Get<Data.GameResourceProvider>().GetGameResourceFile<PolFile>(@"m25.cpk\2\2.pol");
            int panel = System.Array.FindIndex(roof.NodeDescriptions, node => node.Name == "Box1541");
            int neighbor = System.Array.FindIndex(roof.NodeDescriptions, node => node.Name == "Box1579");
            Assert.That(panel, Is.GreaterThanOrEqualTo(0));
            Assert.That(neighbor, Is.GreaterThanOrEqualTo(0));

            var original = source.Meshes[panel].VertexInfo;
            var adjusted = roof.Meshes[panel].VertexInfo;
            var adjacent = roof.Meshes[neighbor].VertexInfo.GameBoxPositions;
            float seam = adjacent.Max(position => position.Z);
            Assert.That(original.GameBoxPositions.Min(position => position.Z), Is.EqualTo(299.48f).Within(.01f));
            Assert.That(seam, Is.EqualTo(366.75f).Within(.01f));
            Assert.That(roof.Meshes[panel].GameBoxBoundsMin.Z, Is.EqualTo(seam).Within(.001f));
            Assert.That(adjusted.GameBoxPositions.Min(position => position.Z), Is.EqualTo(seam).Within(.001f));
            Assert.That(adjusted.GameBoxPositions.Max(position => position.Z), Is.EqualTo(543.49f).Within(.01f));
            foreach (var vertex in adjusted.GameBoxPositions.Where(position => Mathf.Abs(position.Z - seam) < .001f))
                Assert.That(adjacent.Any(other => GameBoxVector3.Distance(vertex, other) < .001f), Is.True, "Unmatched roof seam vertex " + vertex);
            Assert.That(adjusted.Uvs, Is.SameAs(original.Uvs));
            Assert.That(source.Meshes[panel].GameBoxBoundsMin.Z, Is.EqualTo(299.48f).Within(.01f));
            Assert.That(roof.Meshes[panel].Textures, Is.SameAs(source.Meshes[panel].Textures));
            Assert.That(roof.Meshes[neighbor].VertexInfo.GameBoxPositions, Is.SameAs(source.Meshes[neighbor].VertexInfo.GameBoxPositions));
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CampExecutionBladeStandsPointDownDuringTheCaptainsDialogue()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(32768, 90700);
            var scene = ObjectMovementLoad("q08", "q08");
            Assert.That(Get<ScriptManager>().AddScript(2005), Is.True);
            yield return Wait(() => NpcPointerDialogueVisible("黄泉路上"), "Q08 execution dialogue");

            var blade = scene.GetSceneObject(26);
            Assert.That(blade.IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(28).IsActivated, Is.False);
            Assert.That(blade.ObjectInfo.GameBoxZRotation, Is.EqualTo(89f));
            var ground = scene.GetTilemap().GetWorldPosition(new Vector2Int(275, 100), 0).y;
            var vertices = blade.GetGameEntity().GetComponentsInChildren<MeshFilter>()
                .SelectMany(mesh => mesh.sharedMesh.vertices.Select(vertex => mesh.transform.TransformPoint(vertex).y - ground))
                .ToArray();
            Assert.That(vertices.Min(), Is.EqualTo(-.45f).Within(.02f), "blade tip below the ground");
            Assert.That(vertices.Max(), Is.EqualTo(2.18f).Within(.02f), "handle above the ground");
            Capture(View(), "Q08-execution-blade");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShushanRoadSaveDiscFollowsTheRampAndKeepsItsTiltAfterReload()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var restricted = new MazeSavingScope(false);
            GameScene scene = LoadMazeWithoutCombatNpcs("m10", "2");
            var (point, player) = PositionForSavingPoint(scene, 2.9f, 4f, (candidate, _) => candidate.ObjectInfo.Id == 38);
            CheckDisc(point);

            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            Assert.That(saves.CanSave(), Is.False);
            Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
            yield return Wait(() => menu.IsOpen, "Approach the save point on the ramp");
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var card = saves.GetSlotCardData(99);
            Assert.That(card.Readable, Is.True);
            Vector3 savedPosition = player.Transform.Position;
            menu.CloseServiceMenu();
            Assert.That(saves.CanSave(), Is.False);

            LoadMazeWithoutCombatNpcs("m02", "1");
            Assert.That(saves.TryLoadSlot(99, card.Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "Restore the ramp save");
            GameScene restored = Get<SceneManager>().GetCurrentScene();
            Assert.That(restored.GetSceneInfo().Is("m10", "2"), Is.True);
            Assert.That(Vector3.Distance(restored.GetActorGameEntity(0).Transform.Position, savedPosition), Is.LessThan(.05f));
            CheckDisc(restored.GetSceneObject(38));

            static void CheckDisc(SceneObject owner)
            {
                Assert.That(owner.ObjectInfo.GameBoxZRotation, Is.EqualTo(14f));
                var effect = owner.GetGameEntity().GetComponent<SavingPointEffect>();
                Assert.That(effect, Is.Not.Null);
                var disc = effect.transform.Find("Save point disc");
                Assert.That(disc, Is.Not.Null);
                Assert.That(disc.up.x, Is.EqualTo(Mathf.Sin(14f * Mathf.Deg2Rad)).Within(.001f));
                Assert.That(disc.up.y, Is.EqualTo(Mathf.Cos(14f * Mathf.Deg2Rad)).Within(.001f));
                Assert.That(disc.up.z, Is.EqualTo(0f).Within(.001f));
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionBattleSuspensionKeepsSavePointHiddenAndFreezesItsClock()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var point = scene.GetAllSceneObjects().Values.OfType<SavingPointObject>().First(item => item.IsActivated);
            var effect = point.GetGameEntity().GetComponent<SavingPointEffect>();
            float time = (float)Field(effect, "_time");
            var scenes = Get<SceneManager>();
            Call(scenes, "HideCurrentScene");
            try
            {
                yield return new WaitForSeconds(.2f);
                Assert.That((float)Field(effect, "_time"), Is.EqualTo(time));
                Assert.That(point.GetGameEntity().GetComponentsInChildren<Renderer>().All(renderer => !renderer.enabled), Is.True);
            }
            finally
            {
                Call(scenes, "ShowCurrentScene");
            }
            Assert.That(point.GetGameEntity().GetComponent<BoxCollider>().size, Is.EqualTo(new Vector3(2.4f, 3f, 2.4f)));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionSavePointOpensAndClosesTheRealSaveMenu()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var point = scene.GetAllSceneObjects().Values.OfType<SavingPointObject>().First(item => item.IsActivated);
            Assert.That(point.GetGameEntity().GetComponent<SavingPointEffect>(), Is.Not.Null);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            var positioned = PositionForSavingPoint(scene, 3f, 4f);
            point = positioned.Point;
            var player = positioned.Player;
            var movement = player.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            Assert.That(point.IsDirectlyInteractable(0f), Is.True);
            try
            {
                movement.SetNavLayer(layer == 0 ? 1 : 0);
                Assert.That(point.IsDirectlyInteractable(0f), Is.False, "Other floors must not steal the facing interaction.");
            }
            finally
            {
                movement.SetNavLayer(layer);
            }
            var routine = point.InteractAsync(new InteractionContext
            {
                StartedByPlayer = true,
                InitObjectId = point.ObjectInfo.Id,
                CurrentScene = scene,
                PlayerActorGameEntity = player
            });
            while (routine.MoveNext())
                yield return routine.Current;
            yield return null;
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            Assert.That(Get<SaveManager>().CanSave(), Is.True);
            Capture(View(), "SceneCompletion-save-point");
            Get<MainMenu>().CloseServiceMenu();
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionHammersRestOnTheNavFloorAndKeepTheirAuthoredMotionOrigin()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m24", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var hammers = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>()
                .Where(item => item.ObjectInfo.Type == SceneObjectType.ColdWeapon && item.ObjectInfo.Parameters[0] == 1).ToArray();
            Assert.That(hammers.Length, Is.EqualTo(5));
            foreach (var hammer in hammers)
            {
                var entity = hammer.GetGameEntity();
                var motion = entity.GetComponent<SceneDamageTrapController>();
                Vector3 authored = hammer.ObjectInfo.GameBoxPosition.ToUnityPosition();
                Assert.That(scene.GetTilemap().TryGetTile(authored, hammer.ObjectInfo.LayerIndex, out var tile), Is.True);
                float ground = tile.GameBoxYPosition.ToUnityYPosition();
                Assert.That(entity.Transform.Position.y, Is.EqualTo(ground).Within(.0001f));
                Assert.That((Vector3)Field(motion, "_origin"), Is.EqualTo(authored));
                Assert.That(entity.GetComponent<BoxCollider>().isTrigger, Is.False);
                var updatedInfo = hammer.ObjectInfo;
                updatedInfo.SwitchState = 1;
                hammer.ObjectInfo = updatedInfo;
                motion.RefreshBlocking();
                typeof(SceneDamageTrapController).GetField("_elapsed", Members).SetValue(motion, -Mathf.PI / 2f);
                yield return null;
                Assert.That(entity.Transform.Position.y, Is.GreaterThanOrEqualTo(ground));
                Assert.That(entity.GetComponent<BoxCollider>().isTrigger, Is.True);
                entity.Transform.Position = authored + Vector3.up * 10f;
                var updatedInfo2 = hammer.ObjectInfo;
                updatedInfo2.SwitchState = 0;
                hammer.ObjectInfo = updatedInfo2;
                motion.RefreshBlocking();
                Assert.That(entity.Transform.Position.y, Is.EqualTo(ground).Within(.0001f));
                Assert.That(entity.GetComponent<BoxCollider>().isTrigger, Is.False);
                Assert.That((Vector3)Field(motion, "_origin"), Is.EqualTo(authored));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionFallingTrapStartsHiddenRunsItsScriptAndCannotRespawnConsumed()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m22", "3");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var trap = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>().First(item =>
                item.IsActivated && item.ObjectInfo.Type == SceneObjectType.FallableWeapon &&
                item.ObjectInfo.ScriptId == 503);
            Assert.That(trap.GetGameEntity().GetComponentsInChildren<Renderer>().All(renderer => !renderer.enabled), Is.True);
            trap.GetGameEntity().GetComponent<SceneDamageTrapController>().TryStart();
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Positive);
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m22", "3", trap.ObjectInfo.Id, out var saved), Is.True);
            Assert.That(saved.IsActivated, Is.False);
            int id = trap.ObjectInfo.Id;
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<SceneManager>().LoadScene("m22", "3");
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneObject(id).IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionWishPoolExplainsUnchargedDonationWhenMedicineIsFull()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var native = (UI.NativeInformationView)Field(Get<UI.InformationManager>(), "_nativeInformation");
            var note = (TMPro.TextMeshProUGUI)Field(native, "_noteText");
            var random = Random.state;
            try
            {
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 4800 });
                inventory.RestoreInventory(100, new()
                {
                    [6201] = 99
                });
                native.Clear();
                crafting.OpenWishPool();
                yield return null;
                int seed = Enumerable.Range(0, 1000).First(value =>
                {
                    Random.InitState(value);
                    return CraftingManager.WishPoolAward(100, Random.Range(0, 100)) == 6201;
                });
                Random.InitState(seed);
                ButtonFor("投入 100 文").onClick.Invoke();
                Assert.That(note.text, Does.Contain("未扣钱").And.Contain("许愿池金额不变"));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(100));
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(99));
                Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(4800));

                Assert.That(inventory.TryTake(6201, 1), Is.True);
                crafting.OpenWishPool();
                yield return null;
                Random.InitState(seed);
                ButtonFor("投入 100 文").onClick.Invoke();
                Assert.That(inventory.GetTotalMoney(), Is.Zero);
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(99));
                Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(4900));
            }
            finally
            {
                Get<MainMenu>().CloseServiceMenu();
                Random.state = random;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionWishPoolChargesOnceAndPermanentlyRewardsJingTian()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            crafting.Restore(new SpecialGameplayState { WishPoolMoney = 4900 });
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(100));
            int money = Get<InventoryManager>().GetTotalMoney();
            int speed = Get<PlayerProgressManager>().GetMaximumAttributes(0)[(int)ActorAttributeType.Speed];
            crafting.OpenWishPool();
            yield return null;
            var donation = ButtonFor("投入 100 文");
            var text = donation.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            text.ForceMeshUpdate();
            Assert.That(text.isTextTruncated, Is.False);
            Assert.That(text.textInfo.characterInfo[text.textInfo.characterCount - 1].character, Is.EqualTo('文'));
            donation.onClick.Invoke();
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money - 100));
            Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(5000));
            Capture(View(), "SceneCompletion-wish-reward");
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                yield return null;
                yield return Activate(ButtonFor("速增加 2"), "touch");
            }
            finally
            {
                InputSystem.RemoveDevice(touch);
            }

            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<PlayerProgressManager>().GetMaximumAttributes(0)[(int)ActorAttributeType.Speed], Is.EqualTo(speed + 2));
            crafting.OpenWishPool();
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(crafting.Capture().WishPoolRewardClaimed, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionWishPoolShowsTheOriginalFairyAndReleasesItOnCancelAndClaim()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(0x8009, 1);
            GameScene scene = Get<SceneManager>().LoadScene("q02", "n05");
            Call(Get<ScriptManager>(), "ClearScripts");
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            var actor = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            actor.Transform.Position = pool.GetRendererBounds().center + Vector3.right * 3f;
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            var crafting = Get<CraftingManager>();
            crafting.Restore(new SpecialGameplayState { WishPoolMoney = 4900 });
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(100));
            int money = Get<InventoryManager>().GetTotalMoney();
            int actors = scene.GetAllActors().Count;
            yield return pool.InteractAsync(new InteractionContext
            {
                CurrentScene = scene,
                PlayerActorGameEntity = actor,
                InitObjectId = pool.ObjectInfo.Id,
                StartedByPlayer = true
            });
            Assert.That(Get<MainMenu>().IsServiceMenuOpen, Is.True);
            yield return Activate(ButtonFor("投入 100 文"), "pad");
            yield return null;
            Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(5000));
            var fairy = GameObject.Find("Wish pool fairy 368");
            Assert.That(fairy, Is.Not.Null);
            Assert.That(Vector3.Distance(fairy.transform.position,
                new GameBoxVector3(-5.19f, -29.88f, 27.82f).ToUnityPosition()), Is.LessThan(.0001f));
            Assert.That(fairy.GetComponent<ActorActionController>(), Is.Not.Null);
            Assert.That(fairy.GetComponentsInChildren<Collider>(), Is.Empty);
            Assert.That(scene.GetAllActors().Count, Is.EqualTo(actors), "The fairy is detached from story actors and save data.");
            foreach (var choice in View().Selectables.OfType<UnityEngine.UI.Button>())
            {
                var label = choice.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                label.ForceMeshUpdate();
                Assert.That(label.isTextTruncated, Is.False);
                Assert.That(label.textInfo.characterInfo.Take(label.textInfo.characterCount).Any(character => character.isVisible), Is.True);
                Assert.That(choice.image.sprite, Is.Not.Null);
                Assert.That(choice.colors.normalColor.a, Is.GreaterThan(.5f), label.text);
                Assert.That(choice.image.rectTransform.rect.height, Is.GreaterThanOrEqualTo(40f));
            }
            var renderers = fairy.GetComponentsInChildren<Renderer>();
            Assert.That(renderers, Is.Not.Empty);
            var camera = Camera.main;
            var cameraData = camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            bool postProcessing = cameraData.renderPostProcessing;
            Vector3 oldPosition = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            try
            {
                // Overlay UI normally renders after depth of field. The capture helper
                // temporarily uses a camera canvas, so avoid blurring its choice labels.
                cameraData.renderPostProcessing = false;
                Capture(View(), "WishPool-native-choice");
                var bounds = renderers[0].bounds;
                camera.transform.position = bounds.center + new Vector3(6, 5, -8);
                camera.transform.LookAt(bounds.center);
                var shown = ScreenEffectsPlayTests.CaptureCamera(camera, "WishPool-fairy");
                foreach (var renderer in renderers)
                    renderer.enabled = false;
                var hidden = ScreenEffectsPlayTests.CaptureCamera(camera, "WishPool-without-fairy");
                Assert.That(shown.Where((pixel, index) => !pixel.Equals(hidden[index])).Count(), Is.GreaterThan(30),
                    "The original 368 model must contribute visible GPU pixels.");
                foreach (var renderer in renderers)
                    renderer.enabled = true;
            }
            finally
            {
                camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
                cameraData.renderPostProcessing = postProcessing;
            }
            Get<MainMenu>().HideMenu();
            yield return null;
            Assert.That(fairy == null, Is.True);
            Assert.That(crafting.Capture().WishPoolRewardClaimed, Is.False);
            crafting.OpenWishPool(pool, actor);
            yield return null;
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money - 100), "Reopening a pending reward cannot charge another donation.");
            fairy = GameObject.Find("Wish pool fairy 368");
            Assert.That(fairy, Is.Not.Null);
            int luck = Get<PlayerProgressManager>().GetMaximumAttributes(0)[(int)ActorAttributeType.Luck];
            // Each scenario owns its synthetic device; other cases may have left
            // a reused touch ID in the UI module's pointer state.
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                yield return null;
                yield return Activate(ButtonFor("运增加 2"), "touch");
                yield return Wait(() => crafting.Capture().WishPoolRewardClaimed, "touch reward selection");
            }
            finally
            {
                InputSystem.RemoveDevice(touch);
            }
            yield return null;
            Assert.That(fairy == null, Is.True);
            Assert.That(crafting.Capture().WishPoolRewardClaimed, Is.True);
            Assert.That(pool.IsActivated, Is.False);
            Assert.That(Get<PlayerProgressManager>().GetMaximumAttributes(0)[(int)ActorAttributeType.Luck], Is.EqualTo(luck + 2));
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("q02", "n05", pool.ObjectInfo.Id, out var saved), Is.True);
            Assert.That(saved.IsActivated, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionOrdinaryWishDonationAndInsufficientMoneyReturnToGameplay()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            crafting.Restore(new SpecialGameplayState());
            inventory.RestoreInventory(100, new());
            crafting.OpenWishPool();
            yield return null;
            yield return Activate(ButtonFor("投入 1 文"), "pad");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(99));
            Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(1));
            inventory.RestoreInventory(0, new());
            crafting.OpenWishPool();
            yield return null;
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                yield return null;
                yield return Activate(ButtonFor("投入 100 文"), "touch");
                yield return Wait(() => !menu.IsOpen, "insufficient donation closes after touch");
            }
            finally
            {
                InputSystem.RemoveDevice(touch);
            }
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
            Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(1));
            Assert.That(Field(crafting, "_wishPresentation"), Is.Null);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionPendingWishFairyIsReleasedOnSceneLeaveAndReset()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var scenes = Get<SceneManager>();
            foreach (bool reset in new[] { false, true })
            {
                GameScene scene = scenes.LoadScene("q02", "n05");
                Call(Get<ScriptManager>(), "ClearScripts");
                var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 5000 });
                crafting.OpenWishPool(pool, scene.GetActorGameEntity(0));
                var fairy = GameObject.Find("Wish pool fairy 368");
                Assert.That(fairy, Is.Not.Null);
                if (reset)
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                else
                    scenes.LoadScene("m09", "1");
                Call(Get<ScriptManager>(), "ClearScripts");
                yield return null;
                Assert.That(fairy == null, Is.True);
                Assert.That(Get<MainMenu>().IsServiceMenuOpen, Is.False);
                Assert.That(crafting.Capture().WishPoolRewardClaimed, Is.False);
                Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(reset ? 0 : 5000));
                Assert.That(Field(crafting, "_wishPresentation"), Is.Null);
                Assert.That(Field(crafting, "_wishPool"), Is.Null);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SpecialSwitchInterruptedSkillPreservesTheMechanismForRetry()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m23", "3");
            var mechanism = (SpecialSwitchObject)scene.GetSceneObject(16);
            var uses = mechanism.ObjectInfo.Times;
            using var sounds = new OperationFeedbackSoundProbe();
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(16));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(0));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "interrupted skill");
            CollectionAssert.DoesNotContain(sounds.Names(), "we026");
            Assert.That(mechanism.IsActivated, Is.True);
            Assert.That(mechanism.ObjectInfo.Times, Is.EqualTo(uses));

            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(16));
            yield return Wait(() => !mechanism.IsActivated, "the next skill can still clear the mechanism");
            Assert.That(sounds.Names().Count(name => name == "we026"), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SpecialSwitchAndJumpRecoverMissingActionsForRestoredRedLongKui()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "3");
            const int role = (int)PlayerActorId.LongKui;
            Pal3.Instance.Execute(new ActorActivateCommand(role, 1));
            Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(role));
            var entity = scene.GetActorGameEntity(role);
            var form = entity.GetComponent<LongKuiController>();
            var action = entity.GetComponent<VertexAnimationActorActionController>();
            var mechanism = (SpecialSwitchObject)scene.GetSceneObject(17);

            // A restored snapshot can apply the red form after binding the leader.
            Pal3.Instance.Execute(new LongKuiSwitchModeCommand(1));
            Assert.That(form.GetCurrentMode(), Is.EqualTo(1));
            Assert.That(scene.GetActor(role).HasAction("c07"), Is.False);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(17));
            yield return Wait(() => !mechanism.IsActivated, "Long Kui must be able to finish the M20 mechanism");
            Assert.That(form.GetCurrentMode(), Is.Zero);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "mechanism releases control");

            Pal3.Instance.Execute(new LongKuiSwitchModeCommand(1));
            Assert.That(scene.GetActor(role).HasAction("c04"), Is.False);
            action.PerformAction(ActorActionType.Jump, overwrite: true, loopCount: 1);
            Assert.That(action.GetCurrentAction(), Is.EqualTo("c04").IgnoreCase);
            Assert.That(form.GetCurrentMode(), Is.Zero);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(role));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SpecialSwitchWaitsForActualSkillCompletionBeforePlayingItsCue()
        {
            yield return BootAndEnter();
            using var sounds = new OperationFeedbackSoundProbe();
            foreach (var (city, room, id, role, cue) in new[]
            {
                ("m23", "3", 16, 0, "we026"), ("m09", "2", 29, 1, "we027"),
                ("m20", "3", 17, 2, "we028"), ("m20", "2", 12, 3, "we029"),
                ("m03", "1", 5, 4, "we030"),
            })
            {
                var scene = SceneStorageLoad(city, room);
                var mechanism = (SpecialSwitchObject)scene.GetSceneObject(id);
                Assert.That(mechanism.IsActivated, Is.True);
                Assert.That(mechanism.ObjectInfo.Parameters[0], Is.EqualTo(role));
                Pal3.Instance.Execute(new ActorActivateCommand(role, 1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(role));
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                var model = scene.GetActorGameEntity(role).GetComponent<Rendering.Renderer.Mv3ModelRenderer>();
                model.SetAnimationTimeScale(0);
                try
                {
                    yield return new WaitForSeconds(1.5f);
                    CollectionAssert.DoesNotContain(sounds.Names(), cue);
                    Assert.That(mechanism.IsActivated, Is.True);
                }
                finally
                {
                    model.SetAnimationTimeScale(1);
                }
                yield return Wait(() => !mechanism.IsActivated, $"Actor {role} should clear {city}/{room} after the skill finishes");
                Assert.That(sounds.Names().Count(name => name == cue), Is.EqualTo(1));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(30000)]
        public IEnumerator SceneCompletionPoisonFogBlocksAndPersistsItsClearedState()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m09", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            var fog = scene.GetAllSceneObjects().Values.OfType<SpecialSwitchObject>().First(item =>
                item.GraphicsEffectType == Core.Contract.Enums.GraphicsEffectType.PoisonFog && item.IsActivated);
            Assert.That(fog.GetGameEntity().GetComponent<BoxCollider>(), Is.Not.Null);
            Assert.That(fog.GetGameEntity().GetComponent<BoxCollider>().size, Is.EqualTo(new Vector3(3f, 2.4f, 2.4f)),
                "gbOBBox xlen/ylen/zlen are full dimensions, converted from 20 original units per metre.");
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            yield return new WaitForSeconds(2);
            Assert.That(fog.GetGameEntity().GetComponentsInChildren<ParticleSystem>().Sum(system => system.particleCount), Is.Positive);
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
            var actor = scene.GetActorGameEntity(1);
            yield return fog.InteractAsync(new InteractionContext
            {
                CurrentScene = scene,
                PlayerActorGameEntity = actor,
                InitObjectId = fog.ObjectInfo.Id,
                StartedByPlayer = true
            });
            Assert.That(fog.IsActivated, Is.False);
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m09", "2", fog.ObjectInfo.Id, out var saved), Is.True);
            Assert.That(saved.IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionTrapSweepRetainsHitsInACrowdedLayer()
        {
            yield return BootAndEnter();
            var root = new GameObject("Trap sweep test");
            try
            {
                var clock = root.AddComponent<SceneTrapDamageClock>();
                var origin = new Vector3(0, 1000, 0);
                BoxCollider target = null;
                for (int i = 0; i < 25; i++)
                {
                    var child = new GameObject();
                    child.transform.SetParent(root.transform, false);
                    child.transform.position = origin + Vector3.right * (i + 1);
                    target = child.AddComponent<BoxCollider>();
                    target.isTrigger = true;
                }
                Physics.SyncTransforms();
                bool Sweep(float length) => clock.SweepHitsBody(origin, Vector3.one * .1f,
                    Vector3.right * length, Quaternion.identity, target);

                Assert.That(Sweep(20), Is.False);
                var buffer = (RaycastHit[])Field(clock, "_sweepHits");
                Assert.That(buffer.Length, Is.GreaterThanOrEqualTo(20));
                Assert.That(Sweep(26), Is.True);
                Assert.That(Sweep(2), Is.False, "Stale results beyond the current count must be ignored.");
                Assert.That(Field(clock, "_sweepHits"), Is.SameAs(buffer));
            }
            finally
            {
                Object.Destroy(root);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionTrapShushanRamHurtsPartyAndAnnouncesLongKuiOnce()
        {
            yield return BootAndEnter();
            Get<TeamManager>().AddActor(PlayerActorId.LongKui);
            var scene = SceneStorageLoad("m11", "2");
            var rams = scene.GetAllSceneObjects().Values.OfType<ImpulsiveObject>().Where(o => o.IsActivated).ToArray();
            Assert.That(rams.Length, Is.GreaterThanOrEqualTo(2));
            Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            var actor = scene.GetActorGameEntity(2);
            var progress = Get<PlayerProgressManager>();
            var members = Get<TeamManager>().GetActorsInTeam().Select(id => (int)id).ToArray();
            var before = members.ToDictionary(id => id, id => progress.GetCurrentAttributes(id)[0]);
            var controller = (ImpulsiveMechanismSubObjectController)Field(rams[0], "_subObjectController");
            var clock = controller.Clock;
            var trigger = (BoxCollider)Field(controller, "_collider");
            controller.GetType().GetField("_phase", Members).SetValue(controller, 4.5f);
            Call(controller, "UpdatePose");
            Assert.That(trigger.enabled, Is.True);
            var states = Get<GameStateManager>();
            Assert.That(states.TryGoToState(GameState.UI), Is.True);
            Call(controller, "OnPlayerActorEntered", null, actor);
            Assert.That(trigger.enabled, Is.False);
            Assert.That(clock.Ready, Is.True);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            Call(controller, "UpdatePose");
            Assert.That(trigger.enabled, Is.True, "An overlap ignored during a menu must be detected on return.");
            Assert.That(clock, Is.SameAs(((ImpulsiveMechanismSubObjectController)Field(rams[1], "_subObjectController")).Clock));
            using var sounds = new OperationFeedbackSoundProbe();
            Call(rams[0], "OnPlayerActorHit", null, actor);
            Assert.That(clock.Ready, Is.False);
            Call(rams[1], "OnPlayerActorHit", null, actor);
            foreach (int id in members)
                Assert.That(progress.GetCurrentAttributes(id)[0], Is.EqualTo(SceneDamageTrapController.RemainingHp(
                    before[id], progress.GetMaximumAttributes(id)[0], 5)));
            int lost = before[2] - progress.GetCurrentAttributes(2)[0];
            Assert.That(lost, Is.Positive);
            Assert.That(((TMPro.TextMeshProUGUI)Field(Pal3.Instance, "_fieldDamageText")).text, Is.EqualTo("-" + lost));
            yield return null;
            Assert.That(sounds.Names().Count(name => name == "we017"), Is.EqualTo(1));
            Assert.That(sounds.Names().Count(name => name == "wb002"), Is.EqualTo(1));
            yield return Wait(() => !(bool)Field(rams[0], "_isDuringInteraction"), "wall ram eventually releases control");
            Assert.That(actor.GetComponent<ActorMovementController>().GetTilePosition(),
                Is.EqualTo(new Vector2Int(rams[0].ObjectInfo.Parameters[0], rams[0].ObjectInfo.Parameters[1])));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionTrapLongKuiAnnouncesActualLossOncePerHit()
        {
            yield return BootAndEnter();
            Get<TeamManager>().AddActor(PlayerActorId.LongKui);
            foreach (var (city, room) in new[] { ("m09", "2"), ("m24", "1"), ("m24", "2") })
            {
                var scene = SceneStorageLoad(city, room);
                var source = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>().First(item => item.IsActivated);
                var trap = source.GetGameEntity().GetComponent<SceneDamageTrapController>();
                Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(2, source.ObjectInfo.LayerIndex));
                var actor = scene.GetActorGameEntity(2);
                var body = actor.GetComponent<CapsuleCollider>();
                trap.TryStart();
                var box = (BoxCollider)Field(trap, "_box");
                actor.Transform.Position = box.transform.TransformPoint(box.center) - actor.Transform.Rotation * body.center;
                Physics.SyncTransforms();
                var progress = Get<PlayerProgressManager>();
                int before = progress.GetCurrentAttributes(2)[0];
                using var sounds = new OperationFeedbackSoundProbe();
                Assert.That(Call(trap, "TryHurt", box.transform.position, 5, true), Is.True, city + room);
                int lost = before - progress.GetCurrentAttributes(2)[0];
                Assert.That(lost, Is.Positive);
                Assert.That(((TMPro.TextMeshProUGUI)Field(Pal3.Instance, "_fieldDamageText")).text, Is.EqualTo("-" + lost));
                Assert.That(Call(trap, "TryHurt", box.transform.position, 5, true), Is.False);
                Assert.That(sounds.Names().Count(name => name == "we017"), Is.EqualTo(1));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionTrapCollisionDamagesThePartyWithOneSharedCooldown()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var arrow = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>().First();
            var trap = arrow.GetGameEntity().GetComponent<SceneDamageTrapController>();
            var projectile = (GameObject)arrow.GetGameEntity().FindChild("Trap arrow").NativeObject;
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, arrow.ObjectInfo.LayerIndex));
            var actor = scene.GetActorGameEntity(0);
            var body = actor.GetComponent<CapsuleCollider>();
            var box = projectile.GetComponent<BoxCollider>();
            trap.TryStart();
            actor.Transform.Position = projectile.transform.TransformPoint(box.center) - actor.Transform.Rotation * body.center;
            Physics.SyncTransforms();
            var progress = Get<PlayerProgressManager>();
            int[] members = Get<TeamManager>().GetActorsInTeam().Select(id => (int)id).ToArray();
            var before = members.ToDictionary(id => id, id => progress.GetCurrentAttributes(id)[0]);
            Assert.That((bool)Call(trap, "TryHurt", projectile.transform.position, 5, true), Is.True);
            foreach (int id in members)
                Assert.That(progress.GetCurrentAttributes(id)[0], Is.EqualTo(SceneDamageTrapController.RemainingHp(
                    before[id], progress.GetMaximumAttributes(id)[0], 5)));
            Assert.That((bool)Call(trap, "TryHurt", projectile.transform.position, 5, true), Is.False);
            var number = (TMPro.TextMeshProUGUI)Field(Pal3.Instance, "_fieldDamageText");
            Assert.That(number.text, Is.EqualTo("-" + (before[0] - progress.GetCurrentAttributes(0)[0])));
            yield return null;
            var model = Field(Pal3.Instance, "_fieldHitBody");
            Assert.That(Field(model, "_fieldHit"), Is.True);
            yield return Wait(() => !number.gameObject.activeSelf, "field damage fades out");
            Assert.That(Field(model, "_fieldHit"), Is.False);
            var leader = scene.GetActorGameEntity(0);
            Pal3.Instance.ShowFieldDamage(leader, 10);
            yield return null;
            Assert.That(Field(model, "_fieldHit"), Is.True);
            float age = (float)Field(Pal3.Instance, "_fieldDamageAge");
            Assert.That(age, Is.Positive);
            var triggerActor = new Engine.Core.Implementation.GameEntity((GameObject)leader.NativeObject);
            Pal3.Instance.ShowFieldDamage(triggerActor, 0);
            Assert.That(number.gameObject.activeSelf, Is.True);
            Assert.That(number.text, Is.EqualTo("-10"));
            Assert.That(Field(Pal3.Instance, "_fieldDamageAge"), Is.EqualTo(age));
            Assert.That(Field(Pal3.Instance, "_fieldFlashAge"), Is.EqualTo(0f));
            Get<Dev.MainMenu>().ShowMenu();
            yield return null;
            Assert.That(number.gameObject.activeSelf, Is.False);
            Assert.That(Field(model, "_fieldHit"), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(20000)]
        public IEnumerator SceneCompletionArrowRepeatsWhileThePlayerStaysInsideItsTrigger()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var arrow = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>().First();
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, arrow.ObjectInfo.LayerIndex));
            var rect = arrow.ObjectInfo.TileMapTriggerRect;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, (rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2));
            var trap = arrow.GetGameEntity().GetComponent<SceneDamageTrapController>();
            trap.TryStart();
            yield return new WaitForSeconds(5.5f);
            Assert.That((float)Field(trap, "_flightTime"), Is.LessThan(1f), "A second arrow must fire without leaving the trigger.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator SceneCompletionCarrierStopsAtAnIntermediateDockAndReboardsInReverse()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m23", "5");
            Call(Get<ScriptManager>(), "ClearScripts");
            var carrier = (MovableCarrierObject)scene.GetSceneObject(1);
            var path = carrier.ObjectInfo.Path;
            var points = path.GameBoxWaypoints.Take(path.NumberOfWaypoints).Select(point => point.ToUnityPosition()).ToArray();
            int dock = -1;
            for (int i = 1; i < points.Length; i++)
            {
                Vector3 heading = points[i] - points[i - 1];
                heading.y = 0f;
                if (scene.GetTilemap().TryGetTile(points[i] + heading.normalized * 7.2f,
                    carrier.ObjectInfo.LayerIndex, out var tile) && tile.IsWalkable())
                {
                    dock = i;
                    break;
                }
            }
            Assert.That(dock, Is.GreaterThan(0).And.LessThan(points.Length - 1));
            var actor = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, carrier.ObjectInfo.LayerIndex));
            typeof(MovableCarrierObject).GetField("_isInteractionInProgress", Members).SetValue(carrier, true);
            var platform = carrier.GetGameEntity().GetComponent<StandingPlatformController>();
            actor.Transform.Position = new Vector3(points[0].x, platform.GetPlatformHeight(), points[0].z);
            var ctx = new InteractionContext
            {
                CurrentScene = scene,
                PlayerActorGameEntity = actor,
                InitObjectId = carrier.ObjectInfo.Id,
                StartedByPlayer = true
            };
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            yield return carrier.InteractAsync(ctx);
            Assert.That(Vector3.Distance(carrier.GetGameEntity().Transform.Position, points[dock]), Is.LessThan(.05f));
            Vector3 incoming = points[dock] - points[dock - 1];
            incoming.y = 0f;
            Assert.That(MovableCarrierObject.CarrierDirection(points, dock,
                carrier.GetGameEntity().Transform.Position - actor.Transform.Position), Is.EqualTo(-1));
            typeof(MovableCarrierObject).GetField("_isInteractionInProgress", Members).SetValue(carrier, true);
            yield return carrier.InteractAsync(ctx);
            Assert.That(Vector3.Distance(carrier.GetGameEntity().Transform.Position, points[0]), Is.LessThan(.05f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMiniGameAudioReleasesLoopsAndPreservesNewMusicCommands()
        {
            yield return BootAndEnter();
            var audio = Get<Audio.AudioManager>();
            audio.Execute(new PlayScriptMusicCommand("NONE", -1));
            var music = audio.BeginMiniGameMusic("PI23");
            Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo("NONE"));
            Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo("PI23"));
            music.Dispose();
            Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo(string.Empty));
            music = audio.BeginMiniGameMusic("PI24");
            audio.Execute(new PlayScriptMusicCommand("PI01", -1));
            music.Dispose();
            Assert.That(Field(audio, "_currentMusicClipName"), Is.EqualTo("PI01"));
            var loop = audio.BeginMiniGameSound("wa039");
            try
            {
                yield return Wait(() => Native2DBindings(audio).Any(play => play != null && (string)Field(play, "Name") == "wa039"), "the actual minigame loop binds before lease disposal");
                object playback = Native2DBindings(audio).Single(play => play != null && (string)Field(play, "Name") == "wa039");
                object policy = Field(audio, "_native2DSoundPolicy");
                Assert.That(Call(policy, "IsPlaying", playback), Is.True);
                Assert.That(((AudioSource[])Field(audio, "_native2DSoundSources")).Count(source => source != null), Is.LessThanOrEqualTo(4));
                loop.Dispose();
                loop.Dispose();
                Assert.That(Call(policy, "IsPlaying", playback), Is.False);
            }
            finally
            {
                loop.Dispose();
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionOriginalTrapModelsLoadAndArrowLeavesItsLauncherBehind()
        {
            yield return BootAndEnter();
            foreach (var address in new[] { ("m09", "1"), ("m09", "2"), ("m08", "1a"), ("m08", "1b"),
                ("m22", "3"), ("m22", "4"), ("m24", "1"), ("m24", "2") })
            {
                GameScene scene = Get<SceneManager>().LoadScene(address.Item1, address.Item2);
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                var traps = scene.GetAllSceneObjects().Values.OfType<DamageTrapObject>().Where(item => item.IsActivated).ToArray();
                Assert.That(traps, Is.Not.Empty, address.ToString());
                foreach (var trap in traps)
                    Assert.That(trap.GetGameEntity().GetComponent<SceneDamageTrapController>(), Is.Not.Null);
                if (address.Item1 != "m09")
                    continue;
                DamageTrapObject arrow = traps[0];
                Vector3 origin = arrow.GetGameEntity().Transform.Position;
                var projectile = (GameObject)arrow.GetGameEntity().FindChild("Trap arrow").NativeObject;
                arrow.GetGameEntity().GetComponent<SceneDamageTrapController>().TryStart();
                Assert.That(projectile.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                yield return new WaitForSeconds(.1f);
                Assert.That(arrow.GetGameEntity().Transform.Position, Is.EqualTo(origin));
                Assert.That(Vector3.Distance(projectile.transform.position, origin), Is.GreaterThan(.1f));
            }
        }
#endif
    }
}

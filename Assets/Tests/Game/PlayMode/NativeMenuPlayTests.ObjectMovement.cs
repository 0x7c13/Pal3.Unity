// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        private delegate SceneObjectStateOverride ObjectMovementOriginalRecordReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

#endif
        private static GameScene ObjectMovementLoad(string city, string room)
        {
            var scene = SceneStorageLoad(city, room);
            // Isolate object commands from an unrelated authored proximity battle.
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            AssertQaAudioMuted();
            return scene;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ObjectMovementCarrierKeepsDepartureSideAcrossScriptMovementAndReload()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "m17";
            const string room = "7";
            const int id = 17;
#elif PAL3A
            const string city = "m07";
            const string room = "2";
            const int id = 3;
#endif
            var scene = ObjectMovementLoad(city, room);
            var carrier = (MovableCarrierObject)scene.GetSceneObject(id);
            var path = carrier.ObjectInfo.Path;
            var first = path.GameBoxWaypoints[0];
            var last = path.GameBoxWaypoints[path.NumberOfWaypoints - 1];
            ObjectMovementAssertPosition(carrier, first.ToUnityPosition());
            var offset = last - first;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, offset.X, offset.Y, offset.Z, .04f));
            scene.TickScriptObjectMovements(.1f);
            ObjectMovementAssertPosition(carrier, last.ToUnityPosition());
            Assert.That(ObjectMovementSaved(scene, id).NativeCarrierAtEnd, Is.False);

            scene = ObjectMovementLoad(city, room);
            carrier = (MovableCarrierObject)scene.GetSceneObject(id);
            ObjectMovementAssertPosition(carrier, last.ToUnityPosition());
            Assert.That(carrier.NativeCarrierAtEnd, Is.False);

            // A linked trigger should still send the carrier to the last stop.
            // Inferring direction from its scripted position would send it back.
            yield return carrier.InteractAsync(new InteractionContext { InitObjectId = 0 });
            ObjectMovementAssertPosition(carrier, last.ToUnityPosition());
            Assert.That(carrier.NativeCarrierAtEnd, Is.Null);
            Assert.That(ObjectMovementSaved(scene, id).NativeCarrierAtEnd, Is.Null);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PedalSwitchRestoresAnExplicitHeightOrReconstructsTheLegacyDropOnce()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "m11";
            const string room = "1";
            const int id = 3;
#elif PAL3A
            const string city = "m07";
            const string room = "1";
            const int id = 4;
#endif
            var scene = ObjectMovementLoad(city, room);
            var origin = ObjectMovementAuthored(scene, id).GameBoxPosition;
            var pressed = origin;
            pressed.Y -= 5f;
            var states = Get<SceneStateManager>();
            states.Execute(new SceneSaveGlobalObjectTimesCountCommand(city, room, id, 0));
            var legacy = ObjectMovementLoad(city, room).GetSceneObject(id);
            ObjectMovementAssertPosition(legacy, pressed.ToUnityPosition(), "Count-only slots reconstruct the drop.");
            Assert.That(legacy.ObjectInfo.GameBoxPosition, Is.EqualTo(pressed));
            for (int cycle = 0; cycle < 2; cycle++)
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                ObjectMovementAssertPosition(legacy, pressed.ToUnityPosition());
            }

            foreach (var saved in new[] { pressed, origin })
            {
                states.Execute(new SceneSaveGlobalObjectPositionCommand(city, room, id, saved.X, saved.Y, saved.Z));
                var pedal = ObjectMovementLoad(city, room).GetSceneObject(id);
                Assert.That(pedal, Is.TypeOf<PedalSwitchObject>());
                Assert.That(pedal.ObjectInfo.Times, Is.Zero);
                ObjectMovementAssertPosition(pedal, saved.ToUnityPosition(), "Info.pos already includes the drop.");
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                ObjectMovementAssertPosition(pedal, saved.ToUnityPosition());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementCarrierLeavingDuringBoardingCancelsTheOldTrip()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "m17";
            const string room = "7";
            const int id = 17;
#elif PAL3A
            const string city = "m07";
            const string room = "2";
            const int id = 3;
#endif
            var scene = ObjectMovementLoad(city, room);
            var carrier = scene.GetSceneObject(id);
            var trip = carrier.InteractAsync(new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = id,
                PlayerActorGameEntity = scene.GetActorGameEntity(0),
            });
            Assert.That(trip.MoveNext(), Is.True);
            var replacement = ObjectMovementLoad(city, room).GetSceneObject(id);
            var position = replacement.ScriptMovementPosition;
            Assert.That(trip.MoveNext(), Is.False);
            ObjectMovementAssertPosition(replacement, position);
        }

        private static (GameScene scene, SceneObject target) ObjectMovementFixture()
        {
#if PAL3
            var scene = ObjectMovementLoad("m11", "1");
            const int id = 4;
#elif PAL3A
            var scene = ObjectMovementLoad("m07", "1");
            const int id = 6;
#endif
            var target = scene.GetSceneObject(id);
            Assert.That(target, Is.Not.Null);
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.GetGameEntity(), Is.Not.Null);
            return (scene, target);
        }

        private static ScnObjectInfo ObjectMovementAuthored(GameScene scene, int id) =>
            Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(
                scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos.Single(info => info.Id == id);

        private static string[] ObjectMovementOwnedCells(GameScene scene, int id)
        {
            var map = SavingPointOwnershipMap(scene);
            Assert.That(map, Is.Not.Null, "Native ownership exists in cities as well as mazes.");
            map.Refresh();
            var authored = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(
                scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos;
            int allocation = Array.FindIndex(authored, info => info.Id == id);
            Assert.That(allocation, Is.GreaterThanOrEqualTo(0));
            return ((int[][])Field(map, "_owners")).SelectMany((owners, layer) => owners
                .Select((owner, index) => (owner, index)).Where(cell => cell.owner == allocation)
                .Select(cell => layer + ":" + cell.index)).OrderBy(cell => cell, StringComparer.Ordinal).ToArray();
        }

        private static SceneObjectStateOverride ObjectMovementSaved(GameScene scene, int id)
        {
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName,
                scene.GetSceneInfo().SceneName, id, out var saved), Is.True);
            return saved;
        }

        private static void ObjectMovementAssertPosition(SceneObject target, Vector3 expected, string reason = null)
        {
            Assert.That(Vector3.Distance(target.ScriptMovementPosition, expected), Is.LessThan(.001f), reason);
        }

#if PAL3
        private static void ObjectMovementAssertModeOneAnchor(SceneObject target, Vector3 savedAnchor, string reason)
        {
            var transform = (Transform)target.GetGameEntity().Transform.NativeObject;
            var sceneRoot = (GameObject)Get<SceneManager>().GetSceneRootGameEntity().NativeObject;
            Assert.That(transform.parent, Is.SameAs(sceneRoot.transform));
            // The native body uses six GameBox units; the legacy controller
            // retains its old Unity-unit amplitude. Bound either phase around
            // the saved anchor rather than treating a sampled bob as an anchor.
            Vector3 worldAnchor = sceneRoot.transform.TransformPoint(savedAnchor);
            float localAmplitude = target is StaticOrAnimatedObject { UsesNativeType17: true } ? 6f / 20f : 1f / 6f;
            float amplitude = sceneRoot.transform.TransformVector(Vector3.up).magnitude * localAmplitude;
            Assert.That(Vector3.Distance(transform.position, worldAnchor), Is.LessThanOrEqualTo(amplitude + .005f), reason);
        }
#endif

        private static IEnumerator ObjectMovementRestore99()
        {
            var saves = Get<SaveManager>();
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var card = saves.GetSlotCardData(99);
            Assert.That(card.Readable, Is.True);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "object movement slot99 restore");
            AssertQaAudioMuted();
        }

        private static GameSaveSnapshot ObjectMovementRead99()
        {
            var saves = Get<SaveManager>();
            return ((SaveSlotStore)Field(saves, "_slots")).Read(99,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)).Snapshot;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementFormalCommandUsesCosineCurrentSavePositionAndClearFillOwnership()
        {
            yield return BootAndEnter();
            var (scene, target) = ObjectMovementFixture();
            Vector3 start = target.ScriptMovementPosition;
            var authored = ObjectMovementAuthored(scene, target.ObjectInfo.Id);
            string[] originalCells = ObjectMovementOwnedCells(scene, target.ObjectInfo.Id);
            Assert.That(originalCells, Is.Not.Empty);
            Vector3 offset = new GameBoxVector3(40, 0, 20).ToUnityPosition();
            double issued = GameTimeProvider.Instance.TimeSinceStartup;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 40, 0, 20, 1f));
            Assert.That(target.HasPendingScriptMovement, Is.True);
            ObjectMovementAssertPosition(target, start, "Issuing positive-duration opcode90 does not teleport.");
            Assert.That(ObjectMovementOwnedCells(scene, target.ObjectInfo.Id), Is.Empty,
                "Common clear executes at issue time.");
            yield return Wait(() => GameTimeProvider.Instance.TimeSinceStartup - issued >= .25,
                "a positive native movement sample");
            double elapsed = GameTimeProvider.Instance.TimeSinceStartup - issued;
            Assert.That(elapsed, Is.LessThan(1d), "The sample must be inside the timed state.");
            float ratio = (1f - Mathf.Cos(Mathf.PI * (float)elapsed)) * .5f;
            Assert.That(Vector3.Distance(target.ScriptMovementPosition, start + offset * ratio), Is.LessThan(.002f));
            Assert.That(GameBoxVector3.Distance(target.ObjectInfo.GameBoxPosition,
                target.ScriptMovementPosition.ToGameBoxPosition()), Is.LessThan(.01f));
            var saved = ObjectMovementSaved(scene, target.ObjectInfo.Id);
            Assert.That(GameBoxVector3.Distance(saved.GameBoxPosition.Value,
                target.ScriptMovementPosition.ToGameBoxPosition()), Is.LessThan(.01f));
            Assert.That(saved.ScriptMoved, Is.EqualTo(1u));
            Assert.That(saved.ScriptMovementRecordEligible, Is.True);
            Assert.That(ObjectMovementOwnedCells(scene, target.ObjectInfo.Id), Is.Empty);
            yield return Wait(() => !target.HasPendingScriptMovement, "opcode90 fill completion");
            ObjectMovementAssertPosition(target, start + offset);
            Assert.That(ObjectMovementOwnedCells(scene, target.ObjectInfo.Id), Is.Not.Empty);
            Assert.That(ObjectMovementAuthored(scene, target.ObjectInfo.Id).GameBoxPosition,
                Is.EqualTo(authored.GameBoxPosition), "Runtime savepos must not mutate cached resource SCN.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementHiddenQueuePausesAndRepeatedCommandsCaptureTheirIssueTimePose()
        {
            yield return BootAndEnter();
            var (scene, target) = ObjectMovementFixture();
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 100, 0, 0, 1f));
            yield return Wait(() => Vector3.Distance(target.ScriptMovementPosition,
                ObjectMovementAuthored(scene, target.ObjectInfo.Id).GameBoxPosition.ToUnityPosition()) > .1f,
                "first movement progress");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            Vector3 hidden = target.ScriptMovementPosition;
            Quaternion rotation = target.RetainedRuntimePose.Value.Rotation;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 0, 20, 0, .5f));
            Assert.That(target.HasPendingScriptMovement, Is.True);
            yield return new WaitForSecondsRealtime(.25f);
            ObjectMovementAssertPosition(target, hidden, "Hidden native objects retain, but do not advance, Common.");
            Assert.That(ObjectMovementOwnedCells(scene, target.ObjectInfo.Id), Is.Empty);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            Assert.That(Quaternion.Angle(target.GetGameEntity().Transform.Rotation, rotation), Is.LessThan(.001f));
            yield return Wait(() => !target.HasPendingScriptMovement, "both queued positive movements");
            ObjectMovementAssertPosition(target, hidden + new GameBoxVector3(0, 20, 0).ToUnityPosition(),
                "The second target is captured while hidden, rather than relative to the first endpoint.");
            Assert.That(ObjectMovementOwnedCells(scene, target.ObjectInfo.Id), Is.Not.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementUiAndFormalBattlePauseTheWorldQueueWithoutCancelingIt()
        {
            yield return BootAndEnter();
            var (scene, target) = ObjectMovementFixture();
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(target.ObjectInfo.Id, 120, 0, 0, 4f));
            yield return Wait(() => Vector3.Distance(target.ScriptMovementPosition, start) > .1f, "pre-pause movement");
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
            Vector3 paused = target.ScriptMovementPosition;
            yield return new WaitForSecondsRealtime(.25f);
            ObjectMovementAssertPosition(target, paused);
            Assert.That(target.HasPendingScriptMovement, Is.True);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var settings = Get<Settings.GameSettings>();
            bool enabled = settings.IsTurnBasedCombatEnabled;
            settings.IsTurnBasedCombatEnabled = true;
            settings.MusicVolume = settings.SfxVolume = 0f;
            try
            {
                var enemy = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc &&
                    actor.Info.MonsterIds[0] != 0).OrderBy(actor => actor.Id).FirstOrDefault();
                Assert.That(enemy, Is.Not.Null, "The actual opcode90 maze must contain a real combat NPC.");
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                // Formal collision delivery, not a claim of physical enemy pursuit.
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
                paused = target.ScriptMovementPosition;
                yield return new WaitForSecondsRealtime(.25f);
                ObjectMovementAssertPosition(target, paused);
                Assert.That(target.HasPendingScriptMovement, Is.True);
                var battleView = (global::Pal3.BattleEditor.BattlePreview)Field(Get<BattleManager>(), "_view");
                var rendered = (RenderTexture)Field(battleView.View, "_presented");
                Assert.That(rendered, Is.Not.Null, "The real battle LateUpdate must publish an offscreen image.");
                Assert.That(battleView.View.Root.GetComponentsInChildren<Rendering.Renderer.Mv3ModelRenderer>().Length,
                    Is.GreaterThanOrEqualTo(2), "Both sides must have actual character models.");
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(rendered.width, rendered.height, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = rendered;
                    image.ReadPixels(new Rect(0, 0, rendered.width, rendered.height), 0, 0);
                    image.Apply();
                    Assert.That(image.GetPixels32().Distinct().Count(), Is.GreaterThan(8),
                        "The cached battle must contain rendered scenery, not a black or clear target.");
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.Destroy(image);
                }
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                Get<BattleManager>().ExitBattle();
                settings.IsTurnBasedCombatEnabled = enabled;
                settings.MusicVolume = settings.SfxVolume = 0f;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                AssertQaAudioMuted();
            }
            yield return Wait(() => !target.HasPendingScriptMovement, "movement resumes after battle");
            ObjectMovementAssertPosition(target, start + new GameBoxVector3(120, 0, 0).ToUnityPosition());
            Assert.That(UnityEngine.Camera.allCameras.Any(camera => camera.enabled && camera.cullingMask != 0), Is.True,
                "Returning to exploration must restore a world camera.");
            Assert.That(UnityEngine.Camera.allCameras.Any(camera => camera.name == "Battle HUD"), Is.False,
                "The blank display camera must not survive battle exit.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementSceneDisposalDiscardsTheOldQueueAndZeroDurationIsExplicitCompatibility()
        {
            yield return BootAndEnter();
            var (scene, target) = ObjectMovementFixture();
            int id = target.ObjectInfo.Id;
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 80, 0, 0, 10f));
            yield return null;
            Assert.That(target.HasPendingScriptMovement, Is.True);
            string city = scene.GetSceneInfo().CityName;
            string room = scene.GetSceneInfo().SceneName;
            var beforeReset = ObjectMovementLoad(city, room).GetSceneObject(id);
            Assert.That(target.HasPendingScriptMovement, Is.False);
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 40, 0, 0, 10f));
            Assert.That(beforeReset.HasPendingScriptMovement, Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(beforeReset.HasPendingScriptMovement, Is.False);
            var fresh = ObjectMovementLoad(city, room).GetSceneObject(id);
            ObjectMovementAssertPosition(fresh, start);
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 12, 0, 0, 0f));
            ObjectMovementAssertPosition(fresh, start,
                "No shipped opcode90 has zero duration; the safe compatibility path waits for a world tick.");
            Assert.That(fresh.HasPendingScriptMovement, Is.True);
            yield return Wait(() => !fresh.HasPendingScriptMovement, "zero-duration safe compatibility tick");
            ObjectMovementAssertPosition(fresh, start + new GameBoxVector3(12, 0, 0).ToUnityPosition());
            Assert.That(float.IsNaN(fresh.ScriptMovementPosition.x), Is.False);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementVisibilityUsesTheSameEligibilityForWorldAndArchive()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = ObjectMovementLoad("m06", "1");
            // 27 and 29 use the same model but different p[1]. Saving point
            // 32 is hidden by the room script and starts visible in the SCN.
            foreach (int id in new[] { 27, 29, 32 })
            {
                Assert.That(scene.GetSceneObject(id).IsActivated, Is.True);
                scene.Execute(new SceneActivateObjectCommand(id, 0));
                Assert.That(scene.GetSceneObject(id).IsActivated, Is.False);
                Assert.That(scene.GetSceneObject(id).ObjectInfo.ScriptActivated, Is.EqualTo(1u));
            }

            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var checkpoint = ObjectMovementRead99();
            var records = checkpoint.NativeArchiveQueries.Scenes.Single(s =>
                NativeArchiveQueryNames.Matches(s.City, "m06") && s.Room == "1").Records;
            foreach (int id in new[] { 27, 29, 32 })
            {
                Assert.That(records.Any(r => r.Id == id), Is.EqualTo(id == 29));
                Assert.That(checkpoint.World.Any(r => r.City == "m06" && r.Scene == "1" && r.Id == id), Is.EqualTo(id == 29));
            }

            // Do not run entry script 6003 here. It would hide 32 again.
            scene = ObjectMovementLoad("m06", "1");
            Assert.That(scene.GetSceneObject(32).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(27).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(29).IsActivated, Is.False);

            // Once movement is admitted the latest visibility must survive,
            // even if the scene is captured before the first movement tick.
            scene.Execute(new SceneActivateObjectCommand(27, 0));
            scene.Execute(new SceneMoveObjectCommand(27, 20f, 0f, 0f, 1f));
            var moved = ObjectMovementSaved(scene, 27);
            Assert.That(moved.ScriptMoved, Is.EqualTo(1u));
            Assert.That(moved.ScriptActivated, Is.EqualTo(1u));
            Assert.That(moved.IsActivated, Is.False);
            scene = ObjectMovementLoad("m06", "1");
            Assert.That(scene.GetSceneObject(27).IsActivated, Is.False);

            Get<SceneStateManager>().RestoreOverrides(checkpoint.World);
            scene = ObjectMovementLoad("m06", "1");
            Assert.That(scene.GetSceneObject(27).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(29).IsActivated, Is.False);
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShushanTreasurePortalSurvivesReloadAndReentryUntilUsed()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            Get<Script.IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 90100);
            var scene = ObjectMovementLoad("q02", "ht");
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.False);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 131, 172));
            var movement = scene.GetActorGameEntity(0).GetComponent<Actor.Controllers.ActorMovementController>();
            var tree = scene.GetTilemap().GetWorldPosition(new Vector2Int(135, 172), 0);
            Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (tree, false) }, true), Is.True);
            yield return Wait(() => scene.GetSceneObject(30).IsActivated, "Tree trigger runs Q02/1301");
            Assert.That(scene.GetSceneObject(29).ObjectInfo.Times, Is.Zero);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var revision = saves.GetSlotCardData(99).Revision;
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.True, "Reload before entering the portal");
            Assert.That(revision.Matches(saves.GetSlotCardData(99).Revision), Is.True);

            ObjectMovementLoad("q02", "hl");
            scene = ObjectMovementLoad("q02", "ht");
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.True, "Return after changing rooms");
            Pal3.Instance.Execute(new PlayerActorTilePositionUpdatedNotification(147, 160, 0, false));
            yield return Wait(() => scene.GetSceneObject(31).IsActivated && !scene.GetSceneObject(30).IsActivated,
                "Q02/1302 transfers the player and opens the return route");
            Assert.That(scene.GetSceneObject(29).IsActivated, Is.False);
            Assert.That(scene.GetActorGameEntity(0).GetComponent<Actor.Controllers.ActorMovementController>().GetTilePosition(),
                Is.EqualTo(new Vector2Int(591, 148)));
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(31).IsActivated, Is.True, "Reload on the treasure side");
            Assert.That(scene.GetSceneObject(32).IsActivated, Is.True);
            Pal3.Instance.Execute(new PlayerActorTilePositionUpdatedNotification(591, 155, 0, false));
            yield return Wait(() => !scene.GetSceneObject(31).IsActivated, "Q02/1303 closes the return route");
            Assert.That(scene.GetActorGameEntity(0).GetComponent<Actor.Controllers.ActorMovementController>().GetTilePosition(),
                Is.EqualTo(new Vector2Int(148, 154)));
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneObject(30).IsActivated || scene.GetSceneObject(31).IsActivated ||
                scene.GetSceneObject(32).IsActivated, Is.False, "Returning completes the one-time route");

            ObjectMovementLoad("q02", "hl");
            scene = ObjectMovementLoad("q02", "ht");
            Assert.That(scene.GetSceneObject(29).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(31).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(32).IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShushanTreasurePortalUsesTheImportedTreeRecordAfterRestore()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            // The importer sets ScriptMoved even when its native DWORD is zero.
            var tree = new SavedSceneObject { City = "q02", Scene = "ht", Id = 29 };
            tree.State.TimesCount = 0;
            tree.State.ScriptMoved = 0;
            tree.State.ScriptMovementRecordEligible = true;
            Get<SceneStateManager>().RestoreOverrides(new[] { tree });
            var scene = ObjectMovementLoad("q02", "ht");
            Assert.That(scene.GetSceneObject(29).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(30).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(30).ObjectInfo.InitActive, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(31).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(32).IsActivated, Is.False);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyAutoTriggerRecoversOnlyAfterAnUnarchivedRoomVisit()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var state = Get<SceneStateManager>();
#if PAL3
            const string city = "q16", room = "q16";
            const int id = 67;
#elif PAL3A
            const string city = "q02", room = "ht";
            const int id = 30;
#endif
            var old = new SavedSceneObject { City = city, Scene = room, Id = id };
            old.State.TimesCount = 0;
            old.State.LayerIndex = 0;
            state.RestoreOverrides(new[] { old });
            state.NativeArchiveQueries.Restore(null);
            var scene = ObjectMovementLoad(city, room);
            Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.Zero, "Unknown history is not evidence of absence.");

            // A checkpoint and an ordinary arrival have different semantics.
            state.NativeArchiveQueries.Publish(city, room, Array.Empty<NativeArchiveQueryRecord>());
            scene = Get<SceneManager>().LoadScene(city, room, saveCurrentScene: false, restoreCheckpointObjects: true);
            Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.Zero);
            scene = ObjectMovementLoad(city, room);
            Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.EqualTo(1));
            var saved = ObjectMovementSaved(scene, id);
            Assert.That(saved.TimesCount, Is.Null);
            Assert.That(saved.LayerIndex, Is.Zero);
            Assert.That(old.State.TimesCount, Is.Zero, "Never mutate the source slot.");

            // Neither actual archive rows nor positions explicitly marked as
            // persistent may be undone by the count-only correction.
            var file = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath(city, room));
            state.RestoreOverrides(new[] { old });
            state.NativeArchiveQueries.Publish(city, room, new[] { new NativeArchiveQueryRecord { Id = id, Type = 0 } });
            state.ResetTransientTriggerUses(file);
            Assert.That(ObjectMovementSaved(scene, id).TimesCount, Is.Zero);
            state.NativeArchiveQueries.Publish(city, room, Array.Empty<NativeArchiveQueryRecord>());
            ObjectMovementSaved(scene, id).ScriptMovementRecordEligible = true;
            state.ResetTransientTriggerUses(file);
            Assert.That(ObjectMovementSaved(scene, id).TimesCount, Is.Zero);
#if PAL3
            // Old PAL3 85 has visibility but no separate activation flag.
            old.State.IsActivated = true;
            old.State.TimesCount = null;
            state.RestoreOverrides(new[] { old });
            scene = ObjectMovementLoad(city, room);
            Assert.That(scene.GetSceneObject(id).IsInteractableBasedOnTimesCount(), Is.True);
            scene = ObjectMovementLoad(city, room);
            Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.Zero);
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AutoTriggerUsesOnlySurviveWhenTheObjectIsArchived()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var state = Get<SceneStateManager>();
#if PAL3
            const string city = "q16", room = "q16";
            const int id = 67;
#elif PAL3A
            const string city = "q02", room = "ht";
            const int id = 30;
            // Older builds persisted 1301's activation without a script flag.
            state.RestoreOverrides(new[]
            {
                new SavedSceneObject { City = city, Scene = room, Id = id, State = new SceneObjectStateOverride { IsActivated = true } },
            });
#endif
            var scene = ObjectMovementLoad(city, room);
            var trigger = scene.GetSceneObject(id);
#if PAL3A
            // Ordinary arrival discards the legacy transient activation. Reopen
            // the trigger with command 85 before spending its live use.
            Assert.That(trigger.IsActivated, Is.False);
            Assert.That(state.TryGetSceneObjectStateOverride(city, room, id, out _), Is.False);
            scene.Execute(new SceneActivateObjectCommand(id, 1));
#endif
            Assert.That(trigger.IsActivated, Is.True);
            Assert.That(trigger.IsInteractableBasedOnTimesCount(), Is.True);
            Assert.That(trigger.IsInteractableBasedOnTimesCount(), Is.False);
#if PAL3A
            scene.Execute(new SceneActivateObjectCommand(id, 0));
            Assert.That(trigger.IsActivated, Is.False);
#endif
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var checkpoint = ObjectMovementRead99();
            state.RestoreOverrides(checkpoint.World);
            scene = ObjectMovementLoad(city, room);
            trigger = scene.GetSceneObject(id);
            bool recorded = checkpoint.World.Any(row => row.City == city && row.Scene == room && row.Id == id);
            Assert.That((recorded, trigger.ObjectInfo.Times, trigger.IsActivated),
                Is.EqualTo((false, (byte)1, ObjectMovementAuthored(scene, id).InitActive != 0)));

#if PAL3A
            scene.Execute(new SceneActivateObjectCommand(id, 1));
#endif
            Assert.That(trigger.IsInteractableBasedOnTimesCount(), Is.True);
#if PAL3
            scene.Execute(new SceneActivateObjectCommand(id, 0));
#elif PAL3A
            scene.Execute(new SceneMoveObjectCommand(id, 20f, 0f, 0f, 1f));
#endif
            Assert.That(ObjectMovementSaved(scene, id).TimesCount, Is.EqualTo(0));
            scene = ObjectMovementLoad(city, room);
            Assert.That(scene.GetSceneObject(id).IsInteractableBasedOnTimesCount(), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementCityFormalCommandUsesTheNativeLogicalOwnerMap()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
#if PAL3
            // Real _q03_q03 entry1501 shows object59 only while the main
            // story value is in [20701,21300). Keep that native entry active.
            Pal3.Instance.Execute(new ScriptVarSetValueCommand(ScriptConstants.MainStoryVariableId, 20701));
            var scene = ObjectMovementLoad("q03", "q03");
            const int id = 59;
#elif PAL3A
            var scene = ObjectMovementLoad("q04", "wnn02");
            const int id = 5;
#endif
            var target = scene.GetSceneObject(id);
            Assert.That(target, Is.Not.Null);
            if (!target.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            var authored = ObjectMovementAuthored(scene, id);
#if PAL3
            Assert.That(authored.GameBoxYRotation, Is.EqualTo(178f));
#elif PAL3A
            Assert.That(authored.GameBoxYRotation, Is.EqualTo(74f));
#endif
            Quaternion rotation = target.GetGameEntity().Transform.Rotation;
            Assert.That(SavingPointOwnershipMap(scene), Is.Not.Null,
                "Scene.Create builds logical ownership in cities; minimap HUD visibility is independent.");
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 20, 120, 0, .1f));
            Assert.That(ObjectMovementOwnedCells(scene, id), Is.Empty);
            yield return Wait(() => !target.HasPendingScriptMovement, "real city opcode90");
            Vector3 destination = start + new GameBoxVector3(20, 120, 0).ToUnityPosition();
            Assert.That(target.ScriptMovementPosition.x, Is.EqualTo(destination.x).Within(.001f));
            Assert.That(target.ScriptMovementPosition.z, Is.EqualTo(destination.z).Within(.001f));
            // PAL3's real jq38 target has its own vertical idle animation.
            // The savepos anchor is sampled by Common, before that special body.
            Vector3 savedAnchor = target.ObjectInfo.GameBoxPosition.ToUnityPosition();
            Assert.That(ObjectMovementOwnedCells(scene, id), Is.Not.Empty);
            yield return null;
            yield return null;
#if PAL3
            ObjectMovementAssertModeOneAnchor(target, savedAnchor,
                "The actual mode1 target oscillates around its moved Info.pos, not the authored Y.");
#elif PAL3A
            ObjectMovementAssertPosition(target, savedAnchor);
#endif
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
#if PAL3
            var visibleSnapshot = ObjectMovementRead99();
            Assert.That(visibleSnapshot.Variables[ScriptConstants.MainStoryVariableId], Is.EqualTo(20701));
            var visibleState = visibleSnapshot.World.Single(entry => entry.City == "q03" &&
                entry.Scene == "q03" && entry.Id == id).State;
            Assert.That(visibleState.IsActivated ?? authored.InitActive == 1, Is.True);
#endif
            yield return ObjectMovementRestore99();
            target = Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
            Assert.That(target.IsActivated, Is.True);
            yield return null;
            yield return null;
#if PAL3
            ObjectMovementAssertModeOneAnchor(target, savedAnchor,
                "Visible typed restoration must survive subsequent mode1 LateUpdates.");
#elif PAL3A
            ObjectMovementAssertPosition(target, savedAnchor);
#endif
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
#if PAL3
            // At the upper boundary the same actual entry hides object59.
            // A saved hidden state inside the visible window would be shown
            // by the native entry and would not be a valid hidden fixture.
            Pal3.Instance.Execute(new ScriptVarSetValueCommand(ScriptConstants.MainStoryVariableId, 21300));
#endif
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
#if PAL3
            var hiddenSnapshot = ObjectMovementRead99();
            Assert.That(hiddenSnapshot.Variables[ScriptConstants.MainStoryVariableId], Is.EqualTo(21300));
            Assert.That(hiddenSnapshot.World.Single(entry => entry.City == "q03" &&
                entry.Scene == "q03" && entry.Id == id).State.IsActivated, Is.False);
#endif
            yield return ObjectMovementRestore99();
            target = Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
            Assert.That(target.IsActivated, Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(Quaternion.Angle(target.GetGameEntity().Transform.Rotation, rotation), Is.LessThan(.001f),
                "The actual rotated SCN model keeps its orientation through hidden native restore and85 show.");
            ObjectMovementAssertPosition(target, savedAnchor);
            yield return null;
            yield return null;
#if PAL3
            ObjectMovementAssertModeOneAnchor(target, savedAnchor,
                "The restored85 display keeps the saved anchor after subsequent idle-animation frames.");
#elif PAL3A
            ObjectMovementAssertPosition(target, savedAnchor);
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementMidwayActualSaveRestoresTheCurrentPositionWithoutSerializingTheQueue()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var (scene, target) = ObjectMovementFixture();
            int id = target.ObjectInfo.Id;
            string[] createdCells = ObjectMovementOwnedCells(scene, id);
            Vector3 start = target.ScriptMovementPosition;
            Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 625, 0, 8.3f, 8f));
            yield return Wait(() => Vector3.Distance(target.ScriptMovementPosition, start) > 3f,
                "substantial midpoint before saving");
            var (point, player) = PositionForSavingPoint(scene);
            StartSavingPointFixture(scene, point, player);
            yield return Wait(() => Get<MainMenu>().IsOpen, "real save-point approach opens the native menu");
            Assert.That(target.HasPendingScriptMovement, Is.True);
            Vector3 midpoint = target.ScriptMovementPosition;
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot snapshot = ObjectMovementRead99();
            Assert.That(snapshot.KeepSceneEntryObjectChanges, Is.True);
            var stored = snapshot.World.Single(entry => entry.Id == id &&
                entry.City.Equals(scene.GetSceneInfo().CityName, StringComparison.OrdinalIgnoreCase) &&
                entry.Scene.Equals(scene.GetSceneInfo().SceneName, StringComparison.OrdinalIgnoreCase)).State;
            Assert.That(GameBoxVector3.Distance(stored.GameBoxPosition.Value, midpoint.ToGameBoxPosition()), Is.LessThan(.01f));
            Assert.That(stored.ScriptMoved, Is.EqualTo(1u));
            yield return ObjectMovementRestore99();
            var restoredScene = Get<SceneManager>().GetCurrentScene();
            var restored = restoredScene.GetSceneObject(id);
            ObjectMovementAssertPosition(restored, midpoint);
            Assert.That(restored.HasPendingScriptMovement, Is.False,
                "Original archive records contain Info/SubObj, not unfinished Common queues.");
#if PAL3
            CollectionAssert.AreEqual(createdCells, ObjectMovementOwnedCells(restoredScene, id),
                "PAL3 type17 generic flag tail moves render without repainting the created owner.");
#elif PAL3A
            Assert.That(restored.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(ObjectMovementOwnedCells(restoredScene, id), Is.Not.Empty);
            Assert.That(ObjectMovementOwnedCells(restoredScene, id), Is.Not.EqualTo(createdCells),
                "PAL3A type22 state2/flag1 fills at saved Info.pos.");
#endif
            yield return new WaitForSecondsRealtime(.2f);
            ObjectMovementAssertPosition(restored, midpoint);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementLegacyLoadResaveReloadRetainsItsCheckpointPolicy()
        {
            yield return BootAndEnter();
#if PAL3A
            using var waterProcess = new NativeWaterProcessScope();
#endif
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
#if PAL3
            var scene = ObjectMovementLoad("m08", "3");
            const int id = 14;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m08", "3", 13, 1));
            var updatedInfo = scene.GetSceneObject(13).ObjectInfo;
            updatedInfo.SwitchState = 1;
            scene.GetSceneObject(13).ObjectInfo = updatedInfo;
            Vector3 lower = ObjectMovementAuthored(scene, id).GameBoxPosition.ToUnityPosition() +
                new GameBoxVector3(0, -475, 0).ToUnityPosition();
            Get<SceneStateManager>().Execute(new SceneSaveGlobalObjectPositionCommand("m08", "3", id,
                lower.ToGameBoxPosition().X, lower.ToGameBoxPosition().Y, lower.ToGameBoxPosition().Z));
#elif PAL3A
            var (scene, target) = ObjectMovementFixture();
            int id = target.ObjectInfo.Id;
            Vector3 lower = target.ScriptMovementPosition;
#endif
            var saves = Get<SaveManager>();
            var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            StripType17MetadataForLegacyFixture(legacy);
#if PAL3A
            ProjectPreArchiveAndWaterLegacyFixture(legacy);
#endif
            legacy.KeepSceneEntryObjectChanges = null;
#if PAL3A
            legacy.NativeThreePhaseCycle = null;
#endif
            foreach (var entry in legacy.World)
            {
                entry.State.ScriptMoved = null;
                entry.State.ScriptMovementRecordEligible = null;
            }
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, legacy,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            yield return ObjectMovementRestore99();
            ObjectMovementAssertPosition(Get<SceneManager>().GetCurrentScene().GetSceneObject(id), lower);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True,
                "Controlled service API acquires the same save permission used by actual points.");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(ObjectMovementRead99().KeepSceneEntryObjectChanges, Is.False,
                "Re-saving a legacy session must not silently switch its object entry ordering.");
            yield return ObjectMovementRestore99();
            ObjectMovementAssertPosition(Get<SceneManager>().GetCurrentScene().GetSceneObject(id), lower);
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementOriginalStoryAnimationRecordRetainsItsVisibleCompletedCvdPose()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m08", "3");
            ScnObjectInfo authored = ObjectMovementAuthored(scene, 18);
            Assert.That(authored.Name, Is.EqualTo("wq13.cvd").IgnoreCase);
            Assert.That(authored.Parameters[1], Is.EqualTo(1));
            var bytes = new byte[0x290];
            bytes[0] = authored.Id;
            bytes[1] = 1;
            bytes[2] = authored.Times;
            bytes[3] = authored.SwitchState;
            bytes[0x48] = (byte)authored.Type;
            bytes[0x4A] = authored.LayerIndex;
            bytes[0x25] = unchecked((byte)authored.Parameters[0]);
            for (int index = 0; index < 6; index++)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x4C + index * 4), authored.Parameters[index]);
            void Single(int offset, float value) => BinaryPrimitives.WriteInt32LittleEndian(
                bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
            Single(0x28, authored.GameBoxPosition.X);
            Single(0x2C, authored.GameBoxPosition.Y);
            Single(0x30, authored.GameBoxPosition.Z);
            Single(0x34, authored.GameBoxYRotation);
            Single(0x184, authored.GameBoxXRotation);
            bytes[0x288] = 1;
            var reader = (ObjectMovementOriginalRecordReader)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(ObjectMovementOriginalRecordReader));
            var saved = reader(bytes, authored, scene.GetSceneInfo(), Get<GameResourceProvider>(), 0);
            Assert.That(saved.ScriptMoved, Is.EqualTo(0u));
            Assert.That(saved.NativeType17Record.SubState, Is.EqualTo(1));
            Assert.That(saved.StoryAnimationStarted, Is.Null, "The native child replaces the old duplicate story flag.");
            // Discard the live source before installing the archive fixture.
            // An ordinary room transition correctly captures that source and
            // would overwrite the injected record with its fresh state0.
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Get<SceneStateManager>().RestoreOverrides(new[]
            {
                new SavedSceneObject { City = "m08", Scene = "3", Id = 18, State = saved },
            });
            scene = ObjectMovementLoad("m08", "3");
            var story = (StaticOrAnimatedObject)scene.GetSceneObject(18);
            Assert.That(story.IsActivated, Is.True);
            Assert.That(story.StoryAnimationStarted, Is.True);
            var renderer = story.GetCvdModelRenderer();
            Assert.That(renderer.GetDefaultAnimationDuration(), Is.GreaterThan(0f));
            Assert.That(renderer.GetCurrentAnimationTime(),
                Is.EqualTo(renderer.GetDefaultAnimationDuration() * .99f).Within(.001f),
                "Native typed restore uses Reset(-1), which selects the original99-percent end pose.");
            yield return null;
            Assert.That(renderer.GetCurrentAnimationTime(),
                Is.EqualTo(renderer.GetDefaultAnimationDuration() * .99f).Within(.001f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementM08NativeEntryReplaysItsRealShortMovesOnceWithoutAFalseArchiveRecord()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = ObjectMovementLoad("m08", "3");
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m08", "3", 13, 1));
            var updatedInfo = scene.GetSceneObject(13).ObjectInfo;
            updatedInfo.SwitchState = 1;
            scene.GetSceneObject(13).ObjectInfo = updatedInfo;
            var authored = Enumerable.Range(14, 4).ToDictionary(id => id, id => ObjectMovementAuthored(scene, id));
            foreach (int id in authored.Keys)
                Pal3.Instance.Execute(new SceneMoveObjectCommand(id, 0, -475, 0, .04f));
            yield return Wait(() => authored.Keys.All(id => !scene.GetSceneObject(id).HasPendingScriptMovement),
                "first controlled m08 ladder moves");
            foreach (int id in authored.Keys)
            {
                Assert.That(ObjectMovementSaved(scene, id).ScriptMoved, Is.EqualTo(0u));
                Assert.That(ObjectMovementSaved(scene, id).ScriptMovementRecordEligible, Is.False);
            }
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            Assert.That(ObjectMovementRead99().World.Any(entry => entry.City == "m08" && entry.Scene == "3" &&
                authored.ContainsKey(entry.Id)), Is.False);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            foreach (int id in authored.Keys)
            {
                var ladder = scene.GetSceneObject(id);
                yield return Wait(() => !ladder.HasPendingScriptMovement, "real entry1503 short movement completion");
                ObjectMovementAssertPosition(ladder, authored[id].GameBoxPosition.ToUnityPosition() +
                    new GameBoxVector3(0, -475, 0).ToUnityPosition(),
                    "Native load keeps the actual entry1503 .01-second queue instead of canceling/reapplying it.");
                Assert.That(ladder.ObjectInfo.ScriptMoved, Is.EqualTo(0u));
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementDependentPlatformReloadCapturesTheFreshCurrentMapBeforeEachRecord()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            // Controlled existing archive dependency, followed by real fresh
            // binding and actual save/load. This is not a natural puzzle run.
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m11", "9", 6, 1));
            var scene = ObjectMovementLoad("m11", "8");
            var objects = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath("m11", "8")).ObjectInfos;
            int[] allocations = new[] { 5, 6 }.Select(id => Array.FindIndex(objects, info => info.Id == id)).ToArray();
            var map = SavingPointOwnershipMap(scene);
            Assert.That(map, Is.Not.Null);
            map.Refresh();
            foreach (int id in new[] { 5, 6 })
            {
                var platform = (LiftingPlatformObject)scene.GetSceneObject(id);
                Assert.That(platform.ObjectInfo.DependentSceneName, Is.EqualTo("9").IgnoreCase);
                Assert.That(platform.ObjectInfo.DependentObjectId, Is.EqualTo(6));
                Assert.That(platform.ObjectInfo.GetParameterValue(0), Is.EqualTo(99.5f));
                Assert.That(platform.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(platform.ObjectInfo.LayerIndex, Is.EqualTo(1));
                Assert.That(platform.NativeMapLayer, Is.EqualTo(1),
                    "Fresh MoveTouched runs before archive OnLoad; its effective pmap is already upper.");
                Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(99.5f / 20f).Within(.001f));
            }
            var nonPlatformOwners = ((int[][])Field(map, "_owners")).SelectMany((layer, layerIndex) => layer
                .Select((owner, index) => (owner, index, layerIndex))
                .Where(cell => cell.owner >= 0 && !allocations.Contains(cell.owner))).ToArray();
            Assert.That(nonPlatformOwners, Is.Not.Empty, "The real NAV also contains other authored owners.");
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var snapshot = ObjectMovementRead99();
            foreach (int id in new[] { 5, 6 })
            {
                var stored = snapshot.World.Single(entry => entry.City == "m11" && entry.Scene == "8" && entry.Id == id).State;
                Assert.That(stored.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(stored.ScriptMoved, Is.Null, "Fresh dependency binding does not invent an opcode90 flag.");
            }
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            yield return null;
            yield return null;
            map = SavingPointOwnershipMap(scene);
            map.Refresh();
            foreach (int id in new[] { 5, 6 })
            {
                var platform = (LiftingPlatformObject)scene.GetSceneObject(id);
                Assert.That(platform.ScriptMovementRestore.ClearBeforeRecordCopy, Is.True);
                Assert.That(platform.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(platform.NativeMapLayer, Is.EqualTo(1));
                Assert.That(platform.ObjectInfo.LayerIndex, Is.EqualTo(1));
                Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(99.5f / 20f).Within(.001f));
                Assert.That(ObjectMovementOwnedCells(scene, id), Is.Not.Empty);
            }
            var finalOwners = (int[][])Field(map, "_owners");
            foreach (var cell in nonPlatformOwners)
                Assert.That(finalOwners[cell.layerIndex][cell.index], Is.EqualTo(cell.owner),
                    "The complete dependent sequence must preserve unrelated owner writes.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementOrdinaryPlatformUsesIndependentStatesAndTheRealFractionalHeight()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "8");
            var platform = (LiftingPlatformObject)scene.GetSceneObject(5);
            var authored = ObjectMovementAuthored(scene, 5);
            Assert.That(authored.GetParameterValue(0), Is.EqualTo(99.5f));
            byte nativeSwitch = platform.ObjectInfo.SwitchState;
            float lower = platform.ScriptMovementPosition.y;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(5));
            yield return Wait(() => platform.ScriptMovementSpecialState == 1, "ordinary up state1");
            Assert.That(platform.ObjectInfo.SwitchState, Is.EqualTo(nativeSwitch));
            yield return Wait(() => platform.ScriptMovementSpecialState == 2, "ordinary upper state2");
            Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(99.5f / 20f).Within(.001f));
            Assert.That(platform.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(platform.RuntimeNonBlocking, Is.True);
            yield return Wait(() => !platform.HasPendingScriptMovement, "native two-second endpoint delay");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay,
                "first scripted interaction releases control");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(5));
            yield return Wait(() => platform.ScriptMovementSpecialState == 3, "ordinary down state3");
            Assert.That(platform.ObjectInfo.SwitchState, Is.EqualTo(nativeSwitch));
            yield return Wait(() => platform.ScriptMovementSpecialState == 0, "ordinary lower state0");
            Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(lower).Within(.001f));
            Assert.That(platform.ObjectInfo.LayerIndex, Is.EqualTo(0));
            Assert.That(platform.RuntimeNonBlocking, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementHiddenTowerLiftRetiresItsStandingAreaImmediately()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "4");
            var lift = scene.GetSceneObject(8);
            var oldDeck = lift.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
            var bounds = oldDeck.GetCollider().bounds;
            Assert.That(oldDeck.AllowsStandingAt(bounds.center, 0), Is.True);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 0));
            // Destroy is deferred. LateUpdate may still query this contact at the padded edge.
            Assert.That(oldDeck.AllowsStandingAt(bounds.max, 0), Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 1));
            Assert.That(oldDeck.AllowsStandingAt(bounds.center, 0), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ObjectMovementResumedTowerLiftTransfersOnlyItsCurrentRider()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "4");
            var lift = (LiftingPlatformObject)scene.GetSceneObject(8);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<Actor.Controllers.ActorMovementController>();
            var bank = player.Transform.Position;
            foreach (int layer in new[] { 0, 1 })
            {
                var deck = lift.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
                var standing = scene.GetTilemap().GetWorldPosition(new Vector2Int(318, 265), layer);
                standing.y = deck.GetPlatformHeight();
                movement.SetNavLayer(layer);
                player.Transform.Position = standing;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(movement.IsRidingPlatform(deck), Is.True);

                float start = lift.ScriptMovementPosition.y;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(8));
                yield return Wait(() => Mathf.Abs(lift.ScriptMovementPosition.y - start) > .2f, "tower lift departure");
                Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 0));
                player.Transform.Position = bank;
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "interrupted lift releases input");
                Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 1));
                if (layer == 1)
                {
                    // Reboard the replacement deck for the return trip.
                    deck = lift.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
                    Physics.SyncTransforms();
                    standing.y = deck.GetPlatformHeight();
                    player.Transform.Position = standing;
                    Physics.SyncTransforms();
                }
                yield return Wait(() => lift.ScriptMovementSpecialState == (layer == 0 ? 2 : 0) &&
                    !lift.HasPendingScriptMovement, "resumed lift endpoint");
                Assert.That(lift.ObjectInfo.LayerIndex, Is.EqualTo(1 - layer));
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero, layer == 0 ? "left behind" : "reboarded");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ObjectMovementCarriedSwitchRestoresOnlyRidersAtDeckHeight()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var scene = ObjectMovementLoad("m11", "4");
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            foreach (var (dx, dy, dz, raised, expectedLayer) in new[]
            {
                (0f, 0f, 0f, false, 0), (0f, 3f, 0f, false, 1), (15f, 0f, 0f, false, 1),
                // The south rim extends beyond the last tile owned by the deck.
                (0f, 0f, -1.75f, false, 0), (0f, 0f, -1.85f, false, 1), (0f, 0f, 0f, true, 1),
            })
            {
                var lift = scene.GetSceneObject(8);
                if (raised)
                {
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(8));
                    yield return Wait(() => lift.ScriptMovementSpecialState == 2 && !lift.HasPendingScriptMovement &&
                        Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lift at upper stop");
                    yield return new WaitForFixedUpdate();
                }

                var deck = lift.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
                var player = scene.GetActorGameEntity(playerId);
                var position = scene.GetTilemap().GetWorldPosition(new Vector2Int(318, 265), 0);
                position.x += dx;
                position.z += dz;
                position.y = deck.GetPlatformHeight() + dy;
                player.Transform.Position = position;
                int savedLayer = raised ? 0 : 1;
                player.GetComponent<Actor.Controllers.ActorMovementController>().SetNavLayer(savedLayer);
                Native17Save99();
                Assert.That(ObjectMovementRead99().Actors[playerId].Layer, Is.EqualTo(savedLayer));
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                player = scene.GetActorGameEntity(playerId);
                Assert.That(player.GetComponent<Actor.Controllers.ActorMovementController>().GetCurrentLayerIndex(),
                    Is.EqualTo(expectedLayer), $"offset {dx}, {dy}, {dz}");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ObjectMovementCarriedObjectFreshBindingAndStateOnlyRestorePreserveNativeRecordOrder()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = ObjectMovementLoad("m11", "4");
            var platform = (LiftingPlatformObject)scene.GetSceneObject(8);
            var carried = scene.GetSceneObject(14);
            Assert.That(ObjectMovementAuthored(scene, 8).GameBoxPosition.Y,
                Is.Not.EqualTo(ObjectMovementAuthored(scene, 14).GameBoxPosition.Y),
                "The real SCN has a fractional initial Y difference, so binding is observable.");
            Assert.That(carried.ScriptMovementPosition.y, Is.EqualTo(platform.ScriptMovementPosition.y).Within(.001f),
                "Fresh native map binding calls MoveTouched even when no archive record exists.");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(8));
            yield return Wait(() => platform.ScriptMovementSpecialState == 2, "carried platform upper state");
            yield return Wait(() => !platform.HasPendingScriptMovement, "carried platform endpoint delay");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay,
                "carried platform interaction releases control");
            Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(147.5f / 20f).Within(.001f));
            Assert.That(carried.ScriptMovementPosition.y, Is.EqualTo(platform.ScriptMovementPosition.y).Within(.001f));
            Assert.That(carried.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(147.5f).Within(.01f));
            Assert.That(platform.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(carried.ObjectInfo.LayerIndex, Is.EqualTo(1));
            string[] carriedCells = ObjectMovementOwnedCells(scene, 14);
            Assert.That(carriedCells, Has.Length.EqualTo(50),
                "The real carried CVD owns all 50 cells after the ordinary endpoint's MoveTouched.");
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var stored = ObjectMovementRead99().World.Single(entry => entry.City == "m11" && entry.Scene == "4" && entry.Id == 8).State;
            Assert.That(stored.ScriptMoved, Is.Null, "Ordinary interaction must not invent opcode90.");
            Assert.That(stored.ScriptMovementSpecialState, Is.EqualTo(2));
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            platform = (LiftingPlatformObject)scene.GetSceneObject(8);
            carried = scene.GetSceneObject(14);
            Assert.That(platform.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(platform.ScriptMovementPosition.y, Is.EqualTo(147.5f / 20f).Within(.001f));
            Assert.That(carried.ScriptMovementPosition.y, Is.EqualTo(platform.ScriptMovementPosition.y).Within(.001f));
            Assert.That(carried.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(carried.NativeMapLayer, Is.EqualTo(1));
            string[] restoredCells = ObjectMovementOwnedCells(scene, 14);
            Assert.That(restoredCells, Is.Empty,
                "Native OnLoad's final platform8 fill covers the complete 50-cell carried14 footprint; its generic tail does not refill it.");
            var map = SavingPointOwnershipMap(scene);
            var objects = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath("m11", "4")).ObjectInfos;
            int platformAllocation = Array.FindIndex(objects, info => info.Id == 8);
            var owners = (int[][])Field(map, "_owners");
            foreach (string cell in carriedCells)
            {
                string[] address = cell.Split(':');
                Assert.That(address[0], Is.EqualTo("1"));
                Assert.That(owners[1][int.Parse(address[1], System.Globalization.CultureInfo.InvariantCulture)],
                    Is.EqualTo(platformAllocation), "Every previously carried-owned cell is covered by the native final platform fill.");
            }
            Assert.That(map.GetOwner(1, 318, 265), Is.EqualTo(platformAllocation),
                "Native state2 OnLoad fills platform8 after MoveTouched14; the final shared cell belongs to8.");
        }
#endif
    }
}


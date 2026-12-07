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
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Nav;
    using Dev;
    using Engine.Extensions;
    using Engine.Navigation;
    using Engine.Services;
    using GamePlay;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    // WORKSPACE CANDIDATE; requires EntryPoseAdapterDraft-v3. Eight whole methods,
    // not a runtime result. No fake natural original archive is constructed.
    public sealed partial class NativeMenuPlayTests
    {
        private sealed class GhostEntryProcessIsolation : IDisposable
        {
            private readonly NativePlayerEntryPose[] _before = NativeMainActorPoseState.Process.CaptureForIsolation();

            public void Dispose() => NativeMainActorPoseState.Process.RestoreForIsolation(_before);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryFormalSetYThenTileAndFirstStartPreserveRawYAndUnwrappedHeading()
        {
            using var poses = new GhostEntryProcessIsolation(); // includes failed Boot/early assertions
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            const float rawY = 37.125f;
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, rawY));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, 725));
            var scene = Get<SceneManager>().GetCurrentScene();
            var entity = scene.GetActorGameEntity(0);
            var movement = entity.GetComponent<ActorMovementController>();
            Vector2Int tile = scene.GetTilemap().GetTilePosition(entity.Transform.Position, movement.GetCurrentLayerIndex());
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            NativePlayerEntryPose before = NativeMainActorPoseState.Process.Read(0);
            Assert.That(before.LogicalYGB, Is.EqualTo(rawY));
            Assert.That(before.NativeYawDegrees, Is.EqualTo(725f));
            Assert.That(before.CompatibleHeading, Is.False);
            Assert.That(entity.Transform.Position.y * 20f, Is.Not.EqualTo(rawY),
                "The actual tile setter resamples display ground without defining the process logicalY.");
            GhostHuntRound round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            Assert.That((bool)Field(round, "_capturedNativePlayerEntry"), Is.False);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Rotate = true });
            Vector3 editingAim = (Vector3)Field(round, "_aim");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.EqualTo(7));
            Assert.That(GhostPosePlayer(round).Logical.Y, Is.EqualTo(rawY));
            Assert.That(GhostPosePlayer(round).Wanted.Y, Is.EqualTo(rawY));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((bool)Field(round, "_nativeEntryLogicalYKnown"), Is.True);
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);
            Vector3 forward = GhostRecoveryPlayer(round).Root.transform.forward;
            Vector3 playingAim = (Vector3)Field(round, "_aim");
            Assert.That(Math.Abs(playingAim.y), Is.LessThan(.00001f));
            Assert.That(Vector3.Dot(playingAim.normalized, forward.normalized), Is.GreaterThan(.9999f));
            Assert.That(Vector3.Dot(editingAim.normalized, playingAim.normalized), Is.LessThan(.9f),
                "The negative control must rotate the cursor away from the inherited player direction.");
            // The old normal-ghost publication helper intentionally asserts
            // logicalY0; it cannot be reused for a nonzero inherited main role.
            var pose = GhostPosePlayer(round);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(pose.Logical.ToUnityPosition()));
            Assert.That(pose.Wanted, Is.EqualTo(pose.Logical));
            Assert.That(pose.Ground.X, Is.EqualTo(pose.Logical.X));
            Assert.That(pose.Ground.Z, Is.EqualTo(pose.Logical.Z));
            Assert.That(pose.Render.X, Is.EqualTo(pose.Ground.X));
            Assert.That(pose.Render.Z, Is.EqualTo(pose.Ground.Z));
            Assert.That(pose.Render.Y, Is.EqualTo(pose.Ground.Y + 2f));
            Assert.That(GhostRecoveryPlayer(round).Root.transform.position, Is.EqualTo(pose.Render.ToUnityPosition()));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryEditingCursorCannotLeakIntoBloodYawOrTheActualPaperThrowDirection()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, -445));
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Rotate = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Rotate = true });
            Vector3 editing = (Vector3)Field(round, "_aim");
            yield return null;
            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(-445f));
            Assert.That(Math.Abs(((Vector3)Field(round, "_aim")).y), Is.LessThan(.00001f));
            yield return TitleGhostFrame(round);
            // Actual blood UI dispatch consumes inherited native yaw directly.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            var blood = (GhostHuntPropState)GhostPropsStates(round)[0];
            GhostPropsAssertModel(round, blood, "DJ01");
            Assert.That(blood.RotationY, Is.EqualTo(-445f));
            GhostPropsSetStock(1, 1);
            yield return GhostPropsSelect(round, 1);
            var cursor = GhostPropsCursorPair(round);
            GameBoxVector3 render = GhostPosePlayer(round).Render;
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = GhostPropsPointer(round, cursor.First),
            });
            Assert.That(GhostPropsStock(1), Is.Zero);
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target));
            yield return GhostPropsReleaseRealWork(round);
            var paper = GhostPropsStates(round).Cast<GhostHuntPropState>().Single(prop => prop.ItemType == 1);
            GhostPropsAssertModel(round, paper, "DJ02");
            Vector2 actual = new Vector2(paper.Target.X - paper.Previous.X, paper.Target.Z - paper.Previous.Z);
            Vector2 target = new Vector2(cursor.Target.X - render.X, cursor.Target.Z - render.Z);
            Assert.That(Vector2.Distance(actual.normalized, target.normalized), Is.LessThan(.0001f));
            Vector3 direction = (Vector3)Field(round, "_aim");
            Assert.That(Math.Abs(direction.y), Is.LessThan(.00001f));
            // Explicitly demonstrate the throw's real target, not an invented
            // fixed forward endpoint or the hidden editing cursor orientation.
            Assert.That(Vector2.Dot(actual.normalized, new Vector2(-direction.x, direction.z).normalized), Is.GreaterThan(.9999f));
            Assert.That(editing.sqrMagnitude, Is.GreaterThan(.1f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryProviderRunsOnlyAtFirstStartAndOldScreenCannotCopyIntoTheNewHost()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 28.75f));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, 725));
            var context = Get<MiniGameHost>().Runtime.Context;
            Func<MiniGameScreen, NativePlayerEntryPose> original = context.CaptureGhostPlayerEntryPose;
            Assert.That(original, Is.Not.Null);
            int calls = 0;
            context.CaptureGhostPlayerEntryPose = requester =>
            {
                calls++;
                return original(requester); // real provider, never a fake pose response
            };
            try
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Assert.That(calls, Is.Zero);
                yield return null;
                GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(GhostPosePlayer(round).Logical.Y, Is.EqualTo(28.75f));
                // Controlled legitimate live Round values discriminate a fresh
                // provider read, while actual Begin/Start own the transition.
                GhostPosePlayer(round).SetLogical(new GameBoxVector3(GhostPosePlayer(round).Logical.X, 45.625f, GhostPosePlayer(round).Logical.Z));
                Call(round, "SetNativePlayerYaw", -1085f, true); // controlled managed writer: compatibleHeading=true
                NativeMainActorPoseState.Process.SetLogicalY(0, 99.25f);
                NativeMainActorPoseState.Process.SetNativeYaw(0, 15f);
                Call(round, "Begin", 1);
                yield return null;
                GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(GhostPosePlayer(round).Logical.Y, Is.EqualTo(45.625f));
                Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(-1085f));
                yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
                Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
                yield return ArmTitleGhostChoice(round);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                yield return null;
                GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
                Assert.That(calls, Is.EqualTo(1), "Actual confirmed Retry does not consult external role state again.");
                Assert.That(GhostPosePlayer(round).Logical.Y, Is.EqualTo(45.625f));
                Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(-1085f));
                MiniGameScreen oldScreen = GhostScreen(round);
                UnityEngine.Events.UnityEvent oldStart = ((Button)Field(round, "_start")).onClick;
                GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
                Assert.That(oldWorld, Is.Not.Null);
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                oldStart.Invoke(); // listener reaches the actual disposed Round guard
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset leaves no admitted story world.");
                GameScene newWorld = SceneStorageLoad("q01", "n04");
                Assert.That(newWorld, Is.Not.Null.And.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
                Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
                GhostHuntRound newest = OpenTitleGhost(0);
                yield return ReadyTitleGhost(newest);
                Assert.That(GhostMechanicsList(newest, "_ghosts").Count, Is.Zero);
                NativePlayerEntryPose[] before = NativeMainActorPoseState.Process.CaptureForIsolation();
                NativePlayerEntryPose rejected = original(oldScreen);
                Assert.That(rejected.LogicalYGB, Is.Null);
                Assert.That(rejected.NativeYawDegrees, Is.Null);
                GhostEntryAssertProcess(before);
                Assert.That(GhostMechanicsList(newest, "_ghosts").Count, Is.Zero);
                oldStart.Invoke();
                Assert.That(calls, Is.EqualTo(1));
                yield return null;
                GhostFixtureStartAndPark(newest, GhostMechanicsFreePoint(newest));
                Assert.That(calls, Is.EqualTo(2));
            }
            finally
            {
                context.CaptureGhostPlayerEntryPose = original;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntrySce204KeepsItsBinaryShapeAndCopiesOnlyForTheNativeCommand()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            var type = typeof(ActorEnablePlayerControlCommand);
            Assert.That(type.GetConstructors().Length, Is.EqualTo(1));
            Assert.That(type.GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType), Is.EqualTo(new[] { typeof(int) }));
            PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
            Assert.That(properties.Select(property => property.Name), Is.EqualTo(new[] { "ActorId" }));
            Assert.That(properties.Single().GetCustomAttribute<SceActorIdAttribute>(), Is.Not.Null);
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((ushort)204);
                writer.Write((ushort)0);
                writer.Write(1);
                writer.Write((ushort)178); // next command detects an added hidden wire parameter
                writer.Write((ushort)0);
                writer.Write(19.125f); // native parameters are stored in reverse order
                writer.Write(0);
            }
            var resolver = new SceCommandTypeResolver();
            resolver.Init();
            var parser = new SceCommandParser(resolver);
            using IBinaryReader reader = new SafeBinaryReader(bytes.ToArray());
            var command = (ActorEnablePlayerControlCommand)parser.ParseNextCommand(reader, 936, out _);
            Assert.That(command.ActorId, Is.EqualTo(1));
            Assert.That(command.CopiesNativePose(), Is.True);
            Assert.That(reader.Position, Is.EqualTo(8));
            var following = (ActorSetYPositionCommand)parser.ParseNextCommand(reader, 936, out _);
            Assert.That(following.ActorId, Is.Zero);
            Assert.That(following.GameBoxYPosition, Is.EqualTo(19.125f));
            Assert.That(reader.Position, Is.EqualTo(bytes.Length));
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 27.625f));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, -725));
            NativeMainActorPoseState.Process.SetLogicalY(1, 88f); // destination precondition, not the tested copy
            NativeMainActorPoseState.Process.SetNativeYaw(1, 12f);
            Pal3.Instance.Execute(command); // decoded original204 through real executors
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(1));
            Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.EqualTo(27.625f));
            Assert.That(NativeMainActorPoseState.Process.Read(1).NativeYawDegrees, Is.EqualTo(-725f));
            NativeMainActorPoseState.Process.SetLogicalY(1, 54.5f);
            NativeMainActorPoseState.Process.SetNativeYaw(1, 44f);
            NativePlayerEntryPose zero = NativeMainActorPoseState.Process.Read(0);
            var modern = ActorEnablePlayerControlCommand.ForBindingOnly(0);
            Assert.That(modern.CopiesNativePose(), Is.False);
            Pal3.Instance.Execute(modern);
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.Zero);
            GhostEntryAssertRole(0, zero);
            Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.EqualTo(54.5f));
            NativePlayerEntryPose[] isolated = NativeMainActorPoseState.Process.CaptureForIsolation();
            Assert.Throws<InvalidOperationException>(() =>
            {
                using var failed = new GhostEntryProcessIsolation();
                NativeMainActorPoseState.Process.SetLogicalY(0, 777.25f);
                NativeMainActorPoseState.Process.SetNativeYaw(1, 1901f);
                throw new InvalidOperationException("Controlled failing Host-test scope: process isolation must unwind.");
            });
            GhostEntryAssertProcess(isolated);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryActualSpaceMovementClearsRawYOnlyOnItsFirstUpdateNotEnqueue()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            var entity = scene.GetActorGameEntity(0);
            var movement = entity.GetComponent<ActorMovementController>();
            Vector3 originalPosition = entity.Transform.Position;
            Quaternion originalRotation = entity.Transform.Rotation;
            bool originalActive = scene.GetActor(0).IsActive;
            try
            {
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 48.125f));
                NativeMainActorPoseState.Process.SetLogicalY(1, 73.75f);
                GameBoxVector3 target = (entity.Transform.Position + Vector3.right * 4f).ToGameBoxPosition();
                Pal3.Instance.Execute(new ActorWalkInSpaceCommand(0, target.X, target.Y, target.Z));
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(48.125f));
                // Same callback cancel proves merely scheduling an AMove is
                // insufficient: no native update happened between these calls.
                movement.CancelMovement();
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(48.125f));
                Pal3.Instance.Execute(new ActorWalkInSpaceCommand(0, target.X, target.Y, target.Z));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(48.125f));
                yield return Wait(() => NativeMainActorPoseState.Process.Read(0).LogicalYGB == 0f,
                    "a real Unity/Pal3 movement update, without invoking the private update method");
                Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.EqualTo(73.75f));
                Assert.That(entity.Transform.Position, Is.Not.EqualTo(originalPosition));
            }
            finally
            {
                movement.CancelMovement();
                if (!entity.IsNullOrDisposed())
                {
                    Pal3.Instance.Execute(new ActorActivateCommand(0, originalActive ? 1 : 0));
                    entity.Transform.Position = originalPosition;
                    entity.Transform.Rotation = originalRotation;
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntrySameProcessResetNewGameSlotAndNativePoseReaderNeverImportPhysicalYAsRawY()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 63.125f));
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.Actors[0].Y = 12.5f; // controlled remake physical checkpoint, not raw/process metadata
            Assert.That((bool)Call(saves, "ValidateSnapshot", snapshot), Is.True);
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(store.Write(99, snapshot, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            string json = JsonConvert.SerializeObject(snapshot);
            Assert.That(json, Does.Not.Contain("LogicalYGB").And.Not.Contain("NativeMainActorPoseState"));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(63.125f));
            // Actual NewGame entry/reset/init-script scheduling. Stop before
            // any story callback can legitimately write a role pose.
            Call(Get<MainMenu>(), "BeginNativeNewGame", (object)null);
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(63.125f));
            Call(Get<ScriptManager>(), "ClearScripts");
            NativeMainActorPoseState.Process.SetLogicalY(0, -17.625f); // current process differs from saved physical12.5
            yield return ObjectMovementRestore99();
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(-17.625f));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0).Transform.Position.y,
                Is.EqualTo(12.5f));
            // No local A full.arc is available in this workspace. A controlled
            // normal 1C record goes through the REAL importer pose reader and
            // RestoreActor hook; this is not fabricated natural full-Arc proof.
            var scene = Get<SceneManager>().GetCurrentScene();
            byte[] record = new byte[0x1c];
            record[0] = 1;
            record[0x10] = 0;
            GameBoxVector3 current = scene.GetActorGameEntity(0).Transform.Position.ToGameBoxPosition();
            using (var writer = new BinaryWriter(new MemoryStream(record)))
            {
                writer.BaseStream.Position = 4;
                writer.Write(current.X);
                writer.Write(901.75f); // record Y is deliberately neither current raw nor restored NAV
                writer.Write(current.Z);
                writer.BaseStream.Position = 0x14;
                writer.Write(725.25f);
                writer.Write(0);
            }
            var read = (GhostEntryPoseReader)typeof(OriginalSaveImporter).GetMethod("ReadPose",
                BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(GhostEntryPoseReader));
            var map = scene.GetTilemap();
            SavedSceneActor imported = read(record, map, map.GetLayerCount(), false);
            Assert.That(imported.Y, Is.Not.EqualTo(901.75f / 20f));
            GhostEntryRestoreActor(scene, imported);
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(-17.625f));
            Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(725.25f));
            NativeMainActorPoseState.Process.InvalidateLogicalY(0);
            GhostEntryRestoreActor(scene, imported);
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null,
                "Unknown history must remain unknown, not fabricated from an Arc record or scene height.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryActualMidThrowRetryFreezesEditingAndDoesNotRearmThrowOnTheFirstPlayingCallback()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 1);
            yield return GhostPropsSelect(round, 1);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = GhostPropsPointer(round, new Vector2(.25f, -.25f)),
            });
            MiniGameModelStage.Character player = GhostRecoveryPlayer(round);
            Assert.That(player.Action, Is.EqualTo("z10"));
            Assert.That(player.Model.TotalGameBoxTicks, Is.EqualTo(6401));
            Assert.That(player.PlaybackTime, Is.LessThan(player.Duration));
            Assert.That(player.PlaybackTime, Is.LessThan(player.EventTime("work")));
            Assert.That(player.Completed, Is.False);
            Assert.That((float)Field(round, "_throwRemaining"), Is.GreaterThan(0f));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            yield return ArmTitleGhostChoice(round);
            Assert.That(player.PlaybackTime, Is.LessThan(player.Duration), "600ms gate does not complete a zero-delta simulated throw.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(player.Action, Is.EqualTo("z10"), "Begin must not 'fix' this by forcibly replacing the hidden player's action.");
            float hiddenTime = player.PlaybackTime;
            Assert.That(player.Completed, Is.False);
            Assert.That(GhostRecoveryVisible(player), Is.False);
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            yield return TitleGhostFrame(round, .2f);
            Assert.That(player.PlaybackTime, Is.EqualTo(hiddenTime));
            Assert.That(player.Action, Is.EqualTo("z10"));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            yield return null;
            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            Assert.That(player.Action, Is.EqualTo("c01"));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            // Controlled safe actual NAV/owner point, with a live stopped bank
            // to exclude unrelated contact. No timer or action mutation here.
            var map = (Tilemap)Field(round, "_map");
            Vector3 safe = ((System.Collections.Generic.IEnumerable<Vector2Int>)Field(round, "_free"))
                .Where(tile => map.TryGetTile(tile, 0, out var data) && data.DistanceToNearestObstacle >= 6)
                .Select(tile => map.GetWorldPosition(tile, 0))
                .First(point => GhostMechanicsOwners(round).GetOwner(point) == byte.MaxValue && (bool)Call(round, "PlacementAllowed", point));
            Call(round, "SetPlayerNativePosition", safe);
            yield return TitleGhostFrame(round);
            Assert.That(player.Action, Is.EqualTo("c01"), "The first real playing model preparation must not return to z10.");
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            Vector3 before = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, .001f, new MiniGameInput { Direction = Vector2.right });
            Vector3 after = (Vector3)Field(round, "_position");
            Assert.That(after.x - before.x, Is.EqualTo(.01f).Within(.00003f), "Actual nonzero direction reaches playing movement instead of stale throw lock.");
            Assert.That(after.z, Is.EqualTo(before.z));
            Assert.That(player.Action, Is.EqualTo("c03"));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryQueuedPathPositionWritesInvalidateEvenAtZeroDeltaWhileEnqueueAndBlockedDoNot()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var scene = Get<SceneManager>().GetCurrentScene();
            var entity = scene.GetActorGameEntity(0);
            var movement = entity.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            NavLayer layer = map.GetLayer(0);
            Vector3 oldPosition = entity.Transform.Position;
            Quaternion oldRotation = entity.Transform.Rotation;
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 });
            int safe = Enumerable.Range(0, layer.Tiles.Length).First(index =>
                index % layer.Width < layer.Width - 2 && layer.Tiles[index].DistanceToNearestObstacle >= 2 &&
                layer.Tiles[index].IsWalkable() && layer.Tiles[index + 1].IsWalkable() &&
                !obstacles.Contains(new Vector2Int(index % layer.Width, index / layer.Width)) &&
                !obstacles.Contains(new Vector2Int(index % layer.Width + 1, index / layer.Width)));
            Vector2Int from = new Vector2Int(safe % layer.Width, safe / layer.Width);
            Vector2Int target = from + Vector2Int.right;
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            var changed = new List<(NavLayer Layer, int Index, NavTile Original)>();
            clock.PauseRequested = () => true;
            try
            {
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 38.625f));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                Pal3.Instance.Execute(new ActorPathToCommand(0, target.x, target.y, 0)); // actual20 owner
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(38.625f));
                // The path worker/coroutine is real; normal controller updates
                // are paused until its production SetupPath has completed.
                yield return Wait(() => movement.IsMovementInProgress(), "actual opcode20 A* path setup");
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(38.625f));
                Vector3 before = entity.Transform.Position;
                Call(movement, "OnUpdateGameEntity", 0f); // accepted native queued position WRITE, even at0dt
                Assert.That(entity.Transform.Position.x, Is.EqualTo(before.x));
                Assert.That(entity.Transform.Position.z, Is.EqualTo(before.z));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null,
                    "Do not infer no commit from zero delta or unchanged displayed XZ.");
                movement.CancelMovement();

                // Independent public ordinary movement is NOT the queued
                // ScriptPath owner. Even its unchanged position assignment
                // must not broadly invalidate the role's known state.
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 39.25f));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                Vector3 unchanged = entity.Transform.Position;
                movement.MoveTowards(unchanged + Vector3.up, MovementMode.Walk,
                    ignoreObstacle: true, maxDistanceDelta: 0f, maxRadiansDelta: 0f);
                Assert.That(entity.Transform.Position, Is.EqualTo(unchanged));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(39.25f));
                // Actual queued Update through public SetupPath takes the
                // pure-vertical early WRITE branch; no reflection flag/hook
                // or manually assigned unknown state supplies the outcome.
                movement.SetupPath(new[] { unchanged + Vector3.up }, MovementMode.Walk,
                    EndOfPathActionType.Idle, ignoreObstacle: true);
                Call(movement, "OnUpdateGameEntity", 0f);
                Assert.That(entity.Transform.Position, Is.EqualTo(unchanged));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null);
                movement.CancelMovement();
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 41.5f));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                unchanged = entity.Transform.Position;
                movement.SetupPath(new[] { unchanged }, MovementMode.Walk,
                    EndOfPathActionType.Idle, ignoreObstacle: true);
                Call(movement, "OnUpdateGameEntity", 0f); // same-point endpoint still commits position
                Assert.That(entity.Transform.Position, Is.EqualTo(unchanged));
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null);

                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 38.625f));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                Pal3.Instance.Execute(new ActorPathToCommand(0, target.x, target.y, 0));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(38.625f));
                yield return Wait(() => movement.IsMovementInProgress(), "fresh actual20 path after controlled zero-step vectors");
                before = entity.Transform.Position;
                clock.PauseRequested = previousPause;
                yield return Wait(() => entity.Transform.Position.x != before.x || entity.Transform.Position.z != before.z,
                    "first actual accepted Unity ScriptPath position step");
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null,
                    "Unproved A ordinary AutoPosition loses qualification; do not invent native zero.");
                movement.CancelMovement();
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return null;
                GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
                Assert.That((bool)Field(round, "_nativeEntryLogicalYKnown"), Is.False);
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.Null);
                GhostScreen(round).Dispose();

                // Explicit blocked queued-update control, not a statement that
                // authored opcode20 naturally chooses a blocked destination.
                clock.PauseRequested = () => true;
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 53.75f));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                Vector3 targetWorld = map.GetWorldPosition(target, 0);
                for (int index = 0; index < map.GetLayerCount(); index++)
                {
                    NavLayer nav = map.GetLayer(index);
                    Vector2Int cell = map.GetTilePosition(targetWorld, index);
                    if (!map.IsTilePositionInsideTileMap(cell, index))
                        continue;
                    int offset = cell.x + cell.y * nav.Width;
                    changed.Add((nav, offset, nav.Tiles[offset]));
                    nav.Tiles[offset].DistanceToNearestObstacle = 0;
                    nav.Tiles[offset].IsObstacle = true;
                }
                Pal3.Instance.Execute(new ActorMoveToCommand(0, target.x, target.y, 0)); // actual214, queued ignoreObstacle=false
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(53.75f));
                before = entity.Transform.Position;
                Call(movement, "OnUpdateGameEntity", 1f);
                Assert.That(entity.Transform.Position, Is.EqualTo(before));
                Assert.That(movement.IsMovementInProgress(), Is.False,
                    "The actual rejected queued step ends the path without reaching its distinct target.");
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(53.75f));
            }
            finally
            {
                foreach (var record in changed)
                    record.Layer.Tiles[record.Index] = record.Original;
                movement.CancelMovement();
                clock.PauseRequested = previousPause;
                if (!entity.IsNullOrDisposed())
                {
                    entity.Transform.Position = oldPosition;
                    entity.Transform.Rotation = oldRotation;
                }
            }
            AssertQaAudioMuted();
        }

        private delegate SavedSceneActor GhostEntryPoseReader(ReadOnlySpan<byte> record, Tilemap map, int layers, bool flying);

        private static void GhostEntryRestoreActor(GameScene scene, SavedSceneActor record)
        {
            MethodInfo restore = typeof(SaveManager).GetMethod("RestoreActor", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(restore, Is.Not.Null);
            restore.Invoke(null, new object[] { scene, 0, record });
        }

        private static void GhostEntryAssertRole(int id, NativePlayerEntryPose expected)
        {
            NativePlayerEntryPose actual = NativeMainActorPoseState.Process.Read(id);
            Assert.That(actual.LogicalYGB, Is.EqualTo(expected.LogicalYGB));
            Assert.That(actual.NativeYawDegrees, Is.EqualTo(expected.NativeYawDegrees));
            Assert.That(actual.CompatibleHeading, Is.EqualTo(expected.CompatibleHeading));
        }

        private static void GhostEntryAssertProcess(NativePlayerEntryPose[] before)
        {
            Assert.That(before.Length, Is.EqualTo(5));
            for (int id = 0; id < before.Length; id++)
                GhostEntryAssertRole(id, before[id]);
        }
    }
}
#endif

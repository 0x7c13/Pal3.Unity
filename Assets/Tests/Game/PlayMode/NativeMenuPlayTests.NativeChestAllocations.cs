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
    using System.Reflection;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine.TestTools;
    using UnityEngine.TestTools.Constraints;
    using Is = UnityEngine.TestTools.Constraints.Is;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChestIdleUpdatesDoNotAllocate()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var world = new NativeChestAllocationWorldScope();
            var scene = ObjectMovementLoad("m04", "1");
            var chest = (RareChestObject)scene.GetSceneObject(63);
            Assert.That(chest.IsActivated && chest.UsesNativeChest && !chest.HasNativeChestAction, Is.True);
            Assert.That(scene.ContainsNativeAllocation(chest), Is.True);

            chest.TickNativeChestCommon(0f);
            Assert.That(() => GC.KeepAlive(new byte[256]), Is.AllocatingGCMemory());
            Assert.That(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    scene.ContainsNativeAllocation(chest);
                    chest.TickNativeChestCommon(0f);
                }
            }, Is.Not.AllocatingGCMemory());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChestDuplicateAllocationRunsItsBodyWithoutStealingTheFirstKeyAndRemovedOwnerStops()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var world = new NativeChestAllocationWorldScope();
            var scene = ObjectMovementLoad("m04", "1");
            var resources = Get<GameResourceProvider>();
            var first = scene.GetSceneObject(63) as RareChestObject;
            Assert.That(first, Is.Not.Null);
            Assert.That((int)first.ObjectInfo.Type, Is.EqualTo(26));
            Assert.That(first.ObjectInfo.RawParameters, Is.EqualTo(new float[] { 80006, 6104, 6211, 6345, 8105, 6233 }));
            Assert.That(first.UsesNativeChest && first.IsActivated, Is.True);
            Assert.That(scene.GetSceneObjects().Count(item => item.ObjectInfo.Id == 63), Is.EqualTo(1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
            var player = scene.GetActorGameEntity(1);
            Assert.That(player.IsNullOrDisposed(), Is.False);
            var action = player.GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(1));
            Assert.That(action.NativeActionIsWaiting, Is.False);

            // A zero-duration production world tick can still draw for an
            // unrelated native17 body. Disable only those peers before the
            // RNG observation window; do not replace the actual scene/player.
            foreach (var peer in scene.GetSceneObjects().OfType<StaticOrAnimatedObject>().Where(item => item.UsesNativeType17).ToArray())
                scene.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 0));
            Assert.That(scene.GetSceneObjects().OfType<StaticOrAnimatedObject>().Where(item => item.UsesNativeType17)
                .All(item => !item.IsActivated), Is.True);

            var detachedOwners = new List<SceneObject>();
            try
            {
                // Controlled complete raw child, not a claim that authored
                // gameplay naturally gives phase7 or duplicate rare chests.
                NativeChestAllocationLoadPhase(first, 7);
                first.PersistNativeChestState();
                Assert.That(NativeChestAllocationSavedSub(scene, first.ObjectInfo.Id), Is.EqualTo(7));

                var second = NativeChestAllocationCreate(scene, first.ObjectInfo);
                detachedOwners.Add(second);
                NativeChestAllocationLoadPhase(second, 2);
                NativeChestAllocationInvoke(typeof(SceneBase), scene, "RegisterSceneObjectAllocation", second);
                second.PrepareNativeChest(scene, resources);
                NativeChestAllocationInvoke(typeof(GameScene), scene, "ActivateSceneObjectAllocation", second, false);
                Assert.That(second.UsesNativeChest && second.IsActivated, Is.True);
                Assert.That(second.GetGameEntity(), Is.Not.SameAs(first.GetGameEntity()));
                Assert.That(scene.ContainsNativeAllocation(second), Is.True);
                Assert.That(scene.GetSceneObject(63), Is.SameAs(first));
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7),
                    "A secondary allocation cannot overwrite the ID-keyed compatibility child.");

                NativeChestAllocationApplyTypedActivation(scene, second, 0);
                Assert.That(first.IsActivated, Is.True);
                Assert.That(second.IsActivated, Is.False,
                    "Typed Info.active0 belongs to the second allocation, not the first object selected by its ID.");
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7));
                NativeChestAllocationApplyTypedActivation(scene, second, 1);
                Assert.That(first.IsActivated && second.IsActivated, Is.True);
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7));

                // Real ID command still selects only the first allocation.
                scene.Execute(new SceneActivateObjectCommand(63, 0));
                Assert.That(first.IsActivated, Is.False);
                Assert.That(second.IsActivated, Is.True);
                Assert.That(second.ObjectInfo.InitActive, Is.EqualTo(1));

                uint crt = NativeType17Random.State;
                uint custom = NativeBattleRandom.State;
                uint calls = NativeBattleRandom.CallCount;
                int registeredObjects = Get<ScriptManager>().NativeInteractions.ObjectCount;
                int registeredScripts = Get<ScriptManager>().NativeInteractions.ScriptCount;
                scene.TickScriptObjectMovements(0f, 0d);
                Assert.That(first.NativeChestRecord.SubState, Is.EqualTo(7));
                Assert.That(second.NativeChestRecord.SubState, Is.EqualTo(3),
                    "The current second allocation must run the real phase2 body, even though an ID command selects the first.");
                Assert.That(action.NativeActionIsWaiting, Is.True,
                    "Phase3 must come from the actual Skill action/waiter, not a reflected result assignment.");
                Assert.That(second.HasNativeChestAction, Is.True);
                Assert.That(second.NativeChestLastDecision, Is.Null);
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7));
                NativeChestAllocationAssertRows(scene, new byte[] { 7, 3 });
                NativeChestAllocationAssertRandom(crt, custom, calls);
                Assert.That(Get<ScriptManager>().NativeInteractions.ObjectCount, Is.EqualTo(registeredObjects));
                Assert.That(Get<ScriptManager>().NativeInteractions.ScriptCount, Is.EqualTo(registeredScripts));

                // Even the full capture hook must preserve the first-key
                // compatibility policy while the ordered sample keeps both.
                scene.CaptureNativeChestStates();
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7));
                NativeChestAllocationAssertRows(scene, new byte[] { 7, 3 });

                var replacement = NativeChestAllocationCreate(scene, first.ObjectInfo);
                detachedOwners.Add(replacement);
                NativeChestAllocationLoadPhase(replacement, 0);
                Assert.That((bool)NativeChestAllocationInvoke(typeof(SceneBase), scene,
                    "ReplaceSceneObjectAllocation", second, replacement), Is.True);
                replacement.PrepareNativeChest(scene, resources);
                NativeChestAllocationInvoke(typeof(GameScene), scene, "ActivateSceneObjectAllocation", replacement, false);
                Assert.That(scene.GetSceneObject(63), Is.SameAs(first));
                Assert.That(scene.ContainsNativeAllocation(second), Is.False);
                Assert.That(scene.ContainsNativeAllocation(replacement), Is.True);
                Assert.That(scene.GetSceneObjects().Where(item => item.ObjectInfo.Id == 63).ToArray(),
                    Is.EqualTo(new SceneObject[] { first, replacement }));

                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(1));
                Assert.That(action.NativeActionIsWaiting, Is.False);
                // Deliberately retain old active display/native state until
                // after this negative: cancellation/hidden gates must not mask
                // the actual current-allocation membership guard.
                NativeChestAllocationLoadPhase(second, 2);
                Assert.That(second.UsesNativeChest && second.IsActivated, Is.True);
                Assert.That(second.GetGameEntity().IsNullOrDisposed(), Is.False);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                second.TickNativeChestBody();
                second.PersistNativeChestState();
                Assert.That(second.NativeChestRecord.SubState, Is.EqualTo(2));
                Assert.That(action.NativeActionIsWaiting, Is.False);
                Assert.That(NativeChestAllocationSavedSub(scene, 63), Is.EqualTo(7));
                NativeChestAllocationAssertRows(scene, new byte[] { 7, 0 });
                NativeChestAllocationAssertRandom(crt, custom, calls);
                AssertQaAudioMuted();
            }
            finally
            {
                // Removed owners are outside the scene list. They must be
                // explicitly retired even if an earlier assertion failed.
                foreach (SceneObject owner in detachedOwners)
                {
                    owner.CancelNativeChestActions();
                    owner.DisposeScriptMovement();
                    owner.Deactivate();
                }
            }
        }

        private static SceneObject NativeChestAllocationCreate(GameScene scene, ScnObjectInfo authored)
        {
            ScnObjectInfo controlled = NativeObjectInfo.Copy(authored);
            controlled.InitActive = 1;
            var owner = (SceneObject)NativeChestAllocationInvoke(typeof(SceneBase), scene,
                "CreateSceneObjectAllocation", controlled);
            Assert.That(owner, Is.TypeOf<RareChestObject>());
            return owner;
        }

        private static void NativeChestAllocationLoadPhase(SceneObject owner, byte phase)
        {
            var child = owner.NativeChestRecord with
            {
                SubState = phase,
                SubTime = 0f
            };
            Assert.That(child.IsValid(), Is.True);
            var restore = NativeScriptObjectRestore.Create(owner.ObjectInfo,
                new SceneObjectStateOverride { NativeChestRecord = child, ScriptMovementRecordEligible = true });
            Assert.That(restore, Is.Not.Null);
            owner.BeginNativeChestRestore(restore);
            Assert.That(owner.NativeChestRecord.SubState, Is.EqualTo(phase));
        }

        private static byte NativeChestAllocationSavedSub(GameScene scene, int id)
        {
            var info = scene.GetSceneInfo();
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(info.CityName, info.SceneName, id, out var saved), Is.True);
            Assert.That(saved.NativeChestRecord, Is.Not.Null);
            return saved.NativeChestRecord.SubState;
        }

        private static void NativeChestAllocationApplyTypedActivation(GameScene scene, SceneObject owner, byte active)
        {
            ScnObjectInfo info = NativeObjectInfo.Copy(owner.ObjectInfo);
            info.InitActive = active;
            var child = owner.NativeChestRecord with
            {
                Info = info
            };
            Assert.That(child.IsValid(), Is.True);
            owner.ScriptMovementRestore = NativeScriptObjectRestore.Create(owner.ObjectInfo,
                new SceneObjectStateOverride { NativeChestRecord = child, ScriptMovementRecordEligible = true });
            Assert.That(owner.ScriptMovementRestore, Is.Not.Null);
            NativeChestAllocationInvoke(typeof(GameScene), scene, "ApplyNativeObjectRecord", owner, null);
            Assert.That(owner.ObjectInfo.InitActive, Is.EqualTo(active));
        }

        private static void NativeChestAllocationAssertRows(GameScene scene, byte[] expected)
        {
            var rows = scene.CaptureNativeArchiveQueryScene().Records.Where(item => item.Id == 63).ToArray();
            Assert.That(rows.Length, Is.EqualTo(2));
            Assert.That(rows.Select(item => item.Type), Is.EqualTo(new byte[] { 26, 26 }));
            Assert.That(rows.Select(item => item.SubState), Is.EqualTo(expected.Select(value => (byte?)value)));
        }

        private static void NativeChestAllocationAssertRandom(uint crt, uint custom, uint calls)
        {
            Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            Assert.That(NativeBattleRandom.State, Is.EqualTo(custom));
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(calls));
        }

        private static object NativeChestAllocationInvoke(Type ownerType, object owner, string name, params object[] arguments)
        {
            MethodInfo method = ownerType.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, ownerType.FullName + "." + name);
            return method.Invoke(owner, arguments);
        }

        private sealed class NativeChestAllocationWorldScope : IDisposable
        {
            private readonly SceneStateManager _state = Get<SceneStateManager>();
            private readonly SavedSceneObject[] _objects;
            private readonly SavedSceneMonster[] _monsters;
            private readonly NativeArchiveQuerySnapshot _archive;
            private readonly NativeThreePhaseProcessState.Memento _threePhase;
            private readonly bool? _type17;
            private readonly int _playerActor;
            private readonly bool _inputEnabled;

            internal NativeChestAllocationWorldScope()
            {
                _objects = _state.GetSceneObjectStateOverrides().Select(pair => new SavedSceneObject
                {
                    City = pair.Key.cityName,
                    Scene = pair.Key.sceneName,
                    Id = pair.Key.objectId,
                    State = pair.Value.Copy(),
                }).ToArray();
                _monsters = _state.CaptureMonsters().ToArray();
                _archive = _state.NativeArchiveQueries.Capture();
                _threePhase = _state.NativeThreePhase.CaptureMemento();
                _type17 = _state.NativeType17Semantics;
                _playerActor = Get<PlayerActorManager>().GetPlayerActorId();
                _inputEnabled = Get<PlayerActorManager>().IsPlayerInputEnabled();
            }

            public void Dispose()
            {
                // Use real scene/script owners, not global new-game reset:
                // no inventory, progress, title or slot data was modified.
                try
                {
                    Get<ScriptManager>().Execute(new ResetGameStateCommand());
                    Get<SceneManager>().Execute(new ResetGameStateCommand());
                    Get<ScriptManager>().NativeInteractions.Update();
                }
                finally
                {
                    _state.RestoreOverrides(_objects);
                    _state.RestoreMonsters(_monsters);
                    _state.NativeArchiveQueries.Restore(_archive);
                    _state.NativeThreePhase.RestoreMemento(_threePhase);
                    _state.RestoreNativeType17Semantics(_type17);
                    Get<PlayerActorManager>().Execute(ActorEnablePlayerControlCommand.ForBindingOnly(_playerActor));
                    Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_inputEnabled ? 1 : 0));
                }
            }
        }
    }
}
#endif

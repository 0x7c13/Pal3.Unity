// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;
    using Pointer = UnityEngine.InputSystem.Pointer;

    public abstract partial class PlayTestBase
    {
        private protected sealed class ClimbCameraInputDevices : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();
            internal readonly Keyboard Keyboard;
            internal readonly Gamepad Gamepad;
            internal readonly Mouse Mouse;
            internal readonly Touchscreen Touch;

            internal ClimbCameraInputDevices()
            {
                Keyboard = CreateTestDevice<Keyboard>();
                Gamepad = CreateTestDevice<Gamepad>();
                Mouse = CreateTestDevice<Mouse>();
                Touch = CreateTestDevice<Touchscreen>();
            }

            internal void ResetAll()
            {
                InputSystem.QueueStateEvent(Keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(Gamepad, new GamepadState());
                InputSystem.QueueStateEvent(Mouse, new MouseState());
                InputSystem.QueueStateEvent(Touch, new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = Vector2.zero,
                });
                InputSystem.QueueStateEvent(Touch, new TouchState
                {
                    touchId = 2,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = Vector2.zero,
                });
            }

            public void Dispose()
            {
                ResetAll();
                InputSystem.Update();
                _input.Dispose();
                InputSystem.Update();
            }
        }

        private protected static Vector3 GetCameraOffset(CameraManager camera) =>
            (Vector3)Field(camera, "_cameraOffset");

        private protected static float SignedHorizontalAngleDelta(Vector3 before, Vector3 after) =>
            Vector3.SignedAngle(
                Vector3.ProjectOnPlane(before, Vector3.up),
                Vector3.ProjectOnPlane(after, Vector3.up),
                Vector3.up);

        private protected static IEnumerator AssertRealOrbitMovesYaw(
            CameraManager camera,
            Action pressInput,
            Action releaseInput,
            int frames,
            bool expectedPositiveSign,
            string label)
        {
            Vector3 beforeOffset = GetCameraOffset(camera);
            Quaternion beforeRotation = camera.GetCameraTransform().Rotation;
            try
            {
                for (int frame = 0; frame < frames; frame++)
                {
                    pressInput();
                    yield return null;
                }
            }
            finally
            {
                releaseInput();
            }

            yield return null;

            Vector3 afterOffset = GetCameraOffset(camera);
            float signedDelta = SignedHorizontalAngleDelta(beforeOffset, afterOffset);
            float rotationDelta = Quaternion.Angle(beforeRotation, camera.GetCameraTransform().Rotation);
            Assert.That(Mathf.Abs(signedDelta), Is.GreaterThan(2f),
                $"{label}: expected camera orbit yaw change during climb, got {signedDelta:F3} deg.");
            Assert.That(signedDelta > 0f, Is.EqualTo(expectedPositiveSign),
                $"{label}: unexpected orbit direction ({signedDelta:F3} deg).");
            Assert.That(rotationDelta, Is.GreaterThan(2f),
                $"{label}: installed camera transform orientation must visibly change.");
        }

        private protected static IEnumerator AssertRealOrbitBlocked(CameraManager camera, Keyboard keyboard, string label)
        {
            Vector3 beforeOffset = GetCameraOffset(camera);
            try
            {
                for (int frame = 0; frame < 4; frame++)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.A));
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }

            yield return null;

            float delta = Mathf.Abs(SignedHorizontalAngleDelta(beforeOffset, GetCameraOffset(camera)));
            Assert.That(delta, Is.LessThan(.05f), $"{label}: camera orbit must remain blocked (moved {delta:F3} deg).");
        }

        private protected static IEnumerator DragTouchDuringClimb(Touchscreen touch, int touchId, Vector2 start, float deltaX, int frames)
        {
            Vector2 current = start;
            try
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = touchId,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = start,
                    startPosition = start,
                });
                yield return null;

                for (int frame = 0; frame < frames; frame++)
                {
                    current += new Vector2(deltaX, 0f);
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = touchId,
                        phase = UnityEngine.InputSystem.TouchPhase.Moved,
                        position = current,
                        startPosition = start,
                        delta = new Vector2(deltaX, 0f),
                    });
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = touchId,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = current,
                    startPosition = start,
                    delta = Vector2.zero,
                });
            }

            yield return null;
        }

        // PlayMode runs one case at a time. Static input helpers, including boot,
        // share its scope even before the game has registered an InputManager.
        private protected static FieldInputScope _activeFieldInput;

        [SetUp]
        public void BeginFieldInput()
        {
            FieldInputScope.Begin();
        }

        // Unity can abandon nested iterators without running their finally blocks.
        [TearDown]
        public void DisposeActiveFieldInput()
        {
            DisposeFieldInputUntil(null);
        }

        private protected static void DisposeFieldInputUntil(FieldInputScope parent)
        {
            while (_activeFieldInput != parent)
                _activeFieldInput.Dispose();
        }

        private protected static T CreateTestDevice<T>() where T : InputDevice =>
            _activeFieldInput.AddDevice<T>(makeActive: false);

        private protected static IEnumerator PressMapShortcut(InputDevice device, bool hold = false)
        {
            void SetPressed(bool pressed)
            {
                if (device is Keyboard keyboard)
                    InputSystem.QueueStateEvent(keyboard, pressed ? new KeyboardState(Key.M) : new KeyboardState());
                else
                    InputSystem.QueueStateEvent((Gamepad)device, new GamepadState().WithButton(GamepadButton.Select, pressed));
            }

            SetPressed(true);
            yield return null;
            if (hold)
                yield return new WaitForSecondsRealtime(.55f);
            SetPressed(false);
            yield return null;
        }

        private protected sealed class FieldInputScope : System.IDisposable
        {
            private readonly FieldInputScope _parent = _activeFieldInput;
            private readonly InputDevice _previousDevice = ServiceLocator.GetExisting<InputManager>()?.GetLastActiveInputDevice();
            private readonly Gamepad _previousGamepad = Gamepad.current;
            private readonly Touchscreen _previousTouchscreen = Touchscreen.current;
            private readonly Keyboard _previousKeyboard = Keyboard.current;
            private readonly Mouse _previousMouse = Mouse.current;
            private readonly Pointer _previousPointer = Pointer.current;
            private readonly bool _previousCursorVisible = Cursor.visible;
            private readonly List<InputDevice> _temporaryDevices = new();

            private FieldInputScope()
            {
            }

            internal static FieldInputScope Begin() => _activeFieldInput = new FieldInputScope();

            internal T Own<T>(T device) where T : InputDevice
            {
                _temporaryDevices.Add(device);
                return device;
            }

            internal T AddDevice<T>(bool makeActive = true) where T : InputDevice
            {
                var device = Own(InputSystem.AddDevice<T>());
                if (makeActive)
                    Get<InputManager>().RecordActiveDevice(device);
                return device;
            }

            public void Dispose()
            {
                if (_activeFieldInput != this)
                    return;

                _activeFieldInput = _parent;
                foreach (var device in _temporaryDevices)
                {
                    if (device.added)
                        InputSystem.RemoveDevice(device);
                }

                ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(_previousDevice is { added: true } ? _previousDevice : null);
                // Removal can select a different device of the same type. Restore
                // the pointer last since Touchscreen.MakeCurrent also changes it.
                if (_previousKeyboard is { added: true } && Keyboard.current != _previousKeyboard)
                    _previousKeyboard.MakeCurrent();
                if (_previousGamepad is { added: true } && Gamepad.current != _previousGamepad)
                    _previousGamepad.MakeCurrent();
                if (_previousTouchscreen is { added: true } && Touchscreen.current != _previousTouchscreen)
                    _previousTouchscreen.MakeCurrent();
                if (_previousMouse is { added: true } && Mouse.current != _previousMouse)
                    _previousMouse.MakeCurrent();
                if (_previousPointer is { added: true } && Pointer.current != _previousPointer)
                    _previousPointer.MakeCurrent();
                Cursor.visible = _previousCursorVisible;
            }
        }

#if PAL3

        private protected static void FaceFieldObject(GameScene scene, int id, int x, int y, int layer = 0)
        {
            var player = scene.GetActorGameEntity(0);
            var target = scene.GetSceneObject(id).GetGameEntity().Transform.Position;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
            player.Transform.LookAt(new Vector3(target.x, player.Transform.Position.y, target.z));
            player.GetComponent<ActorActionController>().PerformAction("c01");
            Physics.SyncTransforms();
        }

#endif

        private protected static InteractionContext MechanismContact(GameScene scene, int id, bool direct = false) => new()
        {
            CurrentScene = scene,
            InitObjectId = id,
            StartedByPlayer = direct,
            PlayerActorGameEntity = scene.GetActorGameEntity(0),
        };

        private protected static IEnumerator GameplayFeedbackFocusGameView()
        {
#if UNITY_EDITOR
            Type type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            var view = UnityEditor.EditorWindow.GetWindow(type);
            view.Show();
            view.Focus();
#endif
            yield return null;
            yield return Wait(() => Application.isFocused, "QA Game view focus");
        }

#if PAL3

        private protected static void AssertCompletedPal3Chest(RareChestObject chest, bool broken)
        {
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(chest.Pal3ChestCompleted, Is.True);
            Assert.That(chest.IsDirectlyInteractable(0), Is.False);
            Assert.That(chest.ModelFileVirtualPath.Contains("wz20_", StringComparison.OrdinalIgnoreCase), Is.EqualTo(broken));
            var model = chest.GetCvdModelRenderer();
            Assert.That(model.GetCurrentAnimationTime(), Is.EqualTo(model.GetDefaultAnimationDuration()).Within(.001f));
        }

        private protected static IEnumerator GameplayFeedbackChestAttempt(RareChestObject chest, GameScene scene, int roll)
        {
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            var context = new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = chest.ObjectInfo.Id,
                PlayerActorGameEntity = scene.GetActorGameEntity(actor),
                StartedByPlayer = true
            };
            // Walk the real production iterators to seed CRT immediately after the approach/check
            // animation, so unrelated animated props cannot consume the controlled draw.
            IEnumerator outer = chest.InteractAsync(context);
            Assert.That(outer.MoveNext(), Is.True);
            IEnumerator body = (IEnumerator)outer.Current;
            try
            {
                Assert.That(body.MoveNext(), Is.True);
                yield return body.Current;
                uint seed = 1;
                while (((unchecked(seed * 214013u + 2531011u) >> 16) & 32767u) % 100 != roll)
                    seed++;
                NativeType17Random.Seed(seed);
                while (body.MoveNext())
                    yield return body.Current;
            }
            finally
            {
                (body as IDisposable)?.Dispose();
                (outer as IDisposable)?.Dispose();
            }
        }

#endif

#if PAL3A
        private protected sealed class NativeChestAllocationWorldScope : IDisposable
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
#endif

#if PAL3A
        private protected const ushort NativeDoorMarker = 0xF7A1;

        private protected sealed class NativeDoorScriptScope : IDisposable
        {
            private const uint Id = 60001;
            private readonly ScriptManager _manager;
            private readonly SceFile _file;

            internal NativeDoorScriptScope(int objectId, bool group, ushort operation = 87)
            {
                _manager = Get<ScriptManager>();
                _file = (SceFile)Field(_manager, "_currentSceFile");
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                void Header(ushort command)
                {
                    writer.Write(command);
                    writer.Write((ushort)0);
                }
                void Mode(int mode)
                {
                    Header(2);
                    writer.Write(mode);
                }
                void Mark(int value)
                {
                    writer.Write((ushort)13);
                    writer.Write((ushort)1);
                    writer.Write(value);
                    writer.Write(NativeDoorMarker);
                }
                if (group)
                    Mode(2);
                Header(operation);
                writer.Write(objectId);
                if (group)
                {
                    Header(187);
                    writer.Write(objectId);
                    Mark(10);
                    Mode(1);
                }
                Mark(20);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled native door poll fixture",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_manager.AddScript(Id), Is.True);
            }

            public void Dispose()
            {
                Call(_manager, "ClearScripts");
                _file.ScriptBlocks.Remove(Id);
            }
        }

        private protected static IEnumerator NativeDoorRunPlayerInteraction(SceneObject mechanism)
        {
            var previous = UnityEngine.Random.state;
            IEnumerator routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithSceneObjectAsync", mechanism, true);
            IEnumerator driver = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            try
            {
                UnityEngine.Random.State successState;
                int seed = 0;
                do
                {
                    UnityEngine.Random.InitState(seed++);
                    successState = UnityEngine.Random.state;
                }
                while (UnityEngine.Random.Range(0, 1024) >= 32);
                while (true)
                {
                    // A legal positive roll, not modified requirements/rates.
                    // The production stack performs the real check action and
                    // consumes its roll inside this single-threaded poll.
                    UnityEngine.Random.state = successState;
                    if (!driver.MoveNext())
                        break;
                    yield return driver.Current;
                }
            }
            finally
            {
                (driver as IDisposable)?.Dispose();
                UnityEngine.Random.state = previous;
            }
        }

        private protected static int[][] NativeDoorOwners(GameScene scene)
        {
            var map = SavingPointOwnershipMap(scene);
            map.Refresh();
            return ((int[][])Field(map, "_owners")).Select(layer => (int[])layer.Clone()).ToArray();
        }

        private protected static void NativeDoorAssertOwners(GameScene scene, int[][] expected)
        {
            int[][] actual = NativeDoorOwners(scene);
            for (int layer = 0; layer < expected.Length; layer++)
                CollectionAssert.AreEqual(expected[layer], actual[layer], "Door cango/active changes do not repaint owners.");
        }
#endif

#if PAL3A
        private protected sealed class RareChestWorldScope : IDisposable
        {
            private readonly PlayerProgressManager _progress = Get<PlayerProgressManager>();
            private readonly InventoryManager _inventory = Get<InventoryManager>();
            private readonly Dictionary<int, PlayerProgressManager.ActorProgress> _actors;
            private readonly Dictionary<int, int> _items;
            private readonly int _money;
            private readonly SavedSceneObject[] _objects;

            internal RareChestWorldScope()
            {
                _actors = _progress.CaptureProgress();
                _items = _inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                _money = _inventory.GetTotalMoney();
                _objects = Get<SceneStateManager>().GetSceneObjectStateOverrides().Select(pair =>
                    new SavedSceneObject { City = pair.Key.cityName, Scene = pair.Key.sceneName, Id = pair.Key.objectId, State = pair.Value.Copy() }).ToArray();
            }

            public void Dispose()
            {
                Pal3.Instance.Execute(new ResetGameStateCommand()); // destroys old chest callbacks before restoring snapshots
                _inventory.RestoreInventory(_money, _items);
                _progress.RestoreProgress(_actors);
                Get<SceneStateManager>().RestoreOverrides(_objects);
            }
        }

        private protected sealed class RareChestUnexpectedErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal RareChestUnexpectedErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Exception or LogType.Error)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "Normal chest interaction and cleanup must not log unexpected runtime errors.");
            }
        }

        private protected static RareChestObject RareChestActualFixture(int actor, out GameScene scene)
        {
            // Fixed real-resource selector, using the native -cos/+sin front.
            scene = ObjectMovementLoad("m11", "5");
            var chest = scene.GetSceneObject(15) as RareChestObject;
            Assert.That(chest, Is.Not.Null);
            Assert.That((int)chest.ObjectInfo.Type, Is.EqualTo(26));
            Assert.That(chest.ObjectInfo.ElementType, Is.EqualTo((ObjectElementType)0));
            Assert.That(chest.ObjectInfo.RawParameters, Is.EqualTo(new float[] { 6317, 6234, 6233, 6211, 6204, 6221 }));
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(actor));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(actor, chest.ObjectInfo.LayerIndex));
            // Explicit tile setters preserve the independent raw logicalY but
            // place the renderer at its real NAV height.178 after the tile
            // would instead overwrite that renderer height with zero.
            Pal3.Instance.Execute(new ActorSetYPositionCommand(actor, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(actor, 153, 51));
            var role = scene.GetActorGameEntity(actor);
            bool admitted = chest.TryFindNativeChestApproach(scene, role, out Vector3 target);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            var tiles = scene.GetTilemap();
            Vector2Int targetTile = tiles.GetTilePosition(target, chest.ObjectInfo.LayerIndex);
            Assert.That(targetTile, Is.EqualTo(new Vector2Int(153, 51)));
            Assert.That(tiles.TryGetTile(targetTile, chest.ObjectInfo.LayerIndex, out var tile), Is.True);
            Assert.That(tile.DistanceToNearestObstacle, Is.GreaterThan(0));
            Assert.That(map.CanGoMovementTile(chest.ObjectInfo.LayerIndex, targetTile.x, targetTile.y,
                tile.DistanceToNearestObstacle), Is.True);
            Assert.That(admitted, Is.True,
                "The pinned real scene/model/NAV and unmodified production admission must accept this exact front cell.");
            AssertQaAudioMuted();
            return chest;
        }

        private protected static void RareChestRunFormalCoordinator(RareChestObject chest)
        {
            var method = typeof(PlayerGamePlayManager).GetMethod("InteractWithSceneObjectAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            var driver = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)method.Invoke(Get<PlayerGamePlayManager>(), new object[] { chest, true }), () => false);
            try
            {
                Assert.That(driver.MoveNext(), Is.False, "Formal coordinator submits scene-owned Common without a fabricated animation wait.");
            }
            finally { (driver as IDisposable)?.Dispose(); }
            Assert.That(chest.HasNativeChestAction, Is.True);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero, "Enqueue is not the Common kind3 state2 writer.");
        }
#endif

#if PAL3
        private protected delegate SceneObjectStateOverride ObjectMovementOriginalRecordReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

#endif
        private protected static GameScene ObjectMovementLoad(string city, string room)
        {
            var scene = SceneStorageLoad(city, room);
            // Isolate object commands from an unrelated authored proximity battle.
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            AssertQaAudioMuted();
            return scene;
        }

        private protected static ScnObjectInfo ObjectMovementAuthored(GameScene scene, int id) =>
            Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(
                scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos.Single(info => info.Id == id);

        private protected static string[] ObjectMovementOwnedCells(GameScene scene, int id)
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

        private protected static SceneObjectStateOverride ObjectMovementSaved(GameScene scene, int id)
        {
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName,
                scene.GetSceneInfo().SceneName, id, out var saved), Is.True);
            return saved;
        }

        private protected static void ObjectMovementAssertPosition(SceneObject target, Vector3 expected, string reason = null)
        {
            Assert.That(Vector3.Distance(target.ScriptMovementPosition, expected), Is.LessThan(.001f), reason);
        }

        private protected static IEnumerator ObjectMovementRestore99()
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

        private protected static GameSaveSnapshot ObjectMovementRead99()
        {
            var saves = Get<SaveManager>();
            return ((SaveSlotStore)Field(saves, "_slots")).Read(99,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)).Snapshot;
        }

        private protected static CancellationTokenSource PatrolOwnershipAnimationToken(ActorActionController animation)
        {
            object renderer = animation is VertexAnimationActorActionController
                ? Field(animation, "_mv3ModelRenderer")
                : Field(animation, "_skeletalModelRenderer");
            return (CancellationTokenSource)Field(renderer, "_animationCts");
        }

        private protected static GameScene PatrolOwnershipLoadMazeScene()
        {
#if PAL3
            return SceneStorageLoad("m02", "1");
#elif PAL3A
            return SceneStorageLoad("m12", "1");
#endif
        }

        private protected static (GameActor Enemy, Vector3 ChaseTarget) PatrolOwnershipFindPatrolMonster(GameScene scene)
        {
            Tilemap tilemap = scene.GetTilemap();
            foreach (GameActor actor in scene.GetAllActors().Values)
            {
                if (!actor.IsActive ||
                    actor.Info.Type != ActorType.CombatNpc ||
                    actor.Info.InitBehaviour != ActorBehaviourType.PathFollow ||
                    actor.Info.Path.NumberOfWaypoints <= 0 ||
                    Array.Find(actor.Info.MonsterIds, value => value != 0) == 0)
                {
                    continue;
                }

                IGameEntity entity = scene.GetActorGameEntity(actor.Id);
                var movement = entity?.GetComponent<ActorMovementController>();
                if (movement == null || !movement.IsMovementInProgress())
                    continue;

                int layer = movement.GetCurrentLayerIndex();
                if (PatrolOwnershipTryFindChaseTarget(tilemap, layer, entity.Transform.Position, out Vector3 chaseTarget))
                    return (actor, chaseTarget);
            }

            Assert.Fail("Expected an active PathFollow CombatNpc with a walkable nearby chase target.");
            return default;
        }

        private protected static bool PatrolOwnershipTryFindChaseTarget(Tilemap tilemap, int layer, Vector3 origin, out Vector3 target)
        {
            Vector2Int startTile = tilemap.GetTilePosition(origin, layer);
            if (!tilemap.TryGetTile(startTile, layer, out NavTile startNavTile) || !startNavTile.IsWalkable())
            {
                target = default;
                return false;
            }

            Vector2Int[] directions =
            {
                new Vector2Int(1, 0),
                new Vector2Int(-1, 0),
                new Vector2Int(0, 1),
                new Vector2Int(0, -1),
            };

            foreach (Vector2Int direction in directions)
            {
                Vector2Int candidate = startTile;
                int steps = 0;
                for (int step = 1; step <= 4; step++)
                {
                    Vector2Int next = startTile + direction * step;
                    if (!tilemap.TryGetTile(next, layer, out NavTile tile) || !tile.IsWalkable())
                        break;

                    candidate = next;
                    steps = step;
                }

                if (steps >= 2)
                {
                    target = tilemap.GetWorldPosition(candidate, layer);
                    return true;
                }
            }

            target = default;
            return false;
        }
    }
}

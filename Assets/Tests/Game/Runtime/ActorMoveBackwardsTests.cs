// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.PlayMode.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using System.Text;
    using Actor;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Navigation;
    using Engine.Services;
    using NUnit.Framework;
    using Rendering;
    using Rendering.Material;
    using Rendering.Native;
    using Scene;
    using Script.Waiter;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    using Color = Core.Primitives.Color;

    public sealed class ActorMoveBackwardsTests
    {
        private const int GridWidth = 20;
        private const int GridHeight = 20;
        private const float StepDeltaTime = 0.05f;
        private const float PositionTolerance = 0.055f;
        private const float HeadingDotThreshold = 0.9999f;

        private static readonly MethodInfo UpdateGameEntityMethod = typeof(ActorMovementController).GetMethod(
            "OnUpdateGameEntity",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo MovementWaiterField = typeof(ActorMovementController).GetField(
            "_movementWaiter",
            BindingFlags.Instance | BindingFlags.NonPublic);

#if PAL3A
        private static readonly Type NativeMainActorPoseStateType =
            typeof(ActorMovementController).Assembly.GetType("Pal3.Game.GamePlay.NativeMainActorPoseState");

        private static readonly FieldInfo NativeMainActorPoseStateProcessField =
            NativeMainActorPoseStateType?.GetField("Process", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo CaptureForIsolationMethod =
            NativeMainActorPoseStateType?.GetMethod(
                "CaptureForIsolation",
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);

        private static readonly MethodInfo RestoreForIsolationMethod =
            NativeMainActorPoseStateType?.GetMethod(
                "RestoreForIsolation",
                BindingFlags.Instance | BindingFlags.NonPublic);
#endif

        private readonly List<IGameEntity> _entities = new();
        private readonly List<IDisposable> _disposables = new();
        private readonly List<string> _errorLogs = new();
        private WaiterRequestSpy _waiterSpy;
        private ServiceLocator _ownedLocator;
        private bool _registeredGdbReader;
        private bool _registeredMv3ConfigReader;
        private bool _subscribedLogMessageReceived;
        private bool _hasSavedPauseRequested;
        private Func<bool> _savedPauseRequested;
        private bool _hasSavedIgnoreFailingMessages;
        private bool _savedIgnoreFailingMessages;
        private bool _hasSavedSleepTimeout;
        private int _savedSleepTimeout;
#if PAL3A
        private object _savedNativeMainActorPoseState;
#endif

        [SetUp]
        public void SetUp()
        {
            _entities.Clear();
            _disposables.Clear();
            _errorLogs.Clear();

            _savedIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            _hasSavedIgnoreFailingMessages = true;
            LogAssert.ignoreFailingMessages = false;

            Application.logMessageReceived += OnLogMessageReceived;
            _subscribedLogMessageReceived = true;

            _savedSleepTimeout = Screen.sleepTimeout;
            _hasSavedSleepTimeout = true;

#if PAL3A
            _savedNativeMainActorPoseState = CaptureNativeMainActorPoseState();
#endif

            _savedPauseRequested = GameTimeProvider.Instance.PauseRequested;
            _hasSavedPauseRequested = true;
            GameTimeProvider.Instance.PauseRequested = null;

            // A test-created locator survives scene changes and would discard the next game's
            // resource initializer, which shares its GameObject with the scene locator.
            if (UnityEngine.Object.FindAnyObjectByType<ServiceLocator>(FindObjectsInactive.Include) == null)
            {
                _ownedLocator = ServiceLocator.Instance;
            }

            if (!ServiceLocator.Instance.GetAllRegisteredServices().OfType<IFileReader<GdbFile>>().Any())
            {
                ServiceLocator.Instance.Register<IFileReader<GdbFile>>(new GdbFileReader());
                _registeredGdbReader = true;
            }

            if (!ServiceLocator.Instance.GetAllRegisteredServices().OfType<IFileReader<Mv3ActionConfig>>().Any())
            {
                ServiceLocator.Instance.Register<IFileReader<Mv3ActionConfig>>(new Mv3ConfigFileReader());
                _registeredMv3ConfigReader = true;
            }

            WaiterRequestSpy waiterSpy = new();
            CommandExecutorRegistry<ICommand>.Instance.Register(waiterSpy);
            _waiterSpy = waiterSpy;
        }

        [TearDown]
        public void TearDown()
        {
            List<Exception> cleanupExceptions = new();

            if (_subscribedLogMessageReceived)
            {
                _subscribedLogMessageReceived = false;
                RunCleanupStep(cleanupExceptions, () => Application.logMessageReceived -= OnLogMessageReceived);
            }

            if (_waiterSpy != null)
            {
                WaiterRequestSpy waiterSpy = _waiterSpy;
                _waiterSpy = null;
                RunCleanupStep(cleanupExceptions, () => CommandExecutorRegistry<ICommand>.Instance.UnRegister(waiterSpy));
            }

            for (int i = _entities.Count - 1; i >= 0; i--)
            {
                IGameEntity entity = _entities[i];
                bool entityAlive = false;
                RunCleanupStep(cleanupExceptions, () =>
                {
                    entityAlive = !entity.IsNullOrDisposed();
                    if (entityAlive && entity.NativeObject is GameObject gameObject)
                        gameObject.SetActive(false);
                });

                if (entityAlive)
                {
                    RunCleanupStep(cleanupExceptions, () =>
                    {
                        if (!entity.IsNullOrDisposed())
                            entity.Destroy();
                    });
                }
            }

            _entities.Clear();

            for (int i = _disposables.Count - 1; i >= 0; i--)
            {
                IDisposable disposable = _disposables[i];
                RunCleanupStep(cleanupExceptions, () => disposable?.Dispose());
            }

            _disposables.Clear();

#if PAL3A
            if (_savedNativeMainActorPoseState != null)
            {
                object poseSnapshot = _savedNativeMainActorPoseState;
                _savedNativeMainActorPoseState = null;
                RunCleanupStep(cleanupExceptions, () => RestoreNativeMainActorPoseState(poseSnapshot));
            }
#endif

            if (_hasSavedSleepTimeout)
            {
                int savedSleepTimeout = _savedSleepTimeout;
                _hasSavedSleepTimeout = false;
                RunCleanupStep(cleanupExceptions, () => Screen.sleepTimeout = savedSleepTimeout);
            }

            if (_registeredMv3ConfigReader)
            {
                _registeredMv3ConfigReader = false;
                RunCleanupStep(cleanupExceptions, () => ServiceLocator.Instance.Unregister<IFileReader<Mv3ActionConfig>>());
            }

            if (_registeredGdbReader)
            {
                _registeredGdbReader = false;
                RunCleanupStep(cleanupExceptions, () => ServiceLocator.Instance.Unregister<IFileReader<GdbFile>>());
            }

            if (_ownedLocator != null)
            {
                ServiceLocator owned = _ownedLocator;
                _ownedLocator = null;
                RunCleanupStep(cleanupExceptions, () => UnityEngine.Object.DestroyImmediate(owned.gameObject));
            }

            if (_hasSavedPauseRequested)
            {
                Func<bool> savedPauseRequested = _savedPauseRequested;
                _savedPauseRequested = null;
                _hasSavedPauseRequested = false;
                RunCleanupStep(cleanupExceptions, () => GameTimeProvider.Instance.PauseRequested = savedPauseRequested);
            }

            if (_hasSavedIgnoreFailingMessages)
            {
                bool savedIgnoreFailingMessages = _savedIgnoreFailingMessages;
                _hasSavedIgnoreFailingMessages = false;
                RunCleanupStep(cleanupExceptions, () => LogAssert.ignoreFailingMessages = savedIgnoreFailingMessages);
            }

            if (cleanupExceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(cleanupExceptions[0]).Throw();
            }
            else if (cleanupExceptions.Count > 1)
            {
                throw new AggregateException(
                    "One or more errors occurred during ActorMoveBackwardsTests.TearDown cleanup.",
                    cleanupExceptions);
            }
        }

        private static void RunCleanupStep(List<Exception> cleanupExceptions, Action cleanupStep)
        {
            try
            {
                cleanupStep();
            }
            catch (Exception exception)
            {
                cleanupExceptions.Add(exception);
            }
        }

#if PAL3A
        private static object CaptureNativeMainActorPoseState()
        {
            object process = GetNativeMainActorPoseStateProcess();
            if (CaptureForIsolationMethod == null)
            {
                throw new InvalidOperationException(
                    "Failed to resolve NativeMainActorPoseState.CaptureForIsolation via reflection.");
            }

            object snapshot;
            try
            {
                snapshot = CaptureForIsolationMethod.Invoke(process, null);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }

            if (snapshot == null)
            {
                throw new InvalidOperationException(
                    "NativeMainActorPoseState.CaptureForIsolation returned null.");
            }

            return snapshot;
        }

        private static void RestoreNativeMainActorPoseState(object snapshot)
        {
            object process = GetNativeMainActorPoseStateProcess();
            if (RestoreForIsolationMethod == null)
            {
                throw new InvalidOperationException(
                    "Failed to resolve NativeMainActorPoseState.RestoreForIsolation via reflection.");
            }

            try
            {
                RestoreForIsolationMethod.Invoke(process, new[] { snapshot });
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static object GetNativeMainActorPoseStateProcess()
        {
            if (NativeMainActorPoseStateType == null)
            {
                throw new InvalidOperationException(
                    "Failed to resolve Pal3.Game.GamePlay.NativeMainActorPoseState via reflection.");
            }

            if (NativeMainActorPoseStateProcessField == null)
            {
                throw new InvalidOperationException(
                    "Failed to resolve NativeMainActorPoseState.Process via reflection.");
            }

            object process = NativeMainActorPoseStateProcessField.GetValue(null);
            if (process == null)
            {
                throw new InvalidOperationException(
                    "NativeMainActorPoseState.Process is null.");
            }

            return process;
        }
#endif

        private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            if (type is LogType.Error or LogType.Assert or LogType.Exception)
            {
                _errorLogs.Add(condition);
            }
        }

        [TestCase("c01")]
        [TestCase("z03")]
        public void MoveBackwards_ActorWithC15Capability_PreservesPoseAndFacing(string initialAction)
        {
            // Synthetic capability-positive controller fixture using PAL3 XueJian representative
            // (script 1001 @1871: ActorId=1, model "104", GameBoxDistance=48 => 2.4m; real PAL3 104
            // has C15.MV3, whereas real PAL3A has zero c15 assets across all 258 roles).
            Tilemap tilemap = CreateWalkableTilemap();
            GameActor actor = CreateMainActor(actorId: 1, actorName: "104", actions: new[] { "c01", "c02", "c03", "c15", "z03" });
            Assert.That(actor.HasAction("c15"), Is.True, "Synthetic PAL3-104 capability fixture must expose c15.");

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction, yawDegrees: 35f);

            Vector3 startPosition = entity.Transform.Position;
            Vector3 initialForward = entity.Transform.Forward;
            const float gameBoxDistance = 48f;
            float expectedDistance = gameBoxDistance / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            Assert.That(expectedDistance, Is.EqualTo(2.4f).Within(0.0001f));

            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, gameBoxDistance));

            Assert.That(movement.IsMovementInProgress(), Is.True);
            Assert.That(actionController.RequestedActions, Is.Empty, "Opcode 208 must not request c15 or overwrite current action on start.");
            Assert.That(actionController.GetCurrentAction(), Is.EqualTo(initialAction));
            AssertNoWaiterAdded(movement);

            // Role::MoveBack uses 70 native units per second in both games.
            int intermediateTicks = 0;
            for (int tick = 0; tick < 30 && movement.IsMovementInProgress(); tick++)
            {
                StepMovement(movement, StepDeltaTime);
                AssertHeadingPreserved(entity.Transform.Forward, initialForward, $"tick {tick}");
                Assert.That(actionController.RequestedActions, Is.Empty, $"No action change allowed on tick {tick}.");
                AssertNoWaiterAdded(movement);
                if (movement.IsMovementInProgress())
                    intermediateTicks++;
            }

            Assert.That(intermediateTicks, Is.EqualTo(13), "48 units at 70 units/s takes 14 ticks at 20 Hz.");
            Assert.That(movement.IsMovementInProgress(), Is.False);
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "completion");
            Assert.That(actionController.RequestedActions, Is.Empty, "Opcode 208 must not stomp pose with idle on completion.");
            Assert.That(actionController.GetCurrentAction(), Is.EqualTo(initialAction));
            AssertBackwardsDisplacement(startPosition, entity.Transform.Position, initialForward, expectedDistance);
        }

        [TestCase(1, "102", 24f, "c01")]
        [TestCase(1, "102", 24f, "z03")]
        [TestCase(2, "103", 12f, "z03")]
        public void MoveBackwards_ActorWithoutC15_TranslatesWithoutRequestingC15OrError(
            int actorId,
            string actorName,
            float gameBoxDistance,
            string initialAction)
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameActor actor = CreateMainActor(actorId, actorName, actions: new[] { "c01", "c02", "c03", "z03" });
            Assert.That(actor.HasAction("c15"), Is.False, $"PAL3A-style actor {actorName} must lack c15.");

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction, yawDegrees: 0f);

            Vector3 startPosition = entity.Transform.Position;
            Vector3 initialForward = entity.Transform.Forward;
            float expectedDistance = gameBoxDistance / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;

            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, gameBoxDistance));

            Assert.That(movement.IsMovementInProgress(), Is.True);
            Assert.That(actionController.RequestedActions, Is.Empty);
            AssertNoWaiterAdded(movement);

            int ticks = 0;
            while (movement.IsMovementInProgress() && ticks < 30)
            {
                StepMovement(movement, StepDeltaTime);
                AssertHeadingPreserved(entity.Transform.Forward, initialForward, $"tick {ticks}");
                Assert.That(actionController.RequestedActions, Is.Empty);
                ticks++;
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            Assert.That(ticks, Is.GreaterThanOrEqualTo(2));
            Assert.That(actionController.RequestedActions, Is.Empty);
            Assert.That(actionController.GetCurrentAction(), Is.EqualTo(initialAction));
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "completion");
            AssertBackwardsDisplacement(startPosition, entity.Transform.Position, initialForward, expectedDistance);
            Assert.That(_errorLogs, Is.Empty, "Opcode 208 must not emit any Error/Assert/Exception logs.");
        }

        [Test]
        public void MoveBackwards_WithRealVertexActionController_EmitsNoErrorAndExplicitInvalidActionStillLogsError()
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameResourceProvider resourceProvider = CreateResourceProvider(
                ("102", new[] { "c01", "c02", "c03", "z03" }),
                ("103", new[] { "c01", "c02", "c03", "z03" }));

            GameActor actor102 = CreateMainActor(actorId: 1, actorName: "102", resourceProvider);
            GameActor actor103 = CreateMainActor(actorId: 2, actorName: "103", resourceProvider);
            Assert.That(actor102.HasAction("c15"), Is.False);
            Assert.That(actor103.HasAction("c15"), Is.False);

            (IGameEntity entity102, ActorMovementController movement102, VertexAnimationActorActionController vertexAction102) =
                CreateVertexActor(actor102, resourceProvider, tilemap, yawDegrees: 0f);
            (IGameEntity entity103, ActorMovementController movement103, VertexAnimationActorActionController _) =
                CreateVertexActor(actor103, resourceProvider, tilemap, yawDegrees: 90f);

            Vector3 start102 = entity102.Transform.Position;
            Vector3 forward102 = entity102.Transform.Forward;
            Vector3 start103 = entity103.Transform.Position;
            Vector3 forward103 = entity103.Transform.Forward;

            DispatchCommand(new ActorMoveBackwardsCommand(actor102.Id, 24f));
            DispatchCommand(new ActorMoveBackwardsCommand(actor103.Id, 12f));

            for (int tick = 0; tick < 30 && (movement102.IsMovementInProgress() || movement103.IsMovementInProgress()); tick++)
            {
                if (movement102.IsMovementInProgress())
                    StepMovement(movement102, StepDeltaTime);
                if (movement103.IsMovementInProgress())
                    StepMovement(movement103, StepDeltaTime);

                AssertHeadingPreserved(entity102.Transform.Forward, forward102, $"102 tick {tick}");
                AssertHeadingPreserved(entity103.Transform.Forward, forward103, $"103 tick {tick}");
            }

            Assert.That(movement102.IsMovementInProgress(), Is.False);
            Assert.That(movement103.IsMovementInProgress(), Is.False);
            AssertBackwardsDisplacement(start102, entity102.Transform.Position, forward102, 1.2f);
            AssertBackwardsDisplacement(start103, entity103.Transform.Position, forward103, 0.6f);
            AssertNoWaiterAdded(movement102);
            AssertNoWaiterAdded(movement103);
            Assert.That(_errorLogs, Is.Empty, "Opcode 208 on actors 102 and 103 must emit zero error logs.");

            const string expectedC15Error = "[VertexAnimationActorActionController] Action c15 not found for actor 102";
            WaitUntilCanceled c15Waiter = new();
            List<(LogType Type, string Message)> c15Captured = CaptureExactExpectedError(
                expectedC15Error,
                () => vertexAction102.PerformAction("c15", overwrite: true, loopCount: 1, waiter: c15Waiter));
            Assert.That(c15Waiter.ShouldWait(), Is.False, "Direct invalid c15 request must cancel its waiter.");
            Assert.That(c15Captured, Has.Count.EqualTo(1));
            Assert.That(c15Captured[0].Type, Is.EqualTo(LogType.Error));
            Assert.That(c15Captured[0].Message, Is.EqualTo(expectedC15Error));
            Assert.That(_errorLogs, Is.Empty, "Captured expected c15 error must not leak into Unity's raw error log.");

            const string expectedUnknownError = "[VertexAnimationActorActionController] Action nonexistent_action not found for actor 102";
            WaitUntilCanceled unknownWaiter = new();
            List<(LogType Type, string Message)> unknownCaptured = CaptureExactExpectedError(
                expectedUnknownError,
                () => vertexAction102.PerformAction("nonexistent_action", overwrite: true, loopCount: 1, waiter: unknownWaiter));
            Assert.That(unknownWaiter.ShouldWait(), Is.False, "Direct invalid action request must cancel its waiter.");
            Assert.That(unknownCaptured, Has.Count.EqualTo(1));
            Assert.That(unknownCaptured[0].Type, Is.EqualTo(LogType.Error));
            Assert.That(unknownCaptured[0].Message, Is.EqualTo(expectedUnknownError));
            Assert.That(_errorLogs, Is.Empty, "Captured expected invalid-action error must not leak into Unity's raw error log.");
        }

        [TestCase(1, true, 1, 0f, true)]
        [TestCase(2, true, 1, 0f, true)]
        [TestCase(1, false, 1, 0f, false)]
        [TestCase(1, true, 0, 0f, false)]
        [TestCase(2, true, 1, 20f, false)]
        public void CarrierDiagonalUsesBankClearanceOnlyOnSupportedLevelGround(
            int cells, bool crossingBank, int clearance, float height, bool expected)
        {
            var map = CreateWalkableTilemap(corner: new NavTile
            {
                FloorType = FloorType.Default,
                GameBoxYPosition = height,
                DistanceToNearestObstacle = (byte)clearance,
            });
            var actor = CreateMainActor(1, "102", new[] { "c01", "c02", "c03", "z03" });
            var (_, movement, _) = CreateRecordingActor(actor, map, "z03", 0f);
            var from = map.GetWorldPosition(new Vector2Int(10, 10), 0);
            var to = map.GetWorldPosition(new Vector2Int(10 + cells, 10 + cells), 0);
            var resolve = typeof(ActorMovementController).GetMethod("ResolveGroundStep", BindingFlags.Instance | BindingFlags.NonPublic);
            var args = new object[] { from, to, true, false, Vector3.Distance(from, to), 0f, crossingBank };
            Assert.That(resolve.Invoke(movement, args), Is.EqualTo(expected));
        }

        [Test]
        public void MoveBackwards_BlockedOnFirstFrame_PreservesPoseAndFacingAndResetsState()
        {
            Tilemap tilemap = CreateWalkableTilemap(blockedTile: new Vector2Int(10, 9));
            GameActor actor = CreateMainActor(actorId: 1, actorName: "102", actions: new[] { "c01", "c02", "c03", "z03" });

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction: "z03", yawDegrees: 0f);

            // Tile (10, 10) spans Unity Z [6.0, 6.6); tile (10, 9) is blocked.
            // Position 0.02m north of the obstacle border so frame 1 step (0.20m) is blocked immediately.
            Vector3 edgePosition = new(entity.Transform.Position.x, 0f, 6.02f);
            entity.Transform.Position = edgePosition;
            Vector3 initialForward = entity.Transform.Forward;

            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, 24f));
            Assert.That(movement.IsMovementInProgress(), Is.True);

            StepMovement(movement, StepDeltaTime);

            Assert.That(movement.IsMovementInProgress(), Is.False, "Frame-1 blocked backwards move must end immediately.");
            Assert.That(Vector3.Distance(entity.Transform.Position, edgePosition), Is.LessThan(0.001f));
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "frame-1 blocked");
            Assert.That(actionController.RequestedActions, Is.Empty, "Frame-1 block must preserve non-idle pose without idle stomp.");
            Assert.That(actionController.GetCurrentAction(), Is.EqualTo("z03"));

            // Verify state was cleanly reset by following with an ordinary sideways walk.
            Vector3 sidewaysTarget = entity.Transform.Position + Vector3.right * 0.6f;
            movement.SetupPath(new[] { sidewaysTarget }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c02" }));

            StepMovement(movement, StepDeltaTime);
            Assert.That(Vector3.Dot(entity.Transform.Forward.normalized, Vector3.right), Is.GreaterThan(0.5f),
                "Following ordinary move must rotate normally after blocked backwards slide.");
        }

        [Test]
        public void MoveBackwards_PauseResumeAndCancellation_PreservesPoseAndFacingAndStopsCleanly()
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameActor actor = CreateMainActor(actorId: 1, actorName: "102", actions: new[] { "c01", "c02", "c03", "z03" });

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction: "z03", yawDegrees: 0f);

            Vector3 initialForward = entity.Transform.Forward;
            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, 24f));

            StepMovement(movement, StepDeltaTime);
            Vector3 positionAfterTick1 = entity.Transform.Position;
            Assert.That(movement.IsMovementInProgress(), Is.True);
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "tick 1");
            Assert.That(actionController.RequestedActions, Is.Empty);

            movement.PauseMovement();
            Assert.That(actionController.RequestedActions, Is.Empty, "PauseMovement must not stomp preserved pose during opcode 208.");
            StepMovement(movement, StepDeltaTime);
            Assert.That(Vector3.Distance(entity.Transform.Position, positionAfterTick1), Is.LessThan(0.0001f),
                "Paused backwards movement must not advance.");

            movement.ResumeMovement();
            Assert.That(actionController.RequestedActions, Is.Empty, "ResumeMovement must not request walk action during opcode 208.");
            StepMovement(movement, StepDeltaTime);
            Assert.That(Vector3.Distance(entity.Transform.Position, positionAfterTick1), Is.GreaterThan(0.15f),
                "Resumed backwards movement must continue translating.");
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "after resume");

            Vector3 positionBeforeCancel = entity.Transform.Position;
            DispatchCommand(new ActorStopActionAndStandCommand(actor.Id));

            Assert.That(movement.IsMovementInProgress(), Is.False, "Cancellation must end backwards movement immediately.");
            StepMovement(movement, StepDeltaTime);
            Assert.That(Vector3.Distance(entity.Transform.Position, positionBeforeCancel), Is.LessThan(0.0001f));
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "after cancel");
            Assert.That(actionController.RequestedActions, Is.Empty,
                "ActorMovementController cancellation must not request actions directly.");
            Assert.That(actionController.GetCurrentAction(), Is.EqualTo("z03"));
        }

        [Test]
        public void MoveBackwards_FollowedByOrReplacedByOrdinaryMove_ResetsPreserveState()
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameActor actor = CreateMainActor(actorId: 1, actorName: "102", actions: new[] { "c01", "c02", "c03", "z03" });

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction: "z03", yawDegrees: 0f);

            // Case 1: complete opcode 208, then run an ordinary walk.
            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, 24f));
            for (int tick = 0; tick < 30 && movement.IsMovementInProgress(); tick++)
            {
                StepMovement(movement, StepDeltaTime);
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            Assert.That(actionController.RequestedActions, Is.Empty);

            Vector3 eastTarget = entity.Transform.Position + Vector3.right * 0.6f;
            movement.SetupPath(new[] { eastTarget }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c02" }));

            for (int tick = 0; tick < 20 && movement.IsMovementInProgress(); tick++)
            {
                StepMovement(movement, StepDeltaTime);
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            AssertHeadingPreserved(entity.Transform.Forward, Vector3.right, "ordinary walk after completion");
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c02", "c01" }));

            // Case 2: interrupt an in-progress opcode 208 directly via SetupPath (e.g., MoveToTapPoint path).
            actionController.RequestedActions.Clear();
            entity.Transform.Forward = Vector3.forward;
            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, 24f));
            StepMovement(movement, StepDeltaTime);
            Assert.That(movement.IsMovementInProgress(), Is.True);

            Vector3 westTarget = entity.Transform.Position + Vector3.left * 0.6f;
            movement.SetupPath(new[] { westTarget }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c02" }));

            for (int tick = 0; tick < 20 && movement.IsMovementInProgress(); tick++)
            {
                StepMovement(movement, StepDeltaTime);
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            AssertHeadingPreserved(entity.Transform.Forward, Vector3.left, "ordinary walk replacing active opcode 208");
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c02", "c01" }));
        }

        [Test]
        public void Mode2StepBack_ActorWithC15_PreservesExistingC15AndFlipSemantics()
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameActor actor = CreateMainActor(actorId: 0, actorName: "101", actions: new[] { "c01", "c02", "c03", "c15" });
            Assert.That(actor.HasAction("c15"), Is.True);

            (IGameEntity entity, ActorMovementController movement, RecordingActorActionController actionController) =
                CreateRecordingActor(actor, tilemap, initialAction: "c01", yawDegrees: 0f);

            Vector3 startPosition = entity.Transform.Position;
            Vector3 initialForward = entity.Transform.Forward;
            Vector3 targetPosition = startPosition + (-initialForward * 1.2f);

            movement.SetupPath(new[] { targetPosition }, MovementMode.StepBack, EndOfPathActionType.Idle, ignoreObstacle: false);

            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c15" }),
                "Genuine MovementMode.StepBack (Mode 2) must still request c15.");

            StepMovement(movement, StepDeltaTime);
            Assert.That(movement.IsMovementInProgress(), Is.True);
            AssertHeadingPreserved(entity.Transform.Forward, -initialForward, "Mode 2 StepBack mid-movement flip");

            for (int tick = 0; tick < 30 && movement.IsMovementInProgress(); tick++)
            {
                StepMovement(movement, StepDeltaTime);
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "Mode 2 StepBack completion flip back");
            Assert.That(actionController.RequestedActions, Is.EqualTo(new[] { "c15", "c01" }),
                "Genuine MovementMode.StepBack (Mode 2) must still return to idle on completion.");
            AssertBackwardsDisplacement(startPosition, entity.Transform.Position, initialForward, 1.2f);
        }

        [UnityTest]
        public IEnumerator MoveBackwards_UnityUpdateLoop_CompletesWithoutError()
        {
            Tilemap tilemap = CreateWalkableTilemap();
            GameResourceProvider resourceProvider = CreateResourceProvider(
                ("102", new[] { "c01", "c02", "c03", "z03" }));
            GameActor actor = CreateMainActor(actorId: 1, actorName: "102", resourceProvider);

            (IGameEntity entity, ActorMovementController movement, VertexAnimationActorActionController _) =
                CreateVertexActor(actor, resourceProvider, tilemap, yawDegrees: 0f);

            Vector3 startPosition = entity.Transform.Position;
            Vector3 initialForward = entity.Transform.Forward;

            DispatchCommand(new ActorMoveBackwardsCommand(actor.Id, 24f));
            Assert.That(movement.IsMovementInProgress(), Is.True);

            float elapsed = 0f;
            while (movement.IsMovementInProgress() && elapsed < 3f)
            {
                yield return null;
                elapsed += Time.deltaTime;
                AssertHeadingPreserved(entity.Transform.Forward, initialForward, "Unity Update frame");
            }

            Assert.That(movement.IsMovementInProgress(), Is.False);
            AssertHeadingPreserved(entity.Transform.Forward, initialForward, "Unity Update completion");
            AssertBackwardsDisplacement(startPosition, entity.Transform.Position, initialForward, 1.2f);
            AssertNoWaiterAdded(movement);
            Assert.That(_errorLogs, Is.Empty, "Unity Update loop opcode 208 must emit zero error logs.");
        }

        private static List<(LogType Type, string Message)> CaptureExactExpectedError(
            string expectedMessage,
            Action action)
        {
            ILogHandler originalHandler = Debug.unityLogger.logHandler;
            ExpectedErrorLogCaptureHandler captureHandler = new(originalHandler, expectedMessage);
            Debug.unityLogger.logHandler = captureHandler;
            try
            {
                action();
            }
            finally
            {
                Debug.unityLogger.logHandler = originalHandler;
            }

            return captureHandler.CapturedErrors;
        }

        private void DispatchCommand(ICommand command)
        {
            CommandDispatcher<ICommand> dispatcher = new(CommandExecutorRegistry<ICommand>.Instance);
            bool dispatched = dispatcher.TryDispatchAndExecute(command);
            Assert.That(dispatched, Is.True, $"Expected command {command.GetType().Name} to be dispatched.");
        }

        private static void StepMovement(ActorMovementController movement, float deltaTime)
        {
            Assert.That(UpdateGameEntityMethod, Is.Not.Null);
            UpdateGameEntityMethod.Invoke(movement, new object[] { deltaTime });
        }

        private void AssertNoWaiterAdded(ActorMovementController movement)
        {
            Assert.That(_waiterSpy.ReceivedRequests, Is.Empty, "Opcode 208 must be non-blocking and add no script waiter.");
            Assert.That(MovementWaiterField, Is.Not.Null);
            Assert.That(MovementWaiterField.GetValue(movement), Is.Null, "ActorMovementController._movementWaiter must remain null.");
        }

        private static void AssertHeadingPreserved(Vector3 actualForward, Vector3 expectedForward, string context)
        {
            float dot = Vector3.Dot(actualForward.normalized, expectedForward.normalized);
            Assert.That(dot, Is.GreaterThan(HeadingDotThreshold),
                $"Expected facing {expectedForward} at {context}, but got {actualForward} (dot={dot:F6}).");
        }

        private static void AssertBackwardsDisplacement(
            Vector3 startPosition,
            Vector3 endPosition,
            Vector3 initialForward,
            float expectedDistance)
        {
            Vector3 displacement = endPosition - startPosition;
            displacement.y = 0f;
            Vector3 expectedDisplacement = -initialForward.normalized * expectedDistance;
            expectedDisplacement.y = 0f;
            Assert.That(Vector3.Distance(displacement, expectedDisplacement), Is.LessThan(PositionTolerance),
                $"Expected displacement {expectedDisplacement} (len {expectedDistance:F2}m), got {displacement} (len {displacement.magnitude:F2}m).");
        }

        private (IGameEntity Entity, ActorMovementController Movement, RecordingActorActionController ActionController)
            CreateRecordingActor(GameActor actor, Tilemap tilemap, string initialAction, float yawDegrees)
        {
            IGameEntity entity = GameEntityFactory.Create($"TestActor_{actor.Id}_{actor.Name}");
            _entities.Add(entity);

            RecordingActorActionController actionController = entity.AddComponent<RecordingActorActionController>();
            actionController.PerformAction(initialAction);
            actionController.RequestedActions.Clear();

            ActorMovementController movement = entity.AddComponent<ActorMovementController>();
            movement.Init(actor,
                tilemap,
                actionController,
                movementMaxYDifferential: 0.5f,
                movementMaxYDifferentialCrossLayer: 1.5f,
                movementMaxYDifferentialCrossPlatform: 1.5f,
                getAllActiveActorBlockingTilePositions: (_, _) => new HashSet<Vector2Int>());

            entity.Transform.Rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            return (entity, movement, actionController);
        }

        private (IGameEntity Entity, ActorMovementController Movement, VertexAnimationActorActionController ActionController)
            CreateVertexActor(GameActor actor, GameResourceProvider resourceProvider, Tilemap tilemap, float yawDegrees)
        {
            IGameEntity entity = GameEntityFactory.Create($"VertexTestActor_{actor.Id}_{actor.Name}");
            _entities.Add(entity);

            VertexAnimationActorActionController actionController = entity.AddComponent<VertexAnimationActorActionController>();
            actionController.Init(resourceProvider,
                actor,
                hasColliderAndRigidBody: false,
                isDropShadowEnabled: false,
                autoStand: false,
                canPerformHoldAnimation: false);

            ActorMovementController movement = entity.AddComponent<ActorMovementController>();
            movement.Init(actor,
                tilemap,
                actionController,
                movementMaxYDifferential: 0.5f,
                movementMaxYDifferentialCrossLayer: 1.5f,
                movementMaxYDifferentialCrossPlatform: 1.5f,
                getAllActiveActorBlockingTilePositions: (_, _) => new HashSet<Vector2Int>());

            entity.Transform.Rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            return (entity, movement, actionController);
        }

        private GameActor CreateMainActor(int actorId, string actorName, string[] actions)
        {
            GameResourceProvider resourceProvider = CreateResourceProvider((actorName, actions));
            return CreateMainActor(actorId, actorName, resourceProvider);
        }

        private static GameActor CreateMainActor(int actorId, string actorName, GameResourceProvider resourceProvider)
        {
            ScnNpcInfo npcInfo = new()
            {
                Id = (byte)actorId,
                Type = ActorType.MainActor,
                Name = actorName,
                LayerIndex = 0,
                GameBoxXPosition = 126f,
                GameBoxYPosition = 0f,
                GameBoxZPosition = 126f,
                InitActive = 1,
                InitBehaviour = ActorBehaviourType.None,
                InitAction = "c01",
                GameBoxMoveSpeed = 0,
            };

            return new GameActor(resourceProvider, npcInfo)
            {
                IsActive = true,
            };
        }

        private GameResourceProvider CreateResourceProvider(params (string ActorName, string[] Actions)[] actorConfigs)
        {
            InMemoryCpkFileSystem fileSystem = new();
            string gdbPath = FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb";
            fileSystem.AddFile(gdbPath, new byte[160]);

            foreach ((string actorName, string[] actions) in actorConfigs)
            {
                string configPath = FileConstants.GetActorFolderVirtualPath(actorName) + $"{actorName}.ini";
                fileSystem.AddFile(configPath, BuildMv3IniBytes(actions));
            }

            GameSettings settings = new(new InMemoryKeyValueStore());
            _disposables.Add(settings);

            GameResourceProvider resourceProvider = new(
                fileSystem,
                new StubTextureLoaderFactory(),
                new StubTextureFactory(),
                new StubMaterialManager(),
                settings);
            _disposables.Add(resourceProvider);

            return resourceProvider;
        }

        private static byte[] BuildMv3IniBytes(string[] actions)
        {
            StringBuilder sb = new();
            sb.AppendLine(";#MV3#");
            for (int i = 0; i < actions.Length; i++)
            {
                sb.AppendLine($"[action_{i}]");
                sb.AppendLine($"name = {actions[i]}");
                sb.AppendLine($"file = {actions[i]}.mv3");
            }

            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private static Tilemap CreateWalkableTilemap(Vector2Int? blockedTile = null, NavTile? corner = null)
        {
            NavTile[] tiles = new NavTile[GridWidth * GridHeight];
            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    bool blocked = blockedTile.HasValue && blockedTile.Value.x == x && blockedTile.Value.y == y;
                    tiles[x + y * GridWidth] = new NavTile
                    {
                        GameBoxYPosition = 0f,
                        DistanceToNearestObstacle = blocked ? (byte)0 : (byte)7,
                        FloorType = FloorType.Default,
                        IsObstacle = blocked,
                    };
                }
            }

            if (corner.HasValue)
                tiles[11 + 10 * GridWidth] = corner.Value;
            NavLayer layer = new()
            {
                Portals = Array.Empty<GameBoxRect>(),
                GameBoxMinWorldPosition = new GameBoxVector3(0f, 0f, 0f),
                GameBoxMaxWorldPosition = new GameBoxVector3(GridWidth * 12f, 0f, GridHeight * 12f),
                Width = GridWidth,
                Height = GridHeight,
                Tiles = tiles,
            };

            NavFile navFile = new(new[] { layer }, Array.Empty<NavMeshData>());
            return new Tilemap(navFile);
        }

        private sealed class RecordingActorActionController : ActorActionController
        {
            public readonly List<string> RequestedActions = new();

            public override void PerformAction(string actionName,
                bool overwrite = false,
                int loopCount = -1,
                WaitUntilCanceled waiter = null)
            {
                RequestedActions.Add(actionName);
                base.PerformAction(actionName, overwrite, loopCount, waiter);
            }

            public override void PauseAnimation()
            {
            }

            public override float GetActorHeight() => 1.8f;

            public override Bounds GetRendererBounds() => new(Transform.Position, Vector3.one);

            public override Bounds GetMeshBounds() => new(Vector3.zero, Vector3.one);

            protected override void ApplyModelOpacity(float opacity)
            {
            }

            protected override void ApplyModelTexture(string texturePath, ITexture2D texture, bool hasAlphaChannel)
            {
            }
        }

        private sealed class ExpectedErrorLogCaptureHandler : ILogHandler
        {
            private readonly ILogHandler _inner;
            private readonly string _expectedMessage;

            public readonly List<(LogType Type, string Message)> CapturedErrors = new();

            public ExpectedErrorLogCaptureHandler(ILogHandler inner, string expectedMessage)
            {
                _inner = inner;
                _expectedMessage = expectedMessage;
            }

            public void LogFormat(LogType logType, UnityEngine.Object context, string format, params object[] args)
            {
                string message = format != null && args is { Length: > 0 }
                    ? string.Format(CultureInfo.InvariantCulture, format, args)
                    : format ?? string.Empty;

                if (logType == LogType.Error && string.Equals(message, _expectedMessage, StringComparison.Ordinal))
                {
                    CapturedErrors.Add((logType, message));
                    return;
                }

                _inner.LogFormat(logType, context, format, args);
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                _inner.LogException(exception, context);
            }
        }

        private sealed class WaiterRequestSpy : ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            public readonly List<ScriptRunnerAddWaiterRequest> ReceivedRequests = new();

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                ReceivedRequests.Add(command);
            }
        }

        private sealed class InMemoryCpkFileSystem : ICpkFileSystem
        {
            private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

            public void AddFile(string virtualPath, byte[] bytes)
            {
                _files[virtualPath] = bytes;
            }

            public string GetRootPath() => string.Empty;

            public void Mount(string cpkFileRelativePath, int codepage)
            {
            }

            public bool FileExists(string fileVirtualPath) => _files.ContainsKey(fileVirtualPath);

            public bool FileExists(string fileVirtualPath, out string archiveName)
            {
                archiveName = string.Empty;
                return _files.ContainsKey(fileVirtualPath);
            }

            public byte[] ReadAllBytes(string fileVirtualPath) => _files[fileVirtualPath];

            public Stream OpenRead(string fileVirtualPath) => new MemoryStream(_files[fileVirtualPath], writable: false);

            public void LoadArchiveIntoMemory(string cpkFileName)
            {
            }

            public void DisposeInMemoryArchive(string cpkFileName)
            {
            }

            public void DisposeAllInMemoryArchives()
            {
            }

            public void ExtractTo(string outputFolder)
            {
            }

            public IList<string> Search(string keyword = "") => Array.Empty<string>();

            public IDictionary<string, IList<string>> BatchSearch(IList<string> keywords) =>
                new Dictionary<string, IList<string>>();
        }

        private sealed class InMemoryKeyValueStore : ITransactionalKeyValueStore
        {
            private readonly Dictionary<string, object> _values = new();

            public void Set<T>(string key, T value) => _values[key] = value;

            public bool TryGet<T>(string key, out T value)
            {
                if (_values.TryGetValue(key, out object raw) && raw is T typed)
                {
                    value = typed;
                    return true;
                }

                value = default;
                return false;
            }

            public void DeleteKey(string key) => _values.Remove(key);

            public void Commit()
            {
            }
        }

        private sealed class StubTextureLoaderFactory : ITextureLoaderFactory
        {
            public ITextureLoader GetTextureLoader(string fileExtension) =>
                throw new NotSupportedException($"Unexpected texture load for extension {fileExtension}.");
        }

        private sealed class StubTextureFactory : ITextureFactory
        {
            public ITexture2D CreateTexture(int width, int height, byte[] rgba32DataBuffer) =>
                throw new NotSupportedException();

            public ITexture2D CreateTexture(ITextureDataSource source, TextureCreateOptions options) =>
                throw new NotSupportedException();

            public ITexture2D CreateWhiteTexture() => throw new NotSupportedException();
        }

        private sealed class StubMaterialManager : IMaterialManager
        {
            public bool UsesToonRendering => false;

            public bool RequiresNormals => false;

            public GameBoxNativeLighting NativeLighting => null;

            public IMaterial CreateOpaqueSpriteMaterial() => throw new NotSupportedException();

            public IMaterial CreateOpaqueSpriteMaterial(ITexture2D texture) => throw new NotSupportedException();

            public IMaterial[] CreateStandardMaterials(
                RendererType rendererType,
                (string name, ITexture2D texture) mainTexture,
                (string name, ITexture2D texture) bakedLightmap,
                Color tintColor,
                GameBoxBlendFlag blendFlag,
                GameBoxMaterial? sourceMaterial = null) => throw new NotSupportedException();

            public IMaterial CreateWaterMaterial(
                (string name, ITexture2D texture) mainTexture,
                (string name, ITexture2D texture) bakedLightmap,
                float opacity) => throw new NotSupportedException();

            public IMaterial CreateSkyboxMaterial(
                ITexture2D rightTex,
                ITexture2D backTex,
                ITexture2D leftTex,
                ITexture2D frontTex,
                ITexture2D upTex,
                ITexture2D downTex) => throw new NotSupportedException();

            public void ReturnToPool(IMaterial[] materials)
            {
            }

            public void Dispose()
            {
            }
        }
    }
}

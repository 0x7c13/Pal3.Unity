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
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    // Workspace author candidate. These are controlled formal Host vectors,
    // not evidence of a naturally reached chapter or a native211/212 adapter.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameMembershipUsesGlobalFormationAndFrameAliasesWithoutCancelingRealWorldTeamMotion()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var formation = new GhostFrameDomainFormationScope();
            using var cleanup = new GhostAiFrameWorldScope();
            GameScene world = GhostFrameDomainPrepareWorld();
            var team = Get<TeamManager>();
            var mover = world.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Vector3 initial = mover.GameEntity.Transform.Position;
            int generation = (int)Field(mover, "_movementGeneration");
            yield return Wait(() => mover.IsSpaceMovement(generation) && mover.IsMovementInProgress() &&
                mover.GameEntity.Transform.Position != initial && (float)Field(mover, "_spaceElapsed") > 0f,
                "actual world211 companion0 must genuinely move and remain pending before opening Ghost");
            Assert.That((float)Field(mover, "_spaceElapsed"), Is.LessThan((float)Field(mover, "_spaceDuration")));
            var beforeOpen = new GhostFrameDomainMotion(mover);
            GhostHuntRound round = OpenTitleGhost(0); // actual160/Host; no manufactured Scene/frame notification
            yield return ReadyTitleGhost(round);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
            beforeOpen.AssertUnchanged(mover, "opening a virtual Ghost frame must not cancel or advance the frozen old team movement");
            var motion = new GhostFrameDomainMotion(mover);
            using var notes = new GhostFrameDomainNotes();
            Func<int, int, ICommand>[] commands =
            {
                (id, inside) => new TeamSetMembershipCommand(id, inside),
                (id, inside) => new TeamAddOrRemoveActorCommand(id, inside),
                (id, inside) => new TeamAddOrRemoveActorSilentlyCommand(id, inside),
            };
            for (int index = 0; index < commands.Length; index++)
            {
                Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(0, 1));
                Assert.That(team.IsActorInTeam((PlayerActorId)0), Is.True);
                int prior = notes.Values.Count;
                Pal3.Instance.Execute(commands[index](0, 0));
                Assert.That(team.IsActorInTeam((PlayerActorId)0), Is.False, "Membership must change the real global formation, not be swallowed as a scene command.");
                Assert.That(notes.Values.Count - prior, Is.EqualTo(index == 2 ? 0 : 1));
                if (index != 2)
                {
                    string name = Get<GameResourceProvider>().GetCombatActorInfos()[ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]].Name;
                    Assert.That(notes.Values[^1], Does.Contain(name));
                    Assert.That(notes.Values[^1], Does.Contain("离开"));
                }
                motion.AssertUnchanged(mover, "global remove must skip frozen-world CancelTeamMovement for44/202/193");
            }
            Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(0, 1));
            for (int index = 0; index < commands.Length; index++)
            {
                Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(2, 1));
                Assert.That(team.IsActorInTeam((PlayerActorId)0), Is.True);
                Pal3.Instance.Execute(commands[index](-1, 0));
                Assert.That(team.IsActorInTeam((PlayerActorId)2), Is.False, "Editing -1 membership must resolve entry-selected frame role2.");
                Assert.That(team.IsActorInTeam((PlayerActorId)0), Is.True);
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
                motion.AssertUnchanged(mover, "editing membership alias cannot touch the companion's live world motion");
            }
            Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(2, 1));
            yield return TitleGhostFrame(round, input: new global::Pal3.Game.MiniGames.MiniGameInput { Alternate = true });
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2), "Start changes the frame's current role to0, never frozen-world binding2.");
            motion.AssertUnchanged(mover, "Start does not perform a world204 activation cycle");
            for (int index = 0; index < commands.Length; index++)
            {
                Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(0, 1));
                Assert.That(team.IsActorInTeam((PlayerActorId)2), Is.True);
                Pal3.Instance.Execute(commands[index](-1, 0));
                Assert.That(team.IsActorInTeam((PlayerActorId)0), Is.False, "After actual Start, membership -1 must resolve native frame0 despite world still2.");
                Assert.That(team.IsActorInTeam((PlayerActorId)2), Is.True);
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
                motion.AssertUnchanged(mover, "current frame0 removal must not cancel that exact frozen world0 movement either");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameRejectsBothUnsupportedTeamTransitionsBeforeReplacingItsLiveWorldTransitionOrCamera()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var formation = new GhostFrameDomainFormationScope();
            using var cleanup = new GhostAiFrameWorldScope();
            GameScene world = GhostFrameDomainPrepareWorld();
            var team = Get<TeamManager>();
            var mover = world.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Vector3 initial = mover.GameEntity.Transform.Position;
            int generation = (int)Field(mover, "_movementGeneration");
            yield return Wait(() => mover.IsSpaceMovement(generation) && mover.GameEntity.Transform.Position != initial &&
                (float)Field(mover, "_spaceElapsed") > 0f, "real world211 motion must already have advanced before the reject matrix");
            Assert.That((float)Field(mover, "_spaceElapsed"), Is.LessThan((float)Field(mover, "_spaceDuration")));
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            object transition = Field(team, "_sceneTransition");
            Assert.That(transition, Is.Not.Null);
            var waiter = (global::Pal3.Game.Script.Waiter.WaitUntilCanceled)Field(transition, "Waiter");
            Assert.That(waiter.ShouldWait(), Is.True);
            var motion = new GhostFrameDomainMotion(mover);
            var camera = Get<CameraManager>();
            var cameraTransform = (ITransform)Field(camera, "_cameraTransform");
            Vector3 offset = (Vector3)Field(camera, "_cameraOffset");
            Vector3 cameraPosition = cameraTransform.Position;
            Quaternion cameraRotation = cameraTransform.Rotation;
            object scriptCameraToken = Field(camera, "_scriptCameraAnimationCts");
            float distance = camera.GetCheckpointDistance();
            Assert.That(distance, Is.EqualTo(30f).Within(.0001f), "Precondition is the actual prior world211 camera-distance lease.");
            foreach (ICommand command in new ICommand[] { new TeamOpenOnSceneChangeCommand(), new TeamCloseOnSceneChangeCommand() })
            {
                Assert.Throws<NotSupportedException>(() => Pal3.Instance.Execute(command), "Reject before ordinary TeamManager.EndSceneTransition and nested old-world actions can run.");
                Assert.That(Field(team, "_sceneTransition"), Is.SameAs(transition));
                Assert.That(waiter.ShouldWait(), Is.True, "The existing transition waiter must not be released by a failed new request.");
                motion.AssertUnchanged(mover, "unsupported211/212 must be refused before it can cancel the old team's motion");
                Assert.That(camera.GetCheckpointDistance(), Is.EqualTo(distance));
                Assert.That((Vector3)Field(camera, "_cameraOffset"), Is.EqualTo(offset));
                Assert.That(cameraTransform.Position, Is.EqualTo(cameraPosition));
                Assert.That(cameraTransform.Rotation, Is.EqualTo(cameraRotation));
                Assert.That(Field(camera, "_scriptCameraAnimationCts"), Is.SameAs(scriptCameraToken));
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
                Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
                Assert.That(GhostScreen(round).IsOpen, Is.True);
            }
            yield return TitleGhostFrame(round);
            Assert.That(Field(team, "_sceneTransition"), Is.SameAs(transition), "The ordinary transition coroutine must still observe its same pending generation on the next actual frame.");
            Assert.That(waiter.ShouldWait(), Is.True);
            motion.AssertUnchanged(mover, "no hidden next-frame cancellation from either refused command");
            AssertQaAudioMuted();
        }

        private static GameScene GhostFrameDomainPrepareWorld()
        {
            // Controlled real-resource world setup. Its original entry is not
            // claimed naturally completed by this short ownership regression.
            var globals = Get<global::Pal3.Game.Script.IUserVariableStore<ushort, int>>();
            globals.Set(32782, 0);
            GameScene world = SceneStorageLoad("q09", "b");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(2, 4));
            var team = Get<TeamManager>();
            Assert.That(Field(team, "_sceneTransition"), Is.Null);
            team.RestoreFormation(new Dictionary<int, int>
            {
                [0] = (int)ElementPosition.AllyWater,
                [2] = (int)ElementPosition.AllyCenter,
            });
            Pal3.Instance.Execute(new TeamOpenOnSceneChangeCommand()); // actual world side effects BEFORE virtual frame admission
            Assert.That(Field(team, "_sceneTransition"), Is.Not.Null);
            var entity = world.GetActorGameEntity(0);
            Assert.That(entity.IsNullOrDisposed(), Is.False);
            var movement = entity.GetComponent<ActorMovementController>();
            Assert.That((bool)Field(movement, "_teamMovement"), Is.True);
            Assert.That((bool)Field(movement, "_spaceMovement"), Is.True);
            Assert.That(movement.IsMovementInProgress(), Is.True);
            Assert.That((float)Field(movement, "_spaceDuration"), Is.GreaterThan(0f));
            return world;
        }

        private sealed class GhostFrameDomainMotion
        {
            private readonly IGameEntity _entity;
            private readonly int _generation;
            private readonly object _path;
            private readonly Vector3[] _waypoints;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly float _elapsed;
            private readonly float _duration;
            private readonly string _action;

            internal GhostFrameDomainMotion(ActorMovementController movement)
            {
                _entity = movement.GameEntity;
                _generation = (int)Field(movement, "_movementGeneration");
                _path = Field(movement, "_currentPath");
                _waypoints = ((Vector3[])Call(_path, "GetAllWayPoints")).ToArray();
                _position = _entity.Transform.Position;
                _rotation = _entity.Transform.Rotation;
                _elapsed = (float)Field(movement, "_spaceElapsed");
                _duration = (float)Field(movement, "_spaceDuration");
                _action = _entity.GetComponent<ActorActionController>().GetCurrentAction();
                Assert.That(movement.IsSpaceMovement(_generation), Is.True);
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(_waypoints.Length, Is.GreaterThan(0));
                Assert.That(_elapsed, Is.GreaterThan(0f));
                Assert.That(_elapsed, Is.LessThan(_duration));
            }

            internal void AssertUnchanged(ActorMovementController movement, string reason)
            {
                Assert.That(movement.GameEntity, Is.SameAs(_entity), reason);
                Assert.That((int)Field(movement, "_movementGeneration"), Is.EqualTo(_generation), reason);
                Assert.That((bool)Field(movement, "_teamMovement"), Is.True, reason);
                Assert.That(movement.IsSpaceMovement(_generation), Is.True, reason);
                Assert.That(movement.IsMovementInProgress(), Is.True, reason);
                Assert.That(Field(movement, "_currentPath"), Is.SameAs(_path), reason);
                Assert.That((Vector3[])Call(_path, "GetAllWayPoints"), Is.EqualTo(_waypoints), reason);
                Assert.That((float)Field(movement, "_spaceElapsed"), Is.EqualTo(_elapsed), reason);
                Assert.That((float)Field(movement, "_spaceDuration"), Is.EqualTo(_duration), reason);
                Assert.That(_entity.Transform.Position, Is.EqualTo(_position), reason);
                Assert.That(_entity.Transform.Rotation, Is.EqualTo(_rotation), reason);
                Assert.That(_entity.GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo(_action), reason);
            }
        }

        private sealed class GhostFrameDomainFormationScope : IDisposable
        {
            private readonly TeamManager _team = Get<TeamManager>();
            private readonly Dictionary<int, int> _before;

            internal GhostFrameDomainFormationScope() => _before = _team.GetActorsInTeam()
                .ToDictionary(actor => (int)actor, actor => (int)_team.GetFormationPosition(actor));

            public void Dispose() => _team.RestoreFormation(_before);
        }

        private sealed class GhostFrameDomainNotes : IDisposable, ICommandExecutor<UIDisplayHeadMessageCommand>
        {
            internal readonly List<string> Values = new();

            internal GhostFrameDomainNotes() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(UIDisplayHeadMessageCommand command) => Values.Add(command.Text);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }
    }
}
#endif

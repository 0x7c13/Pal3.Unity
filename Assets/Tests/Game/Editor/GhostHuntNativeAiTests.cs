// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using MiniGames;
    using NUnit.Framework;
    using V = Core.Primitives.GameBoxVector3;

    public sealed class GhostHuntNativeAiTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static AiActor Actor(int type = 1)
        {
            var pose = new GhostHuntActorPose(_ => 0f);
            pose.SetNativePosition(new V());
            var config = new GhostHuntAiConfig
            {
                FreeSpeedL = 100f,
                WalkForce = 800f,
                RunSpeed = 200f,
                RunForce = 1200f,
                AttackSpeedL = 240f,
                MoveSpeedLevel = 2,
                ChaseSpeedLevel = 0,
                MoveRangeLevel = 3,
                AttackRange = 10f
            };
            config.FreeSpeed[1] = 30f;
            config.FreeSpeed[2] = 50f;
            config.FreeSpeed[3] = 100f;
            config.AttackSpeed[0] = 160f;
            config.AttackSpeed[1] = 210f;
            config.AttackSpeed[2] = 240f;
            return new AiActor(new GhostRecoveryState(), pose, new GhostHuntAiScratch())
            {
                Type = type,
                Config = config,
                HomeRange = 100f,
                ChaseRange = 1000f,
                Radius = 20f
            };
        }

        private sealed class World
        {
            internal int RandomCalls, Finds, Contacts, Bears, Models, Frames;
            internal bool Control = true, Direct, MouseHit;
            internal readonly List<string> Events = new List<string>();
            internal readonly AiWorld State = new AiWorld { ControlEnabled = true, GameState = 4, FreeSpeedL = 100f, AttackSpeedL = 240f };
            internal GhostHuntAiServices Services;
            internal GhostHuntAiDriver Driver;
            internal GhostHuntAiState Fsm;

            internal World()
            {
                State.Player.Present = true;
                State.Player.Position = new V(1000f, 0f, 0f);
                State.Player.Radius = 15f;
                State.Player.RenderY = 2f;
                Services = new GhostHuntAiServices
                {
                    NextRandom = () =>
                    {
                        RandomCalls++;
                        return RandomCalls == 1 ? 0 : RandomCalls == 2 ? 16383 : 32767;
                    },
                    ControlEnabled = () => Control,
                    FindPath = (actor, target) =>
                    {
                        Finds++;
                        return new[] { actor.Position, target };
                    },
                    CanDirectGo = (actor, target) => Direct,
                    MouseRayHitsRole = actor => MouseHit,
                    CanGoto = (actor, target) => true,
                    AutoPosition = (actor, target) =>
                    {
                        actor.Pose.SetLogical(target);
                        return true;
                    },
                    PublishRender = actor => actor.Pose.SyncGroundAndRender(),
                    Rotate = actor => { },
                    ModelAction = (actor, action) =>
                    {
                        Models++;
                        Events.Add(action);
                    },
                    ModelRate = (actor, rate) => actor.ModelPlaybackRate = rate,
                    Opacity = (actor, alpha) => Events.Add("opacity:" + alpha),
                    BearTrap = actor => Bears++,
                    ContactGate = () => true,
                    NeutralContact = actor => Events.Add("blood"),
                    PlayerContact = actor => Contacts++
                };
                Driver = new GhostHuntAiDriver(Services);
                Fsm = new GhostHuntAiState(Driver);
            }
        }

        [Test]
        public void WanderConsumesThreeDrawsOnlyAtTheActualSteeringCallback()
        {
            var actor = Actor();
            var world = new World();
            world.Fsm.Patrol(actor, world.State);
            Check(world.RandomCalls == 0, "Patrol must not draw CRT");
            world.Driver.UpdateSteer(actor, 0f);
            Check(world.RandomCalls == 3, "Zero-delta wander callback still consumes all three draws");
            Check(actor.WanderDirection.X > .7f && actor.WanderDirection.Z < -.7f,
                "Raw third/second/first maps positive X and negative Z; swapping first/second fails");
            Check(actor.Steer.Y == 0f && GhostHuntAiMath.Length(actor.Steer) <= 120.00001,
                "Wander truncates to force400*.3");
        }

        [Test]
        public void RetainedWanderScratchIsNotResetByANewAllocationBinding()
        {
            var old = Actor();
            old.WanderDirection = new V(1f, 0f, 0f);
            old.Steer = new V(7f, 0f, 8f);
            var next = new AiActor(new GhostRecoveryState(), new GhostHuntActorPose(_ => 0f), old.Scratch) { Config = old.Config };
            Check(next.WanderDirection.X == 1f && next.Steer.Z == 8f, "Same Scene slot retains ctor-only fields");
            Check(!ReferenceEquals(old.Recovery, next.Recovery), "Resettable recovery is not the retained scratch");
        }

        [Test]
        public void DiscoveryUsesStrictExtendedFloatRadiusAndThePlayersLayer()
        {
            var actor = Actor();
            var world = new World();
            world.State.Player.Position = new V(800f, 0f, 0f);
            Check(world.Fsm.DetectsPlayer(actor, world.State.Player), "1000*.8f before spill exceeds nominal800");
            world.State.Player.Layer = 1;
            Check(!world.Fsm.DetectsPlayer(actor, world.State.Player), "Discovery requires equal layer");
            world.State.Player.Layer = 0;
            world.State.Player.Position = new V(800.00006103515625f, 0f, 0f);
            Check(!world.Fsm.DetectsPlayer(actor, world.State.Player), "Next Single outside radius must reject");
        }

        [Test]
        public void FirstBaitUsesActionOneThenOnlyLabelsActionTwo()
        {
            var actor = Actor();
            var world = new World();
            var bait = new GhostHuntPropState { ItemType = 1, Position = new PropVectorGB(300f, 0f, 0f) };
            world.State.Baits = new[] { bait };
            world.Fsm.Advance(actor, world.State, .01f);
            Check(ReferenceEquals(actor.Bait, bait) && actor.State == 1 && actor.Behavior == 4, "First bait enters native directSeek");
            Check(actor.Action == 2 && actor.CurrentSpeed == 160f && actor.CurrentForce == 800f,
                "Label2 must not call OnChangeAct and erase action1 CHASE0 speed160");
            world.Fsm.Advance(actor, world.State, .01f);
            Check(actor.CurrentSpeed == 200f && actor.CurrentForce == 1200f, "Following request action2 changes speed to actualPRun");
        }

        [Test]
        public void PlayerPursuitOverridesSpeedAfterActionChangeAndBaitTargetsPersist()
        {
            var actor = Actor();
            var world = new World();
            world.State.Player.Position = new V(300f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, .01f);
            Check(actor.CurrentSpeed == 240f && actor.CurrentForce == 800f && actor.Action == 2,
                "First pursuit applies player override after action1 and then labels2");
            var first = new GhostHuntPropState { ItemType = 1, Position = new PropVectorGB(500f, 0f, 0f) };
            var second = new GhostHuntPropState { ItemType = 0, Position = new PropVectorGB(-500f, 0f, 0f) };
            actor.Bait = null;
            world.State.Baits = new[] { first, second };
            world.Fsm.Advance(actor, world.State, 0f);
            Check(ReferenceEquals(actor.Bait, first) && actor.Target.X == 300f, "New state1 bait is retained but THIS request still follows player");
            first.InFlight = true;
            first.State = 2;
            world.State.Baits = Array.Empty<GhostHuntPropState>();
            world.Fsm.Advance(actor, world.State, 0f);
            Check(ReferenceEquals(actor.Bait, first) && actor.Target.X == 500f, "Existing native bait pointer is not re-searched each callback");
        }

        [Test]
        public void MirrorAndHurtLatchesHaveDistinctThresholdsAndReleaseOrder()
        {
            var actor = Actor();
            var world = new World();
            world.State.Player.Position = new V(143f, 0f, 0f);
            world.State.Player.MirrorRemaining = 1f;
            world.Fsm.Advance(actor, world.State, .01f);
            Check(actor.MirrorLatch && actor.State == 1 && world.Bears == 0, "Mirror entry returns before contact tail");
            world.State.Player.Position = new V(201.59999084472656f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, .01f);
            Check(world.Bears == 0, "Predecessor of201.6f remains below144*float1.4 retained product");
            world.State.Player.Position = new V(201.6f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, 0f);
            Check(world.Bears == 1, "Nominal201.6f rounds above the retained144*float1.4 threshold");
            actor.HurtLatch = true;
            world.State.Player.MirrorRemaining = 0f;
            world.State.Player.HurtRemaining = 1f;
            world.State.Player.Position = new V(70f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, .01f);
            Check(!actor.MirrorLatch && actor.HurtLatch && actor.State == 1, "Mirror release keeps other latch's state1");
            world.State.Player.HurtRemaining = 0f;
            world.State.Player.Position = new V(1000f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, .01f);
            Check(!actor.HurtLatch && actor.State == 0, "Final latch release returns to patrol");
        }

        [Test]
        public void TrapExpirySkipsAiButStillAllowsTheLaterActorMovementPhase()
        {
            var actor = Actor();
            var world = new World();
            actor.TrapRemaining = .01f;
            actor.Velocity = new V(10f, 0f, 0f);
            actor.Behavior = 0;
            world.Fsm.Advance(actor, world.State, .1f);
            Check(actor.TrapRemaining == 0f && world.Bears == 0 && world.RandomCalls == 0, "Expiry only callsPatrol withinAI");
            world.Driver.AdvanceMovement(actor, .1f);
            Check(actor.Position.X == 1f, "Role.Update sees zero28C and consumes retained velocity afterward");
        }

        [Test]
        public void BusyAndFixedFlagsShareRecoveryButDoNotOverwriteTheAiAlpha()
        {
            var actor = Actor();
            var world = new World();
            actor.Recovery.Busy = true;
            actor.TrapRemaining = 2f;
            world.Fsm.Advance(actor, world.State, 1f);
            Check(actor.TrapRemaining == 2f && world.RandomCalls == 0, "Busy gate precedes timer/steer");
            actor.Recovery.Busy = false;
            actor.TrapRemaining = 0f;
            actor.AlphaMode = true;
            actor.Recovery.Alpha = .17f;
            world.Fsm.Advance(actor, world.State, 0f);
            Check(actor.Alpha == .5f && actor.Recovery.Alpha == .17f, "AI alpha and fade-table alpha are distinct sources");
        }

        [Test]
        public void CachedAndFastRequestsKeepTheirDifferentCounterAndLineOfSightRules()
        {
            var actor = Actor(0);
            var world = new World();
            actor.Behavior = 2;
            actor.RepathCounter = 7;
            world.Direct = true;
            world.Driver.RequestCached(actor, new V(300f, 0f, 0f), 0, 2, false);
            Check(world.Finds == 0 && actor.RepathCounter == 7, "Cached LOS success retainscounter");
            world.Direct = false;
            actor.RepathCounter = 29;
            world.Driver.RequestCached(actor, new V(350f, 0f, 0f), 0, 2, false);
            Check(world.Finds == 0 && actor.RepathCounter == 30, "Counter30 retains path");
            world.Driver.RequestCached(actor, new V(400f, 0f, 0f), 0, 2, false);
            Check(world.Finds == 1 && actor.RepathCounter == 0, "Counter31 repaths");
            world.Driver.RequestFast(actor, new V(500f, 0f, 0f), 0, 2);
            Check(world.Finds == 1 && actor.RepathCounter == 1 && actor.Scratch.Path.Points[1].X == 500f,
                "Fast same-layer collapses path with noLOS query");
            actor.RepathCounter = 30;
            world.Driver.RequestFast(actor, new V(550f, 0f, 0f), 0, 2);
            Check(world.Finds == 2 && actor.RepathCounter == 0, "Fast counter31 repaths aswell");
        }

        [Test]
        public void DirectSeekNearTargetDoesNotRunFinishAndTheEndpointHasANativeTolerance()
        {
            var actor = Actor();
            var world = new World();
            actor.Action = 1;
            actor.CurrentSpeed = 77f;
            actor.Velocity = new V(9f, 0f, 0f);
            world.Driver.DirectSeek(actor, new V(11f, 900f, 0f), 2);
            Check(actor.Behavior == 0 && actor.Action == 1 && actor.CurrentSpeed == 77f && actor.Velocity.X == 9f,
                "Direct near gate ignores destinationY and onlychangesbehavior");
            Check(!GhostHuntAiDriver.EndpointReached(new V(9.8f, 0f, 0f), new V(), new V(10f, 0f, 0f)), "Before tolerance notfinished");
            Check(GhostHuntAiDriver.EndpointReached(new V(9.95f, 0f, 0f), new V(), new V(10f, 0f, 0f)), "Native minus.1 tolerance accepts");
            Check(GhostHuntAiDriver.EndpointReached(new V(-100f, 0f, 0f), new V(), new V(.00001f, 0f, 0f)), "Tiny segment earlyfinish precedes negativeprojection gate");
        }

        [Test]
        public void PathFollowerUsesFortyEightLookAheadAndHasNoEighteenGbStepCap()
        {
            var actor = Actor(0);
            var world = new World();
            actor.Behavior = 2;
            actor.CurrentSpeed = 200f;
            actor.Scratch.Path.Set(new[] { new V(), new V(100f, 0f, 0f), new V(100f, 0f, 100f) });
            world.Driver.AdvanceMovement(actor, .2f);
            Check(actor.Position.X == 40f && actor.Position.Z == 0f, "Path2 advances40GB, not Move's18GB cap");
            Check(actor.Velocity.X == 88f && actor.Velocity.Z == 0f, "Orientationvelocity uses advance40+48");
            var normal = Actor();
            normal.Behavior = 4;
            normal.Velocity = new V(200f, 0f, 0f);
            world.Driver.AdvanceMovement(normal, 1f);
            Check(normal.Position.X == 18f, "Ordinary velocity movement retains18GBcap");
        }

        [Test]
        public void PathProjectionKeepsFirstEqualSegmentAndActualEndpointSampling()
        {
            var path = new GhostHuntAiPath();
            path.Set(new[] { new V(0f, 0f, 0f), new V(10f, 0f, 0f), new V(10f, 0f, 10f) });
            Check(path.DistanceAlong(new V(5f, 0f, 5f)) == 5f, "Equal distance chooses firstsegment");
            Check(path.At(-1f).X == 0f && path.At(99f).Z == 10f && path.At(10f).X == 10f, "Path ends and segment boundaries");
        }

        [Test]
        public void NativePlannerAllowsDiagonalCornerAndPreservesPartialBudget()
        {
            var planner = new GhostHuntAiPlanner((x, y) => x >= 0 && y >= 0 && x < 3 && y < 3 && (x == y),
                (x, y) => true, (x, y) => 7, (x, y) => new V(x * 12f, 99f, y * 12f));
            V[] result = planner.Find(new GhostHuntAiTile(0, 0), new GhostHuntAiTile(2, 2));
            Check(result.Length == 3 && result[1].X == 12f && result[1].Z == 12f && result[1].Y == 0f,
                "No cardinal-side restriction or displayheight in exportedpath");
            var equal = new GhostHuntAiPlanner((x, y) => x >= 0 && x < 3 && y >= 0 && y < 2, (x, y) => true, (x, y) => 7, (x, y) => new V(x, 0f, y));
            V[] tie = equal.Find(new GhostHuntAiTile(0, 0), new GhostHuntAiTile(2, 1));
            Check(tie.Length == 3 && tie[1].X == 1f && tie[1].Z == 1f, "Equal-f newlyinserted diagonal comes before oldcardinal");
            var corridor = new GhostHuntAiPlanner((x, y) => x >= 0 && x < 500 && y == 0, (x, y) => true, (x, y) => 7, (x, y) => new V(x, 0f, y));
            result = corridor.Find(new GhostHuntAiTile(0, 0), new GhostHuntAiTile(499, 0));
            Check(result.Length == 256 && result[255].X == 255f, "301stpop budget exports atmost256 partialpoints");
        }

        [Test]
        public void GoalCorrectionUsesOrdinaryGoalFirstAndDoesNotStoreTheDestination()
        {
            var visited = new List<string>();
            var planner = new GhostHuntAiPlanner((x, y) => true, (x, y) =>
            {
                visited.Add(x + "," + y);
                return true;
            }, (x, y) => 7, (x, y) => new V());
            GhostHuntAiTile result = planner.CorrectGoal(new GhostHuntAiTile(4, 0), new GhostHuntAiTile(0, 0));
            Check(result.X == 1 && visited.Count == 5 && visited[0] == "4,0" && visited[1] == "4,0" && visited[4] == "1,0",
                "Goal repeated and start omitted; modern nearest-free correction differs");
        }

        [Test]
        public void NativeNavigationKeepsOrdinaryPlannerAndCanGotoAsThreeDifferentQueries()
        {
            GhostHuntAiOwner owner = new GhostHuntAiOwner(true, false);
            byte distance = 7;
            float height = 0f;
            var nav = new GhostHuntAiNavigation(4, 4, new V(), (x, y) => distance, (x, y) => height, (x, y) => owner);
            var actor = Actor();
            V candidate = new V(18f, 0f, 18f);
            Check(!nav.Planner(1, 1, 2) && !nav.Ordinary(1, 1) && nav.CanGoto(actor, candidate),
                "Active general owner passesCanGoto but cango0 blocksordinary/planner");
            Check(nav.TryAutoPosition(actor, candidate) && actor.AlphaMode && actor.Alpha == 1f && actor.Position.X == 18f,
                "Ordinary CG accepts inbounds failedplanner and startsalpha");
            var boss = Actor(0);
            Check(!nav.TryAutoPosition(boss, candidate) && boss.Position.X == 0f && !boss.AlphaMode,
                "Boss cannot use ordinary ghost's phase-through override");
            owner = new GhostHuntAiOwner(false, false);
            Check(nav.Planner(1, 1, 2), "Inactive owner does not blockplanner");
            height = 31f;
            Check(!nav.CanGoto(boss, candidate), "No owner rejects31 minusrender2 greaterthan28");
            height = 30f;
            Check(nav.CanGoto(boss, candidate), "Heightdifference28 accepts equality");
            distance = 1;
            Check(nav.CanGoto(boss, candidate) && !nav.Planner(1, 1, 2), "Noowner dist1 firstgatepasses whileplannerfails");
            Check(!nav.Ordinary(1, 1), "Ordinary requires strictdist greaterthan1");
        }

        [Test]
        public void BlockedOwnerMutationIsLiveAndDoesNotRequireRebuildingThePathfinder()
        {
            bool cango = false;
            var nav = new GhostHuntAiNavigation(3, 3, new V(), (x, y) => 7, (x, y) => 0f, (x, y) => new GhostHuntAiOwner(true, cango));
            Check(!nav.Planner(1, 1, 2), "Initiallyblocked");
            cango = true;
            Check(nav.Planner(1, 1, 2), "Same owner query seeslivecango");
            cango = false;
            Check(!nav.CanDirectGo(new V(6f, 0f, 6f), new V(30f, 0f, 30f)), "Cachedrequest LOS readsordinary livebyte");
        }

        [Test]
        public void DisabledTransitionStillConsumesTheOldSteeringBeforeDispatch()
        {
            var actor = Actor();
            var world = new World();
            actor.State = 3;
            actor.Behavior = 1;
            world.State.ControlEnabled = false;
            world.Control = false;
            world.Fsm.Advance(actor, world.State, 0f);
            Check(world.RandomCalls == 3 && actor.State == 3 && world.Bears == 0, "Control is not a blanket pre-steering gate");
            actor.Behavior = 0;
            world.Control = true;
            world.State.ControlEnabled = true;
            actor.HomeX = 300f;
            world.Fsm.Advance(actor, world.State, 0f);
            Check(actor.State == 2 && !actor.PathMove && actor.Behavior == 2 && world.Finds == 1,
                "Enabled state3 requests native home path and entersreturn");
        }

        [Test]
        public void ExactMirrorEntryBoundaryDoesNotSetLatchAndDirectFlagSurvivesStop()
        {
            var actor = Actor();
            var world = new World();
            world.State.Player.MirrorRemaining = 1f;
            world.State.Player.Position = new V(144f, 0f, 0f);
            world.Fsm.Advance(actor, world.State, 0f);
            Check(!actor.MirrorLatch && world.Bears == 1, "Strict144 entry must not evade inthisinitialcallback");
            world.Fsm.Advance(actor, world.State, 0f);
            Check(actor.MirrorLatch && world.Bears == 1, "Alreadychasing144 is inside maintainedband");
            actor.Recovery.DirectTrapFlag = true;
            world.Fsm.Stop(actor);
            world.Fsm.Patrol(actor, world.State);
            Check(actor.Recovery.DirectTrapFlag && actor.CanTriggerPurchased, "StopPatroldo not erase independentdirectflag");
        }

        [Test]
        public void DistantPersistentBaitSuppressesPlayerContactAndEqualCandidatesKeepFirst()
        {
            var actor = Actor();
            var world = new World();
            actor.State = 1;
            world.State.Player.Position = new V();
            var first = new GhostHuntPropState { ItemType = 1, Position = new PropVectorGB(100f, 0f, 0f) };
            var second = new GhostHuntPropState { ItemType = 0, Position = new PropVectorGB(-100f, 0f, 0f) };
            Check(ReferenceEquals(world.Fsm.FindBait(actor, new[] { first, second }), first), "Strict closer preservesfirstallocation");
            actor.Bait = first;
            world.Fsm.Advance(actor, world.State, 0f);
            Check(world.Contacts == 0 && first.State == 0, "Farretainedbait returnsbefore playercontact despite playeroverlap");
        }

        [Test]
        public void ExcessiveHeightChangeRollsBackAllPoseCachesButLeavesWanted()
        {
            var actor = Actor();
            var world = new World();
            actor.Behavior = 4;
            actor.Velocity = new V(10f, 0f, 0f);
            V logical = actor.Position, ground = actor.Pose.Ground, render = actor.Pose.Render;
            world.Services.PublishRender = value => value.Pose.RestoreCached(value.Position, new V(value.Position.X, 99f, 0f), new V(value.Position.X, 101f, 0f));
            world.Driver.AdvanceMovement(actor, .1f);
            Check(actor.Position.X == logical.X && actor.Pose.Ground.Y == ground.Y && actor.Pose.Render.Y == render.Y,
                "Native45GB parentguard rollsback allthree caches");
            Check(actor.Pose.Wanted.X == 1f && actor.Behavior == 0, "Wantedretained andfinish runs afterrollback");
        }

        [Test]
        public void TheExplicitPSourceMathCompatibilityKeepsItsUpVectorNearZeroRule()
        {
            V tiny = GhostHuntAiMath.Normalize(new V(.004f, 0f, 0f));
            Check(tiny.X == 0f && tiny.Y == 1f && tiny.Z == 0f, "P engine Normalize returnsup below .005, notCorezero");
            V edge = GhostHuntAiMath.Normalize(new V(.005f, 0f, 0f));
            Check(edge.X == 1f && edge.Y == 0f, "Strict tolerance accepts its boundary fornormal division");
        }

        [Test]
        public void StandClearsMotionButDoesNotEraseCgStateOrTheIndependentDirectFlag()
        {
            var actor = Actor();
            var world = new World();
            actor.State = 1;
            actor.Behavior = 4;
            actor.Recovery.DirectTrapFlag = true;
            actor.Velocity = new V(88f, 0f, 9f);
            actor.PathMove = true;
            world.Driver.Stand(actor);
            Check(actor.State == 1 && actor.Recovery.DirectTrapFlag, "GenericStand isnotCGStop and preservesAI/directflag");
            Check(actor.Behavior == 0 && actor.Velocity.X == 0f && actor.Velocity.Z == 0f && !actor.PathMove,
                "Nativewood validcarry usesStand beforeOnSetPosition, not an extraAIpause");
        }

        [Test]
        public void ContactGateIsAnIndependentPureQueryAfterTheAiAndBearTail()
        {
            var actor = Actor();
            var world = new World();
            world.State.Player.Position = new V();
            int queries = 0;
            world.Services.ContactGate = () =>
            {
                queries++;
                return false;
            };
            world.Fsm.Advance(actor, world.State, 0f);
            Check(world.Bears == 1 && queries == 1 && world.Contacts == 0, "Pendingregistry gatescontact only, notearlierAI/bear work");
            world.Services.ContactGate = () =>
            {
                queries++;
                return true;
            };
            world.Fsm.Advance(actor, world.State, 0f);
            Check(queries == 2 && world.Contacts == 1, "Emptyregistry allows its ownradius/protection consumer");
        }

        [Test]
        public void GenericBossActionSelectionAttemptsMissingNpcEntriesUntilACgHelperOverridesIt()
        {
            var actor = Actor(0);
            var world = new World();
            string current = "c02";
            world.Services.ModelAction = (value, name) => { if (name == "c01" || name == "c02" || name == "c03") current = name; };
            actor.Action = 0;
            world.Driver.OnChangeAction(actor);
            Check(current == "c02", "Generickind2Stand requestsmissingz1 and mustretaincurrentBossmodel");
            actor.Action = 2;
            world.Driver.OnChangeAction(actor);
            Check(current == "c02" && actor.ModelPlaybackRate == 2.4f, "GenericRun requestsmissingz3;scale isstillthecallerwrite");
            world.Fsm.Stop(actor);
            Check(current == "c01", "OnlyCGStop's explicitstringoverrideselectsBossC01here");
        }

        [Test]
        public void RetiredActorAdmissionPrecedesTimersRequestsAndSharedCrtConsumption()
        {
            var actor = Actor();
            var world = new World();
            actor.Behavior = 1;
            actor.TrapRemaining = 2f;
            actor.OwnerAdmission = () => false;
            world.Fsm.Advance(actor, world.State, .5f);
            world.Driver.UpdateSteer(actor, 0f);
            world.Driver.RequestFast(actor, new V(900f, 0f, 0f), 0, 2);
            Check(actor.TrapRemaining == 2f && world.RandomCalls == 0 && world.Finds == 0 && actor.Target.X == 0f,
                "A retired allocation mustnot alter sharedrng or a reusedscratch beforeRoot disposal");
        }

    }
}
#endif

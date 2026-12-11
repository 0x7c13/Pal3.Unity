// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnRecoversWhenATemporaryNavigationBlockIsRemoved()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.BlockHome(true);
            var originalRoute = new Queue<Vector3>(new[] { fixture.Home });
            fixture.Returns[fixture.Enemy.Id] = originalRoute;

            Vector3 blockedPosition = fixture.Entity.Transform.Position;
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, blockedPosition), Is.LessThan(0.001f),
                "The temporary NAV obstacle must actually block the already-planned return step.");
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(fixture.Returns[fixture.Enemy.Id], Is.SameAs(originalRoute));
            Assert.That(originalRoute.Count, Is.EqualTo(1));
            Assert.That(originalRoute.Peek(), Is.EqualTo(fixture.Home),
                "A transient blocker must retain the next waypoint instead of launching another full-grid path search.");

            fixture.BlockHome(false);
            var idleToken = PatrolOwnershipAnimationToken(fixture.Animation);
            for (int i = 0; i < 100; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(blockedPosition),
                "The blocked step must wait for its cooldown even when it becomes traversable within the same Unity frame.");
            Assert.That(PatrolOwnershipAnimationToken(fixture.Animation), Is.SameAs(idleToken),
                "Cooldown ticks must not repeatedly restart walk/idle animations.");
            float deadline = Time.realtimeSinceStartup + 3f;
            while (Time.realtimeSinceStartup < deadline && fixture.Returns.Contains(fixture.Enemy.Id))
            {
                fixture.FocusMonster();
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
                if (fixture.Returns.Contains(fixture.Enemy.Id))
                {
                    Assert.That(fixture.Returns[fixture.Enemy.Id], Is.SameAs(originalRoute));
                    Assert.That(originalRoute.Count, Is.EqualTo(1));
                    Assert.That(originalRoute.Peek(), Is.EqualTo(fixture.Home),
                        "Recovery must not insert another start-tile waypoint or allocate a replacement path.");
                }
                yield return null;
            }

            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, fixture.Home), Is.LessThan(0.001f),
                "A blocked existing route must finish returning home after its temporary obstruction clears.");
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(originalRoute.Count, Is.Zero);
            Assert.That(((IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt")).Contains(fixture.Enemy.Id), Is.False,
                "Normal arrival must clear a previously active retry deadline.");
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnPreservesZeroSpeedArrivalDetectionAndStandDownBoundaries()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            var retryTimes = (IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt");

            fixture.SetMoveSpeed(0);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            Vector3 stationary = fixture.Entity.Transform.Position;
            for (int i = 0; i < 10; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 30f);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(stationary));
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);

            fixture.SetMoveSpeed(3);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(Vector3.Distance(fixture.Entity.Transform.Position, fixture.Home), Is.LessThan(0.001f));
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);

            BlockReturnStep();
            fixture.Player.Transform.Position = fixture.Away + Vector3.right;
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Pursuits.Contains(fixture.Enemy.Id), Is.True,
                "A live return cooldown must not starve close-range reacquisition.");
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);

            BlockReturnStep();
            Call(fixture.Gameplay, "StandDownFieldMonsters", false);
            Assert.That(fixture.Pursuits.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(fixture.Animation.IsCurrentActionIdleAction(), Is.True);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False,
                "Stand-down must clear an active cooldown before the empty route is rebuilt.");

            BlockReturnStep();
            Call(fixture.Gameplay, "ResetFieldItemPresentation");
            Assert.That(fixture.Pursuits.Count, Is.Zero);
            Assert.That(fixture.Returns.Count, Is.Zero);
            Assert.That(retryTimes.Count, Is.Zero);

            BlockReturnStep();
            try
            {
                fixture.Enemy.IsActive = false;
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
                Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
                Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            }
            finally
            {
                fixture.Enemy.IsActive = true;
            }

            void BlockReturnStep()
            {
                fixture.Pursuits.Clear();
                fixture.Entity.Transform.Position = fixture.Away;
                fixture.Player.Transform.Position = fixture.Home + Vector3.right * 200f;
                fixture.BlockHome(true);
                fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
                fixture.FocusMonster();
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
                Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.True);
                Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.True,
                    "The cleanup probes must begin with an actual blocked move and a live retry deadline.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnInitiallyUnreachableHomeKeepsLegacyReleaseWithoutRepeatedSearches()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.BlockHome(true);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>();
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False,
                "An initially unreachable home retains the legacy release policy; this patch only recovers interrupted existing routes.");
            var retryTimes = (IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt");
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            Vector3 stationary = fixture.Entity.Transform.Position;
            fixture.BlockHome(false);
            for (int i = 0; i < 100; i++)
                Call(fixture.Gameplay, "UpdateFieldMonsters", 1f / 60f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(retryTimes.Contains(fixture.Enemy.Id), Is.False);
            Assert.That(fixture.Entity.Transform.Position, Is.EqualTo(stationary));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterReturnFailedHomeDoesNotStarveAuthoredPatrol()
        {
            yield return BootAndEnter();
            using var fixture = new MonsterReturnFixture(PatrolOwnershipLoadMazeScene());
            fixture.Prepare();
            fixture.RestoreAuthoredBehaviour();
            fixture.BlockHome(true);
            fixture.Returns[fixture.Enemy.Id] = new Queue<Vector3>(new[] { fixture.Home });
            Call(fixture.Gameplay, "UpdateFieldMonsters", 1f);
            Assert.That(fixture.Returns.Contains(fixture.Enemy.Id), Is.False,
                "A failed return must hand an authored patrol back to its existing controller.");
            Assert.That(fixture.AuthoredMovementInProgress, Is.True,
                "An existing authored route remains available even if the exact SCN home is temporarily blocked.");
            Assert.That(((IDictionary)Field(fixture.Gameplay, "_monsterReturnReplanAt")).Contains(fixture.Enemy.Id), Is.False);
        }

        private sealed class MonsterReturnFixture : IDisposable
        {
            private readonly ActorController _controller;
            private readonly ActorMovementController _movement;
            private readonly ActorBehaviourType _behaviour;
            private readonly IDictionary<int, CombatActorInfo> _monsterTypes;
            private readonly int _monsterType;
            private readonly CombatActorInfo _monsterInfo;
            private readonly Tilemap _map;
            private readonly NavLayer[] _layers;
            private readonly int _layer;
            private readonly NavLayer _originalLayer;
            private readonly Vector3 _originalEnemy;
            private readonly Vector3 _originalPlayer;
            private readonly int _originalPlayerLayer;
            private readonly Camera _camera;
            private readonly Vector3 _cameraPosition;
            private readonly Quaternion _cameraRotation;

            internal readonly PlayerGamePlayManager Gameplay;
            internal readonly GameActor Enemy;
            internal readonly IGameEntity Entity;
            internal readonly IGameEntity Player;
            internal readonly ActorActionController Animation;
            internal readonly IDictionary Pursuits;
            internal readonly IDictionary Returns;
            internal readonly Vector3 Home;
            internal readonly Vector3 Away;

            internal bool AuthoredMovementInProgress => _movement.IsMovementInProgress();

            internal MonsterReturnFixture(GameScene scene)
            {
                Gameplay = Get<PlayerGamePlayManager>();
                (Enemy, _) = PatrolOwnershipFindPatrolMonster(scene);
                Entity = scene.GetActorGameEntity(Enemy.Id);
                _controller = Entity.GetComponent<ActorController>();
                _movement = Entity.GetComponent<ActorMovementController>();
                _behaviour = _controller.GetCurrentBehaviour();
                Animation = Entity.GetComponent<ActorActionController>();
                Player = scene.GetActorGameEntity(0);
                _originalEnemy = Entity.Transform.Position;
                _originalPlayer = Player.Transform.Position;
                _originalPlayerLayer = Player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                _layer = _movement.GetCurrentLayerIndex();
                _map = scene.GetTilemap();
                _layers = (NavLayer[])Field(_map, "_layers");
                _originalLayer = _layers[_layer];
                Vector3 home = new GameBoxVector3(Enemy.Info.GameBoxXPosition, Enemy.Info.GameBoxYPosition,
                    Enemy.Info.GameBoxZPosition).ToUnityPosition();
                Vector2Int homeTile = _map.GetTilePosition(home, _layer);
                Assert.That(_map.TryGetTile(homeTile, _layer, out NavTile homeNav) && homeNav.IsWalkable(), Is.True,
                    "The real monster's SCN home must be a walkable NAV tile.");
                home.y = _map.GetWorldPosition(homeTile, _layer).y;
                Home = home;
                Assert.That(PatrolOwnershipTryFindChaseTarget(_map, _layer, Home, out Vector3 away), Is.True,
                    "Expected a clear return corridor near the SCN home, independent of the current authored patrol position.");
                Away = away;
                _monsterTypes = Get<GameResourceProvider>().GetCombatActorInfos();
                _monsterType = (int)Array.Find(Enemy.Info.MonsterIds, id => id != 0);
                _monsterInfo = _monsterTypes[_monsterType];
                Pursuits = (IDictionary)Field(Gameplay, "_pursuingMonsters");
                Returns = (IDictionary)Field(Gameplay, "_returningMonsters");
                _camera = Camera.main;
                _cameraPosition = _camera.transform.position;
                _cameraRotation = _camera.transform.rotation;
            }

            internal void Prepare()
            {
                Assert.That(Vector3.Distance(Home, Away), Is.InRange(0.2f, 4f));
                Vector2Int homeTile = _map.GetTilePosition(Home, _layer);
                Assert.That(_map.TryGetTile(homeTile, _layer, out NavTile nav) && nav.IsWalkable(), Is.True);
                NavLayer isolated = _originalLayer;
                isolated.Tiles = (NavTile[])isolated.Tiles.Clone();
                _layers[_layer] = isolated;
                Pursuits.Clear();
                Returns.Clear();
                _movement.CancelMovement();
                // This fixture isolates the non-authored-patrol branch using a real active monster/model/NAV.
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, ActorBehaviourType.None);
                Entity.Transform.Position = Away;
                Animation.PerformAction(Enemy.GetIdleAction());
                SetMoveSpeed(3);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, _layer));
                Player.Transform.Position = Home + Vector3.right * 200f;
                FocusMonster();
            }

            internal void FocusMonster()
            {
                _camera.transform.position = Entity.Transform.Position + new Vector3(0f, 15f, 15f);
                _camera.transform.LookAt(Entity.Transform.Position);
            }

            internal void SetMoveSpeed(byte speed)
            {
                CombatActorInfo info = _monsterTypes[_monsterType];
                info.MoveSpeedLevel = speed;
                _monsterTypes[_monsterType] = info;
            }

            internal void RestoreAuthoredBehaviour()
            {
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, _behaviour);
            }

            internal void BlockHome(bool blocked)
            {
                Vector2Int tile = _map.GetTilePosition(Home, _layer);
                NavLayer layer = _layers[_layer];
                layer.Tiles[tile.x + tile.y * layer.Width].IsObstacle = blocked;
            }

            public void Dispose()
            {
                Call(Gameplay, "ResetFieldItemPresentation");
                _layers[_layer] = _originalLayer;
                _monsterTypes[_monsterType] = _monsterInfo;
                _movement.CancelMovement();
                Entity.Transform.Position = _originalEnemy;
                typeof(ActorController).GetField("_currentBehaviour", Members).SetValue(_controller, _behaviour);
                Animation.PerformAction(Enemy.GetIdleAction());
                _controller.ResumeAuthoredPatrol();
                Player.Transform.Position = _originalPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, _originalPlayerLayer));
                _camera.transform.position = _cameraPosition;
                _camera.transform.rotation = _cameraRotation;
            }
        }
    }
}

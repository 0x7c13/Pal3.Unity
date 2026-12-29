// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects.Common;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ExcludedFootprintDoesNotRaiseActorOrStealOrdinaryPlatformCarry()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            int layerIndex = movement.GetCurrentLayerIndex();
            var layer = map.GetLayer(layerIndex);
            Vector3 original = player.Transform.Position;
            Vector3 start = default;
            float nearest = float.MaxValue;
            // Boot's authored actor point can be over non-walkable NAV. This
            // collision fixture needs a real floor with room for the carry.
            for (int y = 2; y < layer.Height - 2; y++)
                for (int x = 2; x < layer.Width - 2; x++)
                {
                    bool clear = true;
                    for (int dy = -2; dy <= 2 && clear; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (!map.TryGetTile(new Vector2Int(x + dx, y + dy), layerIndex, out var candidate) || !candidate.IsWalkable())
                            {
                                clear = false;
                                break;
                            }
                    if (!clear)
                        continue;
                    Vector3 position = map.GetWorldPosition(new Vector2Int(x, y), layerIndex);
                    float distance = (position - original).sqrMagnitude;
                    if (distance < nearest)
                    {
                        nearest = distance;
                        start = position;
                    }
                }
            Assert.That(nearest, Is.LessThan(float.MaxValue), "Use a real clear NAV patch for collision recovery.");
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            start = player.Transform.Position;
            Assert.That(map.TryGetTile(start, layerIndex, out var startingTile) && startingTile.IsWalkable(), Is.True);
            var root = Get<SceneManager>().GetSceneRootGameEntity();
            var plain = GameEntityFactory.Create("OrdinaryMovingPlatform", root, worldPositionStays: false);
            plain.Transform.Position = start + Vector3.up;
            var ordinary = plain.AddComponent<StandingPlatformController>();
            ordinary.Init(new Bounds(new Vector3(0, -1, 0), new Vector3(6, 2, 6)), movement.GetCurrentLayerIndex());
            var excluded = GameEntityFactory.Create("ExcludedFootprintBroadPhase", root, worldPositionStays: false);
            excluded.Transform.Position = plain.Transform.Position + Vector3.up * 0.5f;
            var exclusion = excluded.AddComponent<StandingPlatformController>();
            exclusion.StandablePositionPredicate = _ => false;
            Engine.Core.Abstraction.IGameEntity blocker = null;
            var exceptions = new List<string>();
            void Record(string message, string stack, LogType type)
            {
                if (type == LogType.Exception)
                    exceptions.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Record;
            try
            {
                // Enter the ordinary platform first. Its null predicate must
                // retain the existing height correction and moving carry.
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(player.Transform.Position.y, Is.EqualTo(ordinary.GetPlatformHeight()).Within(0.03f));
                Vector3 onOrdinary = player.Transform.Position;
                // Add the later broad-phase trigger, so choosing the latest
                // platform without footprint filtering would steal the carry.
                exclusion.Init(new Bounds(new Vector3(0, -1, 0), new Vector3(6, 2, 6)), movement.GetCurrentLayerIndex());
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(player.Transform.Position.y, Is.EqualTo(onOrdinary.y).Within(0.03f));
                var active = ((IEnumerable)Field(movement, "_activeStandingPlatforms")).Cast<object>();
                Assert.That(active.Any(info => ReferenceEquals(Field(info, "Platform"), exclusion)), Is.True);
                plain.Transform.Position += Vector3.right;
                yield return null;
                Assert.That(player.Transform.Position.x, Is.EqualTo(onOrdinary.x + 1f).Within(0.03f));
                Assert.That(player.Transform.Position.y, Is.EqualTo(onOrdinary.y).Within(0.03f));
                plain.Destroy();
                yield return null;
                Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
                // With only the excluded broad-phase left, a real blocking
                // collision must restore ordinary NAV height instead of
                // treating the actor as still supported by a platform.
                Assert.That(scene.GetTilemap().TryGetTile(player.Transform.Position, movement.GetCurrentLayerIndex(), out var tile), Is.True);
                float navY = tile.GameBoxYPosition.ToUnityYPosition();
                blocker = GameEntityFactory.Create("PlatformExitCollision", root, worldPositionStays: false);
                blocker.Transform.Position = new Vector3(player.Transform.Position.x + 0.4f, navY, player.Transform.Position.z);
                var collision = blocker.AddComponent<BoxCollider>();
                collision.center = Vector3.up;
                collision.size = new Vector3(1, 4, 1);
                Physics.SyncTransforms();
                for (int step = 0; step < 3; step++)
                {
                    yield return new WaitForFixedUpdate();
                    yield return null;
                }
                Assert.That(map.TryGetTile(player.Transform.Position, layerIndex, out var recoveredTile) && recoveredTile.IsWalkable(), Is.True);
                Assert.That(player.Transform.Position.y, Is.EqualTo(recoveredTile.GameBoxYPosition.ToUnityYPosition()).Within(0.04f),
                    "Excluded platform broad-phase must not suppress collision NAV-height recovery.");
                excluded.Destroy();
                blocker.Destroy();
                yield return null;
                yield return new WaitForFixedUpdate();
                Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
                Assert.That(exceptions, Is.Empty);
            }
            finally
            {
                Application.logMessageReceived -= Record;
                if (!plain.IsNullOrDisposed())
                    plain.Destroy();
                if (!excluded.IsNullOrDisposed())
                    excluded.Destroy();
                if (!blocker.IsNullOrDisposed())
                    blocker.Destroy();
            }
        }
    }
}

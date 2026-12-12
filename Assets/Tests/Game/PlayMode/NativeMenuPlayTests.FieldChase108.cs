// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------
#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using Actor;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Data;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BishanIdleMonsterUsesTheOriginalPursuitStartSpeed()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m01", "1");
            var gameplay = Get<PlayerGamePlayManager>();
            GameActor enemy = scene.GetAllActors()[11];
            var entity = scene.GetActorGameEntity(enemy.Id);
            var movement = entity.GetComponent<ActorMovementController>();
            var player = scene.GetActorGameEntity(0);
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            const float chaseCap = 210f;
            Assert.That(enemy.Info.InitBehaviour, Is.EqualTo(ActorBehaviourType.None));
            Assert.That(enemy.Info.MonsterIds[0], Is.EqualTo(7301));
            var type = Get<GameResourceProvider>().GetCombatActorInfos()[7301];
            Assert.That(type.MoveSpeedLevel, Is.Zero);
            Assert.That(type.ChaseSpeedLevel, Is.EqualTo(1));
            Assert.That(enemy.IsActive, Is.True);

            var directRoute = typeof(PlayerGamePlayManager).GetMethod("HasDirectMonsterRoute",
                BindingFlags.NonPublic | BindingFlags.Static);
            Vector3 home = entity.Transform.Position;
            Vector2Int start = map.GetTilePosition(home, layer);
            Vector3 target = Vector3.zero;
            float longest = 0f;
            for (int z = -24; z <= 24; z++)
            {
                for (int x = -24; x <= 24; x++)
                {
                    Vector2Int end = start + new Vector2Int(x, z);
                    if (!map.TryGetTile(end, layer, out var tile) || !tile.IsWalkable())
                        continue;

                    Vector3 candidate = map.GetWorldPosition(end, layer);
                    float distance = Vector2.Distance(new Vector2(home.x, home.z), new Vector2(candidate.x, candidate.z));
                    if (distance <= longest || distance < 4.9f || distance > 5.96f ||
                        Mathf.Abs(candidate.y - home.y) > 0.2f ||
                        !(bool)directRoute.Invoke(null, new object[] { map, layer, home, candidate }))
                        continue;

                    target = candidate;
                    longest = distance;
                }
            }
            Assert.That(longest, Is.AtLeast(4.9f), "The real spawn needs a clear pursuit corridor.");

            Camera camera = Camera.main;
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            System.Action restoreCamera = cameraManager.BeginManualView(55f);
            Vector3 oldPlayer = player.Transform.Position;
            Vector3 oldForward = entity.Transform.Forward;
            var activeOthers = scene.GetAllActors().Values
                .Where(actor => actor.IsActive && actor.Id != enemy.Id && actor.Info.Type == ActorType.CombatNpc)
                .ToList();
            try
            {
                foreach (var actor in activeOthers)
                    actor.IsActive = false;
                Vector3 direction = target - home;
                direction.y = 0f;
                Vector3 center = (home + target) * 0.5f;
                player.Transform.Position = target;
                // A 250 ms frame exercises the native 18-unit step cap as the monster accelerates.
                foreach (int rate in new[] { 4, 30, 60 })
                {
                    Call(gameplay, "ResetFieldItemPresentation");
                    entity.Transform.Position = home;
                    entity.Transform.Forward = direction.normalized;
                    Vector3 cameraPosition = center + Vector3.Cross(Vector3.up, direction.normalized) * 6f + Vector3.up * 8f;
                    Vector3 focus = center + Vector3.up;
                    cameraManager.SetManualView(cameraPosition, Quaternion.LookRotation(focus - cameraPosition), 55f);
                    camera.ResetWorldToCameraMatrix();
                    float speed = 0f;
                    float nativeDistance = 0f;
                    int steps = rate * 3 / 4;
                    for (int frame = 0; frame < steps; frame++)
                    {
                        Call(gameplay, "UpdateFieldMonsters", 1f / rate);
                        if (frame == 0)
                        {
                            Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(enemy.Id), Is.True,
                                "Expected the real scene actor to acquire the nearby player.");
                            Assert.That(entity.Transform.Position, Is.EqualTo(home),
                                "Native steering starts advancing on the tick after acquisition.");
                        }
                        if (frame > 0)
                            speed += Mathf.Min(chaseCap - speed, 800f) / rate;
                        nativeDistance += Mathf.Min(speed / rate, 18f);
                    }
                    float distance = Vector2.Distance(new Vector2(home.x, home.z),
                        new Vector2(entity.Transform.Position.x, entity.Transform.Position.z));
                    Assert.That(distance, Is.EqualTo(nativeDistance.ToUnityDistance()).Within(0.05f), $"{rate} Hz");
                }
            }
            finally
            {
                Call(gameplay, "ResetFieldItemPresentation");
                entity.Transform.Position = home;
                entity.Transform.Forward = oldForward;
                player.Transform.Position = oldPlayer;
                foreach (var actor in activeOthers)
                    actor.IsActive = true;
                restoreCamera();
            }
        }
    }
}
#endif

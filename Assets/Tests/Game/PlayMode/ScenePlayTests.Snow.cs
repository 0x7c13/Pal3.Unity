// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using NUnit.Framework;
    using Scene.Details;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [TestCase("201", 1.9f, 7.9f, 0f)]
#if PAL3
        [TestCase("219", .035f, 7.995f, 64f)]
#elif PAL3A
        [TestCase("212", .035f, 7.995f, 110f)]
#endif
        public void SnowWalkKeepsBothNpcPrintsAtTheEdgeOfTheTrackingRadius(string model, float movement, float distance, float yaw)
        {
#if PAL3
            var map = SnowCatalog.Maps["q15/q15"];
            var start = new Vector3(70, 0, -102);
#elif PAL3A
            var map = SnowCatalog.Maps["q02/qs"];
            var start = new Vector3(-45, 0, -54);
#endif
            var root = new GameObject("Snow window test");
            var layer = root.AddComponent<SceneDetailLayer>();
            float age = Shader.GetGlobalFloat("_Pal3TrackAge");
            try
            {
                var tracks = new SnowTracks(layer, map, SnowCatalog.Read(map.File, map.Width * map.Height * 2));
                var clip = SnowCatalog.Contacts[model]["z3"];
                tracks.Stamp(start + clip.Left.Sole, Quaternion.identity, Vector3.one, clip.Left, -1, true);
                tracks.Refresh();

                // Even an outward step at the tracking radius must fit both soles.
                var npc = start + Vector3.right * (movement + distance);
                var facing = Quaternion.Euler(0, yaw, 0);
                tracks.Stamp(npc + facing * clip.Left.Sole, facing, Vector3.one, clip.Left, -1, false);
                tracks.Stamp(npc + facing * clip.Right.Sole, facing, Vector3.one, clip.Right, 1, false);
                tracks.Refresh();
                Assert.That(Field(tracks, "_count"), Is.EqualTo(3));
                var prints = (SnowTracks.Footprint[])Field(tracks, "_prints");
                Assert.That(Field(tracks, "_written"), Is.EqualTo(prints.Take(3).Sum(print => print.Count)));
            }
            finally
            {
                Shader.SetGlobalFloat("_Pal3TrackAge", age);
                UnityEngine.Object.Destroy(root);
            }
        }

        [Test]
        public void SnowWalkTurningBackCannotRestoreAnEvictedPrint()
        {
            var root = new GameObject("Snow trail");
            float age = Shader.GetGlobalFloat("_Pal3TrackAge");
            try
            {
                var map = new SnowSurface { Width = 40, Height = 1 };
                var snow = Enumerable.Range(0, map.Width).SelectMany(_ => new byte[] { 255, 40 }).ToArray();
                var tracks = new SnowTracks(root.AddComponent<SceneDetailLayer>(), map, snow);
                var contact = SnowCatalog.Contacts["201"]["z3"].Left;
                void Step(float distance)
                {
                    tracks.Stamp(new Vector3(-distance, 0, 0), Quaternion.identity, Vector3.one, contact, -1, true);
                    tracks.Refresh();
                }

                Step(0);
                Step(12);
                Step(8);
                var prints = (SnowTracks.Footprint[])Field(tracks, "_prints");
                Assert.That((int)Field(tracks, "_written"), Is.EqualTo(prints.Take(3).Sum(print => print.Count)));

                Step(20);
                Step(6);
                Assert.That((int)Field(tracks, "_count"), Is.EqualTo(4));
                Assert.That(prints.Take(4).Select(print => print.Position.x), Is.EqualTo(new[] { -12f, -8f, -20f, -6f }));
            }
            finally
            {
                Shader.SetGlobalFloat("_Pal3TrackAge", age);
                UnityEngine.Object.Destroy(root);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SnowWalkSurvivesPackFailureDuringSettingsChange()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            bool priorSnow = settings.ToonSnow;
            bool priorPacks = settings.ToonSceneDetails;
            bool priorRendering = settings.ToonRendering;
            try
            {
                settings.ToonRendering = settings.ToonSnow = true;
                settings.ToonSceneDetails = false;
#if PAL3
                var scene = SceneStorageLoad("q15", "q15");
#elif PAL3A
                var scene = SceneStorageLoad("q02", "qs");
#endif
                var tracks = scene.DetailLayer.Snow;
                Assert.That(tracks, Is.Not.Null);
                var rules = ScenePackStore.Current.Active().SelectMany(pack => pack.Rules.entries)
                    .Select(rule => (Rule: rule, Original: rule.accepts)).ToArray();
                Assert.That(rules, Is.Not.Empty);
                try
                {
                    foreach (var item in rules)
                    {
                        item.Rule.accepts = _ => throw new System.IO.InvalidDataException("invalid test rule");
                    }
                    LogAssert.Expect(LogType.Warning, "场景增强包加载失败 invalid test rule");
                    settings.ToonSceneDetails = true;
                    Assert.That(scene.DetailLayer.Snow, Is.SameAs(tracks));
                    Assert.That(scene.DetailLayer.isActiveAndEnabled, Is.True);
                    LogAssert.Expect(LogType.Warning, "场景增强包加载失败 invalid test rule");
                    settings.ToonSnow = false;
                    Assert.That(scene.DetailLayer, Is.Null);
                }
                finally
                {
                    foreach (var item in rules)
                    {
                        item.Rule.accepts = item.Original;
                    }
                }

                settings.ToonSnow = true;
                Assert.That(scene.DetailLayer.Snow, Is.Not.Null);
                Assert.That((List<string>)Field(scene, "_appliedRevisions"), Is.Not.Empty);
            }
            finally
            {
                settings.ToonSnow = priorSnow;
                settings.ToonSceneDetails = priorPacks;
                settings.ToonRendering = priorRendering;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SnowWalkLeavesTemporaryPrintsAndToggleResetsHistory()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            bool priorSnow = settings.ToonSnow;
            bool priorPacks = settings.ToonSceneDetails;
            bool priorRendering = settings.ToonRendering;
            try
            {
                settings.ToonRendering = settings.ToonSnow = true;
                settings.ToonSceneDetails = false;
                Assert.IsFalse(ScenePackStore.Current.Installed().Any(row => row.Target.Id == "base-snow"));
#if PAL3
                var scene = SceneStorageLoad("q15", "q15");
                var from = new Vector2Int(87, 269);
                var to = new Vector2Int(87, 280);
#elif PAL3A
                var scene = SceneStorageLoad("q02", "qs");
                var from = new Vector2Int(77, 155);
                var to = new Vector2Int(88, 155);
#endif
                Get<GameStateManager>().TryGoToState(GameState.Debug);
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, from.x, from.y));
                yield return null;
                var tracks = scene.DetailLayer.Snow;
                Assert.NotNull(tracks);
                var surfaces = (List<Material>)Field(tracks, "_materials");
                Assert.That(surfaces, Is.Not.Empty);
                Assert.That(surfaces.All(surface => surface.IsKeywordEnabled("PAL3_SNOW") &&
                    surface.GetTexture("_SnowField") != null && surface.GetTexture("_SnowTracks") != null), Is.True);
                var actor = scene.GetActorGameEntity(0);
                var movement = actor.GetComponent<ActorMovementController>();
                var goal = scene.GetTilemap().GetWorldPosition(to, 0);
                for (int i = 0; i < 5; i++)
                {
                    yield return null;
                }
#if PAL3
                var slope = new Vector2Int(268, 41);
#elif PAL3A
                var slope = new Vector2Int(84, 207);
#endif
                var map = scene.GetTilemap();
                var upper = map.GetWorldPosition(slope + Vector2Int.up, 0);
                var sole = map.GetWorldPosition(slope, 0) + Vector3.forward * .56f;
                Assert.That(movement.TryProjectFoot(ref sole), Is.True);
                Assert.That(sole.y, Is.EqualTo(upper.y).Within(.001f));
                sole.y += 10;
                Assert.That(movement.TryProjectFoot(ref sole), Is.False);

                // Both leaders have a running contact at tick zero.
                var action = actor.GetComponent<ActorActionController>();
                action.PerformAction(ActorActionType.Stand);
                tracks.Advance(scene, 0, .016f);
                var origin = actor.Transform.Position;
                actor.Transform.Position = origin + (goal - origin).normalized * .1f;
                action.PerformAction(ActorActionType.Run);
                tracks.Advance(scene, 0, .016f);
                Assert.That((int)Field(tracks, "_count"), Is.EqualTo(1));
                action.PerformAction(ActorActionType.Stand);
                // Moving away and back without landing must not hide and redraw the trail.
                float initialUpload = (float)Field(tracks, "_uploaded");
                var initialWindow = (Vector4)Field(tracks, "_window");
                Assert.That(initialWindow.w, Is.Positive);
                actor.Transform.Position = origin + Vector3.right * 20;
                tracks.Advance(scene, 0, .1f);
                Assert.That(Field(tracks, "_window"), Is.EqualTo(initialWindow));
                Assert.That((float)Field(tracks, "_uploaded"), Is.EqualTo(initialUpload));
                actor.Transform.Position = origin;
                tracks.Advance(scene, 0, .1f);
                Assert.That(Field(tracks, "_window"), Is.EqualTo(initialWindow));
                scene.SuspendDetails(true);
                scene.SuspendDetails(false);
                Assert.That((int)Field(tracks, "_count"), Is.EqualTo(1));
                scene.ShowDetails(false);
                scene.ShowDetails(true);
                Assert.That((int)Field(tracks, "_count"), Is.Zero);

                float start = Time.time;
                while (Time.time - start < 1.2f)
                {
                    movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 5 * Time.deltaTime, Mathf.PI);
                    action.PerformAction(ActorActionType.Walk);
                    yield return null;
                }
                Assert.That((int)Field(tracks, "_count"), Is.GreaterThan(1));
                int walked = (int)Field(tracks, "_count");
                var texture = (Texture2D)Field(tracks, "_texture");
                var pixels = texture.GetRawTextureData<uint>();
                int covered = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i] != 0)
                    {
                        covered++;
                    }
                }
                Assert.That(covered, Is.InRange(walked, walked * 256));
                goal = scene.GetTilemap().GetWorldPosition(from, 0);
                start = Time.time;
                while (Time.time - start < .62f)
                {
                    movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Run, 10 * Time.deltaTime, Mathf.PI);
                    action.PerformAction(ActorActionType.Run);
                    yield return null;
                }
                Assert.That((int)Field(tracks, "_count"), Is.GreaterThan(walked));
                action.PerformAction(ActorActionType.Stand);
                float uploaded = (float)Field(tracks, "_uploaded");
                tracks.Advance(scene, 0, 6.2f);
                Assert.That((int)Field(tracks, "_count"), Is.Positive);
                Assert.That((float)Field(tracks, "_uploaded"), Is.EqualTo(uploaded));
                Assert.That(Shader.GetGlobalFloat("_Pal3TrackAge"), Is.GreaterThanOrEqualTo(6.2f / 9f - .001f));
                tracks.Advance(scene, 0, 3f);
                Assert.That((int)Field(tracks, "_count"), Is.Zero);
                settings.ToonSnow = false;
                Assert.IsNull(scene.DetailLayer);
                settings.ToonSceneDetails = true;
                Assert.IsNull(scene.DetailLayer?.Snow);
                settings.ToonSnow = true;
                Assert.That(scene.DetailLayer.Snow, Is.Not.SameAs(tracks));
                Assert.That((int)Field(scene.DetailLayer.Snow, "_count"), Is.Zero);
                settings.ToonSceneDetails = false;
                Assert.IsNotNull(scene.DetailLayer.Snow);
                Assert.That(scene.DetailLayer.isActiveAndEnabled, Is.True);
            }
            finally
            {
                settings.ToonSnow = priorSnow;
                settings.ToonSceneDetails = priorPacks;
                settings.ToonRendering = priorRendering;
            }
        }
    }
}
#endif

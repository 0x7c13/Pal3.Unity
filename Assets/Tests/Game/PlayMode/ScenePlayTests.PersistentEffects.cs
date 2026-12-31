// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Data;
    using Effect;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WaterMagicLeavesEmittedParticlesBehindWhenThePlayerMoves()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(Get<GamePlay.PlayerActorManager>().GetPlayerActorId());
            Vector3 start = player.Transform.Position;
            scene.SetWaterMagicActive(true);
            try
            {
                var water = (Effect.Runtime.ParticleNode)Field(scene, "_waterMagic");
                var root = (GameObject)Field(water, "Root");
                var system = root.GetComponentInChildren<ParticleSystem>();
                Assert.That(system.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
                var particles = new ParticleSystem.Particle[system.main.maxParticles];
                water.Step(.1f, .1f);
                water.Render(Camera.main);
                int count = system.GetParticles(particles);
                Assert.That(count, Is.Positive);
                Vector3 first = particles[0].position;
                root.transform.position += Vector3.right * 12f;
                water.Step(.2f, .1f);
                water.Render(Camera.main);
                int moved = system.GetParticles(particles);
                Assert.That(moved, Is.GreaterThan(count));
                Assert.That(particles[0].position.x, Is.EqualTo(first.x).Within(.01f));
                Assert.That(particles[0].position.y - first.y, Is.InRange(0f, .01f));
                Assert.That(particles[count].position.x, Is.EqualTo(root.transform.position.x).Within(2.5f));
                for (int i = 1; i <= 500; i++)
                    water.Step(.2f + i * .02f, .02f);
                Assert.That(water.QuadCount, Is.Positive);

                player.Transform.Position = start - Vector3.right * 12f;
                yield return null;
                yield return null;
                Assert.That(root.transform.position.x, Is.EqualTo(start.x - 12f).Within(.01f));
                Assert.That(root.transform.position.y, Is.EqualTo(player.Transform.Position.y + 2f).Within(.01f));
            }
            finally
            {
                scene.SetWaterMagicActive(false);
                player.Transform.Position = start;
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PoisonAuraFollowsNangongWhenHeCollapsesInChangjisRoom()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q02", "qn07");
            Get<State.GameStateManager>().TryGoToState(State.GameState.Debug);
            var player = scene.GetActorGameEntity(0);
            var action = player.GetComponent<Actor.Controllers.VertexAnimationActorActionController>();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 11, 13));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 2));
            Pal3.Instance.Execute(new NanGongHuangEnableTransformEffectCommand());
            try
            {
                var aura = (GameObject)Field(Field(Get<EffectManager>(), "_transformAura"), "Root");
                yield return null;
                Vector3 standing = aura.transform.position;
                action.PerformAction("z13", overwrite: true);
                yield return null;
                yield return null;
                var head = action.SampledModel.GetTagPosition("tag_headpos");
                Assert.That(head.HasValue, Is.True);
                Assert.That(Vector3.Distance(aura.transform.position, action.transform.TransformPoint(head.Value)), Is.LessThan(.01f));
                Assert.That(aura.transform.position.y, Is.LessThan(standing.y - 1f));
                action.PerformAction("c01", overwrite: true);
                yield return null;
                yield return null;
                Assert.That(Vector3.Distance(aura.transform.position, standing), Is.LessThan(.01f));
            }
            finally
            {
                Pal3.Instance.Execute(new NanGongHuangDisableTransformEffectCommand());
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PersistentParticleResourcesSurviveDeferredSceneCacheTrim()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var scenes = Get<SceneManager>();
            Pal3.Instance.Execute(new EffectShowWaterMagicCommand(0));
#if PAL3A
            Pal3.Instance.Execute(new NanGongHuangDisableTransformEffectCommand());
#endif
            yield return null;
            try
            {
                // Scene leaving schedules this trim, then scene entry creates
                // persistent effects in the same frame, before the trim runs.
                resources.Effects.ClearPlayedEffects();
                var roots = new List<GameObject>();
#if PAL3
                Pal3.Instance.Execute(new EffectShowWaterMagicCommand(1));
                object water = Field(scenes.GetCurrentScene(), "_waterMagic");
                Assert.That(water, Is.Not.Null, "PAL3's shipped water particle must be created.");
                roots.Add((GameObject)Field(water, "Root"));
#elif PAL3A
                Pal3.Instance.Execute(new NanGongHuangEnableTransformEffectCommand());
                object aura = Field(Get<EffectManager>(), "_transformAura");
                Assert.That(aura, Is.Not.Null, "PAL3A's shipped transformation particle must be created.");
                roots.Add((GameObject)Field(aura, "Root"));
#endif
                var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
                var materials = renderers.SelectMany(renderer => renderer.sharedMaterials).Where(material => material != null).Distinct().ToArray();
                var textures = materials.SelectMany(material => material.GetTexturePropertyNameIDs().Select(material.GetTexture))
                    .Where(texture => texture != null).Distinct().ToArray();
                Assert.That(materials, Is.Not.Empty);
                Assert.That(textures, Is.Not.Empty);
                yield return null;
                yield return null;
                Assert.That(roots.All(root => root != null), Is.True);
                Assert.That(materials.All(material => material != null), Is.True, "The scene cache must retain materials used by persistent effect owners.");
                Assert.That(textures.All(texture => texture != null), Is.True, "Persistent effect textures remain live after the deferred trim.");
                foreach (Renderer renderer in renderers)
                    Assert.That(renderer.sharedMaterials.All(material => material != null), Is.True);
            }
            finally
            {
                Pal3.Instance.Execute(new EffectShowWaterMagicCommand(0));
#if PAL3A
                Pal3.Instance.Execute(new NanGongHuangDisableTransformEffectCommand());
#endif
            }
        }
    }
}

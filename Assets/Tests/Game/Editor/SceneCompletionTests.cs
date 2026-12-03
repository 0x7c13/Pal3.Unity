// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Cpk;
    using Core.DataReader.Data;
    using Core.DataReader.Gdb;
    using Core.DataReader.Pol;
    using Core.FileSystem;
    using Effect.Runtime;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;

    public sealed class SceneCompletionTests
    {
#if PAL3
        [TestCase(1, 9)]
        [TestCase(10, 24)]
        [TestCase(100, 74)]
        public void WishPoolUsesNativeStrictProbabilityThreshold(int donation, int rewards)
        {
            Assert.That(Enumerable.Range(0, 100).Count(roll => CraftingManager.WishPoolAward(donation, roll) != 0), Is.EqualTo(rewards));
        }

        [Test]
        public void WishPoolRejectsUnfundedDonationAndResumesAtItsPermanentReward()
        {
            var state = new SpecialGameplayState { WishPoolMoney = 4999 };
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6101] = new() });
            inventory.RestoreInventory(99, new());
            Assert.That(CraftingManager.TryDonateWishPool(state, inventory, 100, 99, out _), Is.False);
            Assert.That(state.WishPoolMoney, Is.EqualTo(4999));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(99));
            inventory.RestoreInventory(100, new());
            Assert.That(CraftingManager.TryDonateWishPool(state, inventory, 100, 99, out int award), Is.True);
            Assert.That(award, Is.Zero, "The threshold donation selects a permanent attribute instead of a random item.");
            Assert.That(state.WishPoolMoney, Is.EqualTo(5099));
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
            state = Newtonsoft.Json.JsonConvert.DeserializeObject<SpecialGameplayState>(Newtonsoft.Json.JsonConvert.SerializeObject(state));
            Assert.That(state.IsValid(), Is.True);
            Assert.That(state.WishPoolMoney, Is.EqualTo(5099));
            Assert.That(CraftingManager.TryDonateWishPool(state, inventory, 1, 99, out _), Is.False);
        }

        [Test]
        public void WishPoolAwardAndMoneyAreSettledAtomically()
        {
            var state = new SpecialGameplayState();
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6101] = new() });
            inventory.RestoreInventory(100, new()
            {
                [6101] = int.MaxValue
            });
            Assert.That(CraftingManager.TryDonateWishPool(state, inventory, 100, 99, out _), Is.False);
            Assert.That(state.WishPoolMoney, Is.Zero);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(100));
            inventory.RestoreInventory(100, new());
            Assert.That(CraftingManager.TryDonateWishPool(state, inventory, 100, 99, out int item), Is.True);
            Assert.That(item, Is.EqualTo(6101));
            Assert.That(inventory.GetQuantity(6101), Is.EqualTo(1));
            Assert.That(inventory.GetTotalMoney(), Is.Zero);
        }

        [TestCase(100, 100, 5, 95)]
        [TestCase(60, 101, 10, 49)]
        [TestCase(2, 100, 15, 1)]
        public void TrapDamageUsesMaximumHealthAndDoesNotKill(int current, int maximum, int percent, int expected) =>
            Assert.That(SceneDamageTrapController.RemainingHp(current, maximum, percent), Is.EqualTo(expected));

        [Test]
        public void MiddleCarrierNodeChoosesDirectionFromTheBoardingSide()
        {
            var points = new[] { Vector3.left, Vector3.zero, Vector3.right };
            Assert.That(MovableCarrierObject.CarrierDirection(points, 1, Vector3.right), Is.EqualTo(1));
            Assert.That(MovableCarrierObject.CarrierDirection(points, 1, Vector3.left), Is.EqualTo(-1));
            Assert.That(MovableCarrierObject.CarrierDirection(points, 0, Vector3.left), Is.EqualTo(1));
            Assert.That(MovableCarrierObject.CarrierDirection(points, 2, Vector3.right), Is.EqualTo(-1));
        }

        [TestCase(0, -.01f)]
        [TestCase(1, -.32f)]
        [Category("LocalGameData")]
        public void SceneParticlesUseEngineVelocityScalingAndAuthoredAlphaBlend(int space, float expectedX)
        {
            using var resources = OpenResources("PAL3");
            const string file = @"effect\gbParticle\poisonfog.par";
            var data = resources.Particle(file);
            data.Space = space;
            foreach (var emitter in data.Emitters)
            {
                emitter.Shape = 0;
                emitter.Position = emitter.Scope = emitter.BoxMin = emitter.BoxMax = default;
                emitter.CycleMin = 10;
                emitter.CycleMax = 0;
                emitter.SpeedMultiplier = 20;
                emitter.Direction.OverrideEvaluation = (_, channel) => channel == 0 ? 1 : 0;
                emitter.RandomVelocity.OverrideEvaluation = (_, _) => 10;
                emitter.Emission.OverrideEvaluation = (_, _) => 100;
                emitter.Life.OverrideEvaluation = (_, _) => 10;
            }
            foreach (var particle in data.Particles)
            {
                particle.Gravity = particle.Resistance = 0;
                particle.BlendMode = 1;
            }
            var root = new GameObject("Scene particle scaling");
            ParticleNode node = null;
            try
            {
                node = new ParticleNode(root, new EffectDefinition { ParticleFileName = file, InitSize = 32, InitColor = uint.MaxValue },
                    Array.Empty<EffectTask>(), Vector3.zero, 0, resources, 1, null, true, true);
                node.Step(.02f, .02f);
                Assert.That(node.QuadCount, Is.EqualTo(data.Controllers.Length * 2), "Scene emitters ignore the combat emission multiplier.");
                node.Render(null);
                ParticleSystem system = root.GetComponentInChildren<ParticleSystem>();
                var particles = new ParticleSystem.Particle[16];
                Assert.That(system.GetParticles(particles), Is.Positive);
                Assert.That(particles[0].position.x, Is.EqualTo(expectedX).Within(.00001f));
                Material material = system.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                Assert.That(material.GetInt("_SrcBlend"), Is.EqualTo((int)UnityEngine.Rendering.BlendMode.SrcAlpha));
                Assert.That(material.GetInt("_DstBlend"), Is.EqualTo((int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            }
            finally
            {
                node?.Dispose();
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test, Category("LocalGameData")]
        public void SceneParticlesKeepEmittingAcrossNativeCycleBoundaries()
        {
            using var resources = OpenResources("PAL3");
            const string file = @"effect\gbParticle\poisonfog.par";
            var data = resources.Particle(file);
            foreach (var emitter in data.Emitters)
            {
                emitter.CycleMin = 1;
                emitter.CycleMax = 0;
                emitter.Loop = true;
                emitter.Emission.OverrideEvaluation = (phase, _) => phase is >= 0 and <= 1 ? 100 : 0;
                emitter.Life.OverrideEvaluation = (_, _) => .1f;
            }
            var root = new GameObject("Scene particle emitter boundary");
            ParticleNode node = null;
            try
            {
                node = new ParticleNode(root, new EffectDefinition { ParticleFileName = file, InitSize = 32, InitColor = uint.MaxValue },
                    Array.Empty<EffectTask>(), Vector3.zero, 0, resources, 1, null, true, true);
                for (int i = 0; i < 90; i++)
                    node.Step((i + 1) * .02f, .02f);
                Assert.That(node.QuadCount, Is.Positive, "Native gbPartParamControl clamps phases beyond the authored sample interval.");
            }
            finally
            {
                node?.Dispose();
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test, Category("LocalGameData")]
        public void OriginalPoisonFogEmitsAndFullyDrainsAfterClearing()
        {
            using var resources = OpenResources("PAL3");
            var root = new GameObject("Poison fog regression");
            ParticleNode node = null;
            try
            {
                node = new ParticleNode(root, new EffectDefinition
                {
                    ParticleFileName = @"effect\gbParticle\poisonfog.par",
                    InitSize = 32,
                    InitColor = uint.MaxValue
                }, Array.Empty<EffectTask>(), Vector3.zero, 0, resources, 1, null, true, true);
                for (int i = 0; i < 500; i++)
                    node.Step(i * .02f, .02f);
                Assert.That(node.QuadCount, Is.Positive);
                node.Render(null);
                node.StopEmission();
                for (int i = 0; i < 3000 && node.QuadCount > 0; i++)
                    node.Step(10f + i * .02f, .02f);
                Assert.That(node.QuadCount, Is.Zero);
            }
            finally
            {
                node?.Dispose();
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }
#endif

        [Test, Category("LocalGameData")]
        public void SavePointUsesInstalledOriginalTexturesAndStone()
        {
            using var resources = OpenResources(Constants.GameConstants.AppName);
            Assert.That(resources.Read<PolFile>(@"effect\stone.pol", new PolFileReader()), Is.Not.Null);
            Assert.That(resources.Material(@"effect\save.tga", true, false, 2).mainTexture, Is.Not.Null);
            Assert.That(resources.Material(@"effect\ray.tga", true, false, 2).mainTexture, Is.Not.Null);
        }

        private static EffectResources OpenResources(string variant)
        {
            string path = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + variant);
            if (!Directory.Exists(path))
                Assert.Ignore("Original local game data is required.");
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(path, crc, 936);
            fs.Mount("basedata/basedata.cpk", 936);
            return new EffectResources(fs);
        }
    }
}

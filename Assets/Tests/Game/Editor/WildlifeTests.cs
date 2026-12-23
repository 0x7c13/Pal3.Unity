// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.IO;
    using System.IO.Compression;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene.Details;

    public sealed class WildlifeTests
    {
        private static JArray Route(string species, float phase)
        {
            return new JArray(species, 20, phase, .6f, new JArray(0, 1, 0), new JArray(2, 1, 0),
                new JArray(2, 1, 2), new JArray(0, 1, 2));
        }

        [Test]
        public void InitialFlowerStayUsesOnlyTheRemainingPartOfTheLeg()
        {
            var visit = new FlowerVisit(new WildlifeRoute(Route("amber", .22f)));
            var random = new System.Random(42);
            Assert.AreEqual(1, visit.Flight(.88f, 0));
            visit.Advance(.59f, random);
            Assert.AreEqual(0, visit.Offset);
            visit.Advance(.02f, random);
            Assert.AreEqual(1, visit.Offset);
        }

        [Test]
        public void CompanionsKeepTheirOwnInitialPositionsAndLeaveTogether()
        {
            var visit = new FlowerVisit(new WildlifeRoute(Route("white", .22f)));
            visit.IncludeCompanion(new WildlifeRoute(Route("azure", .58f)));
            var random = new System.Random(3);
            Assert.AreEqual(1, visit.Flight(.88f, 0));
            Assert.AreEqual(.5f, visit.Flight(.32f, 1), .0001f);
            visit.Advance(3.39f, random);
            Assert.AreEqual(1, visit.Flight(.32f, 1));
            Assert.AreEqual(0, visit.Offset);
            visit.Advance(.02f, random);
            Assert.AreEqual(1, visit.Offset);
        }

        [Test]
        public void ShoalTravelIsIndependentOfFrameRateAcrossStops()
        {
            var reference = new FishPace();
            reference.Advance(90, new System.Random(7));
            var school = new FishPace();
            var random = new System.Random(7);
            int idle = 0;
            for (int i = 0; i < 2700; i++)
            {
                double previous = school.Travel;
                school.Advance(1f / 30, random);
                Assert.GreaterOrEqual(school.Travel, previous);
                if (school.Travel == previous)
                {
                    idle++;
                }
            }
            Assert.Greater(idle, 30);
            Assert.AreEqual(reference.Travel, school.Travel, .005f);
            Assert.AreEqual(reference.Drift, school.Drift, .005f);
        }

        [Test]
        public void ShortFlowerLegsNeverFlyBackwardsOrTurnBeforeLanding()
        {
            var route = Route("azure", 0);
            route[1] = 2;
            for (int i = 4; i < 16; i++)
            {
                route.Add(new JArray(i, 1, 0));
            }
            var visit = new FlowerVisit(new WildlifeRoute(route));
            var random = new System.Random(42);
            visit.Advance(.05f, random);
            Assert.AreEqual(0, visit.Turn);
            visit.Advance(.075f, random);
            float previous = 0;
            for (int i = 0; i < 100; i++)
            {
                float progress = visit.Flight(0, 1.57f);
                Assert.GreaterOrEqual(progress, previous);
                previous = progress;
                visit.Advance(.001f, random);
            }
            Assert.AreEqual(1, previous);
        }

        [Test]
        public void ButterflyPitchIsIndependentOfFlowerSpacing()
        {
            var data = Route("azure", .04f);
            var route = new WildlifeRoute(data);
            route.Pose(0, 0, new FlowerVisit(route), null, out _, out var heading, out _, out _, out _);
            Assert.Greater(heading.y, .01f);
            data[5] = new JArray(.5f, 1, 0);
            var shorter = new WildlifeRoute(data);
            shorter.Pose(0, 0, new FlowerVisit(shorter), null, out _, out var other, out _, out _, out _);
            Assert.AreEqual(heading.normalized.y, other.normalized.y, .0001f);
        }

        [Test]
        public void IndependentFlocksMayShareSpeciesAndPeriod()
        {
            var leader = new WildlifeRoute(Route("egret", 0));
            var companion = Route("egret", .4f);
            Assert.IsTrue(new WildlifeRoute(companion).Follows(leader));
            companion[6] = new JArray(70, 1, 2);
            Assert.IsFalse(new WildlifeRoute(companion).Follows(leader));
        }

        [Test]
        public void VerticalMotionDoesNotBankABirdOnAStraightCourse()
        {
            var data = new JArray("gull", 20, 0, .6f, new JArray(0, 3, 0), new JArray(0, 6, 3),
                new JArray(0, 5, 6), new JArray(0, 7, 9));
            var bird = new WildlifeRoute(data);
            for (int frame = 0; frame < 240; frame++)
            {
                double time = 5.5 + frame / 60.0;
                bird.Pose(time, 2, null, null, out var position, out _, out float bank, out _, out _);
                Assert.AreEqual(0, bank, .001f);
                Assert.AreEqual(bird.BirdPosition(time, 2), position);
            }
        }

        [Test]
        public void RippleStartsExactlyOnceAtALatePeriodBoundary()
        {
            const float phase = .22f;
            const double boundary = 50000 * 5.14 - phase * 11;
            double first = boundary - .003;
            double second = first + 1.0 / 60;
            Assert.IsTrue(Wildlife.RippleAge(first, second, phase, out float age));
            Assert.AreEqual(.01366667f, age, .00001f);
            Assert.IsFalse(Wildlife.RippleAge(second, second, phase, out _));
            Assert.IsFalse(Wildlife.RippleAge(second, second + 1.0 / 60, phase, out _));
        }

        [Test]
        public void LateLapsRetainSmallMovements()
        {
            var bird = new WildlifeRoute(Route("egret", .25f));
            const double time = 86400;
            var start = bird.BirdPosition(time, 0);
            var next = bird.BirdPosition(time + 1.0 / 240, 0);
            Assert.Greater(next.x, start.x);
            Assert.Greater(next.z, start.z);
            var fish = new FishPace { Travel = time };
            fish.Advance(.001f, new System.Random(9));
            Assert.AreEqual(time + .001, fish.Travel, .000002);
        }

        [Test]
        public void InvalidWaterLevelAndVerticalFlowerSeamAreRejected()
        {
            var fish = Route("koi", 0);
            fish[6] = new JArray(2, 3, 2);
            Assert.Throws<InvalidDataException>(() => new WildlifeRoute(fish));
            var butterfly = Route("amber", 0);
            butterfly[7] = new JArray(0, 3, 0);
            Assert.Throws<InvalidDataException>(() => new WildlifeRoute(butterfly));
        }

        [Test]
        public void EmbeddedWildlifeMatchesTheCurrentEdition()
        {
            const string Id = "base-wildlife";
            var bundle = ScenePackBundle.FromResources();
            var info = bundle.Inspect(Id);
            Assert.IsTrue(info.Supported);
            Assert.IsFalse(info.Universal);
            Assert.AreEqual("飞羽游鳞", info.Title);
            var bytes = bundle.ReadBytes(Id);
            bundle.Verify(Id, bytes);
            string path = Path.Combine(ScenePackEdition.Library, Id + ScenePackTarget.Suffix);
            Assert.AreEqual(ScenePack.Digest(File.ReadAllBytes(path)), bundle.Hash(Id));
        }

        [Test]
        public void EditionModelsValidateNormalsAndCompactVertices()
        {
            string path = Path.Combine("Mods", Constants.GameConstants.AppName, "base-wildlife.pal3pack");
            using var file = File.OpenRead(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            using var input = zip.GetEntry("Wildlife.bytes").Open();
            using var buffer = new MemoryStream();
            input.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var models = Wildlife.ReadModels(bytes);
            foreach (var model in models)
            {
                Assert.Greater(model.Vertices, 0);
            }
            var bird = models[(int)WildlifeSpecies.Egret];
            Assert.IsTrue(bird.Feathered);
            System.Array.Clear(bytes, bird.Offset + 10, 3);
            Assert.Throws<InvalidDataException>(() => Wildlife.ReadModels(bytes));
            var fish = models[(int)WildlifeSpecies.Barbel];
            Assert.IsTrue(fish.Compact);
            bytes = buffer.ToArray();
            bytes[fish.Offset + 1] = 127;
            Assert.Throws<InvalidDataException>(() => Wildlife.ReadModels(bytes));
        }

        [Test]
        public void WildlifeRuleRejectsMissingAndDamagedModelsOnLoad()
        {
            // Original VLF2 directory with twelve species, before the compact records.
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x32464C56);
            for (int k = 0; k < (int)WildlifeSpecies.White; k++)
            {
                writer.Write((ushort)3);
                writer.Write((ushort)3);
                bool bird = k is 0 or 5 or 6 or 7 or 8;
                for (int i = 0; i < 3; i++)
                {
                    writer.Write(new byte[bird ? 10 : 16]);
                    if (bird)
                    {
                        writer.Write(new byte[] { 0, 127, 0 });
                    }
                }
                writer.Write(new byte[] { 0, 0, 1, 0, 2, 0 });
            }
            byte[] bytes = stream.ToArray();
            var routes = new JObject { ["test"] = new JArray { Route("amber", 0) } };
            void Read() => new ScenePackRule().ReadWildlife(routes, (_, _) => bytes);
            Read();
            routes["test"] = new JArray { Route("white", 0) };
            Assert.Throws<InvalidDataException>(Read);
            routes["test"] = new JArray { Route("amber", 0) };
            bytes[bytes.Length - 2] = 3;
            Assert.Throws<InvalidDataException>(Read);
            bytes = stream.ToArray();
            System.Array.Resize(ref bytes, bytes.Length - 1);
            Assert.Throws<InvalidDataException>(Read);
        }
    }
}

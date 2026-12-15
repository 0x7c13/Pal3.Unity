// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using System.Text;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using NUnit.Framework;
    using State;

    public sealed class NativeEarthOrbTests
    {
        private static ScnSceneInfo Room(string city, string room) => new() { CityName = city, SceneName = room };

        [TestCase("m07", "2", "2")]
        [TestCase("M07", "3", "23")]
        [TestCase("M09", "1", "12")]
        [TestCase("M09", "2", "12")]
        [TestCase("M12", "2", "2")]
        [TestCase("m12", "3", "23")]
        [TestCase("M13", "5", "5")]
        [TestCase("M13", "6", "56")]
        [TestCase("M14", "1", "1")]
        [TestCase("M14", "2", "12")]
        [TestCase("M14", "3", "123")]
        [TestCase("M14", "4", "1234")]
        [TestCase("M14", "5", "")]
        [TestCase("M08", "1", "")]
        public void OnlyTheRoomsOnTheReturnRouteResetOnce(string city, string room, string expected)
        {
            var orb = new NativeEarthOrbState();
            orb.Schedule(Room(city, room));
            if (expected.Length == 0)
                Assert.That(orb.Capture(), Is.Null);
            foreach (char id in "123456")
            {
                var target = Room(city.ToLowerInvariant(), id.ToString());
                Assert.That(orb.Consume(target), Is.EqualTo(expected.Contains(id)), id.ToString());
                Assert.That(orb.Consume(target), Is.False);
            }
        }

        [TestCase(128)]
        [TestCase(142)]
        public void ConsumeUsesBothNamesEvenWithClearFlagAndPreservesAllOtherBytes(int length)
        {
            var raw = Enumerable.Range(1, length).Select(i => (byte)i).ToArray();
            int row = length - 58 - 7;
            Encoding.ASCII.GetBytes("m09\0" + "2\0\0").CopyTo(raw, row);
            var orb = new NativeEarthOrbState();
            orb.Restore(raw);
            Assert.That(orb.Consume(Room("m09", "1")), Is.False);
            Assert.That(orb.Consume(Room("M09", "2")), Is.True);
            Assert.That(raw[row], Is.EqualTo((byte)'m'));
            raw[row] = raw[row + 4] = (byte)'0';
            Assert.That(orb.Capture(), Is.EqualTo(raw));
            orb.Capture()[0] = 0;
            Assert.That(orb.Capture(), Is.EqualTo(raw));
        }

        [Test]
        public void NativeNamesAreComparedCaseInsensitivelyAcrossBothFields()
        {
            var raw = new byte[128];
            Encoding.ASCII.GetBytes("mAb\0C\0\u0001").CopyTo(raw, 0);
            var orb = new NativeEarthOrbState();
            orb.Restore(raw);
            Assert.That(orb.Consume(Room("MaB", "c")), Is.True);
        }

        [Test]
        public void ShortLayoutCanAccumulateAllRoutesWithoutOverwritingAnotherRoomOrTheTail()
        {
            var raw = new byte[128];
            Encoding.ASCII.GetBytes("M14\0" + "4\0\u0001").CopyTo(raw, 0);
            Array.Fill(raw, (byte)0xAF, 70, 58);
            var orb = new NativeEarthOrbState();
            orb.Restore(raw);
            orb.Schedule(Room("m07", "3"));
            Assert.That(orb.Capture().Length, Is.EqualTo(128));
            orb.Schedule(Room("m09", "2"));
            orb.Schedule(Room("m12", "3"));
            orb.Schedule(Room("m13", "6"));
            orb.Schedule(Room("m14", "4"));
            var result = orb.Capture();
            Assert.That(result.Length, Is.EqualTo(142));
            Assert.That(result[84..], Is.EqualTo(raw[70..]));
            var loaded = new NativeEarthOrbState();
            loaded.Restore(result);
            foreach (var (city, rooms) in new[] { ("M07", "23"), ("M09", "12"), ("M12", "23"), ("M13", "56"), ("M14", "1234") })
            {
                foreach (char room in rooms)
                    Assert.That(loaded.Consume(Room(city, room.ToString())), Is.True, city + room);
            }
        }

        [Test]
        public void EntryResetsOnlyCarrierPositionAndWallAnglesAndLeavesSubsequentMovementAlone()
        {
            using var states = new SceneStateManager();
            var scene = Room("m09", "1");
            var first = new GameBoxVector3(12, 4, 15);
            var carrier = new ScnObjectInfo
            {
                Id = 6,
                Type = SceneObjectType.MovableCarrier,
                Path = new ScnPath { NumberOfWaypoints = 1, GameBoxWaypoints = new[] { first } },
            };
            var wall = new ScnObjectInfo
            {
                Id = 37,
                Type = SceneObjectType.RotatingWall,
                GameBoxXRotation = 3,
                GameBoxYRotation = 42,
                GameBoxZRotation = 7,
            };
            var objects = new[] { carrier, wall };
            var saved = new SceneObjectStateOverride { InteractionCount = 3, GameBoxYRotation = -138, GameBoxPosition = first };
            var scripted = new SceneObjectStateOverride { NativeCarrierAtEnd = true, ScriptMoved = 1 };
            states.GetSceneObjectStateOverrides().Add(("m09", "1", 6), scripted);
            states.GetSceneObjectStateOverrides().Add(("m09", "1", 37), saved);
            states.EarthOrb.Schedule(scene);
            states.ApplyEarthOrbReset(scene, objects);
            Assert.That(scripted.GameBoxPosition, Is.EqualTo(first));
            Assert.That(scripted.NativeCarrierAtEnd, Is.Null);
            Assert.That(scripted.ScriptMoved, Is.EqualTo(1u));
            Assert.That(saved.GameBoxXRotation, Is.EqualTo(3));
            Assert.That(saved.GameBoxYRotation, Is.EqualTo(42));
            Assert.That(saved.GameBoxZRotation, Is.EqualTo(7));
            Assert.That(saved.InteractionCount, Is.EqualTo(3));
            Assert.That(saved.GameBoxPosition, Is.EqualTo(first));
            saved.GameBoxYRotation = 132;
            states.ApplyEarthOrbReset(scene, objects);
            Assert.That(saved.GameBoxYRotation, Is.EqualTo(132));
            states.Execute(new ResetGameStateCommand());
            Assert.That(states.EarthOrb.Capture(), Is.Null);
        }
    }
}
#endif

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using NUnit.Framework;
    using State;

    // Original-byte-derived controlled input, not an original-game execution
    // or a claim that a naturally played y01 archive creates a type22 wall.
    public sealed class NativeGhostArchiveCrossObjectTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void PlatformOnLoadMovesCarriedFixedInfoBeforeLaterArchiveRecordsMayReplaceIt(bool laterFixedRecord)
        {
            ScnObjectInfo platform = Info(141, 22);
            platform.RawParameters[0] = 100f;
            platform.Parameters[0] = 100;
            platform.RawParameters[2] = 140f;
            platform.Parameters[2] = 140;
            ScnObjectInfo fixedInfo = Info(140, 57);
            fixedInfo.GameBoxPosition.Y = 11.414194107055664f;
            var records = new List<NativeArchiveQueryRecord>
            {
                new() { Id = 141, Type = 22, Switch = 0, SubState = 2, ObjectInfo = platform },
            };
            if (laterFixedRecord)
            {
                ScnObjectInfo replacement = Info(140, 57);
                replacement.GameBoxPosition.Y = 55;
                records.Add(new NativeArchiveQueryRecord { Id = 140, Type = 57, Switch = 0, ObjectInfo = replacement });
            }
            var history = new NativeArchiveQuerySnapshot
            {
                MissingScenesKnownAbsent = true,
                Scenes = new List<NativeArchiveQueryScene> { new() { City = "y01", Room = "1", Records = records } },
            };
            var authored = new ScnFile(new ScnSceneInfo { CityName = "y01", SceneName = "1" },
                Array.Empty<ScnNpcInfo>(), new[] { fixedInfo, Info(141, 58) });
            Assert.That(history.IsValid(), Is.True);
            ScnObjectInfo retained = NativeGhostArchiveReplay.ReadRetainedObjects(authored, history).Single();
            Assert.That(retained.Id, Is.EqualTo(140));
            Assert.That(retained.GameBoxPosition.Y, Is.EqualTo(laterFixedRecord ? 55f : 100f),
                "A42F73A state2 -> MoveTouched42EC75 writes target Info.posY before retain; the later full fixed record then overwrites it.");
        }

        private static ScnObjectInfo Info(byte id, int type) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            InitActive = 1,
            Times = 255,
            Name = "jg11.pol",
            Parameters = new int[6],
            RawParameters = new float[6],
            Reserved = new uint[44],
            Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
            FailedMessage = "",
            DependentSceneName = "",
            SfxName = "",
        };
    }
}
#endif

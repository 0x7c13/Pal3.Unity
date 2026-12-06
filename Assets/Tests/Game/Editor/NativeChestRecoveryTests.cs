// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;

    public sealed class NativeChestRecoveryTests
    {
        [Test]
        public void Type26RestoreFromOpeningSubState4CompletesToSubState1WithoutMutatingRawBytes()
        {
            ScnObjectInfo authored = Info(26, 0);
            var chest = new RareChestObject(authored, new ScnSceneInfo());
            ScnObjectInfo savedInfo = Info(26, 255);
            var state = new SceneObjectStateOverride
            {
                NativeChestRecord = new NativeChestObjectRecord
                {
                    Info = savedInfo,
                    SubState = 4,
                    SubBoxState = 1,
                    AnimationCompleted = 0,
                },
                ScriptMovementRecordEligible = true,
            };

            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, state);
            Assert.That(restore, Is.Not.Null);
            chest.BeginNativeChestRestore(restore);

            Assert.That(chest.NativeChestRecord.SubState, Is.EqualTo(1));
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(1));
            Assert.That(chest.NativeChestRecord.AnimationCompleted, Is.Zero);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(255),
                "Normalizing mid-opening SubState4 must keep the raw archived cango byte intact.");
            Assert.That(chest.TryCaptureNativeChestSubState(out byte queried), Is.True);
            Assert.That(queried, Is.EqualTo(1));
            Assert.That(chest.IsDirectlyInteractable(0f), Is.False);
        }

        [TestCase((byte)0, (byte)0)]
        [TestCase((byte)0, (byte)2)]
        [TestCase((byte)0, (byte)3)]
        [TestCase((byte)2, (byte)0)]
        [TestCase((byte)7, (byte)0)]
        public void Type26RestorePreservesNonOpeningSubStates(byte subState, byte boxState)
        {
            ScnObjectInfo authored = Info(26, 0);
            var chest = new RareChestObject(authored, new ScnSceneInfo());
            var state = new SceneObjectStateOverride
            {
                NativeChestRecord = new NativeChestObjectRecord
                {
                    Info = Info(26, 0),
                    SubState = subState,
                    SubBoxState = boxState,
                    AnimationCompleted = 0,
                },
                ScriptMovementRecordEligible = true,
            };

            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, state);
            Assert.That(restore, Is.Not.Null);
            chest.BeginNativeChestRestore(restore);

            Assert.That(chest.NativeChestRecord.SubState, Is.EqualTo(subState));
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(boxState));
        }

        private static ScnObjectInfo Info(int type, byte cango) => new()
        {
            Id = 15,
            Type = (SceneObjectType)type,
            InitActive = 1,
            Times = 255,
            IsNonBlocking = cango,
            Name = "wz02_1.cvd",
            Parameters = new int[6],
            RawParameters = new float[6],
            Reserved = new uint[44],
            Path = new ScnPath
            {
                GameBoxWaypoints = new GameBoxVector3[16],
            },
            GameBoxPosition = new GameBoxVector3(144, 0, 144),
            FailedMessage = string.Empty,
            DependentSceneName = string.Empty,
            SfxName = string.Empty,
        };
    }
}
#endif

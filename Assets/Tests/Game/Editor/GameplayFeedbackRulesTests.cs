// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Reflection;
    using System.IO;
    using Core.DataReader.Scn;
    using Data;
    using Core.Contract.Enums;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using UnityEngine;
    using GameSystems.Favor;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;

    public sealed class GameplayFeedbackRulesTests
    {
        private sealed class SoundProbe : ICommandExecutor<PlaySfxCommand>
        {
            internal string Sound;

            public void Execute(PlaySfxCommand command) => Sound = command.SfxName;
        }

        [Test]
        public void FavorSoundDispatchDoesNotCreateAGameSingleton()
        {
            int before = Resources.FindObjectsOfTypeAll<Pal3>().Length;
            var recorder = new SoundProbe();
            var registry = CommandExecutorRegistry<ICommand>.Instance;
            registry.Register(recorder);
            try
            {
                using var favor = new FavorManager();
                favor.Execute(new FavorAddCommand(1, 2));
                Assert.That(recorder.Sound, Is.EqualTo("wa008"));
                Assert.That(Resources.FindObjectsOfTypeAll<Pal3>().Length, Is.EqualTo(before));
            }
            finally
            {
                registry.UnRegister(recorder);
            }
        }

        [TestCase(-2, "wa048")]
        [TestCase(0, null)]
        [TestCase(1, "wa008")]
        [TestCase(3, "wa008")]
        [TestCase(4, "wa009")]
        [TestCase(5, "wa009")]
        [TestCase(6, "wa010")]
        public void FavorUsesTheNativeSoundThresholds(int change, string sound) =>
            Assert.That(FavorManager.FavorSound(change), Is.EqualTo(sound));

#if PAL3
        private delegate SceneObjectStateOverride OriginalObjectReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void OriginalArchiveKeepsRareChestFailureCount(int failures)
        {
            var info = new ScnObjectInfo { Id = 9, Type = SceneObjectType.RareChest, InitActive = 1, Times = 255, Parameters = new int[6] };
            var bytes = new byte[0x290];
            bytes[0] = info.Id;
            bytes[1] = info.InitActive;
            bytes[2] = info.Times;
            bytes[0x48] = (byte)info.Type;
            bytes[0x4A] = byte.MaxValue;
            bytes[^7] = (byte)failures;
            var reader = (OriginalObjectReader)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(OriginalObjectReader));
            var state = reader(bytes, info, new ScnSceneInfo { CityName = "m02", SceneName = "1" }, null, -1);
            Assert.That(state.RareChestFailures, Is.EqualTo(failures));
            Assert.That(RareChestObject.ExperienceForFailures(state.RareChestFailures.Value),
                Is.EqualTo(failures == 0 ? 55 : failures == 1 ? 33 : failures == 2 ? 11 : 0));
            bytes[^7] = 4;
            Assert.Throws<InvalidDataException>(() => reader(bytes, info, new ScnSceneInfo(), null, -1));
        }

        [Test]
        public void ChangQingRetainsTheNativeFavorSlotForChestDestruction()
        {
            using var favor = new FavorManager();
            favor.Execute(new FavorAddCommand((int)PlayerActorId.ChangQing, -2));
            Assert.That(favor.GetFavorByActor((int)PlayerActorId.ChangQing), Is.EqualTo(18));
        }

        [Test]
        public void CabinAndMazeRespectManualSavingWithoutRelaxingShipLoadRestrictions()
        {
            Assert.That(SceneStorageRules.AllowsOrdinarySave(SceneType.InDoor, false), Is.True);
            Assert.That(SceneStorageRules.AllowsOrdinarySave(SceneType.Maze, false), Is.False);
            Assert.That(SceneStorageRules.AllowsUserLoad("M04"), Is.False);
            Assert.That(SceneStorageRules.AllowsUserLoad("M05"), Is.False);
            Assert.That(SceneStorageRules.AllowsUserLoad("M02"), Is.True);
        }

        [Test]
        public void RareChestChanceUsesAuthoredElementAndCurrentActorIncludingTheInclusiveBoundary()
        {
            Assert.That(RareChestObject.CanOpen(0, 3, 80), Is.True);
            Assert.That(RareChestObject.CanOpen(0, 3, 81), Is.False);
            Assert.That(RareChestObject.CanOpen(0, 4, 31), Is.False);
            Assert.That(RareChestObject.CanOpen(2, 0, 80), Is.True);
            Assert.That(RareChestObject.CanOpen(3, 2, 80), Is.True);
        }

        [TestCase(0, 55)]
        [TestCase(1, 33)]
        [TestCase(2, 11)]
        [TestCase(3, 0)]
        public void RareChestRewardsShrinkAndStopAtDestruction(int failures, int experience) =>
            Assert.That(RareChestObject.ExperienceForFailures(failures), Is.EqualTo(experience));

        [Test]
        public void RareChestAttemptsSurviveSceneStateCopyAndSerialization()
        {
            var state = new SceneObjectStateOverride { RareChestFailures = 2 };
            var copy = JsonConvert.DeserializeObject<SceneObjectStateOverride>(JsonConvert.SerializeObject(state.Copy()));
            Assert.That(copy.RareChestFailures, Is.EqualTo(2));
        }
#endif
    }
}

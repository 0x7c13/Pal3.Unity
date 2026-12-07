// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using State;

    public sealed class Pal3NativeArchiveEligibilityTests
    {
        // Independent table from the complete P sceneobj.cpp4441..4472.
        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(3, false)]
        [TestCase(13, false)]
        [TestCase(14, false)]
        [TestCase(15, false)]
        [TestCase(18, false)]
        [TestCase(21, false)]
        [TestCase(25, false)]
        [TestCase(27, false)]
        [TestCase(42, false)]
        [TestCase(43, false)]
        [TestCase(4, true)]
        [TestCase(6, true)]
        [TestCase(16, true)]
        [TestCase(26, true)]
        [TestCase(32, true)]
        [TestCase(38, true)]
        [TestCase(41, true)]
        [TestCase(255, true)]
        public void Pal3QualificationIsNotTheExternalGamesRawFloatTable(int type, bool expected)
        {
            ScnObjectInfo info = Info(7, type, 0);
            info.InitActive = 0;
            info.Times = 0;
            info.Parameters[1] = 1;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info, SceneInfo()), Is.EqualTo(expected));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EitherCompleteScriptDwordQualifiesBeforeExcludedTypeOrParameterAccess(bool activationFlag)
        {
            ScnObjectInfo info = Info(7, 17, 0);
            info.Parameters = null;
            if (activationFlag)
                info.ScriptActivated = 0x80000000u;
            else
                info.ScriptMoved = uint.MaxValue;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info, SceneInfo()), Is.True);
        }

        [TestCase(-1, false)]
        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(2, false)]
        [TestCase(16777217, false)]
        public void Pal3StoryQualificationReadsFullIntegerP1RatherThanBooleanOrByteTruncation(int p1, bool expected)
        {
            ScnObjectInfo info = Info(7, 17, 0);
            info.Parameters[1] = p1;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info, SceneInfo()), Is.EqualTo(expected));
        }

        [TestCase("m22", "4", true)]
        [TestCase("M22", "4", true)]
        [TestCase("m22", "3", false)]
        [TestCase("m21", "4", false)]
        public void TypeZeroUsesTheActualNativeCityAndRoom(string city, string room, bool expected)
        {
            ScnObjectInfo info = Info(7, 0, 0);
            info.Name = "+controlled";
            info.EffectModelType = 1;
            info.Parameters[2] = 1;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info, SceneInfo(city, room)), Is.EqualTo(expected));
        }

        private static ScnSceneInfo SceneInfo(string city = "m04", string room = "1") => new()
        {
            CityName = city,
            SceneName = room,
            Model = room,
        };

        private static ScnObjectInfo Info(byte id, int type, byte value) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            Name = "g01.pol",
            SwitchState = value,
            InitActive = 0,
            Times = 0,
            Parameters = new int[6],
        };
    }
}
#endif

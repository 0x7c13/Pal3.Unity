// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using State;

    public sealed class NativeArchiveQueryEligibilityTests
    {
        [TestCase(1u)]
        [TestCase(256u)]
        [TestCase(0x80000000u)]
        [TestCase(uint.MaxValue)]
        public void FullScriptMovedDwordPrecedesAllOtherFields(uint flags)
        {
            var info = new ScnObjectInfo { Type = (SceneObjectType)42, ScriptMoved = flags };
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
            info.Type = (SceneObjectType)(-1);
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
        }

        [TestCase(null, 1u, true)]
        [TestCase("", 1u, true)]
        [TestCase("\0+effect", 1u, true)]
        [TestCase("object+effect", 1u, true)]
        [TestCase("+effect", 0u, true)]
        [TestCase("+effect", 257u, true)]
        [TestCase("+effect", 1u, false)]
        public void TypeZeroReadsOnlyLeadingPlusAndTheFullEffectDword(string name, uint effect, bool expected)
        {
            var info = Info(0);
            info.Name = name;
            info.EffectModelType = effect;
            info.RawParameters[2] = -.25f;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.EqualTo(expected));
        }

        [TestCase(0, 2)]
        [TestCase(6, 4)]
        [TestCase(38, 2)]
        public void StrictPositiveBranchesRetainFractionsAndRejectBothZeros(int type, int index)
        {
            var info = Info(type);
            info.Name = "+effect";
            info.EffectModelType = 1;
            info.RawParameters[index] = .25f;
            Assert.That(info.Parameters[index], Is.Zero);
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
            info.RawParameters[index] = -.25f;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
            info.RawParameters[index] = 0f;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
            info.RawParameters[index] = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
        }

        [TestCase(14)]
        [TestCase(15)]
        [TestCase(18)]
        [TestCase(21)]
        [TestCase(25)]
        [TestCase(43)]
        public void NonzeroBranchesAcceptBothSignsWithoutRounding(int type)
        {
            var info = Info(type);
            foreach (float value in new[] { .25f, -.25f, 1f, -1f })
            {
                info.RawParameters[1] = value;
                Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True, "raw p1=" + value);
            }
            info.RawParameters[1] = 0f;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
            info.RawParameters[1] = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
        }

        [TestCase(-1f, false)]
        [TestCase(0f, false)]
        [TestCase(.25f, false)]
        [TestCase(.75f, false)]
        [TestCase(1f, true)]
        [TestCase(1.25f, false)]
        [TestCase(float.PositiveInfinity, false)]
        [TestCase(float.NegativeInfinity, false)]
        public void TypeSeventeenRequiresExactOneForOrderedValues(float value, bool expected)
        {
            var info = Info(17);
            info.Parameters[1] = 1;
            info.RawParameters[1] = value;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.EqualTo(expected));
        }

        [TestCase(0, 2, false)]
        [TestCase(6, 4, false)]
        [TestCase(14, 1, false)]
        [TestCase(15, 1, false)]
        [TestCase(17, 1, true)]
        [TestCase(18, 1, false)]
        [TestCase(21, 1, false)]
        [TestCase(25, 1, false)]
        [TestCase(38, 2, false)]
        [TestCase(43, 1, false)]
        public void QuietNaNUsesNativeUnorderedZFInsteadOfManagedInequality(int type, int index, bool expected)
        {
            var info = Info(type);
            info.Name = "+effect";
            info.EffectModelType = 1;
            foreach (int bits in new[] { 0x7fc00001, unchecked((int)0xffc00001) })
            {
                info.RawParameters[index] = BitConverter.Int32BitsToSingle(bits);
                Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.EqualTo(expected));
            }
        }

        [TestCase(6, 4, true, false)]
        [TestCase(38, 2, true, false)]
        [TestCase(14, 1, true, true)]
        [TestCase(17, 1, false, false)]
        public void InfinitiesRemainOrdered(int type, int index, bool positive, bool negative)
        {
            var info = Info(type);
            info.RawParameters[index] = float.PositiveInfinity;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.EqualTo(positive));
            info.RawParameters[index] = float.NegativeInfinity;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.EqualTo(negative));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(26)]
        [TestCase(41)]
        [TestCase(49)]
        [TestCase(54)]
        [TestCase(55)]
        [TestCase(57)]
        [TestCase(58)]
        [TestCase(60)]
        [TestCase(68)]
        [TestCase(255)]
        public void DefaultTypesSaveEvenWhenHiddenUnchangedAndWithoutTimes(int type)
        {
            var info = new ScnObjectInfo { Type = (SceneObjectType)type };
            Assert.That(info.InitActive, Is.Zero);
            Assert.That(info.Times, Is.Zero);
            Assert.That(info.SwitchState, Is.Zero);
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
        }

        [Test]
        public void SavingPointIgnoresOtherModernStateAndScriptActivated()
        {
            var info = Info(42);
            info.SaveState = 1;
            info.InitActive = 1;
            info.Times = 255;
            info.SwitchState = 1;
            info.ScriptActivated = uint.MaxValue;
            Array.Fill(info.RawParameters, 1f);
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
        }

        [Test]
        public void MissingOrShortRawDataNeverFallsBackToRoundedParameters()
        {
            var info = Info(17);
            info.RawParameters = new[] { 0f };
            info.Parameters[1] = 1;
            Assert.Throws<ArgumentException>(() => NativeArchiveQueryEligibility.IsEligible(info));
            info.RawParameters = null;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
            info.Parameters = null;
            Assert.Throws<ArgumentException>(() => NativeArchiveQueryEligibility.IsEligible(info));
            info.Type = (SceneObjectType)42;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.False);
            info.Type = (SceneObjectType)26;
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
        }

        [TestCase(-1)]
        [TestCase(256)]
        public void UnrepresentableManagedTypesAreRejectedInsteadOfByteWrapped(int type)
        {
            var info = Info(type);
            Assert.Throws<ArgumentOutOfRangeException>(() => NativeArchiveQueryEligibility.IsEligible(info));
        }

        [Test]
        public void EligibilityDoesNotMutateCurrentInfoOrParameterArrays()
        {
            var info = Info(14);
            info.RawParameters[1] = -.25f;
            info.Parameters[1] = 99;
            var originalRaw = (float[])info.RawParameters.Clone();
            var originalIntegers = (int[])info.Parameters.Clone();
            Assert.That(NativeArchiveQueryEligibility.IsEligible(info), Is.True);
            Assert.That(info.RawParameters, Is.EqualTo(originalRaw));
            Assert.That(info.Parameters, Is.EqualTo(originalIntegers));
            Assert.That(info.Name, Is.EqualTo("object.cvd"));
            Assert.That(info.ScriptMoved, Is.Zero);
        }

        private static ScnObjectInfo Info(int type) => new()
        {
            Type = (SceneObjectType)type,
            Name = "object.cvd",
            Parameters = new int[6],
            RawParameters = new float[6],
        };
    }
}
#endif

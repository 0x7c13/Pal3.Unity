// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;

    public sealed class PaperweightNativeRulesTests
    {
        [Test]
        public void PaperweightNativeAdmissionKeepsTouchRoleAndGroupSentinelsSeparate()
        {
            // Literal native48 contract: active is deliberately absent from
            // admission; a hidden selected48 must be allowed to activate.
            Assert.That(PaperweightObject.AdmitsNativePaperweight(255, 2, true), Is.True);
            Assert.That(PaperweightObject.AdmitsNativePaperweight(1, 2, true), Is.True);
            Assert.That(PaperweightObject.AdmitsNativePaperweight(0, 2, true), Is.False);
            Assert.That(PaperweightObject.AdmitsNativePaperweight(255, 0, true), Is.False);
            Assert.That(PaperweightObject.AdmitsNativePaperweight(255, 1, true), Is.False);
            Assert.That(PaperweightObject.AdmitsNativePaperweight(255, 2, false), Is.False);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(1, false, true), Is.True);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(1, true, false), Is.False);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(0, false, true), Is.False);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(255, false, true), Is.False);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(0, true, false), Is.True);
            Assert.That(PaperweightObject.SelectNativePaperweightRole(255, true, false), Is.True);
        }

        [Test]
        public void PaperweightNativeJoinUsesTypeByteGroupAndWordLinkRatherThanIdOrActive()
        {
            ScnObjectInfo selected = Row(4, 48, 1, 27, 1);
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(5, 48, 1, 27, 0), selected), Is.True);
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(6, 48, 1, 27, 1), selected), Is.True);
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(4, 48, 1, 27, 0), selected), Is.True,
                "An inactive duplicate-ID allocation is still a matching completion gate.");
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(7, 47, 1, 27, 0), selected), Is.False);
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(8, 48, 2, 27, 0), selected), Is.False);
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(9, 48, 1, 283, 0), selected), Is.False,
                "Link is a WORD, not a byte alias of27.");
            Assert.That(PaperweightObject.MatchesNativePaperweightJoin(Row(10, 48, 1, 26, 0), selected), Is.False);
        }

        [Test]
        public void PaperweightNativeDefensiveWrongResultIsAnAddWithoutImaginaryPreDebit()
        {
            // Controlled arithmetic only: wrong special rows are not a
            // naturally admissible result from the ordinary special-tab UI.
            foreach (int count in new[] { 0, 1, 98 })
            {
                Assert.That(GameScene.PaperweightSelection.TryGetDefensiveWrongDelta(count, out long delta), Is.True);
                Assert.That(delta, Is.EqualTo(1L));
                Assert.That(count + delta, Is.EqualTo(count + 1L));
            }
            Assert.That(GameScene.PaperweightSelection.TryGetDefensiveWrongDelta(99, out long capped), Is.True);
            Assert.That(capped, Is.Zero);
            Assert.That(GameScene.PaperweightSelection.TryGetDefensiveWrongDelta(-1, out _), Is.False);
            Assert.That(GameScene.PaperweightSelection.TryGetDefensiveWrongDelta(100, out _), Is.False);
            Assert.That(GameScene.PaperweightSelection.TryGetDefensiveWrongDelta(int.MaxValue, out _), Is.False);
        }

        private static ScnObjectInfo Row(byte id, int type, byte group, ushort link, byte active) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            LinkedObjectGroupId = group,
            LinkedObjectId = link,
            InitActive = active,
            Times = 255,
        };
    }
}
#endif

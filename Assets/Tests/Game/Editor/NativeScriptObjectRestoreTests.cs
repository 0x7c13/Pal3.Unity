// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;

    public sealed class NativeScriptObjectRestoreTests
    {
        private static readonly GameBoxVector3 SavedPosition = new(140f, 75f, -90f);

        private static ScnObjectInfo Object(int type) => new()
        {
            Id = 4,
            Type = (SceneObjectType)type,
            Name = "example.pol",
            InitActive = 1,
            Times = 7,
            LayerIndex = 1,
            GameBoxPosition = new GameBoxVector3(10f, 20f, 30f),
            Parameters = new int[6],
            DependentSceneName = string.Empty,
            DependentObjectId = byte.MaxValue,
        };

        private static SceneObjectStateOverride Saved(uint flag) => new()
        {
            ScriptMoved = flag,
            ScriptMovementRecordEligible = true,
            GameBoxPosition = SavedPosition,
        };

        [Test]
        public void LegacyPositionOverridesDoNotInventNativeMovementMetadata()
        {
#if PAL3
            ScnObjectInfo authored = Object(17);
#elif PAL3A
            ScnObjectInfo authored = Object(0);
#endif
            var saved = new SceneObjectStateOverride { GameBoxPosition = SavedPosition };
            Assert.That(NativeScriptObjectRestore.Create(authored, saved), Is.Null);
            Assert.That(saved.ApplyOverrides(authored).GameBoxPosition, Is.EqualTo(SavedPosition));
        }

        [Test]
        public void AFlagOnlyTailChangesTheRenderPoseWithoutMovingTheCreatedOwner()
        {
#if PAL3
            ScnObjectInfo authored = Object(17);
#elif PAL3A
            ScnObjectInfo authored = Object(0);
#endif
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, Saved(1));
            Assert.That(restore, Is.Not.Null);
            Assert.That(restore.IgnoreSavedRecord, Is.False);
            Assert.That(restore.CreateInfo.GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.RenderPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
            Assert.That(restore.PlacementPosition, Is.Null);
            Assert.That(restore.ClearBeforeRecordCopy, Is.False);
            Assert.That(authored.ScriptMoved, Is.Zero);
            Assert.That(authored.GameBoxPosition, Is.EqualTo(new GameBoxVector3(10f, 20f, 30f)));
        }

#if PAL3
        [Test]
        public void AnIneligibleMovedItemRestoresNeitherItsInfoNorItsRenderPosition()
        {
            ScnObjectInfo authored = Object(25);
            SceneObjectStateOverride saved = Saved(0);
            saved.ScriptMovementRecordEligible = false;
            saved.TimesCount = 0;
            saved.SwitchState = 1;
            saved.LayerIndex = 0;
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, saved);
            Assert.That(restore.IgnoreSavedRecord, Is.True);
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.RuntimeInfo.Times, Is.EqualTo(authored.Times));
            Assert.That(restore.RuntimeInfo.SwitchState, Is.EqualTo(authored.SwitchState));
            Assert.That(restore.RuntimeInfo.LayerIndex, Is.EqualTo(authored.LayerIndex));
            Assert.That(restore.RenderPosition, Is.EqualTo(authored.GameBoxPosition));
        }

        [Test]
        public void AnExistingUnflaggedItemRecordCopiesInfoButRetainsItsCreatedPose()
        {
            ScnObjectInfo authored = Object(25);
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, Saved(0));
            Assert.That(restore.IgnoreSavedRecord, Is.False);
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.RenderPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
        }

        [TestCase(0u), TestCase(1u)]
        public void TheSwordBridgeRestoresItsSavedPositionAndExplicitlyRefillsItsOwner(uint flag)
        {
            ScnObjectInfo authored = Object(34);
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, Saved(flag));
            Assert.That(restore.RuntimeInfo.ScriptMoved, Is.EqualTo(flag));
            Assert.That(restore.RenderPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.PlacementPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.ReplaceCreatedWithRuntime));
            Assert.That(restore.ClearBeforeRecordCopy, Is.False);
        }
#elif PAL3A
        [Test]
        public void ADefaultItemRejectsTheEntireRecordEvenWithAScriptMovedFlag()
        {
            ScnObjectInfo authored = Object(25);
            SceneObjectStateOverride saved = Saved(1);
            saved.TimesCount = 0;
            saved.SwitchState = 1;
            saved.IsActivated = false;
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, saved);
            Assert.That(restore.IgnoreSavedRecord, Is.True);
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.RuntimeInfo.ScriptMoved, Is.Zero);
            Assert.That(restore.RuntimeInfo.Times, Is.EqualTo(authored.Times));
            Assert.That(restore.RuntimeInfo.SwitchState, Is.EqualTo(authored.SwitchState));
            Assert.That(restore.RenderPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
        }

        [TestCase(0u), TestCase(1u)]
        public void AnEnabledItemCopiesItsPositionWithoutRefillingItsOwner(uint flag)
        {
            ScnObjectInfo authored = Object(25);
            authored.Parameters[0] = 1;
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, Saved(flag));
            Assert.That(restore.IgnoreSavedRecord, Is.False);
            Assert.That(restore.RenderPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
            Assert.That(restore.PlacementPosition, Is.Null);
        }

        [TestCase(0u), TestCase(1u)]
        public void TheUpperPlatformClearsBeforeCopyAndFillsAtItsNativeRestoredPose(uint flag)
        {
            ScnObjectInfo authored = Object(22);
            authored.Parameters[0] = 148;
            authored.RawParameters = new[] { 147.5f, 0f, 0f, 0f, 0f, 0f };
            SceneObjectStateOverride saved = Saved(flag);
            saved.ScriptMovementSpecialState = 2;
            saved.SwitchState = 0;
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, saved);
            var upper = new GameBoxVector3(10f, 147.5f, 30f);
            GameBoxVector3 expected = flag == 0 ? upper : SavedPosition;
            Assert.That(restore.SpecialState, Is.EqualTo(2));
            Assert.That(restore.RuntimeInfo.SwitchState, Is.Zero, "SubObj.state must not overwrite siwtch.");
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(SavedPosition));
            Assert.That(restore.RuntimeInfo.IsNonBlocking, Is.EqualTo(1));
            Assert.That(restore.RenderPosition, Is.EqualTo(expected));
            Assert.That(restore.PlacementPosition, Is.EqualTo(expected));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.ReplaceCreatedWithRuntime));
            Assert.That(restore.ClearBeforeRecordCopy, Is.True);
        }

        [Test]
        public void TheLowerPlatformDoesNotInferAnUpperStateFromItsSwitch()
        {
            ScnObjectInfo authored = Object(22);
            authored.Parameters[0] = 160;
            SceneObjectStateOverride saved = Saved(0);
            saved.ScriptMovementSpecialState = 0;
            saved.SwitchState = 1;
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, saved);
            Assert.That(restore.SpecialState, Is.Zero);
            Assert.That(restore.RuntimeInfo.SwitchState, Is.EqualTo(1));
            Assert.That(restore.RenderPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
            Assert.That(restore.ClearBeforeRecordCopy, Is.False);
        }

        [Test]
        public void AStateOnlyPlatformRecordRestoresItsEndpointWithoutInventingAScriptMove()
        {
            ScnObjectInfo authored = Object(22);
            authored.Parameters[0] = 160;
            var saved = new SceneObjectStateOverride
            {
                ScriptMovementSpecialState = 2,
                LiftingPlatformNonBlocking = true,
            };
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, saved);
            Assert.That(restore, Is.Not.Null);
            Assert.That(saved.ScriptMoved, Is.Null);
            Assert.That(restore.RuntimeInfo.ScriptMoved, Is.Zero);
            Assert.That(restore.RuntimeInfo.GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            Assert.That(restore.RenderPosition, Is.EqualTo(new GameBoxVector3(10f, 160f, 30f)));
            Assert.That(restore.SpecialState, Is.EqualTo(2));
            Assert.That(restore.Placement, Is.EqualTo(NativeObjectRestorePlacement.ReplaceCreatedWithRuntime));
            Assert.That(restore.ClearBeforeRecordCopy, Is.True);
            var legacy = new SceneObjectStateOverride { SwitchState = 1 };
            Assert.That(NativeScriptObjectRestore.Create(authored, legacy), Is.Null,
                "Old switch-only checkpoints keep their explicit compatibility path.");
        }
#endif
    }
}

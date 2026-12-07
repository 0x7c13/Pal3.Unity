// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;
#if PAL3
    using Map = GamePlay.Pal3SceneNavigationMap;
    using Snapshot = GamePlay.Pal3SceneNavigationMap.ObjectSnapshot;
    using Obb = GamePlay.Pal3SceneNavigationMap.NativeObb;
#elif PAL3A
    using Map = GameSystems.Minimap.NativeMinimapObjectMap;
    using Snapshot = GameSystems.Minimap.NativeMinimapObjectMap.ObjectSnapshot;
    using Obb = GameSystems.Minimap.NativeMinimapObjectMap.NativeObb;
#endif

    public sealed class NativeObjectMovementMapTests
    {
        [Test]
        public void CommonClearDoesNotEraseOrRecreateTheSeparateInitialTriggerRectangle()
        {
            ScnObjectInfo moving = Info(5);
            ScnObjectInfo later = Info(0, 2);
            later.TileMapTriggerRect = moving.TileMapTriggerRect;
            var states = new[] { State(moving), State(later) };
            var map = Create(new[] { moving, later }, states);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            map.BeginScriptObjectMovement(moving.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(1),
                "Common Fill clears model geometry, not OnCreateMap's additional ctype fallback.");
            states[0] = State(moving, new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            map.EndScriptObjectMovement(moving.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(1),
                "Fill must not reinsert the earlier owner's initial trigger rectangle over a later owner.");
            states[0] = State(moving, new Vector3(480f, 0f, 480f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 40, 40), Is.Zero);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(1),
                "Once moved, the native-fill recipe remains separate from scene initialization.");
        }

        [Test]
        public void ClearErasesLaterOwnersAndRefreshCannotResurrectThemDuringOrAfterMotion()
        {
            ScnObjectInfo moving = Info(16);
            ScnObjectInfo covered = Info(0, 2);
            covered.TileMapTriggerRect = new GameBoxRect(28, 28, 32, 32);
            var states = new[] { State(moving), State(covered) };
            var map = Create(new[] { moving, covered }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            map.BeginScriptObjectMovement(moving.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1),
                "Native clear is unconditional and can erase a different allocation.");
            foreach (float coordinate in new[] { 420f, 480f, 540f })
            {
                states[0] = State(moving, new Vector3(coordinate, 0f, coordinate));
                map.Refresh();
                Assert.That(map.GetOwner(0, (int)(coordinate / 12f), (int)(coordinate / 12f)), Is.EqualTo(-1));
                Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            }
            states[0] = State(moving, new Vector3(600f, 0f, 600f), active: false);
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1), "Hiding does not release clear-phase suppression.");
            map.EndScriptObjectMovement(moving.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.Refresh(), Is.False);
        }

        [Test]
        public void ConsecutiveFillThenClearLeavesTheSecondMovementUnpainted()
        {
            ScnObjectInfo info = Info(25);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            map.BeginScriptObjectMovement(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.EndScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            map.BeginScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            states[0] = State(info, new Vector3(480f, 0f, 480f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 40, 40), Is.EqualTo(-1));
            map.EndScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 40, 40), Is.Zero);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
        }

        [Test]
        public void NewFlagOnlyRestorationRetainsCreatedOwnershipWhileLegacyConstructionKeepsItsExistingRecipe()
        {
            ScnObjectInfo info = Info(25);
            var states = new[] { State(info, new Vector3(600f, 0f, 600f)) };
            var map = Create(new[] { info }, states, createFromAuthored: true);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.RetainCreated);
            Assert.That(map.Refresh(), Is.False);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1),
                "The saved script-moved tail updates render/query pose without filling its final location.");
            var legacy = Create(new[] { info }, states);
            Assert.That(legacy.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(legacy.GetOwner(0, 50, 50), Is.Zero,
                "The bounded new restore policy does not rewrite old saves lacking its metadata.");
        }

        [Test]
        public void TypedRestoreCanReplaceCreatedOrRemainClearAcrossAFlagTail()
        {
            ScnObjectInfo info = Info(25);
            var states = new[] { State(info, new Vector3(600f, 0f, 600f)) };
            var replaced = Create(new[] { info }, states, createFromAuthored: true);
            replaced.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ReplaceCreatedWithRuntime);
            Assert.That(replaced.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(replaced.GetOwner(0, 50, 50), Is.Zero);
            var cleared = Create(new[] { info }, states, createFromAuthored: true);
            cleared.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated);
            cleared.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.RetainCreated);
            states[0] = State(info, new Vector3(480f, 0f, 480f));
            cleared.Refresh();
            Assert.That(cleared.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(cleared.GetOwner(0, 50, 50), Is.EqualTo(-1));
            Assert.That(cleared.GetOwner(0, 40, 40), Is.EqualTo(-1),
                "Retaining a flag-only tail must not turn a native clear-only restore back into auto-fill.");
        }

        [Test]
        public void PreCopyTokenClearsTheLatestLivePoseInsteadOfTheCreatedAnchor()
        {
            ScnObjectInfo info = Info(16);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            map.BeginScriptObjectMovement(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.EndScriptObjectMovement(info.Id);
            object token = map.CaptureScriptObjectRestore(info.Id, 0);
            states[0] = State(info, new Vector3(480f, 0f, 480f));
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1), "The record starts after earlier live movement, not at Create.");
            Assert.That(map.GetOwner(0, 40, 40), Is.EqualTo(-1), "Saved Info copying must not replace the pre-copy pose.");
        }

        [Test]
        public void PreCopyTokenKeepsEffectiveOwnerMapSeparateFromInfoNavProjection()
        {
            ScnObjectInfo info = Info(16);
            info.LayerIndex = 1;
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states, layers: DifferentLayers());
            map.TransferNativeObjectLayer(info.Id, 1, 0, 1);
            Assert.That(map.GetOwner(0, 20, 20), Is.Zero);
            object token = map.CaptureScriptObjectRestore(info.Id, 0);
            info.LayerIndex = 0;
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 20, 20), Is.EqualTo(-1),
                "Captured Info.layer1 projects tile20, but the captured effective pmap0 receives that clear.");
            Assert.That(map.GetOwner(1, 20, 20), Is.EqualTo(-1));
        }

        [Test]
        public void PreCopyTokenFreezesMutableParametersAndRejectsForeignMissingOrReusedTokens()
        {
            ScnObjectInfo info = Info(11);
            info.Parameters[0] = 1;
            ScnObjectInfo other = Info(16, 2);
            other.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            var states = new[] { State(info), State(other) };
            var map = Create(new[] { info, other }, states);
            object token = map.CaptureScriptObjectRestore(info.Id, 0);
            var foreign = Create(new[] { info, other }, states);
            foreign.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(foreign.GetOwner(0, 30, 30), Is.Zero);
            map.ReplayScriptObjectRestore(other.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(1));
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated, clearBeforeRecordCopy: true);
            Assert.That(map.GetOwner(0, 34, 30), Is.Zero);
            info.Parameters[0] = 0;
            states[0] = State(info);
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 34, 30), Is.EqualTo(-1),
                "Copying/mutating the source parameter array after capture cannot narrow the captured clear shape.");
            map.EndScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero, "The same pre-copy operation cannot execute twice.");
            Assert.That(map.CaptureScriptObjectRestore(255, 0), Is.Null);
            Assert.That(map.CaptureScriptObjectRestore(info.Id, -1), Is.Null);
        }

#if PAL3
        [Test]
        public void PostCopyClearStillUsesSavedRotationRatherThanThePreCopyToken()
        {
            ScnObjectInfo info = Info(34);
            ScnObjectInfo covering = Info(0, 2);
            covering.TileMapTriggerRect = new GameBoxRect(26, 26, 34, 34);
            var states = new[] { State(info), State(covering) };
            var map = Create(new[] { info, covering }, states);
            object token = map.CaptureScriptObjectRestore(info.Id, 0);
            info.GameBoxYRotation = 90f;
            states[0] = new Snapshot(info, true, new Vector3(600f, 0f, 600f), Map.NativeRotation(info));
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ReplaceCreatedWithRuntime, preCopyToken: token);
            Assert.That(map.GetOwner(0, 32, 30), Is.EqualTo(-1), "PAL3 type34 clears after record-copy using its saved rotation.");
            Assert.That(map.GetOwner(0, 30, 32), Is.EqualTo(1), "A pre-copy token must not silently change this independent post-copy contract.");
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
        }
#endif

        [Test]
        public void OrdinaryPoseObservationDoesNotClearAndCannotReleaseTheCommonClearPhase()
        {
            ScnObjectInfo info = Info(16);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            map.BeginNativeObjectPoseUpdate(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            map.EndNativeObjectPoseUpdate(info.Id);
            Assert.That(map.Refresh(), Is.False);
            map.BeginScriptObjectMovement(info.Id);
            map.BeginNativeObjectPoseUpdate(info.Id);
            states[0] = State(info, new Vector3(480f, 0f, 480f));
            map.EndNativeObjectPoseUpdate(info.Id);
            states[0] = State(info, new Vector3(420f, 0f, 420f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 35, 35), Is.EqualTo(-1),
                "Releasing an ordinary observer pause must not release Common9 suppression.");
        }

        [Test]
        public void LegacyRewindKeepsNonDriftEntryWritesAndSyncsTheRebuiltQueryPose()
        {
            ScnObjectInfo drift = Info(16);
            ScnObjectInfo retained = Info(16, 2);
            retained.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            var states = new[] { State(drift), State(retained) };
            var map = Create(new[] { drift, retained }, states);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(drift.Id);
            states[0] = State(drift, new Vector3(480f, 0f, 480f));
            map.EndScriptObjectMovement(drift.Id);
            map.BeginScriptObjectMovement(retained.Id);
            states[1] = State(retained, new Vector3(360f, 0f, 360f));
            map.EndScriptObjectMovement(retained.Id);
            // The legacy world rebuild has already chosen the final query pose.
            states[0] = State(drift, new Vector3(540f, 0f, 540f));
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)drift.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1),
                "A retained entry writer still covers the checkpoint's original drift footprint.");
            Assert.That(map.GetOwner(0, 40, 40), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 45, 45), Is.EqualTo(-1));
            Assert.That(map.Refresh(), Is.False, "Synchronizing query pose prevents an immediate phantom repaint.");
        }

        [Test]
        public void LegacyRewindReplaysAnIdenticalNonDriftClearInsteadOfResurrectingTheBaseOwner()
        {
            ScnObjectInfo drift = Info(16);
            ScnObjectInfo retained = Info(16, 2);
            var states = new[] { State(drift), State(retained) };
            var map = Create(new[] { drift, retained }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(drift.Id);
            map.BeginScriptObjectMovement(retained.Id);
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)drift.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1),
                "The retained clear wrote FF over FF, but must still erase the restored checkpoint owner.");
            states[1] = State(retained, new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1),
                "The non-drift pending queue retains its clear-phase metadata.");
        }

        [Test]
        public void DiscardedAndSupersededLegacyCheckpointTokensCannotRewindTheMap()
        {
            ScnObjectInfo info = Info(16);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            object stale = map.CaptureLegacyObjectOwnership();
            object current = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(info.Id);
            map.RestoreLegacyObjectOwnership(stale, new[] { (int)info.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            map.DiscardLegacyObjectOwnership(current);
            map.RestoreLegacyObjectOwnership(current, new[] { (int)info.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
        }

        [Test]
        public void TypedFillPoseAndFinalQueryPoseRemainSeparateAcrossTheGenericFlagTail()
        {
            ScnObjectInfo info = Info(25);
            var states = new[] { State(info, new Vector3(600f, 0f, 600f)) };
            var map = Create(new[] { info }, states, createFromAuthored: true);
            map.ReplayScriptObjectRestore(info.Id, NativeObjectRestorePlacement.ReplaceCreatedWithRuntime,
                new GameBoxVector3(480f, 0f, 480f));
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 40, 40), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            Assert.That(map.Refresh(), Is.False,
                "The generic tail is the query baseline, not an unobserved movement that should repaint ownership.");
            map.BeginScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 40, 40), Is.Zero,
                "A later Common clear acts at the current render pose, not at an earlier typed fill pose.");
        }

        [Test]
        public void PlatformTransferUsesTheNewInfoNavProjectionEvenWhenClearingTheOldOwnerMap()
        {
            ScnObjectInfo info = Info(22);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states, layers: DifferentLayers());
            map.BeginNativeObjectPoseUpdate(info.Id);
            info.LayerIndex = 1;
            states[0] = State(info);
            map.TransferNativeObjectLayer(info.Id, 0, 1, 1);
            map.EndNativeObjectPoseUpdate(info.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero,
                "Native MoveLayer changes Info.layer first, so old-map clear uses the new NAV coordinates too.");
            Assert.That(map.GetOwner(1, 20, 20), Is.Zero);
            Assert.That(map.GetOwner(1, 30, 30), Is.EqualTo(-1));
            Assert.That(map.Refresh(), Is.False);
        }

        [Test]
        public void CarriedObjectTransferUsesTheOldInfoNavProjectionForBothOwnerMaps()
        {
#if PAL3
            ScnObjectInfo info = Info(23);
#elif PAL3A
            ScnObjectInfo info = Info(27);
#endif
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states, layers: DifferentLayers());
            map.BeginNativeObjectPoseUpdate(info.Id);
            map.TransferNativeObjectLayer(info.Id, 0, 1, 0);
            info.LayerIndex = 1;
            states[0] = State(info);
            map.EndNativeObjectPoseUpdate(info.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.GetOwner(1, 30, 30), Is.Zero,
                "MoveTouched copies Info.layer only after the old-map clear and new-map fill.");
            Assert.That(map.GetOwner(1, 20, 20), Is.EqualTo(-1));
            Assert.That(map.Refresh(), Is.False);
        }

        [Test]
        public void ExplicitLayerTransferCannotReleaseAPendingCommonClear()
        {
            ScnObjectInfo info = Info(22);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states, layers: DifferentLayers());
            map.BeginScriptObjectMovement(info.Id);
            map.BeginNativeObjectPoseUpdate(info.Id);
            info.LayerIndex = 1;
            states[0] = State(info);
            map.TransferNativeObjectLayer(info.Id, 0, 1, 1);
            map.EndNativeObjectPoseUpdate(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(1, 20, 20), Is.Zero);
            Assert.That(map.GetOwner(1, 40, 40), Is.EqualTo(-1));
        }

#if PAL3A
        [Test]
        public void LegacyRewindRestoresBridgeDistanceAndItsStoredRectangle()
        {
            ScnObjectInfo info = Info(54);
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.EndScriptObjectMovement(info.Id);
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)info.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            Assert.That(map.GetDistance(0, 30, 30, 0), Is.EqualTo(3));
            states[0] = State(info, new Vector3(480f, 0f, 480f));
            map.BeginScriptObjectMovement(info.Id);
            Assert.That(map.GetDistance(0, 30, 30, 3), Is.Zero);
            Assert.That(map.GetDistance(0, 50, 50, 3), Is.EqualTo(3),
                "The discarded entry fill must not become the bridge's retained stored rectangle.");
        }

        [Test]
        public void ClearBeforeRecordCopyUsesTheCompleteCreatedLayerRotationAndFootprint()
        {
            ScnObjectInfo authored = Info(22);
            ScnObjectInfo covering = Info(0, 2);
            covering.TileMapTriggerRect = new GameBoxRect(26, 26, 34, 34);
            ScnObjectInfo saved = authored;
            saved.LayerIndex = 1;
            saved.GameBoxYRotation = 90;
            var states = new[] { State(authored), State(covering) };
            var map = Create(new[] { authored, covering }, states, createFromAuthored: true);
            Assert.That(map.GetOwner(0, 30, 33), Is.EqualTo(1));
            object token = map.CaptureScriptObjectRestore(authored.Id, 0);
            states[0] = new Snapshot(saved, true, new Vector3(600f, 0f, 600f), Map.NativeRotation(saved));
            map.ReplayScriptObjectRestore(authored.Id, NativeObjectRestorePlacement.ClearCreated,
                clearBeforeRecordCopy: true, preCopyToken: token);
            Assert.That(map.GetOwner(0, 30, 33), Is.EqualTo(-1),
                "Type22 clears before copying the saved Info: its saved rotation must not narrow the created footprint.");
            Assert.That(map.GetOwner(1, 50, 50), Is.EqualTo(-1));
        }

        [Test]
        public void ThreePhaseClearReclaimsAnOverwrittenOwnerAndSeparatesStoredRectFromCurrentMapRect()
        {
            ScnObjectInfo bridge = Info(54);
            ScnObjectInfo later = Info(0, 2);
            later.TileMapTriggerRect = new GameBoxRect(28, 28, 32, 32);
            var states = new[] { State(bridge), State(later) };
            var map = Create(new[] { bridge, later }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            map.BeginScriptObjectMovement(bridge.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero,
                "Native SetRectFloor writes the bridge owner again even after clear erased a later allocation.");
            Assert.That(map.GetDistance(0, 30, 30, 3), Is.Zero);
            states[0] = State(bridge, new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            map.EndScriptObjectMovement(bridge.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetDistance(0, 50, 50, 0), Is.EqualTo(3));
            // A controlled pose change before the next explicit call distinguishes
            // the stored SCN rectangle from this call's freshly computed maprect.
            states[0] = State(bridge, new Vector3(480f, 0f, 480f));
            map.BeginScriptObjectMovement(bridge.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            Assert.That(map.GetDistance(0, 50, 50, 3), Is.Zero);
            Assert.That(map.GetOwner(0, 40, 40), Is.Zero);
        }

        [Test]
        public void ThreePhaseNonwritingFillStillUpdatesTheStoredNativeRectangle()
        {
            ScnObjectInfo info = Info(54);
            info.Parameters[5] = 1;
            var states = new[] { State(info) };
            var map = Create(new[] { info }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            map.BeginScriptObjectMovement(info.Id);
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.EndScriptObjectMovement(info.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1));
            info.Parameters = new int[6];
            states[0] = State(info, new Vector3(600f, 0f, 600f));
            map.BeginScriptObjectMovement(info.Id);
            Assert.That(map.GetDistance(0, 50, 50, 3), Is.Zero);
            Assert.That(map.GetDistance(0, 30, 30, 3), Is.EqualTo(3));
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
        }
#endif

        private static NavLayer[] DifferentLayers() => new[]
        {
            Layer(64), Layer(40, new GameBoxVector3(120f, 0f, 120f))
        };

        private static NavLayer Layer(int size, GameBoxVector3 min = default)
        {
            var layer = new NavLayer { Width = size, Height = size, Tiles = new NavTile[size * size], GameBoxMinWorldPosition = min };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = 3;
            return layer;
        }

        private static Map Create(ScnObjectInfo[] objects, Snapshot[] states, bool createFromAuthored = false,
            NavLayer[] layers = null)
        {
            layers ??= new[] { Layer(64), Layer(64) };
            var scene = new ScnSceneInfo { CityName = "m01", SceneName = "1", SceneType = SceneType.Maze };
#if PAL3
            return new Map(scene, layers, objects, index => states[index],
                (_, _) => new Obb(new Vector3(72f, 48f, 72f), Matrix4x4.identity), createFromAuthored: createFromAuthored);
#elif PAL3A
            return new Map(scene, layers, objects, index => states[index],
                _ => new Obb(new Vector3(72f, 48f, 72f), Matrix4x4.identity), createFromAuthored: createFromAuthored);
#endif
        }

        private static ScnObjectInfo Info(int type, byte id = 1) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            Name = "model.pol",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(360f, 0f, 360f),
            Parameters = new int[6],
            TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5)
        };

        private static Snapshot State(ScnObjectInfo info, Vector3? position = null, bool active = true) => new(
            info, active, position ?? new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
            Matrix4x4.identity);
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GameSystems.Minimap;
    using State;

    // Stages the proven position/placement record-copy boundaries and delegates
    // mechanism-specific completion to its runtime. Other OnLoad types remain separate.
    internal sealed class NativeScriptObjectRestore
    {
        internal readonly ScnObjectInfo CreateInfo;
        internal readonly ScnObjectInfo RuntimeInfo;
        internal readonly GameBoxVector3 RenderPosition;
        internal readonly GameBoxVector3 AuthoredPosition;
        internal readonly NativeObjectRestorePlacement Placement;
        internal readonly GameBoxVector3? PlacementPosition;
        internal readonly bool ClearBeforeRecordCopy;
        internal readonly bool IgnoreSavedRecord;
        internal readonly SceneObjectStateOverride SavedState;

        internal NativeType17ObjectRecord Type17Record => SavedState.NativeType17Record?.Copy();

#if PAL3A
        internal readonly byte SpecialState;
#endif

        private NativeScriptObjectRestore(ScnObjectInfo authored, SceneObjectStateOverride saved)
        {
            SavedState = saved.Copy();
            IgnoreSavedRecord = saved.ScriptMovementRecordEligible == false;
#if PAL3A
            IgnoreSavedRecord |= (int)authored.Type == 25 && authored.GetParameterValue(0) <= 0f;
#endif
            RuntimeInfo = IgnoreSavedRecord ? authored : saved.ApplyOverrides(authored);
#if PAL3A
            if (!IgnoreSavedRecord && (int)authored.Type == 22 && saved.LiftingPlatformNonBlocking is { } cango)
                RuntimeInfo.IsNonBlocking = cango ? (byte)1 : (byte)0;
#endif
            // Native scene creation, initial ownership and MoveTouched happen
            // before archive records are copied in SCN allocation order.
            CreateInfo = authored;
            AuthoredPosition = authored.GameBoxPosition;
            RenderPosition = authored.GameBoxPosition;
            Placement = NativeObjectRestorePlacement.RetainCreated;
            if (IgnoreSavedRecord)
                return;

#if PAL3
            if ((int)authored.Type == 34)
            {
                RenderPosition = RuntimeInfo.GameBoxPosition;
                Placement = NativeObjectRestorePlacement.ReplaceCreatedWithRuntime;
                PlacementPosition = RenderPosition;
            }
#elif PAL3A
            if ((int)authored.Type is 25 or 49 or 54)
                RenderPosition = RuntimeInfo.GameBoxPosition;
            if ((int)authored.Type is 54 or 55)
                SpecialState = saved.ScriptMovementSpecialState ?? 0;
            if ((int)authored.Type == 49)
                SpecialState = saved.ScriptMovementSpecialState.Value;
            if ((int)authored.Type == 22)
            {
                SpecialState = saved.ScriptMovementSpecialState ?? 0;
                if (SpecialState == 2)
                {
                    // This clear precedes Info/SubObj copying. The dependent
                    // branch adds no separate typed fill here; its subsequent
                    // MoveTouched/MoveLayer keeps the native clear/fill order.
                    Placement = NativeObjectRestorePlacement.ClearCreated;
                    ClearBeforeRecordCopy = true;
                    bool dependent = !string.IsNullOrEmpty(RuntimeInfo.DependentSceneName) && RuntimeInfo.DependentObjectId != byte.MaxValue;
                    if (!dependent)
                    {
                        RenderPosition.Y = RuntimeInfo.GetParameterValue(0);
                        RuntimeInfo.IsNonBlocking = 1;
                        if (RuntimeInfo.GetParameterValue(1) != 0f)
                            RuntimeInfo.LayerIndex = 1;
                        Placement = NativeObjectRestorePlacement.ReplaceCreatedWithRuntime;
                        PlacementPosition = RuntimeInfo.ScriptMoved != 0 ? RuntimeInfo.GameBoxPosition : RenderPosition;
                    }
                }
            }
#endif
            // The generic native tail changes only the render pose, never the
            // owner placement selected by the preceding typed OnLoad branch.
            if (RuntimeInfo.ScriptMoved != 0)
                RenderPosition = RuntimeInfo.GameBoxPosition;
        }

        internal static NativeScriptObjectRestore Create(ScnObjectInfo authored, SceneObjectStateOverride saved,
            bool useNativeType17 = false)
        {
            if ((int)authored.Type == 17)
            {
                // The session marker and full child are both required. In
                // particular an old opcode90 position override is not a SubObj.
                if (saved?.NativeType17Record != null)
                    return useNativeType17 ? new NativeScriptObjectRestore(authored, saved) : null;
                if (useNativeType17)
                    return null;
#if PAL3
                // PAL3 already staged opcode90 restores for 17 before this
                // native body existed; preserve that legacy loading contract.
                return saved?.ScriptMoved.HasValue == true ? new NativeScriptObjectRestore(authored, saved) : null;
#elif PAL3A
                return null;
#endif
            }
#if PAL3A
            if ((int)authored.Type == 53)
                return saved?.NativeWaterRecord != null ? new NativeScriptObjectRestore(authored, saved) : null;
            if ((int)authored.Type is 54 or 55)
                return saved?.NativeThreePhaseRecord != null ? new NativeScriptObjectRestore(authored, saved) : null;
            if ((int)authored.Type is 26 or 41)
                return saved?.NativeChestRecord != null ? new NativeScriptObjectRestore(authored, saved) : null;
            // Existing count-only or opcode90 saves must never silently opt
            // into the newer A49 OnLoad/writer contract.
            if ((int)authored.Type == 49)
                return saved?.HasNativeRoadState == true ? new NativeScriptObjectRestore(authored, saved) : null;
#endif
            bool native = saved?.ScriptMoved.HasValue == true;
#if PAL3A
            native |= (int)authored.Type == 22 && saved?.ScriptMovementSpecialState.HasValue == true;
            native |= (int)authored.Type == 14 && DoorObject.HasNativeDoorRecord(saved);
#endif
            return native && Supports(authored) ? new NativeScriptObjectRestore(authored, saved) : null;
        }

#if PAL3A
        internal static NativeScriptObjectRestore CreateCarried(ScnObjectInfo authored, SceneObjectStateOverride saved) =>
            saved != null && (int)authored.Type == 27 && authored.GetParameterValue(0) != 1f
                ? new NativeScriptObjectRestore(authored, saved) : null;
#endif

        internal static bool Supports(ScnObjectInfo authored)
        {
#if PAL3
            return (int)authored.Type is 17 or 25 or 31 or 34;
#elif PAL3A
            return (int)authored.Type is 0 or 17 or 22 or 49 or 53 or 54 or 55 ||
                (int)authored.Type == 14 && authored.GetParameterValue(1) != 0f ||
                (int)authored.Type == 25 && (authored.GetParameterValue(0) <= 0f || authored.GetParameterValue(1) == 0f);
#endif
        }
    }
}

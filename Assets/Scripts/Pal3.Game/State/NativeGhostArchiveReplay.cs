// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.DataReader.Scn;

    internal enum NativeGhostArchiveReplayFailure
    {
        None,
        MissingHistory,
        MissingObjectInfo,
        MissingPlatformState,
        MissingDependencyHistory,
    }

    // Return only the Info retained by CG Begin. OnLoad can write another
    // allocation's Info before that rebuild, so its carried-object writes must
    // remain ordered with subsequent archive records.
    internal static class NativeGhostArchiveReplay
    {
        internal static ScnObjectInfo[] ReadRetainedObjects(ScnFile authored,
            NativeArchiveQuerySnapshot archive, IReadOnlyCollection<int> excludedObjectIds = null)
        {
            if (TryReadRetainedObjects(authored, archive, out ScnObjectInfo[] retained, out NativeGhostArchiveReplayFailure failure,
                excludedObjectIds))
                return retained;
            throw new NotSupportedException(FailureMessage(failure));
        }

        internal static ScnObjectInfo[] ReadLegacyInitialObjects(ScnFile authored)
        {
            RequireGhostScene(authored);
            return authored.ObjectInfos.Where(info => (int)info.Type is 57 or 58).Select(NativeObjectInfo.Copy).ToArray();
        }

        internal static bool TryReadRetainedObjects(ScnFile authored, NativeArchiveQuerySnapshot archive,
            out ScnObjectInfo[] retained, out NativeGhostArchiveReplayFailure failure,
            IReadOnlyCollection<int> excludedObjectIds = null)
        {
            retained = Array.Empty<ScnObjectInfo>();
            failure = NativeGhostArchiveReplayFailure.None;
            RequireGhostScene(authored);
            if (archive != null && !archive.IsValid())
                throw new ArgumentException("Invalid native archive history.", nameof(archive));
            NativeArchiveQueryScene saved = archive?.Scenes.FirstOrDefault(scene =>
                NativeArchiveQueryNames.Matches(scene.City, authored.SceneInfo.CityName) &&
                NativeArchiveQueryNames.Matches(scene.Room, authored.SceneInfo.SceneName));
            if (saved == null && archive?.MissingScenesKnownAbsent != true)
            {
                failure = NativeGhostArchiveReplayFailure.MissingHistory;
                return false;
            }

            ScnObjectInfo[] objects = authored.ObjectInfos.Select(NativeObjectInfo.Copy).ToArray();
            float[] renderHeights = objects.Select(info => info.GameBoxPosition.Y).ToArray();
            if (saved != null)
            {
                foreach (NativeArchiveQueryRecord record in saved.Records)
                {
                    if (excludedObjectIds?.Contains((int)record.Id) == true)
                        continue;
                    int allocation = Array.FindIndex(objects, info => info.Id == record.Id);
                    if (allocation < 0 || !CopiesInfo(objects[allocation], authored.SceneInfo.CityName))
                        continue;
                    if (record.CompleteInfo is not { } info)
                    {
                        if (record.Type is >= 60 and <= 68)
                        {
                            // A bought object's other Info fields cannot reach
                            // the retained57/58 result: these live types have no
                            // pre-copy early gate and Begin destroys them. Keep
                            // their ordered type overwrite, including duplicate
                            // fixed IDs, without inventing a complete saved Info.
                            ScnObjectInfo discarded = objects[allocation];
                            discarded.Type = (Core.Contract.Enums.SceneObjectType)record.Type;
                            discarded.SwitchState = record.Switch;
                            objects[allocation] = discarded;
                            continue;
                        }
                        failure = NativeGhostArchiveReplayFailure.MissingObjectInfo;
                        return false;
                    }
                    // Archive.ReadScene visits every record in order. It finds
                    // the first live ID each time, then OnLoad copies full Info
                    // without a saved/live type equality gate. Query lookup is
                    // a separate first-record consumer and cannot be used here.
                    objects[allocation] = NativeObjectInfo.Copy(info);
                    if ((int)info.Type == 22 && !TryReplayPlatform(objects, renderHeights, allocation, record.SubState,
                        archive, authored.SceneInfo.CityName, out failure))
                        return false;
                    if (objects[allocation].ScriptMoved != 0)
                        renderHeights[allocation] = objects[allocation].GameBoxPosition.Y;
                }
            }

            // Preserve current allocation order and every Info field. A later
            // purchased duplicate can change a fixed ID to type60..68 before
            // Begin retains57/58; such a fixed allocation must disappear.
            retained = objects.Where(info => (int)info.Type is 57 or 58).ToArray();
            return true;
        }

        private static void RequireGhostScene(ScnFile authored)
        {
            if (authored == null || !authored.SceneInfo.Is("y01", "1"))
                throw new ArgumentException("CG archive replay requires the actual y01/1 scene.", nameof(authored));
        }

        private static string FailureMessage(NativeGhostArchiveReplayFailure failure) => failure switch
        {
            NativeGhostArchiveReplayFailure.MissingHistory => "This older save has no qualified initial CG archive history.",
            NativeGhostArchiveReplayFailure.MissingObjectInfo => "The saved CG query projection has no complete object Info for replay.",
            NativeGhostArchiveReplayFailure.MissingPlatformState => "CG platform replay requires the original raw Sub.state.",
            NativeGhostArchiveReplayFailure.MissingDependencyHistory => "CG dependent platform requires qualified archived switch history.",
            _ => "The CG archive replay qualification is unavailable.",
        };

        private static bool TryReplayPlatform(ScnObjectInfo[] objects, float[] renderHeights, int allocation,
            byte? subState, NativeArchiveQuerySnapshot archive, string city, out NativeGhostArchiveReplayFailure failure)
        {
            failure = NativeGhostArchiveReplayFailure.None;
            ScnObjectInfo info = objects[allocation];
            bool dependent = info.DependentSceneName is { Length: > 0 } && info.DependentSceneName[0] != '\0' &&
                info.DependentObjectId != byte.MaxValue;
            byte dependencySwitch = 0;
            if (dependent && !TryReadDependencySwitch(archive, city, info.DependentSceneName,
                info.DependentObjectId, out dependencySwitch))
            {
                failure = NativeGhostArchiveReplayFailure.MissingDependencyHistory;
                return false;
            }
            if (!dependent)
            {
                if (!subState.HasValue)
                {
                    failure = NativeGhostArchiveReplayFailure.MissingPlatformState;
                    return false;
                }
                if (subState.Value != 2)
                    return true;
                // A42F73A restores renderY first, without changing this
                // platform's own Info.posY; MoveTouched then writes the carried
                // object's renderY AND Info.posY. The generic flag tail is later.
                renderHeights[allocation] = info.GetParameterValue(0);
                info.IsNonBlocking = 1;
                if (info.GetParameterValue(1) != 0f)
                    info.LayerIndex = 1;
                objects[allocation] = info;
            }
            else if (dependencySwitch != 0)
            {
                // MoveTouched42ED3C also updates the dependent platform's own
                // Info.posY, unlike the nondependent OnLoad state2 branch.
                renderHeights[allocation] = info.GetParameterValue(0);
                info.GameBoxPosition.Y = renderHeights[allocation];
                info.IsNonBlocking = 1;
                if (info.GetParameterValue(1) != 0f)
                    info.LayerIndex = 1;
                objects[allocation] = info;
            }

            int converted = Convert.ToInt32(info.GetParameterValue(2));
            ushort id = unchecked((ushort)converted);
            int carried = Array.FindIndex(objects, candidate => candidate.Id == id);
            if (carried < 0)
                return true;
            ScnObjectInfo attached = objects[carried];
            attached.GameBoxPosition.Y = renderHeights[allocation];
            attached.LayerIndex = objects[allocation].LayerIndex;
            objects[carried] = attached;
            renderHeights[carried] = renderHeights[allocation];
            return true;
        }

        private static bool TryReadDependencySwitch(NativeArchiveQuerySnapshot archive, string city, string room, byte id, out byte state)
        {
            state = 0;
            NativeArchiveQueryScene scene = archive.Scenes.FirstOrDefault(candidate =>
                NativeArchiveQueryNames.Matches(candidate.City, city) && NativeArchiveQueryNames.Matches(candidate.Room, room));
            if (scene != null)
            {
                state = scene.Records.FirstOrDefault(record => record.Id == id)?.Switch ?? 0;
                return true;
            }
            return archive.MissingScenesKnownAbsent;
        }

        private static bool CopiesInfo(ScnObjectInfo current, string city)
        {
            // A OnLoad42EF30..42F0FF early-return predicates inspect the live
            // pre-copy type. The type-specific branches after the copy do not
            // change type/ID/these predicate fields. Only final57/58 Info is
            // observed after the immediate CG retain/recreate boundary.
            switch ((int)current.Type)
            {
                case 23:
                    float parameter = current.GetParameterValue(2);
                    return parameter != 2f && !float.IsNaN(parameter);
                case 11:
                    return current.ScriptId == 0 && !NativeArchiveQueryNames.Matches(city, "m02") &&
                        current.GetParameterValue(0) > 0f;
                case 25:
                    return current.GetParameterValue(0) > 0f;
                default:
                    return true;
            }
        }
    }
}
#endif

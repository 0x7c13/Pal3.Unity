// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using SceneObjects;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        internal static readonly (string City, string Room, int Id) DivineTreeMaster = ("m16", "4", 22);

#if PAL3
        internal bool IsFlowerMaster(in ScnObjectInfo info) => info.Parameters[2] == 1 &&
            info.Id == DivineTreeMaster.Id && _scene.Is(DivineTreeMaster.City, DivineTreeMaster.Room);

        internal FloorType? SubmergedFloor => _scene.IsCity("m09") ? FloorType.Soil : null;

        // The third tomb chamber labels its one-use bridge plate as unlimited.
        // Apply only when the step has committed, never on activation or replay.
        internal byte? GravitySwitchUses(in ScnObjectInfo info) =>
            _scene.Is("m24", "3") && info.Id == 8 && info.Times == SceneObject.INFINITE_TIMES_COUNT &&
            info.ScriptId == ScriptConstants.InvalidScriptId && string.Equals(info.Name, "wz05.cvd", StringComparison.OrdinalIgnoreCase)
                ? (byte)1 : null;

        internal bool UseSnowballs => _scene.IsCity("m22");

        // The quay's side triggers still reference the daytime ferry.
        internal uint? TriggerScript(in ScnObjectInfo info) =>
            _scene.Is("q01", "ba") && info.Id is 53 or 54 or 56 && info.ScriptId == 287 ? 313u : null;

        // Only the save-point end of the log has a trigger. Keep the ends
        // separate so the isolated tile (91, 40) cannot become a landing.
        internal Core.Primitives.GameBoxRect? AdditionalJumpArea(in ScnObjectInfo info) =>
            _scene.Is("m10", "2") && info.Id == 37 && info.LayerIndex == 1
                ? new Core.Primitives.GameBoxRect(87, 37, 96, 39) : null;

        // NAV fitting shrinks these panels to posts. Leave M17/6 #3 fitted
        // so that the exit at x=212 remains open.
        internal bool UseFullPanel(in ScnObjectInfo info) =>
            (_scene.Is("m17", "4") && info.Id == 1 || _scene.Is("m17", "6") && info.Id is 5 or 6) &&
            info.Name.Equals("_f1.cvd", StringComparison.OrdinalIgnoreCase) ||
            _scene.Is("m09", "2") && info.Id == 15 && info.Name.Equals("_b.cvd", StringComparison.OrdinalIgnoreCase);

        internal bool OpensOwnDoor(in ScnObjectInfo info) =>
            _scene.Is("m17", "3") && (info.Id, info.ScriptId) is (3, 500) or (4, 501);
#elif PAL3A
        internal bool FreezeForTransition(uint scriptId) => scriptId == 1402 && _scene.Is("m14", "4");

        internal bool FollowChainAxis => _scene.Is("m01", "2");

        internal bool FrontFacingLever(string name) => _scene.Is("m05", "1") &&
            string.Equals(name, "_b.cvd", StringComparison.OrdinalIgnoreCase);

        internal bool IsDropGate(string name) => _scene.IsCity("m18") &&
            string.Equals(name, "_c.cvd", StringComparison.OrdinalIgnoreCase);

        internal bool FinishExitDoor(int id) => id is 1 or 3 && _scene.Is("m20", "1");

        // Use the base of the ice clusters, not the tips or the narrow NAV rows.
        internal (Vector2 Center, Vector2 Size)? ToggleFootprint(string name) =>
            _scene.Is("m15", "2") && name.Equals("_c.cvd", StringComparison.OrdinalIgnoreCase)
                ? (new Vector2(.65f, -.265f), new Vector2(4.5f, 4.35f)) : null;

        internal bool UseFullTogglePanel => IsFourthTowerFloor || _scene.Is("m11", "5") || _scene.Is("m11", "7");

        internal float? ToggleDelay => _scene.Is("m06", "2") ? 1f : null;

        // The fire chest faces a NAV margin. The water chest faces a slope.
        internal bool AllowAlternateChestApproach(int id, Tilemap tiles, Vector2Int front, int layer,
            bool heightReachable, bool frontClear) =>
            id == 12 && _scene.Is("m18", "1") && tiles.TryGetTile(front, layer, out var margin) &&
            margin.DistanceToNearestObstacle == 1 ||
            id == 9 && _scene.Is("m18", "3") && !heightReachable && frontClear;

        // The only aisle ends 3.054 units from this chest.
        internal bool InspectChestFromCorner(int id, Vector2Int from, float distance) =>
            id == 4 && _scene.Is("q04", "wnn08y") && from == new Vector2Int(30, 9) && distance <= 3.4f;
#endif
    }
}

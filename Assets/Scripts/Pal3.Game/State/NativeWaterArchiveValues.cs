// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using Core.DataReader.Scn;

    internal static class NativeWaterArchiveValues
    {
        internal static SceneObjectStateOverride Read(NativeArchiveQueryLedger archive, ScnSceneInfo scene, byte id)
        {
            NativeArchiveQueryResult result = archive.Lookup(scene.CityName, scene.SceneName, id);
            if (result.Status == NativeArchiveQueryStatus.Absent)
                return null;
            if (result.Status == NativeArchiveQueryStatus.Unknown)
                throw new NotSupportedException($"Native water archive history is unknown for {scene.CityName}/{scene.SceneName}.");
            if (result.Record.Type != 53 || result.Record.RuntimeRecord == null)
                throw new NotSupportedException("The published water archive lacks a qualified full type53 record.");
            return result.Record.RuntimeRecord.ToWaterOverride();
        }
    }
}
#endif

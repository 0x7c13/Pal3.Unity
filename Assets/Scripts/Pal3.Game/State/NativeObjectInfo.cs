// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Buffers.Binary;
    using System.Linq;
    using Core.DataReader;
    using Core.DataReader.Scn;

    internal static class NativeObjectInfo
    {
        internal static ScnObjectInfo Copy(ScnObjectInfo info)
        {
            info.Parameters = info.Parameters?.ToArray();
            info.RawParameters = info.RawParameters?.ToArray();
            info.Reserved = info.Reserved?.ToArray();
            info.Path.GameBoxWaypoints = info.Path.GameBoxWaypoints?.ToArray();
            return info;
        }

        // Decode all scalar/array fields with the real Core SCN reader and
        // caller's game codepage. No saved-type qualification or query lookup.
        internal static ScnObjectInfo Read(ReadOnlySpan<byte> record, int codepage)
        {
            if (record.Length < 0x25c)
                throw new System.IO.InvalidDataException("Truncated native object Info.");
            byte[] wrapper = new byte[150 + 0x25c];
            wrapper[0] = (byte)'S';
            wrapper[1] = (byte)'C';
            wrapper[2] = (byte)'N';
            BinaryPrimitives.WriteInt16LittleEndian(wrapper.AsSpan(12), 1);
            BinaryPrimitives.WriteInt32LittleEndian(wrapper.AsSpan(8), 150);
            BinaryPrimitives.WriteInt32LittleEndian(wrapper.AsSpan(14), 150);
            record[..0x25c].CopyTo(wrapper.AsSpan(150));
            using var reader = new SafeBinaryReader(wrapper);
            return new ScnFileReader().Read(reader, codepage).ObjectInfos[0];
        }
    }
}
#endif

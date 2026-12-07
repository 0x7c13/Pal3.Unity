// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Mv3
{
    /// <summary>Reads validated timing, events and mesh bounds. The result has no rendering geometry.</summary>
    public sealed class Mv3MetadataReader
    {
        public Mv3File Read(byte[] data, int codepage)
        {
            // This explicit entry point must not join the full-resource reader registry.
#if ENABLE_IL2CPP || UNITY_EDITOR
            using IBinaryReader reader = new UnsafeBinaryReader(data);
#else
            using IBinaryReader reader = new SafeBinaryReader(data);
#endif
            return Read(reader, codepage);
        }

        public Mv3File Read(IBinaryReader reader, int codepage) =>
            new Mv3FileReader().Read(reader, codepage, metadataOnly: true);
    }
}

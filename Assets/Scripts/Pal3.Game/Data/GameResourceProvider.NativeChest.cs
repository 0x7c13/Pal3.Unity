// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Data
{
    using System;
    using Core.DataReader.Scn;
    using State;

    public sealed partial class GameResourceProvider
    {
        internal byte[] ReadNativeChestModelBytes(string path) => _fileSystem.ReadAllBytes(path);

        internal ScnObjectInfo DecodeNativeObjectInfo(ReadOnlySpan<byte> record) => NativeObjectInfo.Read(record, _codepage);
    }
}
#endif

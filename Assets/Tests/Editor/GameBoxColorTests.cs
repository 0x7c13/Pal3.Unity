// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System.IO;
    using DataReader;
    using DataReader.Pol;
    using NUnit.Framework;
    using Primitives;

    public sealed class GameBoxColorTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void PackedModelColorsLeaveGenericRgbaReadsUnchanged(bool fast)
        {
            byte[] bytes = { 0x10, 0x20, 0xe0, 0x80, 7, 7, 7, 0 };
            using IBinaryReader reader = ProtocolTestData.Reader(bytes, fast);
            Assert.That(reader.ReadGameBoxColor32(), Is.EqualTo(new Color32(0xe0, 0x20, 0x10, 0x80)));
            Assert.That(reader.Position, Is.EqualTo(4));
            Assert.That(reader.ReadGameBoxColor32(), Is.EqualTo(new Color32(7, 7, 7, 0)));
            reader.Seek(0, SeekOrigin.Begin);
            Assert.That(reader.ReadColor32s(2), Is.EqualTo(new[] { new Color32(0x10, 0x20, 0xe0, 0x80), new Color32(7, 7, 7, 0) }));
            reader.Seek(-3, SeekOrigin.End);
            Assert.Throws<EndOfStreamException>(() => reader.ReadGameBoxColor32());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PolDecodesBothPackedVertexChannels(bool fast)
        {
            byte[] bytes = ProtocolTestData.Build(w =>
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("POLY"));
                w.Write(100);
                w.Write(1);
                w.Write(new byte[52 + 24]); // Node description and mesh bounds.
                w.Write(GameBoxVertexType.XYZ | GameBoxVertexType.Diffuse | GameBoxVertexType.Specular);
                w.Write(1);
                w.Write(new byte[12]);
                w.Write(new byte[] { 16, 32, 224, 128, 77, 55, 33, 11 });
                w.Write(0);
            });
            using IBinaryReader reader = ProtocolTestData.Reader(bytes, fast);
            var vertex = new PolFileReader().Read(reader, 936).Meshes[0].VertexInfo;
            Assert.That(vertex.DiffuseColors[0], Is.EqualTo(new Color32(224, 32, 16, 128)));
            Assert.That(vertex.SpecularColors[0], Is.EqualTo(new Color32(33, 55, 77, 11)));
            Assert.That(reader.Position, Is.EqualTo(bytes.Length));
        }
    }
}

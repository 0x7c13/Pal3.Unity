// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System.IO;
    using System.Linq;
    using System.Text;
    using DataReader;
    using DataReader.Ini;
    using DataReader.Txt;
    using Newtonsoft.Json;
    using NUnit.Framework;

    public sealed class TextReaderStreamTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void TextReadersConsumeOnlyTheRemainingBytesAndLeaveTheCallerOpen(int kind)
        {
            switch (kind)
            {
                case 0:
                    Check(new MovConfigFileReader(), "[actor]\nmesh=actor.pol\nmaterial=actor.mat\neffect=default.gbf\n[action_0]\nname=繁體\nfile=stand.mov\n");
                    break;
                case 1:
                    Check(new Mv3ConfigFileReader(), "[action_0]\nname=繁體\nfile=stand.mv3\n");
                    break;
                case 2:
                    Check(new CombatConfigFileReader(), "[Level]\n" + string.Join("\n", Enumerable.Range(1, 99).Select(level => level + "=" + level * 100)) + "\n");
                    break;
                case 3:
                    Check(new CombatCameraConfigFileReader(), "[DefaultCam0]\nx=1.25\ny=2\nz=3\nyaw=0\npitch=-.5\nroll=0\n");
                    break;
                case 4:
                    Check(new CombatScnFileReader(), "test$0&\nBEGIN,m01\nDefault$test&\nEND\n");
                    break;
                case 5:
                    Check(new TaskDefinitionFileReader(), "tname$001&\ntitle$繁體&\ninfo$內容&\ntype$0&\nlast$1&\n#\n");
                    break;
            }
        }

        private static void Check<T>(IFileReader<T> parser, string text)
        {
            const int codepage = 950;
            byte[] bytes = Encoding.GetEncoding(codepage).GetBytes(text);
            byte[] prefix = Encoding.ASCII.GetBytes("This is not part of the text file.");
            using var reader = new SafeBinaryReader(prefix.Concat(bytes).ToArray());
            reader.Seek(prefix.Length, SeekOrigin.Begin);
            T parsed = parser.Read(reader, codepage);
            Assert.That(JsonConvert.SerializeObject(parsed), Is.EqualTo(JsonConvert.SerializeObject(parser.Read(bytes, codepage))));
            Assert.That(reader.Position, Is.EqualTo(reader.Length));
            reader.Seek(0, SeekOrigin.Begin);
            Assert.That(reader.ReadByte(), Is.EqualTo(prefix[0]), "The reader belongs to the caller.");
        }
    }
}

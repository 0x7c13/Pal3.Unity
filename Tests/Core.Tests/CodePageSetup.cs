// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System.Text;
    using NUnit.Framework;

    [SetUpFixture]
    public sealed class CodePageSetup
    {
        [OneTimeSetUp]
        public void RegisterLegacyChineseEncodings()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }
}

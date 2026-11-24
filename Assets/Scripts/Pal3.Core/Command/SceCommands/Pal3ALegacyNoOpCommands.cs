// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(101, "外传原版空处理入口 101")]
    public sealed class LegacyNoOp101Command : ICommand
    {
        public LegacyNoOp101Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(103, "外传原版空处理入口 103")]
    public sealed class LegacyNoOp103Command : ICommand
    {
        public LegacyNoOp103Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(104, "外传原版空处理入口 104")]
    public sealed class LegacyNoOp104Command : ICommand
    {
        public LegacyNoOp104Command()
        {
        }
    }

    [SceCommand(105, "外传原版空处理入口 105")]
    public sealed class LegacyNoOp105Command : ICommand
    {
        public LegacyNoOp105Command()
        {
        }
    }

    [SceCommand(106, "外传原版空处理入口 106")]
    public sealed class LegacyNoOp106Command : ICommand
    {
        public LegacyNoOp106Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(107, "外传原版空处理入口 107")]
    public sealed class LegacyNoOp107Command : ICommand
    {
        public LegacyNoOp107Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(108, "外传原版空处理入口 108")]
    public sealed class LegacyNoOp108Command : ICommand
    {
        public LegacyNoOp108Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(120, "外传原版空处理入口 120")]
    public sealed class LegacyNoOp120Command : ICommand
    {
        public LegacyNoOp120Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(121, "外传原版空处理入口 121")]
    public sealed class LegacyNoOp121Command : ICommand
    {
        public LegacyNoOp121Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(122, "外传原版空处理入口 122")]
    public sealed class LegacyNoOp122Command : ICommand
    {
        public LegacyNoOp122Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(123, "外传原版空处理入口 123")]
    public sealed class LegacyNoOp123Command : ICommand
    {
        public LegacyNoOp123Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

    [SceCommand(127, "外传原版空处理入口 127")]
    public sealed class LegacyNoOp127Command : ICommand
    {
        public LegacyNoOp127Command(int value1, int value2)
        {
            Value1 = value1;
            Value2 = value2;
        }

        public int Value1
        {
            get;
        }

        public int Value2
        {
            get;
        }
    }

    [SceCommand(129, "外传原版空处理入口 129")]
    public sealed class LegacyNoOp129Command : ICommand
    {
        public LegacyNoOp129Command(int value1)
        {
            Value1 = value1;
        }

        public int Value1
        {
            get;
        }
    }

}
#endif

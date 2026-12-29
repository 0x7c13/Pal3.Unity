// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using UnityEngine.InputSystem;

    public abstract partial class PlayTestBase
    {
        private protected sealed class MiniGameDebugDevicesScope : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();

            internal readonly Keyboard Keyboard = CreateTestDevice<Keyboard>();
            internal readonly Gamepad Gamepad = CreateTestDevice<Gamepad>();
            internal readonly Mouse Mouse = CreateTestDevice<Mouse>();

            public void Dispose() => _input.Dispose();
        }
    }
}

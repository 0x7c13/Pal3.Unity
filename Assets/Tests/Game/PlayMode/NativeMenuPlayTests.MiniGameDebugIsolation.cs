// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using NUnit.Framework;
    using Script;
    using Settings;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MiniGameHidesDebugHeaderUntilExitWithoutChangingSettings()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var info = Get<UI.InformationManager>();
            var debug = (UnityEngine.UIElements.Label)Field(info, "_debugInfo");
            bool enabled = settings.IsDebugInfoEnabled;
            bool detailed = settings.IsDebugInfoDetailed;
#if PAL3
            var sailing = Get<SailingMiniGame>();
#elif PAL3A
            using var scope = new TitleGhostScope();
#endif
            try
            {
                settings.IsDebugInfoDetailed = false;
                settings.IsDebugInfoEnabled = true;
                info.Update(0f);
                Assert.That(debug.visible, Is.True);
#if PAL3
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(Get<ScriptManager>(), "ClearScripts");
                sailing.Update(0f);
#elif PAL3A
                OpenTitleGhost(0);
#endif
                info.Update(0f);
                Assert.That(debug.visible, Is.False);
                Assert.That(settings.IsDebugInfoEnabled, Is.True);
                Assert.That(info.TryGetCompactDebugInfoScreenRect(out _), Is.False);
                settings.IsDebugInfoEnabled = false;
                settings.IsDebugInfoEnabled = true;
                info.Update(0f);
                Assert.That(debug.visible, Is.False);
#if PAL3
                Call(sailing, "Stop");
#elif PAL3A
                Get<MiniGameHost>().Current.Dispose();
#endif
                info.Update(0f);
                Assert.That(debug.visible, Is.True);
            }
            finally
            {
#if PAL3
                Call(sailing, "Stop");
                Call(Get<ScriptManager>(), "ClearScripts");
#elif PAL3A
                Get<MiniGameHost>().Current?.Dispose();
#endif
                settings.IsDebugInfoDetailed = detailed;
                settings.IsDebugInfoEnabled = enabled;
                info.Update(0f);
            }
        }

        private sealed class MiniGameDebugDevicesScope : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();

            internal readonly Keyboard Keyboard = CreateTestDevice<Keyboard>();
            internal readonly Gamepad Gamepad = CreateTestDevice<Gamepad>();
            internal readonly Mouse Mouse = CreateTestDevice<Mouse>();

            public void Dispose() => _input.Dispose();
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using Constants;
    using Data;
    using UI;
    using Engine.Services;
    using NUnit.Framework;
    using Settings;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator GameDataLocationRestartReloadsPreferredOverrideAheadOfLegacyPath()
        {
            using var restart = new GameRestartScope();
            string brokenLegacyPath = Path.Combine(
                Path.GetTempPath(),
                "Pal3BrokenLegacyRoot_" + Guid.NewGuid().ToString("N"));
            PlayerPrefs.SetString(nameof(GameSettings.GameDataFolderPath), brokenLegacyPath);
            PlayerPrefs.Save();

            yield return RestartGameThroughNotices();
            yield return null;
            yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?
                .GetAllRegisteredServices().OfType<MainMenu>().FirstOrDefault()?.IsOpen == true,
                "restarted Game scene initialized from preferred override");

            MuteQaVideoPlayback();

            GameSettings reloadedSettings = Get<GameSettings>();
            reloadedSettings.MusicVolume = 0f;
            reloadedSettings.SfxVolume = 0f;
            GameResourceProvider reloadedResources = Get<GameResourceProvider>();
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedResources.DataRoot, restart.DataRoot), Is.True);
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedSettings.EffectiveGameDataFolderPath, restart.DataRoot), Is.True);
            Assert.That(reloadedSettings.AreSameDirectoryPath(reloadedSettings.PreferredGameDataFolderPath, restart.DataRoot), Is.True);
            AssertQaAudioMuted();
        }
    }
}

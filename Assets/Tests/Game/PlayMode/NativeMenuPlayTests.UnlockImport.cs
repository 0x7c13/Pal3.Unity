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
    using System.Reflection;
    using System.Threading.Tasks;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class UnlockPreferences : IDisposable
        {
            private readonly string[] _keys;
            private readonly bool[] _existed;
            private readonly int[] _values;

            internal UnlockPreferences()
            {
                string prefix = (string)Field(Get<GameSettings>().Progress, "_prefix");
                var slots = (Array)typeof(MainMenu).GetField("NativeGalleryMovieSlots", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                var movies = slots.Cast<object>().Select(slot => prefix + slot.GetType().GetField("Key").GetValue(slot));
#if PAL3
                var mini = Enumerable.Range(1, 3).Select(id => prefix.Replace(".Movie.", ".MiniGame.") + id);
#elif PAL3A
                var mini = Array.Empty<string>();
#endif
                _keys = movies.Concat(mini).Distinct().ToArray();
                _existed = _keys.Select(PlayerPrefs.HasKey).ToArray();
                _values = _keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
                foreach (string key in _keys)
                    PlayerPrefs.DeleteKey(key);
            }

            public void Dispose()
            {
                for (int i = 0; i < _keys.Length; i++)
                    if (_existed[i])
                        PlayerPrefs.SetInt(_keys[i], _values[i]);
                    else
                        PlayerPrefs.DeleteKey(_keys[i]);
                PlayerPrefs.Save();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnlockImportUsesTheRealPickerRejectsMalformedDataAndMonotonicallyMerges()
        {
            yield return BootAndEnter();
            using var preferences = new UnlockPreferences();
            var menu = Get<MainMenu>();
            var progress = Get<GameSettings>().Progress;
            progress.MarkMovie("END");
#if PAL3
            const string imported = "1A";
#elif PAL3A
            const string imported = "1C";
#endif
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "UnlockImport-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(folder);
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                Call(menu, "ShowNativeGallery");
                yield return null;
                var address = Get<SceneManager>().CurrentSceneAddress;
                var canvas = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
                foreach (bool valid in new[] { false, true })
                {
                    string path = Path.Combine(folder, valid ? "registry.txt" : "broken.reg");
                    string key = @"SOFTWARE\SOFTSTAR\" + GameSaveSnapshot.CurrentGame + "_MOVIE";
                    string text = valid ? key + " MOVIE_A 00000002\n" :
                        "Windows Registry Editor Version 5.00\n[HKEY_LOCAL_MACHINE\\" + key + "]\n\"MOVIE_A\"=dword:2\n\"MOVIE_A\"=dword:invalid";
#if PAL3
                    if (valid)
                        text += @"SOFTWARE\SOFTSTAR\PAL3_S_GAME S_GAME_B 00000001";
#endif
                    File.WriteAllText(path, text);
                    yield return Activate(ButtonFor("导入原版记录"), "mouse");
                    Assert.That(FileBrowser.IsOpen, Is.True);
                    Assert.That(canvas.interactable, Is.False);
                    object browser = typeof(FileBrowser).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                    browser.GetType().GetProperty("CurrentPath", Members).SetValue(browser, folder);
                    ((InputField)Field(browser, "filenameInputField")).text = Path.GetFileName(path);
                    yield return null;
                    yield return Activate(((Button[])Field(browser, "allButtons"))[0], "mouse");
                    yield return Wait(() => Field(menu, "_releaseOriginalSaveReadMenu") == null, "unlock record read and menu release");
                    Assert.That(FileBrowser.IsOpen, Is.False);
                    Assert.That(canvas.interactable, Is.True);
                    Assert.That(progress.IsMovieUnlocked(imported), Is.EqualTo(valid));
                    Assert.That(progress.IsMovieUnlocked("END"), Is.True, "An import must not revoke existing records.");
                    Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address), "Importing records does not restore a game slot.");
#if PAL3
                    Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.EqualTo(valid));
#endif
                    Assert.That((bool)Field(menu, "_nativeGalleryVideoActive"), Is.False, "Import never starts a movie.");
                }
                Assert.That(new GlobalProgress(new Engine.Utilities.PlayerPrefsStore()).IsMovieUnlocked(imported), Is.True);
                Capture(View(), "UnlockImport-merged");
            }
            finally
            {
                menu.HideMenu();
                InputSystem.RemoveDevice(mouse);
                Directory.Delete(folder, true);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnlockImportLateReadCannotPublishOrCloseANewerPicker()
        {
            yield return BootAndEnter();
            using var preferences = new UnlockPreferences();
            var menu = Get<MainMenu>();
            var result = new TaskCompletionSource<(byte[] Data, Exception Error)>();
            byte[] data = System.Text.Encoding.UTF8.GetBytes(@"SOFTWARE\SOFTSTAR\" +
                GameSaveSnapshot.CurrentGame + "_MOVIE MOVIE_A 00000002");
#if PAL3
            const string imported = "1A";
#elif PAL3A
            const string imported = "1C";
#endif
            try
            {
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                Call(menu, "ShowNativeGallery");
                Call(menu, "ShowOriginalUnlockRecordPicker");
                var previousRelease = (Action<bool>)Field(menu, "_releaseOriginalSaveReadMenu");
                bool OwnsPreviousPicker() => ReferenceEquals(Field(menu, "_releaseOriginalSaveReadMenu"), previousRelease) && menu.IsOpen;
                // Control only the read completion time. The production reader
                // continuation and actual menu leases handle the delayed result.
                var continuation = (IEnumerator)Call(menu, "FinishOriginalUnlockRead", result.Task,
                    (Func<bool>)OwnsPreviousPicker, previousRelease);
                Pal3.Instance.StartCoroutine(continuation);
                yield return null;
                menu.HideMenu();
                Call(menu, "ShowNativeGallery");
                Call(menu, "ShowOriginalUnlockRecordPicker");
                object currentRelease = Field(menu, "_releaseOriginalSaveReadMenu");
                Assert.That(currentRelease, Is.Not.SameAs(previousRelease));
                result.SetResult((data, null));
                yield return null;
                yield return null;
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(imported), Is.False);
                Assert.That(FileBrowser.IsOpen, Is.True, "The new picker must not be closed by a stale completion.");
                Assert.That(Field(menu, "_releaseOriginalSaveReadMenu"), Is.SameAs(currentRelease));
                Assert.That(((CanvasGroup)Field(menu, "_mainMenuCanvasGroup")).interactable, Is.False,
                    "Only the new picker may restore its menu input.");
            }
            finally
            {
                menu.HideMenu();
                result.TrySetResult((data, null));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnlockImportPickerClosesOnMenuHideAndDoesNotLeaveInputLocked()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            Call(menu, "ShowNativeGallery");
            yield return null;
            Call(menu, "ShowOriginalUnlockRecordPicker");
            Assert.That(FileBrowser.IsOpen, Is.True);
            menu.HideMenu();
            Assert.That(FileBrowser.IsOpen, Is.False);
            Assert.That(Field(menu, "_releaseOriginalSaveReadMenu"), Is.Null);
            Assert.That(((CanvasGroup)Field(menu, "_mainMenuCanvasGroup")).interactable, Is.False);
            Call(menu, "ShowNativeGallery");
            yield return null;
            Assert.That(((CanvasGroup)Field(menu, "_mainMenuCanvasGroup")).interactable, Is.True);
            Assert.That(ButtonFor("导入原版记录").IsInteractable(), Is.True);
            menu.HideMenu();
        }
    }
}

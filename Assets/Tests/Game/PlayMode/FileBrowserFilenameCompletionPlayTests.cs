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
    using NUnit.Framework;
    using SimpleFileBrowser;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed class FileBrowserFilenameCompletionPlayTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator MultiSelectUnquotedTypedNamePrefersArcOverJpgAndRefusesAmbiguityOrStandaloneImage()
        {
            using var scope = new FileBrowserTestScope();
            yield return scope.EnsureReady();

            string preferredFolder = scope.CreateFolder("prefer-arc", "PAL01.arc", "pal01.jpg");
            string[] submitted = scope.SubmitTyped(
                preferredFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "pal01");
            Assert.That(submitted, Is.Not.Null);
            Assert.That(submitted.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { "PAL01.arc" }));

            string ambiguousArcFolder = scope.CreateFolder("ambiguous-arc", "pal01.arc", "pal01.bak.arc", "pal01.jpg");
            Assert.That(scope.SubmitTyped(
                ambiguousArcFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "pal01"), Is.Null);

            string wrongPrefixFolder = scope.CreateFolder("wrong-prefix", "pal01.bak.arc", "pal01.jpg");
            Assert.That(scope.SubmitTyped(
                wrongPrefixFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "pal01"), Is.Null);

            string imageOnlyFolder = scope.CreateFolder("image-only", "pal01.jpg");
            Assert.That(scope.SubmitTyped(
                imageOnlyFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "pal01"), Is.Null);

            string[] explicitImage = scope.SubmitTyped(
                imageOnlyFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "pal01.jpg");
            Assert.That(explicitImage, Is.Not.Null);
            Assert.That(explicitImage.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { "pal01.jpg" }));
        }

        [UnityTest]
        public IEnumerator MultiSelectPreservesQuotedMultipleNamesAndUnquotedWhitespace()
        {
            using var scope = new FileBrowserTestScope();
            yield return scope.EnsureReady();

            string pairFolder = scope.CreateFolder("quoted-pair", "pal01.arc", "pal01.jpg");
            string[] pair = scope.SubmitTyped(
                pairFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "\"pal01.arc\" \"pal01.jpg\"");
            Assert.That(pair, Is.Not.Null);
            Assert.That(pair.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { "pal01.arc", "pal01.jpg" }));

            string leadingSpaceFolder = scope.CreateFolder("leading-space", " pal02.arc", "pal02.arc");
            string[] spaced = scope.SubmitTyped(
                leadingSpaceFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: " pal02");
            Assert.That(spaced, Is.Not.Null);
            Assert.That(spaced.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { " pal02.arc" }));

            string plainFolder = scope.CreateFolder("plain-only", "pal03.arc");
            Assert.That(scope.SubmitTyped(
                plainFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: " pal03"), Is.Null);

            Assert.That(scope.SubmitTyped(
                plainFolder,
                new FileBrowser.Filter("原版存档和截图", ".arc", ".jpg", ".jpeg"),
                allowMultiSelection: true,
                completionExtension: ".arc",
                typedInput: "   "), Is.Null);
        }

        [UnityTest]
        public IEnumerator UnlockImportPrefersRegAndAllowsUniqueTxtFallbackWhileRefusingAmbiguity()
        {
            using var scope = new FileBrowserTestScope();
            yield return scope.EnsureReady();

            string bothFolder = scope.CreateFolder("unlock-both", "registry.reg", "registry.txt");
            string[] preferredReg = scope.SubmitTyped(
                bothFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry");
            Assert.That(preferredReg, Is.Not.Null);
            Assert.That(preferredReg.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { "registry.reg" }));

            string txtOnlyFolder = scope.CreateFolder("unlock-txt-only", "registry.txt");
            string[] fallbackTxt = scope.SubmitTyped(
                txtOnlyFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry");
            Assert.That(fallbackTxt, Is.Not.Null);
            Assert.That(fallbackTxt.Select(Path.GetFileName).ToArray(), Is.EqualTo(new[] { "registry.txt" }));

            string ambiguousTxtFolder = scope.CreateFolder("unlock-ambiguous-txt", "registry.txt", "registry.bak.txt");
            Assert.That(scope.SubmitTyped(
                ambiguousTxtFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry"), Is.Null);

            string wrongTxtPrefixFolder = scope.CreateFolder("unlock-wrong-txt-prefix", "registry.bak.txt");
            Assert.That(scope.SubmitTyped(
                wrongTxtPrefixFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry"), Is.Null);

            string ambiguousRegFolder = scope.CreateFolder("unlock-ambiguous-reg", "registry.reg", "registry.bak.reg", "registry.txt");
            Assert.That(scope.SubmitTyped(
                ambiguousRegFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry"), Is.Null);

            string unrelatedFolder = scope.CreateFolder("unlock-unrelated", "registry.png");
            Assert.That(scope.SubmitTyped(
                unrelatedFolder,
                new FileBrowser.Filter("原版解锁记录", ".reg", ".txt"),
                allowMultiSelection: false,
                completionExtension: ".reg",
                typedInput: "registry"), Is.Null);
        }

        private sealed class FileBrowserTestScope : IDisposable
        {
            private readonly string _root;
            private readonly bool _hadLastPath;
            private readonly string _previousLastPath;
            private GameObject _eventSystemObject;

            internal FileBrowserTestScope()
            {
                _root = Path.Combine(Path.GetTempPath(), "pal3-filebrowser-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_root);
                _hadLastPath = PlayerPrefs.HasKey("FBLastPath");
                _previousLastPath = _hadLastPath ? PlayerPrefs.GetString("FBLastPath") : null;
            }

            internal IEnumerator EnsureReady()
            {
                if (EventSystem.current == null)
                {
                    _eventSystemObject = new GameObject("FileBrowserCompletionTestEventSystem");
                    _eventSystemObject.AddComponent<EventSystem>();
                    _eventSystemObject.AddComponent<InputSystemUIInputModule>();
                    yield return null;
                }

                Assert.That(EventSystem.current, Is.Not.Null);
            }

            internal string CreateFolder(string name, params string[] filenames)
            {
                string folder = Path.Combine(_root, name);
                Directory.CreateDirectory(folder);
                foreach (string filename in filenames)
                {
                    File.WriteAllText(Path.Combine(folder, filename), filename);
                }

                return folder;
            }

            internal string[] SubmitTyped(
                string folder,
                FileBrowser.Filter filter,
                bool allowMultiSelection,
                string completionExtension,
                string typedInput)
            {
                string[] submitted = null;
                try
                {
                    FileBrowser.SetFilters(true, filter);
                    bool opened = FileBrowser.ShowLoadDialog(
                        paths => submitted = paths,
                        null,
                        FileBrowser.PickMode.Files,
                        allowMultiSelection: allowMultiSelection,
                        initialPath: folder);
                    Assert.That(opened, Is.True);
                    FileBrowser.FocusFileList("Tab / 肩键切换控件", filenameCompletionExtension: completionExtension);

                    FileBrowser browser = (FileBrowser)typeof(FileBrowser)
                        .GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic)
                        .GetValue(null);
                    InputField input = (InputField)typeof(FileBrowser)
                        .GetField("filenameInputField", InstanceMembers)
                        .GetValue(browser);

                    // Clear list-selection binding before entering typed text so even exact filenames exercise typed resolution.
                    input.text = string.Empty;
                    input.text = typedInput;
                    browser.OnSubmitButtonClicked();

                    if (submitted == null)
                    {
                        Assert.That(FileBrowser.IsOpen, Is.True, "Rejected input should keep the dialog open.");
                    }
                    else
                    {
                        Assert.That(FileBrowser.IsOpen, Is.False, "Accepted input should close the dialog.");
                    }

                    return submitted;
                }
                finally
                {
                    if (FileBrowser.IsOpen)
                    {
                        FileBrowser.HideDialog(invokeCancelCallback: false);
                    }
                }
            }

            public void Dispose()
            {
                if (FileBrowser.IsOpen)
                {
                    FileBrowser.HideDialog(invokeCancelCallback: false);
                }

                if (_eventSystemObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(_eventSystemObject);
                }

                if (_hadLastPath)
                {
                    PlayerPrefs.SetString("FBLastPath", _previousLastPath);
                }
                else
                {
                    PlayerPrefs.DeleteKey("FBLastPath");
                }

                PlayerPrefs.Save();

                if (Directory.Exists(_root))
                {
                    Directory.Delete(_root, true);
                }
            }
        }
    }
}

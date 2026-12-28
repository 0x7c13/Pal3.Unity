// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Data;
    using UI;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsKeepZhenwuBootsOnJingtianAndRejectOtherWearers()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            byte[] archive = File.ReadAllBytes(fixture.Stage(OriginalDocumentsArc).Single());
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            GameSaveSnapshot ReadArchive() => OriginalSaveImporter.Read(archive, resources, progress);
            const int boots = 83006;
            int shoeOffset = BitConverter.ToInt32(archive, 0x9C) + 0x20 + 0x354 + 2 * 12;
            GameSaveSnapshot original = ReadArchive();
            Assert.That(original.Items[boots], Is.EqualTo(1));
            Assert.That(progress.CanEquip(0, EquipmentSlot.Shoes, boots), Is.True);
            BitConverter.GetBytes(boots).CopyTo(archive, shoeOffset);
            GameSaveSnapshot imported = ReadArchive();
            Assert.That(imported.Progress[0].Equipment[(int)EquipmentSlot.Shoes], Is.EqualTo(boots));
            Assert.That(imported.Items[boots], Is.EqualTo(original.Items[boots]));

            // The next player record belongs to Xuejian, whose user flag is zero.
            byte[] other = (byte[])archive.Clone();
            BitConverter.GetBytes(boots).CopyTo(other, shoeOffset + 0x580);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(other, resources, progress));
            BitConverter.GetBytes(6603).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
            BitConverter.GetBytes(int.MaxValue).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsRenamedRemakeSaveIsNotANativeCompletion()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(1), Is.True);
            var store = (SaveSlotStore)Field(saves, "_slots");
            byte[] bytes = File.ReadAllBytes(store.GetSlotPath(1));
            Assert.That(saves.TryDeleteSlot(1, saves.GetSlotCardData(1).Revision, out _), Is.True);
            var archive = new OriginalArchiveBytes { Name = "PAL3A98.ARC", Data = bytes };
            var import = saves.ImportOriginalFolderAsync(new[] { archive }, saves.OriginalImportGeneration, () => true);
            yield return Wait(() => import.IsCompleted, "ordinary remake save with a native filename");
            Assert.That(import.Result.Error, Is.Null);
            Assert.That(import.Result.Imported, Is.EqualTo(1));
            Assert.That(saves.SaveSlotExists(1), Is.True);
            Assert.That(saves.SaveSlotExists(SaveManager.CompletionSaveSlotIndex), Is.False);
            yield return EditorTask(saves.OpenEditorDocumentAsync(bytes, null, archive.Name, () => true));
            AssertQaAudioMuted();
        }

#endif

#if PAL3
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3/save/pal26.arc";
#elif PAL3A
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3A/save/pal3a04.arc";
#endif

        private static string OriginalDocumentsSourceHash(string relative)
        {
            string hex = relative switch
            {
                "others/游戏存档/PAL3/save/pal26.arc" => "cfaf6e7206e98c39b0e59b63606c01da257ae8f1798e3780213dd456fc1c665b",
                "others/游戏存档/PAL3/save/pal25.arc" => "18ae7f86149325f870fcf2293ce250253ac1f0e0c019a5f0e8a3790ddcf2a2b9",
                "others/游戏存档/PAL3/save/PAL3_0026.JPG" => "cc49646460c2cf162fed9509fe291dcd82246c1cfdb6e4a474c157512270b3bd",
                "others/游戏存档/PAL3/save/PAL3_0025.JPG" => "4e0f28153280f1ae340489104ccd31388feba1e12e170fca912e420e27f3eb6e",
                "others/游戏存档/PAL3A/save/pal3a04.arc" => "b34d17505b00d20d5c9c1826f6a74297c9baae1438d7ce78719e128de547e73e",
                "others/游戏存档/PAL3A/save/pal3a05.arc" => "2d6b3d4f10dfe76eb9b761c67c728192ef8db65348af929026e57283c182e5d0",
                "others/游戏存档/PAL3A/save/PAL3_0004.JPG" => "ab530cb13b2489b2e67e4a3cd6ed361fd89a52dcd73d9dd6e89a0a0d4a2eadd8",
                "others/游戏存档/PAL3A/save/PAL3_0005.JPG" => "d82f84c988a61bff3ad5189764dfbf3274b58be10f5a08ce84c8328083ddf201",
                "others/游戏存档/PAL3A/save/pal3a98.arc" => "aaa203750f5b743f0946442e69f19eedb8f6a27b0e22c47fdf1ac16b6f4abae2",
                "PAL3 Installation/save/registry.txt" => "6e74db31775613d53fed80a5ffbe484a9e741bcac1256222fa31054ba2ecfc4b",
                _ => throw new ArgumentException("No independently pinned source: " + relative),
            };
            return string.Join("-", Enumerable.Range(0, hex.Length / 2).Select(index => hex.Substring(index * 2, 2))).ToUpperInvariant();
        }

        private sealed class OriginalDocumentsRequest : IOriginalDocumentRequest
        {
            internal OriginalDocumentSelection Result = new(OriginalDocumentStatus.Pending);
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            internal readonly ManualResetEventSlim Closed = new();
            internal Action BeforePoll;

            public OriginalDocumentSelection Poll()
            {
                var callback = BeforePoll;
                BeforePoll = null;
                callback?.Invoke();
                return Result;
            }

            public void Dispose()
            {
                Interlocked.Increment(ref _disposals);
                Closed.Set();
                // Keep actual files readable until the OUTER fixture ends, so
                // wrong late delivery cannot pass merely because they vanished.
            }
        }

        private sealed class OriginalDocumentsFixture : IDisposable, ICommandExecutor<UIDisplayNoteCommand>
        {
            private readonly MainMenu _menu = Get<MainMenu>();
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly object _factoryBefore;
            private readonly object _readerBefore;
            private readonly object _uiStyleBefore;
            private readonly GameSaveSnapshot _before;
            private readonly bool _entryPolicy;
            private readonly string _slots, _root, _backup;
            private readonly List<string> _originalSlotNames = new();
            private readonly Dictionary<string, string> _sources = new();
            private readonly List<OriginalDocumentsRequest> _opened = new();
            private readonly Queue<(OriginalDocumentKind Kind, OriginalDocumentsRequest Request)> _queue = new();
            private readonly List<string> _errors = new();
            private readonly Dictionary<string, (bool Had, int Value)> _globalBefore = new();
            private readonly UnlockPreferences _unlocks;
#if PAL3A
            private readonly NativeThreePhaseProcessState.Memento _threePhase;
#endif
            internal Func<OriginalDocumentKind, IOriginalDocumentRequest> NextOpen;
            internal int Opens;
            internal readonly List<string> Notes = new();

            public void Execute(UIDisplayNoteCommand command) => Notes.Add(command.Note);

            internal OriginalDocumentsFixture()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _factoryBefore = Field(_menu, "_openOriginalDocuments");
                _readerBefore = Field(_menu, "_readOriginalDocuments");
                _uiStyleBefore = Field(_menu, "_originalDocumentUiStyle");
                _before = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(Call(_saves, "CaptureSnapshot")));
                _entryPolicy = (bool)Field(_saves, "_keepSceneEntryObjectChanges");
#if PAL3A
                _threePhase = _states.NativeThreePhase.CaptureMemento();
#endif
                _slots = Path.GetDirectoryName(((SaveSlotStore)Field(_saves, "_slots")).GetSlotPath(1));
                _root = PlayModeTestArtifacts.CreateTempDirectory("OriginalDocumentsHost");
                _backup = Path.Combine(_root, "slot-backup");
                Directory.CreateDirectory(_backup);
                Directory.CreateDirectory(_slots);
                bool backupComplete = false;
                try
                {
                    foreach (string file in Directory.GetFiles(_slots).Where(path => Path.GetFileName(path).StartsWith("slot_", StringComparison.Ordinal)))
                    {
                        File.Copy(file, Path.Combine(_backup, Path.GetFileName(file)));
                        _originalSlotNames.Add(Path.GetFileName(file));
                    }
                    backupComplete = true; // never remove an original QA slot until ALL copies succeeded
                    foreach (string name in _originalSlotNames)
                        File.Delete(Path.Combine(_slots, name));
                    foreach (string key in new[] { "Progress." + GameSaveSnapshot.CurrentGame + ".FINISH", "Progress.PAL3A.GhostHunt.LEVEL" })
                        _globalBefore[key] = (PlayerPrefs.HasKey(key), PlayerPrefs.GetInt(key));
                    _unlocks = new UnlockPreferences();
                    SetFactory(Open);
                    Application.logMessageReceived += Record;
                    CommandExecutorRegistry<ICommand>.Instance.Register(this);
                }
                catch
                {
                    if (backupComplete)
                        RestoreSlotFiles();
                    _unlocks?.Dispose();
                    typeof(MainMenu).GetField("_openOriginalDocuments", Members).SetValue(_menu, _factoryBefore);
                    typeof(MainMenu).GetField("_readOriginalDocuments", Members).SetValue(_menu, _readerBefore);
                    typeof(MainMenu).GetField("_originalDocumentUiStyle", Members).SetValue(_menu, _uiStyleBefore);
                    if (Directory.Exists(_root))
                    {
                        Directory.Delete(_root, recursive: true);
                    }

                    throw;
                }
            }

            private IOriginalDocumentRequest Open(OriginalDocumentKind kind)
            {
                Opens++;
                IOriginalDocumentRequest result;
                if (NextOpen != null)
                {
                    var action = NextOpen;
                    NextOpen = null;
                    result = action(kind);
                }
                else
                {
                    Assert.That(_queue.Count, Is.Positive, "Every admitted request must have an explicit test backend plan.");
                    var next = _queue.Dequeue();
                    Assert.That(kind, Is.EqualTo(next.Kind));
                    result = next.Request;
                }
                if (result is OriginalDocumentsRequest request)
                    _opened.Add(request);
                return result;
            }

            internal void SetFactory(Func<OriginalDocumentKind, IOriginalDocumentRequest> value) => typeof(MainMenu)
                .GetField("_openOriginalDocuments", Members).SetValue(_menu, value);

            internal void SetReader(Func<OriginalDocumentKind, string[], OriginalDocumentBytes> value) => typeof(MainMenu)
                .GetField("_readOriginalDocuments", Members).SetValue(_menu, value);

            internal void SetAndroidUiStyle()
            {
                var field = typeof(MainMenu).GetField("_originalDocumentUiStyle", Members);
                field.SetValue(_menu, Enum.Parse(field.FieldType, "Android"));
            }

            internal void SetIosUiStyle()
            {
                var field = typeof(MainMenu).GetField("_originalDocumentUiStyle", Members);
                field.SetValue(_menu, Enum.Parse(field.FieldType, "Ios"));
            }

            internal OriginalDocumentsRequest Queue(OriginalDocumentKind kind)
            {
                var request = new OriginalDocumentsRequest();
                _queue.Enqueue((kind, request));
                return request;
            }

            internal string[] Stage(params string[] relativeSources)
            {
                string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                return relativeSources.Select(relative =>
                {
                    string expected = OriginalDocumentsSourceHash(relative);
                    string source = Path.GetFullPath(Path.Combine(Get<GameResourceProvider>().DataRoot, "..", "..", relative));
                    if (!File.Exists(source))
                    {
                        Assert.Ignore("Optional private original fixture is absent: " + source);
                    }

                    Assert.That(Hash(source), Is.EqualTo(expected), "Pin the independent original-resource oracle before staging.");
                    _sources.TryAdd(source, expected);
                    string target = Path.Combine(folder, Path.GetFileName(source));
                    File.Copy(source, target);
                    return target;
                }).ToArray();
            }

            internal string Write(string name, byte[] data)
            {
                string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, name);
                File.WriteAllBytes(path, data);
                return path;
            }

            internal string Sized(string name, int length)
            {
                string path = Write(name, Array.Empty<byte>());
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
                stream.SetLength(length);
                return path;
            }

            internal int[] ManualSlots() => Enumerable.Range(1, SaveSlotStore.ManualSlotCount)
                .Where(SaveManager.IsManualSaveSlot).Where(_saves.SaveSlotExists).ToArray();

            internal string Fingerprint() => JsonConvert.SerializeObject(new
            {
                Get<SceneManager>().CurrentSceneAddress,
                Money = Get<InventoryManager>().GetTotalMoney(),
                Slots = ManualSlots(),
#if PAL3A
                Finished = Get<GameSettings>().Progress.HasFinished,
#elif PAL3
                MiniGames = Get<GameSettings>().Progress.MiniGameUnlockMask,
#endif
                Policy = _states.Compatibility,
                Archive = _states.NativeArchiveQueries.Capture(),
                Movies = UI.Library.GalleryController.MovieKeys
                    .Distinct(StringComparer.Ordinal).ToDictionary(key => key, key => Get<GameSettings>().Progress.IsMovieUnlocked(key)),
#if PAL3A
                GhostLevel = PlayerPrefs.HasKey("Progress.PAL3A.GhostHunt.LEVEL")
                    ? (int?)PlayerPrefs.GetInt("Progress.PAL3A.GhostHunt.LEVEL") : null,
                Count = _states.NativeWater53.Value,
#endif
            });

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                try
                {
                    _menu.HideMenu();
                    Pal3.Instance.Execute(new ResetGameStateCommand()); // cancel real generation/scene owners before restoring data
                    foreach (var request in _opened)
                    {
                        Assert.That(request.Closed.Wait(TimeSpan.FromSeconds(15)), Is.True,
                            "A finite local reader must release its lease before staging cleanup.");
                        Assert.That(request.Disposals, Is.EqualTo(1));
                    }
                    Call(_saves, "RestoreProgressState", _before); // cleanup only: never used as an import oracle or a full scene restore
                    _states.RestoreOverrides(_before.World);
                    _states.RestoreMonsters(_before.Monsters);
                    _states.RestoreNativeType17Semantics(_before.NativeType17Semantics);
#if PAL3A
                    _states.NativeThreePhase.RestoreMemento(_threePhase);
#endif
                    Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(1));
                    typeof(SaveManager).GetField("_keepSceneEntryObjectChanges", Members).SetValue(_saves, _entryPolicy);
                    // Do not roll OriginalImportGeneration backwards: Reset
                    // intentionally invalidates every old asynchronous owner.
                }
                finally
                {
                    try
                    {
                        typeof(MainMenu).GetField("_openOriginalDocuments", Members).SetValue(_menu, _factoryBefore);
                        typeof(MainMenu).GetField("_readOriginalDocuments", Members).SetValue(_menu, _readerBefore);
                        typeof(MainMenu).GetField("_originalDocumentUiStyle", Members).SetValue(_menu, _uiStyleBefore);
                        RestoreSlotFiles();
                        foreach (var pair in _globalBefore)
                            if (pair.Value.Had)
                                PlayerPrefs.SetInt(pair.Key, pair.Value.Value);
                            else
                                PlayerPrefs.DeleteKey(pair.Key);
                        PlayerPrefs.Save();
                        _unlocks.Dispose();
                        foreach (var pair in _sources)
                            Assert.That(Hash(pair.Key), Is.EqualTo(pair.Value), "Original source bytes must never change.");
                        foreach (var request in _opened.Where(request => request.Disposals == 1))
                            request.Closed.Dispose();
                        if (_opened.All(request => request.Disposals == 1))
                            Directory.Delete(_root, true);
                    }
                    finally
                    {
                        Application.logMessageReceived -= Record;
                        CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    }
                    Assert.That(_errors, Is.Empty, "No unexpected native-document UI/restore error may be hidden by a passed case.");
                }
            }

            private void RestoreSlotFiles()
            {
                foreach (string path in Directory.GetFiles(_slots).Where(file => Path.GetFileName(file).StartsWith("slot_", StringComparison.Ordinal)))
                    File.Delete(path);
                foreach (string name in _originalSlotNames)
                    File.Copy(Path.Combine(_backup, name), Path.Combine(_slots, name));
            }

            private static string Hash(string path)
            {
                using var hash = SHA256.Create();
                using var stream = File.OpenRead(path);
                return BitConverter.ToString(hash.ComputeHash(stream));
            }
        }
    }
}

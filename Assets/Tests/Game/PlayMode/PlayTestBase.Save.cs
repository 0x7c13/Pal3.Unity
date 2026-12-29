// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using NUnit.Framework;
    using Newtonsoft.Json;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UI;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
#if PAL3A
        private protected sealed class CompletionSaveScope : IDisposable
        {
            private const string FinishKey = "Progress.PAL3A.FINISH";
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly Dictionary<string, byte[]> _files;
            private readonly bool _hadFinish = PlayerPrefs.HasKey(FinishKey);
            private readonly int _finish = PlayerPrefs.GetInt(FinishKey);

            internal string Path98 => Path.Combine(_directory, "slot_98.save");

            internal CompletionSaveScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_98.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
                PlayerPrefs.DeleteKey(FinishKey);
            }

            public void Dispose()
            {
                Get<MainMenu>().CloseServiceMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_98.save*"))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
                if (_hadFinish)
                    PlayerPrefs.SetInt(FinishKey, _finish);
                else
                    PlayerPrefs.DeleteKey(FinishKey);
                PlayerPrefs.Save();
            }
        }
#endif

        // Shared across partials. Construct AFTER Boot and before scene/reset
        // scopes, so its final restoration runs after those owners are closed.
        private protected sealed class LegacyCompatibilityScope : IDisposable
        {
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly LegacySaveCompatibility _compatibility;
            private readonly NativeArchiveQuerySnapshot _archive;
#if PAL3A
            private readonly int? _counter;
#endif

            internal LegacyCompatibilityScope()
            {
                _compatibility = _states.Compatibility;
                _archive = _states.NativeArchiveQueries.Capture();
#if PAL3A
                _counter = _states.NativeWater53.CaptureMemento();
#endif
            }

            public void Dispose()
            {
                _states.NativeArchiveQueries.Restore(_archive);
                _states.RestoreCompatibility(_compatibility);
#if PAL3A
                _states.NativeWater53.RestoreMemento(_counter);
#endif
            }
        }

#if PAL3
        private protected const string LegacyCheckpointTownRoom = "b";
#elif PAL3A
        private protected const string LegacyCheckpointTownRoom = "n04";
#endif

        private protected static bool LegacyCheckpointValidate(GameSaveSnapshot value) => (bool)Call(Get<SaveManager>(), "ValidateSnapshot", value);

        private protected static void LegacyCheckpointClear99(SaveSlotStore store)
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            string primary = store.GetSlotPath(99);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(primary)))
                if (Path.GetFileName(file).StartsWith(Path.GetFileName(primary), StringComparison.Ordinal))
                    File.Delete(file);
        }

        private protected sealed class LegacyCheckpointPreloadFault : IDisposable, ICommandExecutor<ScenePreLoadingNotification>
        {
            internal bool Armed;
            internal Action Fault;

            internal LegacyCheckpointPreloadFault() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePreLoadingNotification notice)
            {
                if (!Armed || !notice.NewSceneInfo.Is("q01", LegacyCheckpointTownRoom))
                    return;
                Armed = false;
                Fault?.Invoke();
                throw new IOException("Controlled legacy checkpoint preloading failure");
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private protected sealed class LegacyCheckpointLogs : IDisposable
        {
            private readonly bool _allowPreloadFault;
            private readonly List<string> _unexpected = new();
            internal int ExpectedFaults;

            internal LegacyCheckpointLogs(bool allowPreloadFault = false)
            {
                _allowPreloadFault = allowPreloadFault;
                Application.logMessageReceived += Observe;
            }

            private void Observe(string message, string stack, LogType type)
            {
                if (_allowPreloadFault && type == LogType.Warning &&
                    message.StartsWith("[SaveManager.Slots] Unable to restore saved scene:", StringComparison.Ordinal) &&
                    message.Contains("System.IO.IOException: Controlled legacy checkpoint preloading failure"))
                {
                    ExpectedFaults++;
                    return;
                }
                if (type is LogType.Error or LogType.Exception || message.Contains("Exception:"))
                    _unexpected.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Observe;
                Assert.That(_unexpected, Is.Empty, "Only the exact named, caught recovery IOException is expected.");
            }
        }

        private protected sealed class LegacyCheckpointWorldScope : IDisposable
        {
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly SavedSceneObject[] _objects;
            private readonly SavedSceneMonster[] _monsters;
            private readonly bool? _type17;
            private readonly Dictionary<ushort, int> _variables;
            private readonly int _player;
            private readonly bool _input;
#if PAL3A
            private readonly NativeThreePhaseProcessState.Memento _threePhase;
#endif

            internal LegacyCheckpointWorldScope()
            {
                _objects = _states.GetSceneObjectStateOverrides().Select(pair => new SavedSceneObject
                {
                    City = pair.Key.cityName,
                    Scene = pair.Key.sceneName,
                    Id = pair.Key.objectId,
                    State = pair.Value.Copy(),
                }).ToArray();
                _monsters = _states.CaptureMonsters().ToArray();
                _type17 = _states.NativeType17Semantics;
                _variables = Get<IUserVariableStore<ushort, int>>().ToDictionary(pair => pair.Key, pair => pair.Value);
                _player = Get<PlayerActorManager>().GetPlayerActorId();
                _input = Get<PlayerActorManager>().IsPlayerInputEnabled();
#if PAL3A
                _threePhase = _states.NativeThreePhase.CaptureMemento();
#endif
            }

            public void Dispose()
            {
                try
                {
#if PAL3A
                    Get<MiniGameHost>().Current?.Dispose();
#endif
                    Get<MainMenu>().HideMenu();
                    Get<SaveManager>().Execute(new ResetGameStateCommand());
                    Get<ScriptManager>().Execute(new ResetGameStateCommand());
#if PAL3A
                    Get<DialogueManager>().Execute(new ResetGameStateCommand());
#endif
                    Get<SceneManager>().Execute(new ResetGameStateCommand());
                }
                finally
                {
                    _states.RestoreOverrides(_objects);
                    _states.RestoreMonsters(_monsters);
                    _states.RestoreNativeType17Semantics(_type17);
#if PAL3A
                    _states.NativeThreePhase.RestoreMemento(_threePhase);
                    Get<ScriptManager>().NativeInteractions.Update();
#endif
                    ((UserVariableManager)Get<IUserVariableStore<ushort, int>>()).RestoreGlobals(_variables);
#if PAL3A
                    Get<PlayerActorManager>().Execute(ActorEnablePlayerControlCommand.ForBindingOnly(_player));
#elif PAL3
                    Get<PlayerActorManager>().Execute(new ActorEnablePlayerControlCommand(_player));
#endif
                    Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_input ? 1 : 0));
                }
            }
        }

#if PAL3A
        private protected static byte[] ArchiveImportHistory(params (string City, string Room, byte[][] Records)[] scenes)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            writer.Write(scenes.Length);
            foreach (var scene in scenes)
            {
                byte[] info = new byte[0x84];
                byte[] city = Encoding.ASCII.GetBytes(scene.City);
                byte[] room = Encoding.ASCII.GetBytes(scene.Room);
                Assert.That(city.Length, Is.LessThan(32));
                Assert.That(room.Length, Is.LessThan(32));
                Buffer.BlockCopy(city, 0, info, 0, city.Length);
                Buffer.BlockCopy(room, 0, info, 32, room.Length);
                writer.Write(info);
                writer.Write(scene.Records.Length);
                foreach (byte[] record in scene.Records)
                {
                    Assert.That(record.Length, Is.EqualTo(0x28c));
                    writer.Write(record);
                }
                writer.Write(0); // no controlled monster records
            }
            writer.Flush();
            return stream.ToArray();
        }

        private protected static string ArchiveImportSha256(byte[] bytes)
        {
            using SHA256 algorithm = SHA256.Create();
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }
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

        private protected sealed class OriginalDocumentsRequest : IOriginalDocumentRequest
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

        private protected sealed class OriginalDocumentsFixture : IDisposable, ICommandExecutor<UIDisplayNoteCommand>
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

        private protected sealed class SceneStorageSlotScope : IDisposable
        {
            private readonly string _directory;
            private readonly string _manualFile;
            private readonly Dictionary<string, (byte[] Bytes, DateTime ModifiedUtc)> _files;

            private readonly MazeSavingScope _permission;

            internal SceneStorageSlotScope(bool allowMazeSaving = false, int manualSlot = 99)
            {
                Get<SaveManager>().FlushAutoSave();
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _manualFile = $"slot_{manualSlot}.save";
                _directory = Path.Combine(Application.persistentDataPath, "Saves", GameSaveSnapshot.CurrentGame);
                Directory.CreateDirectory(_directory);
                _files = SlotFiles()
                    .ToDictionary(path => path, path => (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path)));
                foreach (string path in _files.Keys)
                    File.Delete(path);
                if (allowMazeSaving)
                    _permission = new MazeSavingScope(true);
            }

            private IEnumerable<string> SlotFiles() => Directory.GetFiles(_directory).Where(path =>
                Path.GetFileName(path).StartsWith(_manualFile, StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("auto_", StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("slot_0.save", StringComparison.Ordinal));

            public void Dispose()
            {
                _permission?.Dispose();
                Get<MainMenu>().HideMenu();
                Get<SaveManager>().FlushAutoSave();
                foreach (string path in SlotFiles())
                    File.Delete(path);
                foreach (var file in _files)
                {
                    File.WriteAllBytes(file.Key, file.Value.Bytes);
                    File.SetLastWriteTimeUtc(file.Key, file.Value.ModifiedUtc);
                }
            }
        }

        private protected sealed class MazeSavingScope : IDisposable
        {
            private readonly bool _original = Get<Settings.GameSettings>().AllowMazeSaving;

            internal MazeSavingScope(bool enabled)
            {
                SetPermission(enabled);
            }

            private static void SetPermission(bool enabled)
            {
                var settings = Get<Settings.GameSettings>();
                Assert.That(settings.TrySaveGlobalSettings(settings.IsTurnBasedCombatEnabled, settings.GameSpeed, enabled, settings.AlwaysEnableJusticeBook, out _), Is.True);
            }

            public void Dispose() => SetPermission(_original);
        }

        private protected static GameScene SceneStorageLoad(string city, string room)
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            Call(Get<ScriptManager>(), "ClearScripts");
            var layer = scene.GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.DistanceToNearestObstacle > 1);
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            return scene;
        }

        private protected static GameScene LoadMazeWithoutCombatNpcs(string city, string room)
        {
            GameScene scene = SceneStorageLoad(city, room);
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
            {
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            }

            return scene;
        }
    }
}

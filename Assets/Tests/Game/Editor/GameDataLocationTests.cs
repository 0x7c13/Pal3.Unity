// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using Constants;
    using Core.Contract.Constants;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Core.Utilities;
    using Data;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;

    public sealed class GameDataLocationTests
    {
        [Test]
        public void PreferredOverridePrecedesEmbeddedDataOnIosAndSurvivesContainerUuidRotation()
        {
            string tempRoot = EditorTestArtifacts.CreateTempDirectory("GameDataLocationIos");
            try
            {
                string streamingAssets = Path.Combine(tempRoot, "AppBundle", "Data", "Raw");
                string persistentV1 = Path.Combine(tempRoot, "Containers", "UUID-1", "Documents");
                string persistentV2 = Path.Combine(tempRoot, "Containers", "UUID-2", "Documents");
                string embeddedDir = Path.Combine(streamingAssets, GameConstants.AppName);
                string managedV1 = Path.Combine(persistentV1, GameDataLocationManager.ManagedOverridesFolderName, GameConstants.AppName, "v-20261209000000000-a1b2c3d4");
                string managedV2 = Path.Combine(persistentV2, GameDataLocationManager.ManagedOverridesFolderName, GameConstants.AppName, "v-20261209000000000-a1b2c3d4");
                Directory.CreateDirectory(Path.Combine(embeddedDir, "basedata"));
                File.WriteAllBytes(Path.Combine(embeddedDir, FileConstants.BaseDataCpkFileRelativePath), new byte[] { 1 });
                Directory.CreateDirectory(managedV1);
                Directory.CreateDirectory(managedV2);

                var store = new InMemoryKeyValueStore();
                using (var settings = new GameSettings(store, streamingAssets, persistentV1, RuntimePlatform.IPhonePlayer))
                {
                    settings.InitOrLoadSettings();
                    settings.RecordLoadedGameDataFolderPath(embeddedDir);
                    Assert.That(settings.HasEmbeddedGameData(), Is.True);
                    Assert.That(settings.HasPendingGameDataFolderChange(), Is.False);
                    Assert.That(settings.CanResetGameDataFolderToAutomatic(), Is.False);

                    settings.SetPreferredGameDataFolderPath(managedV1);
                    settings.SaveSettings();

                    Assert.That(settings.HasPendingGameDataFolderChange(), Is.True);
                    Assert.That(settings.CanResetGameDataFolderToAutomatic(), Is.True);
                    Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string stored), Is.True);
                    Assert.That(stored, Does.StartWith(GameSettings.PersistentPathPrefix),
                        "Paths inside persistentDataPath must be stored portably for iOS sandbox UUID changes.");

                    string[] locations = settings.GetGameDataFolderSearchLocations().ToArray();
                    Assert.That(settings.AreSameDirectoryPath(locations[0], managedV1), Is.True,
                        "Preferred override must be searched ahead of embedded StreamingAssets on iOS.");
                    Assert.That(settings.AreSameDirectoryPath(locations[1], embeddedDir), Is.True);
                }

                // Simulate an iOS app update rotating the container UUID from UUID-1 to UUID-2.
                using (var rotated = new GameSettings(store, streamingAssets, persistentV2, RuntimePlatform.IPhonePlayer))
                {
                    rotated.InitOrLoadSettings();
                    Assert.That(rotated.AreSameDirectoryPath(rotated.PreferredGameDataFolderPath, managedV2), Is.True);
                    string[] locations = rotated.GetGameDataFolderSearchLocations().ToArray();
                    Assert.That(rotated.AreSameDirectoryPath(locations[0], managedV2), Is.True);
                    Assert.That(rotated.AreSameDirectoryPath(locations[1], embeddedDir), Is.True);
                }

                // Reject directory traversal in stored portable tokens.
                store.Set(SettingsBase.PreferredGameDataFolderPathKey, GameSettings.PersistentPathPrefix + "../escape");
                using (var tampered = new GameSettings(store, streamingAssets, persistentV2, RuntimePlatform.IPhonePlayer))
                {
                    tampered.InitOrLoadSettings();
                    Assert.That(tampered.PreferredGameDataFolderPath, Is.Empty);
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Test]
        public void ResetToAutomaticDoesNotReuseStalePathAndFallbackPreservesPendingPreference()
        {
            string tempRoot = EditorTestArtifacts.CreateTempDirectory("GameDataLocationReset");
            try
            {
                string streamingAssets = Path.Combine(tempRoot, "StreamingAssets");
                string persistent = Path.Combine(tempRoot, "Persistent");
                string embeddedDir = Path.Combine(streamingAssets, GameConstants.AppName);
                string oldCustom = Path.Combine(tempRoot, "CustomModA");
                string offlinePreferred = Path.Combine(tempRoot, "UnpluggedDrive", "ModB");
                Directory.CreateDirectory(Path.Combine(embeddedDir, "basedata"));
                File.WriteAllBytes(Path.Combine(embeddedDir, FileConstants.BaseDataCpkFileRelativePath), new byte[] { 1 });
                Directory.CreateDirectory(oldCustom);

                var store = new InMemoryKeyValueStore();
                store.Set(nameof(GameSettings.GameDataFolderPath), oldCustom);

                using (var settings = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.OSXPlayer))
                {
                    settings.InitOrLoadSettings();
                    settings.RecordLoadedGameDataFolderPath(oldCustom);
                    Assert.That(settings.AreSameDirectoryPath(settings.EffectiveGameDataFolderPath, oldCustom), Is.True);

                    // Reset to automatic clears both PreferredGameDataFolderPath and stale GameDataFolderPath.
                    settings.ClearPreferredGameDataFolderPath();
                    settings.MusicVolume = 0.25f; // Generic settings change + save must not resurrect old path.
                    settings.SaveSettings();

                    Assert.That(settings.PreferredGameDataFolderPath, Is.Empty);
                    Assert.That(settings.GameDataFolderPath, Is.Empty);
                    Assert.That(settings.AreSameDirectoryPath(settings.EffectiveGameDataFolderPath, oldCustom), Is.True,
                        "Current session effective root remains the mounted root until restart.");
                    Assert.That(settings.HasPendingGameDataFolderChange(), Is.True);
                }

                using (var restarted = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.OSXPlayer))
                {
                    restarted.InitOrLoadSettings();
                    string[] locations = restarted.GetGameDataFolderSearchLocations().ToArray();
                    Assert.That(restarted.AreSameDirectoryPath(locations[0], embeddedDir), Is.True,
                        "After reset-to-automatic, restart must search embedded/automatic data first and never reuse stale path.");
                    Assert.That(locations.Any(path => restarted.AreSameDirectoryPath(path, oldCustom)), Is.False);

                    // Set an offline preferred path, then simulate startup falling back to embedded data.
                    restarted.SetPreferredGameDataFolderPath(offlinePreferred);
                    restarted.SaveSettings();
                }

                using (var fallback = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.OSXPlayer))
                {
                    fallback.InitOrLoadSettings();
                    fallback.RecordLoadedGameDataFolderPath(embeddedDir, fromExplicitUserSelection: false);
                    fallback.MusicVolume = 0.8f;
                    fallback.SaveSettings();

                    Assert.That(fallback.AreSameDirectoryPath(fallback.EffectiveGameDataFolderPath, embeddedDir), Is.True);
                    Assert.That(fallback.AreSameDirectoryPath(fallback.PreferredGameDataFolderPath, offlinePreferred), Is.True,
                        "Startup fallback and generic settings saves must never overwrite the user's pending preference.");
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Test]
        public void ManagedVersionedCopyIsolatesFromActiveReaderPreservesSavesAndOtherVariant()
        {
            using var fixture = new SyntheticResourceFixture();

            // Active reader currently mounted on v1 managed copy.
            var first = GameDataLocationManager.ImportManagedCopy(
                fixture.PersistentRoot,
                Array.Empty<string>(),
                (stage, _) => fixture.CopyArchiveSource(fixture.SourceOld, stage),
                fixture.Validate,
                CancellationToken.None);

            Assert.That(GameDataLocationManager.IsManagedOverridePath(fixture.PersistentRoot, first.InstalledPath), Is.True);
            Assert.That(SyntheticResourceFixture.ReadPayload(first.FileSystem), Is.EqualTo("OLD"));

            // Keep an open reader handle on the active slot's CPK while importing a new candidate.
            using var activeFileLock = new FileStream(
                Path.Combine(first.InstalledPath, "proof.cpk"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            // Failure or cancellation during second import must never touch the active v1 slot.
            using var cancelSource = new CancellationTokenSource();
            Assert.Throws<OperationCanceledException>(() => GameDataLocationManager.ImportManagedCopy(
                fixture.PersistentRoot,
                new[] { first.InstalledPath },
                (stage, token) =>
                {
                    fixture.CopyArchiveSource(fixture.SourceNew, stage);
                    cancelSource.Cancel();
                    token.ThrowIfCancellationRequested();
                },
                fixture.Validate,
                cancelSource.Token));

            Assert.That(SyntheticResourceFixture.ReadPayload(first.FileSystem), Is.EqualTo("OLD"));
            Assert.That(Directory.Exists(first.InstalledPath), Is.True);

            // Successful second import must allocate a DISTINCT versioned directory, leaving v1 readable.
            var second = GameDataLocationManager.ImportManagedCopy(
                fixture.PersistentRoot,
                new[] { first.InstalledPath },
                (stage, _) => fixture.CopyArchiveSource(fixture.SourceNew, stage),
                fixture.Validate,
                CancellationToken.None);

            Assert.That(GameSettings.TrimDirectorySeparators(second.InstalledPath),
                Is.Not.EqualTo(GameSettings.TrimDirectorySeparators(first.InstalledPath)));
            Assert.That(SyntheticResourceFixture.ReadPayload(first.FileSystem), Is.EqualTo("OLD"),
                "Active reader on the old directory must remain intact until restart.");
            Assert.That(SyntheticResourceFixture.ReadPayload(second.FileSystem), Is.EqualTo("NEW"));

            // Release the old file lock (simulating restart onto second.InstalledPath) and prune stale copies.
            activeFileLock.Dispose();
            GameDataLocationManager.PruneUnusedManagedCopies(fixture.PersistentRoot, new[] { second.InstalledPath });

            Assert.That(Directory.Exists(first.InstalledPath), Is.False,
                "Old superseded positively owned slot should be pruned after restart.");
            Assert.That(Directory.Exists(second.InstalledPath), Is.True,
                "Currently active slot must be retained during pruning.");
            Assert.That(SyntheticResourceFixture.ReadPayload(fixture.Validate(second.InstalledPath)), Is.EqualTo("NEW"));
        }

        [Test]
        public void PruneNeverDeletesUnrecognizedUserFilesOrManuallyNamedFoldersWithoutOwnershipMarker()
        {
            using var fixture = new SyntheticResourceFixture();

            var owned = GameDataLocationManager.ImportManagedCopy(
                fixture.PersistentRoot,
                Array.Empty<string>(),
                (stage, _) => fixture.CopyArchiveSource(fixture.SourceNew, stage),
                fixture.Validate,
                CancellationToken.None);

            string managedRoot = GameDataLocationManager.GetManagedOverridesRoot(fixture.PersistentRoot);
            string userFolder = Path.Combine(managedRoot, "MyCustomModFolder");
            string userFile = Path.Combine(managedRoot, "readme.txt");
            string fakeGeneratedNameFolder = Path.Combine(managedRoot, "v-20261209010203000-deadbeef");
            Directory.CreateDirectory(userFolder);
            File.WriteAllText(Path.Combine(userFolder, "keep.txt"), "user mod data");
            File.WriteAllText(userFile, "user note");
            Directory.CreateDirectory(fakeGeneratedNameFolder);
            File.WriteAllText(Path.Combine(fakeGeneratedNameFolder, "keep.txt"), "unmarked user data");

            // Prune with empty protected set: only the positively owned generated slot should be removed.
            GameDataLocationManager.PruneUnusedManagedCopies(fixture.PersistentRoot, Array.Empty<string>());

            Assert.That(Directory.Exists(owned.InstalledPath), Is.False);
            Assert.That(File.Exists(GameSettings.TrimDirectorySeparators(owned.InstalledPath) + GameDataLocationManager.SlotOwnershipSiblingSuffix), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(userFolder, "keep.txt")), Is.EqualTo("user mod data"));
            Assert.That(File.ReadAllText(userFile), Is.EqualTo("user note"));
            Assert.That(File.ReadAllText(Path.Combine(fakeGeneratedNameFolder, "keep.txt")), Is.EqualTo("unmarked user data"));
        }

        [Test]
        public void SymlinkedManagedRootAndSourceSymlinksCannotDeleteOrTraverseUserOriginals()
        {
            using var fixture = new SyntheticResourceFixture();
            int executedLinkChecks = 0;

            // 1. CopyDirectorySafely must never follow a directory/file link pointing outside the selected source.
            string outsideSecret = Path.Combine(fixture.Root, "outside-secret");
            Directory.CreateDirectory(outsideSecret);
            File.WriteAllText(Path.Combine(outsideSecret, "secret.txt"), "must not be copied");
            string symlinkedDirInsideSource = Path.Combine(fixture.SourceNew, "escape-link");
            string symlinkedFileInsideSource = Path.Combine(fixture.SourceNew, "escape-file.txt");
            bool createdSourceDirLink = TryCreateSymlink(outsideSecret, symlinkedDirInsideSource, isDirectory: true);
            bool createdSourceFileLink = TryCreateSymlink(Path.Combine(outsideSecret, "secret.txt"), symlinkedFileInsideSource, isDirectory: false);
            try
            {
                if (createdSourceDirLink || createdSourceFileLink)
                {
                    string copiedDest = Path.Combine(fixture.Root, "copied-safe");
                    GameDataLocationManager.CopyDirectorySafely(fixture.SourceNew, copiedDest, CancellationToken.None);
                    if (createdSourceDirLink)
                    {
                        Assert.That(Directory.Exists(Path.Combine(copiedDest, "escape-link")), Is.False);
                        executedLinkChecks++;
                    }

                    if (createdSourceFileLink)
                    {
                        Assert.That(File.Exists(Path.Combine(copiedDest, "escape-file.txt")), Is.False);
                        executedLinkChecks++;
                    }

                    Assert.That(File.Exists(Path.Combine(copiedDest, "proof.cpk")), Is.True);
                }
            }
            finally
            {
                if (createdSourceDirLink && Directory.Exists(symlinkedDirInsideSource))
                {
                    Directory.Delete(symlinkedDirInsideSource);
                }

                if (createdSourceFileLink && File.Exists(symlinkedFileInsideSource))
                {
                    File.Delete(symlinkedFileInsideSource);
                }
            }

            // 2. Symlinked/junctioned ManagedGameData/<AppName> pointing to user originals must reject create/allocate and never prune originals.
            string originalsTarget = Path.Combine(fixture.Root, "user-original-install");
            Directory.CreateDirectory(originalsTarget);
            string fakeSlotInOriginals = Path.Combine(originalsTarget, "v-20261209010203000-abcdef01");
            Directory.CreateDirectory(fakeSlotInOriginals);
            File.WriteAllText(Path.Combine(fakeSlotInOriginals, "important.cpk"), "original game bytes");
            File.WriteAllText(
                Path.Combine(fakeSlotInOriginals, GameDataLocationManager.SlotOwnershipMarkerFileName),
                $"Pal3.ManagedGameDataSlot/1\n{GameConstants.AppName}\nv-20261209010203000-abcdef01\n");
            File.WriteAllText(Path.Combine(originalsTarget, "basedata.cpk"), "untouched original");

            string symlinkedPersistent = Path.Combine(fixture.Root, "persistent-symlink-root");
            string managedParent = Path.Combine(symlinkedPersistent, GameDataLocationManager.ManagedOverridesFolderName);
            Directory.CreateDirectory(managedParent);
            string variantLink = Path.Combine(managedParent, GameConstants.AppName);

            if (TryCreateSymlink(originalsTarget, variantLink, isDirectory: true))
            {
                try
                {
                    Assert.Throws<IOException>(() =>
                        GameDataLocationManager.AllocateVersionedSlotPath(symlinkedPersistent, Array.Empty<string>()));
                    Assert.Throws<IOException>(() =>
                        GameDataLocationManager.ImportManagedCopy(
                            symlinkedPersistent,
                            Array.Empty<string>(),
                            (stage, _) => fixture.CopyArchiveSource(fixture.SourceNew, stage),
                            fixture.Validate,
                            CancellationToken.None));

                    GameDataLocationManager.PruneUnusedManagedCopies(symlinkedPersistent, Array.Empty<string>());
                    GameDataLocationManager.DeleteAbandonedManagedSlot(
                        symlinkedPersistent,
                        Path.Combine(variantLink, "v-20261209010203000-abcdef01"),
                        Array.Empty<string>());

                    Assert.That(File.ReadAllText(Path.Combine(fakeSlotInOriginals, "important.cpk")), Is.EqualTo("original game bytes"));
                    Assert.That(File.ReadAllText(Path.Combine(originalsTarget, "basedata.cpk")), Is.EqualTo("untouched original"));
                    executedLinkChecks++;
                }
                finally
                {
                    if (Directory.Exists(variantLink))
                    {
                        Directory.Delete(variantLink);
                    }
                }
            }

            // 3. Symlinked/junctioned ManagedGameData parent itself must also reject allocation and refuse pruning.
            string symlinkedParentPersistent = Path.Combine(fixture.Root, "persistent-symlink-parent");
            Directory.CreateDirectory(symlinkedParentPersistent);
            string parentTarget = Path.Combine(fixture.Root, "external-drive-root");
            Directory.CreateDirectory(Path.Combine(parentTarget, GameConstants.AppName));
            File.WriteAllText(Path.Combine(parentTarget, GameConstants.AppName, "keep.dat"), "never touch");
            string parentLink = Path.Combine(symlinkedParentPersistent, GameDataLocationManager.ManagedOverridesFolderName);
            if (TryCreateSymlink(parentTarget, parentLink, isDirectory: true))
            {
                try
                {
                    Assert.Throws<IOException>(() =>
                        GameDataLocationManager.AllocateVersionedSlotPath(symlinkedParentPersistent, Array.Empty<string>()));
                    GameDataLocationManager.PruneUnusedManagedCopies(symlinkedParentPersistent, Array.Empty<string>());
                    Assert.That(File.ReadAllText(Path.Combine(parentTarget, GameConstants.AppName, "keep.dat")), Is.EqualTo("never touch"));
                    executedLinkChecks++;
                }
                finally
                {
                    if (Directory.Exists(parentLink))
                    {
                        Directory.Delete(parentLink);
                    }
                }
            }

            if (Path.DirectorySeparatorChar == '\\' && executedLinkChecks < 3)
            {
                Assert.Inconclusive($"Windows environment could not create all directory junctions/links (executed {executedLinkChecks} checks).");
            }

            Assert.That(executedLinkChecks, Is.GreaterThanOrEqualTo(3),
                "Reparse-point/symlink protection assertions must actually execute rather than silently skipping.");
        }

        [Test]
        public void WrongGameDirectoryIsRejectedWithClearVariantMessage()
        {
            string tempRoot = EditorTestArtifacts.CreateTempDirectory("WrongGameData");
            try
            {
                string wrongGameDir = Path.Combine(tempRoot, "WrongGameFolder");
                Directory.CreateDirectory(Path.Combine(wrongGameDir, "scene"));
                Directory.CreateDirectory(Path.Combine(wrongGameDir, "basedata"));
                Directory.CreateDirectory(Path.Combine(wrongGameDir, "music"));
#if PAL3
                File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "SCN.CPK"), new byte[] { 1, 2, 3, 4 });
                File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "sce.cpk"), new byte[] { 1, 2, 3, 4 });
#elif PAL3A
                File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "T01.cpk"), new byte[] { 1, 2, 3, 4 });
                File.WriteAllBytes(Path.Combine(wrongGameDir, "scene", "Q17.cpk"), new byte[] { 1, 2, 3, 4 });
#endif
                var crc = new Crc32Hash();
                crc.Init();
                Exception error = Assert.Catch(() =>
                    GameDataLocationManager.ValidateGameDataDirectory(wrongGameDir, crc, 936));
                Assert.That(error, Is.Not.Null);
                string formatted = GameDataLocationManager.FormatValidationError(wrongGameDir, error);
#if PAL3
                Assert.That(formatted, Does.Contain("仙剑奇侠传三外传"));
#elif PAL3A
                Assert.That(formatted, Does.Contain("仙剑奇侠传三"));
#endif
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Test, Category("LocalGameData")]
        public void RealVariantDataInArbitrarilyNamedFolderPassesValidationAndOtherVariantFails()
        {
            string currentRoot = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            Assert.That(currentRoot, Is.Not.Null.And.Not.Empty);
            Assert.That(Directory.Exists(currentRoot), Is.True);

            var crc = new Crc32Hash();
            crc.Init();
            ICpkFileSystem valid = GameDataLocationManager.ValidateGameDataDirectory(currentRoot, crc, 936);
            Assert.That(valid, Is.Not.Null);

            // Also verify Traditional Chinese codepage 950 validates cleanly without rejecting by folder name.
            ICpkFileSystem validBig5 = GameDataLocationManager.ValidateGameDataDirectory(currentRoot, crc, 950);
            Assert.That(validBig5, Is.Not.Null);

#if PAL3
            string otherRoot = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
#elif PAL3A
            string otherRoot = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
#endif
            if (!string.IsNullOrEmpty(otherRoot) && Directory.Exists(otherRoot))
            {
                Exception wrongError = Assert.Catch(() =>
                    GameDataLocationManager.ValidateGameDataDirectory(otherRoot, crc, 936));
                Assert.That(wrongError, Is.Not.Null);
                Assert.That(GameDataLocationManager.FormatValidationError(otherRoot, wrongError), Does.Contain("原始游戏数据根目录"));
            }
        }

        [TestCase("")]
        [TestCase("原版/PAL3/")]
        public void StartupArchiveUsesOneValidatedRootAndKeepsTheUsersFiles(string prefix)
        {
            using var fixture = new SyntheticResourceFixture();
            string path = Path.Combine(fixture.Root, "Game.ZIP");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                zip.CreateEntry("__MACOSX/basedata/basedata.cpk");
                zip.CreateEntry(prefix + "basedata/basedata.cpk");
                zip.CreateEntry(prefix + "scene/m08.cpk");
                zip.CreateEntryFromFile(Path.Combine(fixture.SourceNew, "proof.cpk"), prefix + "proof.cpk");
            }

            var result = GameDataLocationManager.ImportFromStagedSelection(path, fixture.PersistentRoot,
                Array.Empty<string>(), fixture.Validate, CancellationToken.None);
            Assert.That(File.Exists(path), Is.True);
            Assert.That(File.Exists(Path.Combine(result.InstalledPath, "scene", "m08.cpk")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(result.InstalledPath, "__MACOSX")), Is.False);
            Assert.That(SyntheticResourceFixture.ReadPayload(result.FileSystem), Is.EqualTo("NEW"));
        }

        [Test]
        public void ArchiveRejectsSameLengthCorruptionBeforeMounting()
        {
            using var fixture = new SyntheticResourceFixture();
            string path = Path.Combine(fixture.Root, "bad.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                zip.CreateEntry("basedata/basedata.cpk");
                zip.CreateEntryFromFile(Path.Combine(fixture.SourceNew, "proof.cpk"), "proof.cpk");
                using var file = zip.CreateEntry("snd/test.wav", System.IO.Compression.CompressionLevel.NoCompression).Open();
                file.WriteByte(42);
            }

            // Corrupt the last central directory CRC without changing sizes or file contents.
            byte[] bytes = File.ReadAllBytes(path);
            int record = Encoding.ASCII.GetString(bytes).LastIndexOf("PK\x03\x04", StringComparison.Ordinal);
            Assert.That(record, Is.Positive);
            int central = Encoding.ASCII.GetString(bytes).LastIndexOf("PK\x01\x02", StringComparison.Ordinal);
            Assert.That(central, Is.GreaterThan(record));
            bytes[central + 16] ^= 1;
            File.WriteAllBytes(path, bytes);
            Assert.Throws<InvalidDataException>(() => GameDataLocationManager.ImportFromStagedSelection(
                path, fixture.PersistentRoot, Array.Empty<string>(), fixture.Validate, CancellationToken.None));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StartupImportCanRetryAfterPersistenceFailure(bool failCommit)
        {
            using var fixture = new SyntheticResourceFixture();
            var store = new FaultInjectedKeyValueStore();
            using var settings = new GameSettings(store, fixture.Root, fixture.PersistentRoot, RuntimePlatform.IPhonePlayer);
            settings.InitOrLoadSettings();
            settings.RecordLoadedGameDataFolderPath(fixture.SourceOld, true);
            settings.SaveSettings();
            if (failCommit)
                store.FailCommit = () => new IOException("Commit failed");
            else
                store.FailSetKey = key => key == nameof(GameSettings.GameDataFolderPath) ? new IOException("Write failed") : null;

            Assert.That(settings.TrySaveStartupImport(fixture.SourceNew, out _), Is.False);
            Assert.That(settings.AreSameDirectoryPath(settings.GameDataFolderPath, fixture.SourceOld), Is.True);
            Assert.That(settings.AreSameDirectoryPath(settings.EffectiveGameDataFolderPath, fixture.SourceOld), Is.True);
            store.FailCommit = null;
            store.FailSetKey = null;
            Assert.That(settings.TrySaveStartupImport(fixture.SourceNew, out _), Is.True);
            Assert.That(settings.AreSameDirectoryPath(settings.GameDataFolderPath, fixture.SourceNew), Is.True);
        }

        [Test]
        public void RetiringStartupAfterImportOnlyRemovesTheUnclaimedCopy()
        {
            using var fixture = new SyntheticResourceFixture();
            var active = GameDataLocationManager.ImportFromStagedSelection(fixture.SourceOld, fixture.PersistentRoot,
                Array.Empty<string>(), fixture.Validate, CancellationToken.None);
            string[] protectedPaths = { active.InstalledPath };
            var owner = new UI.StartupGameDataPicker();
            using var cancellation = new CancellationTokenSource();
            using var registration = cancellation.Token.Register(() => GameDataLocationManager.ScheduleAbandonedManagedSlotCleanup(
                owner.ImportTask, fixture.PersistentRoot, protectedPaths));
            var request = new FakeRequest
            {
                Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { fixture.SourceNew }),
            };
            var picker = owner.Pick(_ => request, (source, token) =>
                GameDataLocationManager.ImportFromStagedSelection(source, fixture.PersistentRoot,
                    protectedPaths, fixture.Validate, token).InstalledPath, _ => { }, () => false, cancellation.Token);
            Assert.That(picker.MoveNext(), Is.True);
            picker.MoveNext();
            Assert.That(owner.ImportTask.Wait(5000), Is.True);
            string installed = owner.ImportTask.Result.InstalledPath;
            Assert.That(Directory.Exists(installed), Is.True);
            cancellation.Cancel();
            Assert.That(picker.MoveNext(), Is.False);
            Assert.That(SpinWait.SpinUntil(() => !File.Exists(GameSettings.TrimDirectorySeparators(installed) + GameDataLocationManager.SlotOwnershipSiblingSuffix), 5000), Is.True);
            Assert.That(Directory.Exists(installed), Is.False);
            Assert.That(Directory.Exists(active.InstalledPath), Is.True);
        }

        [TestCase("../outside.txt")]
        [TestCase("scene\\..\\bad.txt")]
        [TestCase("/absolute.txt")]
        [TestCase("scene/Q01.CPK")]
        [TestCase("other/basedata/basedata.cpk")]
        public void InvalidArchiveCannotReplaceExistingData(string invalidEntry)
        {
            using var fixture = new SyntheticResourceFixture();
            var original = GameDataLocationManager.ImportFromStagedSelection(fixture.SourceOld, fixture.PersistentRoot,
                Array.Empty<string>(), fixture.Validate, CancellationToken.None);
            string path = Path.Combine(fixture.Root, "data.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                zip.CreateEntry("basedata/basedata.cpk");
                zip.CreateEntry("scene/q01.cpk");
                zip.CreateEntry(invalidEntry);
                zip.CreateEntryFromFile(Path.Combine(fixture.SourceNew, "proof.cpk"), "proof.cpk");
            }

            Assert.Throws<InvalidDataException>(() => GameDataLocationManager.ImportFromStagedSelection(
                path, fixture.PersistentRoot, new[] { original.InstalledPath }, fixture.Validate, CancellationToken.None));
            Assert.That(SyntheticResourceFixture.ReadPayload(fixture.Validate(original.InstalledPath)), Is.EqualTo("OLD"));
            Assert.That(Directory.GetFiles(fixture.PersistentRoot, "outside.txt", SearchOption.AllDirectories), Is.Empty);
        }

        [TestCase("Cancelled")]
        [TestCase("Failed")]
        [TestCase("Selected")]
        public void StartupPickerReleasesFailedRequestsAndWaitsForNewInput(string result)
        {
            var status = Enum.Parse<OriginalDocumentStatus>(result);
            var request = new FakeRequest();
            bool retry = false;
            string message = null;
            var picker = new UI.StartupGameDataPicker().Pick(_ => request, (_, _) => throw new InvalidDataException(),
                text => message = text, () => retry, CancellationToken.None);
            Assert.That(picker.MoveNext(), Is.True);
            Assert.That(message, Does.Contain("ZIP"));
            Assert.That(picker.MoveNext(), Is.True);
            request.Result = new OriginalDocumentSelection(status, new[] { "bad.zip" });
            Assert.That(SpinWait.SpinUntil(() => picker.MoveNext() && request.Disposals == 1, 5000), Is.True);
            Assert.That(message, Does.Contain("轻触"));
            Assert.That(picker.MoveNext(), Is.True);
            retry = true;
            Assert.That(picker.MoveNext(), Is.False);
            Assert.That(request.Disposals, Is.EqualTo(1));
        }

        [Test]
        public void StartupPickerAutomaticallyOpensAndReturnsAfterSuccessfulImport()
        {
            var request = new FakeRequest
            {
                Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { "data.zip" }),
            };
            string imported = null;
            var picker = new UI.StartupGameDataPicker().Pick(kind =>
            {
                Assert.That(kind, Is.EqualTo(OriginalDocumentKind.GameDataFolder));
                return request;
            }, (path, _) => imported = path, _ => { }, () => false, CancellationToken.None);
            Assert.That(SpinWait.SpinUntil(() => !picker.MoveNext(), 5000), Is.True);
            Assert.That(imported, Is.EqualTo("data.zip"));
            Assert.That(request.Disposals, Is.EqualTo(1));
        }

        [Test]
        public void GameDataFolderSessionCancelsWorkerAndHoldsRequestLeaseUntilWorkerStops()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            bool observedCancellation = false;
            var request = new FakeRequest
            {
                Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { "/tmp/fake-staged-folder" }),
            };
            var session = new GameDataFolderSession(request, (stagedPath, token) =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException("Worker barrier was not released.");
                }

                observedCancellation = token.IsCancellationRequested;
                Assert.That(request.Disposals, Is.Zero,
                    "Native staging lease must remain alive while the background import worker is still running.");
                token.ThrowIfCancellationRequested();
                return stagedPath;
            });

            try
            {
                Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Selected));
                var task = session.StartImport();
                Assert.That(entered.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.Throws<InvalidOperationException>(() => session.StartImport());

                session.Dispose();
                session.Dispose();
                Assert.That(request.Disposals, Is.Zero, "Request must not dispose before active worker exits.");
                Assert.That(session.Poll().Status, Is.EqualTo(OriginalDocumentStatus.Cancelled));

                release.Set();
                Assert.That(task.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(observedCancellation, Is.True);
                Assert.That(task.Result.Error, Is.TypeOf<OperationCanceledException>());
                Assert.That(SpinWait.SpinUntil(() => request.Disposals == 1, TimeSpan.FromSeconds(10)), Is.True);
            }
            finally
            {
                release.Set();
                session.Dispose();
                Assert.That(SpinWait.SpinUntil(() => request.Disposals == 1, TimeSpan.FromSeconds(10)), Is.True);
            }
        }

        [TestCase(1f)]
        [TestCase(1.2f)]
        [TestCase(1.5f)]
        [TestCase(2f)]
        public void GlobalSpeedSurvivesReloadAndResetsToNormal(float speed)
        {
            var store = new FaultInjectedKeyValueStore();
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            Assert.That(settings.GameSpeed, Is.EqualTo(1f));
            Assert.That(settings.TrySaveGlobalSettings(true, speed, true, true, out _), Is.True);
            using var reloaded = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            reloaded.InitOrLoadSettings();
            Assert.That(reloaded.GameSpeed, Is.EqualTo(speed));
            Assert.That(reloaded.AllowMazeSaving, Is.True);
            Assert.That(reloaded.AlwaysEnableJusticeBook, Is.True);
            reloaded.ResetSettings();
            Assert.That(reloaded.GameSpeed, Is.EqualTo(1f));
            Assert.That(reloaded.AllowMazeSaving, Is.False);
            Assert.That(reloaded.AlwaysEnableJusticeBook, Is.False);
        }

        [Test]
        public void InvalidSpeedFallsBackToNormalAndCommitFailureRollsBackBothSettings()
        {
            var store = new FaultInjectedKeyValueStore();
            store.Set(nameof(GameSettings.GameSpeed), 0f);
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            Assert.That(settings.GameSpeed, Is.EqualTo(1f));
            Assert.That(settings.TrySaveGlobalSettings(false, 3f, out _), Is.False);
            Assert.That(settings.TrySaveGlobalSettings(true, 1.2f, out _), Is.True);
            store.FailCommit = () => new IOException("Commit failed");
            Assert.That(settings.TrySaveGlobalSettings(false, 2f, true, true, out _), Is.False);
            Assert.That(settings.AllowMazeSaving, Is.False);
            Assert.That(store.TryGet(nameof(GameSettings.AllowMazeSaving), out bool _), Is.False);
            Assert.That(settings.AlwaysEnableJusticeBook, Is.False);
            Assert.That(store.TryGet(nameof(GameSettings.AlwaysEnableJusticeBook), out bool _), Is.False);
            Assert.That(settings.GameSpeed, Is.EqualTo(1.2f));
            Assert.That(settings.IsTurnBasedCombatEnabled, Is.True);
            Assert.That(store.TryGet(nameof(GameSettings.GameSpeed), out float saved), Is.True);
            Assert.That(saved, Is.EqualTo(1.2f));
            Assert.That(store.TryGet(SettingsBase.TurnBasedCombatPreference, out bool _), Is.False);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void CombatPreferenceOnlyChangesAfterSuccessfulSave(bool hasPreference, bool failCommit)
        {
            var store = new FaultInjectedKeyValueStore();
            const string key = SettingsBase.TurnBasedCombatPreference;
            if (hasPreference)
                store.Set(key, false);

            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            bool original = settings.IsTurnBasedCombatEnabled;
            Assert.That(original, Is.EqualTo(!hasPreference));
            var notifications = new List<string>();
            settings.OnGameSettingsChanged += notifications.Add;

            if (failCommit)
                store.FailCommit = () => new IOException("Commit failed");
            else
                store.FailSetKey = name => name == key ? new PlayerPrefsException("Set failed") : null;

            Assert.That(settings.TrySaveGlobalSettings(original, 1f, out _), Is.True);
            Assert.That(settings.TrySaveGlobalSettings(!original, 1f, out Exception error), Is.False);
            Assert.That(error, Is.Not.Null);
            Assert.That(settings.IsTurnBasedCombatEnabled, Is.EqualTo(original));
            Assert.That(notifications, Is.Empty);
            Assert.That(store.TryGet(key, out bool restored), Is.EqualTo(hasPreference));
            if (hasPreference)
                Assert.That(restored, Is.EqualTo(original));

            store.FailSetKey = null;
            store.FailCommit = null;
            settings.SaveSettings();
            using var afterFailure = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            afterFailure.InitOrLoadSettings();
            Assert.That(afterFailure.IsTurnBasedCombatEnabled, Is.EqualTo(original));

            Assert.That(settings.TrySaveGlobalSettings(!original, 1f, out Exception retryError), Is.True);
            Assert.That(retryError, Is.Null);
            Assert.That(settings.IsTurnBasedCombatEnabled, Is.EqualTo(!original));
            Assert.That(notifications, Is.EqualTo(new[] { nameof(GameSettings.IsTurnBasedCombatEnabled) }));
            using var afterRetry = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            afterRetry.InitOrLoadSettings();
            Assert.That(afterRetry.IsTurnBasedCombatEnabled, Is.EqualTo(!original));
        }

        [Test]
        public void PreferenceSetAndCommitFailuresRollBackInMemoryAndRawStoreAndAllowRetry()
        {
            string tempRoot = EditorTestArtifacts.CreateTempDirectory("GameDataLocationFaultSet");
            try
            {
                string streamingAssets = Path.Combine(tempRoot, "StreamingAssets");
                string persistent = Path.Combine(tempRoot, "Persistent");
                string oldManaged = Path.Combine(persistent, GameDataLocationManager.ManagedOverridesFolderName, GameConstants.AppName, "v-20261209000000000-11111111");
                string newManaged = Path.Combine(persistent, GameDataLocationManager.ManagedOverridesFolderName, GameConstants.AppName, "v-20261209000000001-22222222");
                Directory.CreateDirectory(oldManaged);
                Directory.CreateDirectory(newManaged);

                var store = new FaultInjectedKeyValueStore();
                using var settings = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.IPhonePlayer);
                settings.InitOrLoadSettings();

                // 1. Commit failure from an initially empty preference must delete staged key and leave memory empty.
                store.FailCommit = () => new IOException("Disk full on commit");
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(newManaged, out Exception emptyCommitError), Is.False);
                Assert.That(emptyCommitError, Is.TypeOf<IOException>());
                Assert.That(settings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.False,
                    "Rollback after failed Commit from empty state must remove the staged key.");

                // Subsequent generic SaveSettings (e.g. HideMenu) must NOT publish the failed choice.
                store.FailCommit = null;
                settings.MusicVolume = 0.25f;
                settings.SaveSettings();
                using (var reloadedAfterEmptyFail = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.IPhonePlayer))
                {
                    reloadedAfterEmptyFail.InitOrLoadSettings();
                    Assert.That(reloadedAfterEmptyFail.PreferredGameDataFolderPath, Is.Empty);
                }

                // Publish initial portable preference successfully.
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(oldManaged, out Exception initialError), Is.True);
                Assert.That(initialError, Is.Null);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string rawOldPreferred), Is.True);
                Assert.That(rawOldPreferred, Does.StartWith(GameSettings.PersistentPathPrefix));

                // 2. Set failure on PreferredGameDataFolderPath preserves both memory and exact raw store value.
                store.FailSetKey = key => key == SettingsBase.PreferredGameDataFolderPathKey
                    ? new PlayerPrefsException("Simulated Set failure")
                    : null;
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(newManaged, out Exception setError), Is.False);
                Assert.That(setError, Is.TypeOf<PlayerPrefsException>());
                Assert.That(settings.AreSameDirectoryPath(settings.PreferredGameDataFolderPath, oldManaged), Is.True);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string rawAfterSetFail), Is.True);
                Assert.That(rawAfterSetFail, Is.EqualTo(rawOldPreferred));

                // Direct property setter failure also leaves in-memory field untouched so retry is not skipped.
                Assert.Throws<PlayerPrefsException>(() => settings.SetPreferredGameDataFolderPath(newManaged));
                Assert.That(settings.AreSameDirectoryPath(settings.PreferredGameDataFolderPath, oldManaged), Is.True);

                // 3. Commit failure after successful Set rolls back BOTH memory and exact raw store value.
                store.FailSetKey = null;
                store.FailCommit = () => new IOException("Simulated Commit failure");
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(newManaged, out Exception commitError), Is.False);
                Assert.That(commitError, Is.TypeOf<IOException>());
                Assert.That(settings.AreSameDirectoryPath(settings.PreferredGameDataFolderPath, oldManaged), Is.True);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string rawAfterCommitFail), Is.True);
                Assert.That(rawAfterCommitFail, Is.EqualTo(rawOldPreferred));

                // Generic SaveSettings (HideMenu / Back) after commit failure must keep old preference intact.
                store.FailCommit = null;
                settings.MusicVolume = 0.75f;
                settings.SaveSettings();
                using (var reloadedAfterCommitFail = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.IPhonePlayer))
                {
                    reloadedAfterCommitFail.InitOrLoadSettings();
                    Assert.That(reloadedAfterCommitFail.AreSameDirectoryPath(reloadedAfterCommitFail.PreferredGameDataFolderPath, oldManaged), Is.True);
                }

                // 4. Retrying the EXACT SAME target path after fault clears succeeds cleanly.
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(newManaged, out Exception retryError), Is.True);
                Assert.That(retryError, Is.Null);
                Assert.That(settings.AreSameDirectoryPath(settings.PreferredGameDataFolderPath, newManaged), Is.True);
                using (var reloadedAfterRetry = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.IPhonePlayer))
                {
                    reloadedAfterRetry.InitOrLoadSettings();
                    Assert.That(reloadedAfterRetry.AreSameDirectoryPath(reloadedAfterRetry.PreferredGameDataFolderPath, newManaged), Is.True);
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Test]
        public void ResetFailureOnDeleteKeyOrCommitRollsBackBothKeysWithoutHalfClearedState()
        {
            string tempRoot = EditorTestArtifacts.CreateTempDirectory("GameDataLocationFaultReset");
            try
            {
                string streamingAssets = Path.Combine(tempRoot, "StreamingAssets");
                string persistent = Path.Combine(tempRoot, "Persistent");
                string preferredManaged = Path.Combine(persistent, GameDataLocationManager.ManagedOverridesFolderName, GameConstants.AppName, "v-20261209000000000-33333333");
                string legacyCustom = Path.Combine(tempRoot, "LegacyCustomFolder");
                Directory.CreateDirectory(preferredManaged);
                Directory.CreateDirectory(legacyCustom);

                var store = new FaultInjectedKeyValueStore();
                using var settings = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.OSXPlayer);
                settings.InitOrLoadSettings();
                settings.GameDataFolderPath = legacyCustom;
                Assert.That(settings.TrySetAndSavePreferredGameDataFolderPath(preferredManaged, out _), Is.True);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string rawPreferred), Is.True);
                Assert.That(store.TryGet(nameof(GameSettings.GameDataFolderPath), out string rawLegacy), Is.True);

                // Case A: First DeleteKey fails.
                store.FailDeleteKey = key => key == SettingsBase.PreferredGameDataFolderPathKey
                    ? new IOException("Delete preferred failed")
                    : null;
                Assert.That(settings.TryClearAndSavePreferredGameDataFolderPath(out Exception deleteFirstError), Is.False);
                Assert.That(deleteFirstError, Is.TypeOf<IOException>());
                AssertBothKeysPreserved();

                // Case B: First DeleteKey succeeds, second DeleteKey fails -> no half-cleared state.
                store.FailDeleteKey = key => key == nameof(GameSettings.GameDataFolderPath)
                    ? new IOException("Delete legacy failed")
                    : null;
                Assert.That(settings.TryClearAndSavePreferredGameDataFolderPath(out Exception deleteSecondError), Is.False);
                Assert.That(deleteSecondError, Is.TypeOf<IOException>());
                AssertBothKeysPreserved();

                // Case C: Both DeleteKey calls succeed, Commit fails -> both keys restored so generic SaveSettings cannot clear them.
                store.FailDeleteKey = null;
                store.FailCommit = () => new PlayerPrefsException("Commit failed on reset");
                Assert.That(settings.TryClearAndSavePreferredGameDataFolderPath(out Exception resetCommitError), Is.False);
                Assert.That(resetCommitError, Is.TypeOf<PlayerPrefsException>());
                AssertBothKeysPreserved();

                // Generic SaveSettings (HideMenu) must commit preserved values, not a half-cleared reset.
                store.FailCommit = null;
                settings.SfxVolume = 0.2f;
                settings.SaveSettings();
                using (var reloaded = new GameSettings(store, streamingAssets, persistent, RuntimePlatform.OSXPlayer))
                {
                    reloaded.InitOrLoadSettings();
                    Assert.That(reloaded.AreSameDirectoryPath(reloaded.PreferredGameDataFolderPath, preferredManaged), Is.True);
                    Assert.That(reloaded.AreSameDirectoryPath(reloaded.GameDataFolderPath, legacyCustom), Is.True);
                }

                // Retrying reset after faults clear succeeds and removes both keys.
                Assert.That(settings.TryClearAndSavePreferredGameDataFolderPath(out Exception retryResetError), Is.True);
                Assert.That(retryResetError, Is.Null);
                Assert.That(settings.PreferredGameDataFolderPath, Is.Empty);
                Assert.That(settings.GameDataFolderPath, Is.Empty);
                Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string _), Is.False);
                Assert.That(store.TryGet(nameof(GameSettings.GameDataFolderPath), out string _), Is.False);

                void AssertBothKeysPreserved()
                {
                    Assert.That(settings.AreSameDirectoryPath(settings.PreferredGameDataFolderPath, preferredManaged), Is.True);
                    Assert.That(settings.AreSameDirectoryPath(settings.GameDataFolderPath, legacyCustom), Is.True);
                    Assert.That(store.TryGet(SettingsBase.PreferredGameDataFolderPathKey, out string currentRawPreferred), Is.True);
                    Assert.That(currentRawPreferred, Is.EqualTo(rawPreferred));
                    Assert.That(store.TryGet(nameof(GameSettings.GameDataFolderPath), out string currentRawLegacy), Is.True);
                    Assert.That(currentRawLegacy, Is.EqualTo(rawLegacy));
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        private static bool TryCreateSymlink(string target, string linkPath, bool isDirectory)
        {
            try
            {
                if (Path.DirectorySeparatorChar == '\\')
                {
                    if (isDirectory)
                    {
                        // Directory junctions (/J) work without elevation/Developer Mode on Windows
                        // and expose FileAttributes.ReparsePoint just like directory symlinks.
                        if (RunWindowsMklink("/J", linkPath, target))
                        {
                            return true;
                        }

                        return RunWindowsMklink("/D", linkPath, target);
                    }

                    return RunWindowsMklink(string.Empty, linkPath, target);
                }
                else
                {
                    var info = new ProcessStartInfo("/bin/ln", $"-s \"{target}\" \"{linkPath}\"")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                    };
                    using Process process = Process.Start(info);
                    process?.WaitForExit(5000);
                    if (process == null || process.ExitCode != 0)
                    {
                        throw new IOException("The Unix symlink regression fixture must create a real link.");
                    }

                    return true;
                }
            }
            catch (Exception)
            {
                if (Path.DirectorySeparatorChar != '\\')
                {
                    throw;
                }

                return false;
            }
        }

        private static bool RunWindowsMklink(string flag, string linkPath, string target)
        {
            string arguments = string.IsNullOrEmpty(flag)
                ? $"/c mklink \"{linkPath}\" \"{target}\""
                : $"/c mklink {flag} \"{linkPath}\" \"{target}\"";
            var info = new ProcessStartInfo("cmd.exe", arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using Process process = Process.Start(info);
            process?.WaitForExit(5000);
            return process != null && process.ExitCode == 0;
        }

        private sealed class FaultInjectedKeyValueStore : ITransactionalKeyValueStore
        {
            private readonly InMemoryKeyValueStore _inner = new();

            internal Func<string, Exception> FailSetKey;
            internal Func<string, Exception> FailDeleteKey;
            internal Func<Exception> FailCommit;

            public void Set<T>(string key, T value)
            {
                Exception error = FailSetKey?.Invoke(key);
                if (error != null)
                {
                    throw error;
                }

                _inner.Set(key, value);
            }

            public bool TryGet<T>(string key, out T value) => _inner.TryGet(key, out value);

            public void DeleteKey(string key)
            {
                Exception error = FailDeleteKey?.Invoke(key);
                if (error != null)
                {
                    throw error;
                }

                _inner.DeleteKey(key);
            }

            public void Commit()
            {
                Exception error = FailCommit?.Invoke();
                if (error != null)
                {
                    throw error;
                }

                _inner.Commit();
            }
        }

        private sealed class FakeRequest : IOriginalDocumentRequest
        {
            internal OriginalDocumentSelection Result = new(OriginalDocumentStatus.Pending);
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            public OriginalDocumentSelection Poll() => Result;

            public void Dispose() => Interlocked.Increment(ref _disposals);
        }

        internal static void WriteSyntheticCpk(string directory, string value, string archive = "proof.cpk", string entry = "proof.bin")
        {
            Directory.CreateDirectory(directory);
            var crc = new Crc32Hash();
            crc.Init();
            byte[] payload = Encoding.ASCII.GetBytes(value);
            byte[] name = Encoding.ASCII.GetBytes(entry + "\0");
            using var file = File.Create(Path.Combine(directory, archive));
            using var writer = new BinaryWriter(file);
            writer.Write(0x1a545352u);
            writer.Write(1u);
            writer.Write(128u);
            writer.Write(256u);
            writer.Write(1u);
            writer.Write(1u);
            writer.Write(0u);
            writer.Write(128u);
            writer.Write(1u);
            writer.Write(1u);
            writer.Write(0u);
            writer.Write((uint)(256 + payload.Length + name.Length));
            writer.Write(new byte[80]);
            writer.Write(crc.Compute(entry, 936));
            writer.Write(0x10001u);
            writer.Write(0u);
            writer.Write(256u);
            writer.Write((uint)payload.Length);
            writer.Write((uint)payload.Length);
            writer.Write((uint)name.Length);
            writer.Write(new byte[256 - 128 - 28]);
            writer.Write(payload);
            writer.Write(name);
        }

        private sealed class SyntheticResourceFixture : IDisposable
        {
            internal readonly string Root;
            internal readonly string PersistentRoot;
            internal readonly string SourceOld;
            internal readonly string SourceNew;
            private readonly string _savesDir;
            private readonly string _otherVariantManaged;
            private readonly Dictionary<string, string> _oldSourceSnapshot;
            private readonly Dictionary<string, string> _newSourceSnapshot;
            private readonly Dictionary<string, string> _savesSnapshot;
            private readonly Dictionary<string, string> _otherVariantSnapshot;

            internal SyntheticResourceFixture()
            {
                Root = EditorTestArtifacts.CreateTempDirectory("GameDataLocationFixture");
                PersistentRoot = Path.Combine(Root, "persistent");
                SourceOld = Path.Combine(Root, "user-source-old");
                SourceNew = Path.Combine(Root, "user-source-new");
                _savesDir = Path.Combine(PersistentRoot, "Saves", GameConstants.AppName);
#if PAL3
                const string otherVariant = "PAL3A";
#elif PAL3A
                const string otherVariant = "PAL3";
#endif
                _otherVariantManaged = Path.Combine(PersistentRoot, GameDataLocationManager.ManagedOverridesFolderName, otherVariant, "v-20261209000000000-11223344");

                WriteSyntheticCpk(SourceOld, "OLD");
                WriteSyntheticCpk(SourceNew, "NEW");
                Directory.CreateDirectory(_savesDir);
                File.WriteAllText(Path.Combine(_savesDir, "pal01.sav"), "must never touch saves");
                Directory.CreateDirectory(_otherVariantManaged);
                File.WriteAllText(Path.Combine(_otherVariantManaged, "sentinel.txt"), "must never touch other variant");

                _oldSourceSnapshot = CaptureTree(SourceOld);
                _newSourceSnapshot = CaptureTree(SourceNew);
                _savesSnapshot = CaptureTree(_savesDir);
                _otherVariantSnapshot = CaptureTree(_otherVariantManaged);
            }

            internal ICpkFileSystem Validate(string path)
            {
                var crc = new Crc32Hash();
                crc.Init();
                var fs = new CpkFileSystem(path, crc, 936);
                fs.Mount("proof.cpk", 936);
                string payload = ReadPayload(fs);
                if (payload != "OLD" && payload != "NEW")
                {
                    throw new InvalidDataException("Unexpected synthetic archive payload: " + payload);
                }

                return fs;
            }

            internal void CopyArchiveSource(string source, string destination)
            {
                GameDataLocationManager.CopyDirectorySafely(source, destination, CancellationToken.None);
            }

            internal static string ReadPayload(ICpkFileSystem fs) =>
                Encoding.ASCII.GetString(fs.ReadAllBytes("proof.cpk\\proof.bin"));

            private static Dictionary<string, string> CaptureTree(string path)
            {
                return Directory.GetFiles(path, "*", SearchOption.AllDirectories)
                    .ToDictionary(file => file.Substring(path.Length + 1), file => Convert.ToBase64String(File.ReadAllBytes(file)));
            }

            public void Dispose()
            {
                try
                {
                    Assert.That(CaptureTree(SourceOld), Is.EquivalentTo(_oldSourceSnapshot), "User source must remain read-only.");
                    Assert.That(CaptureTree(SourceNew), Is.EquivalentTo(_newSourceSnapshot), "User source must remain read-only.");
                    Assert.That(CaptureTree(_savesDir), Is.EquivalentTo(_savesSnapshot), "Saves must never be touched.");
                    Assert.That(CaptureTree(_otherVariantManaged), Is.EquivalentTo(_otherVariantSnapshot), "Other game variant must never be touched.");
                }
                finally
                {
                    if (Directory.Exists(Root))
                    {
                        Directory.Delete(Root, recursive: true);
                    }
                }
            }
        }
    }
}

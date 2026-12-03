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
    using System.Text;
    using System.Threading;
    using Core.Contract.Constants;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Data;
    using NUnit.Framework;

    public sealed class ResourceDirectoryImportTests
    {
        [Test]
        public void SuccessfulReplacementReturnsARealFileSystemBoundToTheFinalDirectory()
        {
            using var files = new ImportFiles();
            ICpkFileSystem staged = null;
            var importer = new ResourceDirectoryImporter(files.Target, path =>
            {
                ICpkFileSystem result = files.Validate(path);
                if (path == files.Target + ".importing")
                    staged = result;
                return result;
            });
            Assert.That(importer.TargetPath, Is.EqualTo(files.Target));
            Assert.That(importer.StagePath, Is.EqualTo(files.Target + ".importing"));
            Assert.That(importer.BackupPath, Is.EqualTo(files.Target + ".previous"));
            int copies = 0;
            ICpkFileSystem installed = importer.Import((destination, token) =>
            {
                copies++;
                Assert.That(destination, Is.EqualTo(importer.StagePath));
                Assert.That(token.IsCancellationRequested, Is.False);
                Assert.That(ImportFiles.Payload(files.Validate(files.Target)), Is.EqualTo("OLD"),
                    "The old tree must remain readable while copying the candidate.");
                files.CopySource(destination);
            }, CancellationToken.None);
            Assert.That(copies, Is.EqualTo(1));
            Assert.That(staged, Is.Not.Null);
            Assert.That(installed, Is.Not.SameAs(staged), "Stage archive objects retain readonly absolute file paths.");
            Assert.That(installed.GetRootPath().TrimEnd(Path.DirectorySeparatorChar), Is.EqualTo(files.Target));
            Assert.That(Directory.Exists(importer.StagePath), Is.False);
            Assert.That(Directory.Exists(importer.BackupPath), Is.False);
            Assert.That(ImportFiles.Payload(installed), Is.EqualTo("NEW"));
            // Trigger the lazy extra-name read only after staging has gone.
            Assert.That(installed.Search("proof.bin"), Is.EquivalentTo(new[] { "proof.cpk\\proof.bin" }));
            Assert.That(File.ReadAllText(Path.Combine(files.Target, "optional", "readme.txt")), Is.EqualTo("new optional file"));
            Assert.That(File.Exists(Path.Combine(files.Target, "old-only.txt")), Is.False, "Replacement must not silently merge stale old resources.");
            Assert.That(ImportFiles.Payload(files.Validate(files.Target)), Is.EqualTo("NEW"));
            using (var fresh = new ImportFiles())
            {
                Directory.Delete(fresh.Target, recursive: true);
                var firstInstall = new ResourceDirectoryImporter(fresh.Target, fresh.Validate);
                ICpkFileSystem first = firstInstall.Import((path, _) => fresh.CopySource(path), CancellationToken.None);
                Assert.That(ImportFiles.Payload(first), Is.EqualTo("NEW"));
                Assert.That(Directory.Exists(firstInstall.StagePath), Is.False);
                Assert.That(Directory.Exists(firstInstall.BackupPath), Is.False);
            }
        }

        [Test]
        public void PartialCopyInvalidCandidateAndCancellationPreserveTheOldResourceTree()
        {
            for (int failure = 0; failure < 3; failure++)
            {
                using var files = new ImportFiles();
                using var cancellation = new CancellationTokenSource();
                var importer = new ResourceDirectoryImporter(files.Target, files.Validate);
                var copyError = new IOException("Controlled resource copy failure after the first real file.");
                Exception error = Assert.Catch(() => importer.Import((destination, token) =>
                {
                    Directory.CreateDirectory(destination);
                    File.Copy(Path.Combine(files.Source, "proof.cpk"), Path.Combine(destination, "proof.cpk"));
                    if (failure == 0)
                        throw copyError;
                    if (failure == 1)
                        File.WriteAllBytes(Path.Combine(destination, "proof.cpk"), new byte[] { 0, 1, 2, 3 });
                    else
                    {
                        cancellation.Cancel();
                        token.ThrowIfCancellationRequested();
                    }
                }, cancellation.Token));
                if (failure == 0)
                    Assert.That(error, Is.SameAs(copyError));
                else if (failure == 1)
                    Assert.That(error, Is.InstanceOf<EndOfStreamException>().Or.InstanceOf<InvalidDataException>());
                else
                    Assert.That(error, Is.InstanceOf<OperationCanceledException>());
                files.AssertOldTree();
                Assert.That(Directory.Exists(importer.StagePath), Is.False);
                Assert.That(Directory.Exists(importer.BackupPath), Is.False);
            }
        }

        [Test]
        public void PromotionFailureAfterTheOldDirectoryMovedRollsBackAndAllowsANewImport()
        {
            using var files = new ImportFiles();
            bool failOnce = true;
            int rejectedPromotions = 0;
            var marked = new IOException("Controlled second rename failure.");
            var importer = new ResourceDirectoryImporter(files.Target, files.Validate, (source, destination) =>
            {
                if (source == files.Target + ".importing" && destination == files.Target && failOnce)
                {
                    failOnce = false;
                    rejectedPromotions++;
                    Assert.That(Directory.Exists(files.Target), Is.False);
                    Assert.That(ImportFiles.Payload(files.Validate(files.Target + ".previous")), Is.EqualTo("OLD"));
                    throw marked;
                }
                Directory.Move(source, destination);
            });
            Assert.That(Assert.Throws<IOException>(() => importer.Import((path, _) => files.CopySource(path), CancellationToken.None)), Is.SameAs(marked));
            Assert.That(rejectedPromotions, Is.EqualTo(1));
            files.AssertOldTree();
            Assert.That(Directory.Exists(importer.BackupPath), Is.False);
            Assert.That(Directory.Exists(importer.StagePath), Is.False);
            var retry = new ResourceDirectoryImporter(files.Target, files.Validate);
            Assert.That(ImportFiles.Payload(retry.Import((path, _) => files.CopySource(path), CancellationToken.None)), Is.EqualTo("NEW"));
        }

        [Test]
        public void FinalDirectoryValidationFailureRestoresTheOldDataInsteadOfReturningTheStagedMount()
        {
            using var files = new ImportFiles();
            int finalCandidateReads = 0;
            var marked = new IOException("Controlled final-root validation failure after actual archive read.");
            var importer = new ResourceDirectoryImporter(files.Target, path =>
            {
                ICpkFileSystem mounted = files.Validate(path);
                if (path == files.Target && ImportFiles.Payload(mounted) == "NEW")
                {
                    finalCandidateReads++;
                    throw marked;
                }
                return mounted;
            });
            Assert.That(Assert.Throws<IOException>(() => importer.Import((path, _) => files.CopySource(path), CancellationToken.None)), Is.SameAs(marked));
            Assert.That(finalCandidateReads, Is.EqualTo(1));
            files.AssertOldTree();
            Assert.That(Directory.Exists(importer.StagePath), Is.False);
            Assert.That(Directory.Exists(importer.BackupPath), Is.False);
            Assert.That(ImportFiles.Payload(new ResourceDirectoryImporter(files.Target, files.Validate)
                .Import((path, _) => files.CopySource(path), CancellationToken.None)), Is.EqualTo("NEW"));
        }

        [Test]
        public void FreshRecoveryReadsPersistedCrashLayoutsAndIsIdempotent()
        {
            for (int crash = 0; crash < 4; crash++)
            {
                using var files = new ImportFiles();
                string stage = files.Target + ".importing", backup = files.Target + ".previous";
                string expected = "OLD";
                if (crash == 0)
                {
                    Directory.CreateDirectory(stage);
                    File.WriteAllText(Path.Combine(stage, "partial"), "interrupted before validation");
                }
                else
                {
                    Directory.Move(files.Target, backup); // real persisted gap after first commit rename
                    files.CopySource(stage);
                    if (crash >= 2)
                    {
                        Directory.Move(stage, files.Target);
                        expected = "NEW";
                        if (crash == 3)
                        {
                            File.WriteAllBytes(Path.Combine(files.Target, "proof.cpk"), new byte[] { 0, 1, 2 });
                            expected = "OLD";
                        }
                    }
                }
                // No live import object or static transaction memory is carried across.
                new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
                Assert.That(ImportFiles.Payload(files.Validate(files.Target)), Is.EqualTo(expected));
                Assert.That(Directory.Exists(stage), Is.False);
                Assert.That(Directory.Exists(backup), Is.False);
                var published = ImportFiles.Tree(files.Target);
                new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
                Assert.That(ImportFiles.Tree(files.Target), Is.EquivalentTo(published));
            }
        }

        [Test]
        public void InvalidTargetAndInvalidBackupAreBothPreservedInsteadOfDeletingTheOnlyRecoveryCopies()
        {
            using var files = new ImportFiles();
            string backup = files.Target + ".previous";
            Directory.CreateDirectory(backup);
            File.WriteAllBytes(Path.Combine(files.Target, "proof.cpk"), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(backup, "proof.cpk"), new byte[] { 4, 5, 6 });
            File.WriteAllText(Path.Combine(backup, "recover-me"), "do not discard an unverified backup");
            var beforeTarget = ImportFiles.Tree(files.Target);
            var beforeBackup = ImportFiles.Tree(backup);
            Assert.Throws<IOException>(() => new ResourceDirectoryImporter(files.Target, files.Validate).Recover());
            Assert.That(ImportFiles.Tree(files.Target), Is.EquivalentTo(beforeTarget));
            Assert.That(ImportFiles.Tree(backup), Is.EquivalentTo(beforeBackup));
            Assert.Throws<IOException>(() => new ResourceDirectoryImporter(files.Target, files.Validate)
                .Import((unusedPath, unusedToken) => Assert.Fail("Recovery must reject before copying over ambiguous invalid trees."), CancellationToken.None));
            Assert.That(ImportFiles.Tree(files.Target), Is.EquivalentTo(beforeTarget));
            Assert.That(ImportFiles.Tree(backup), Is.EquivalentTo(beforeBackup));
        }

        [Test]
        public void RecoveryKeepsAValidTargetAndReturnsAnOnlyBackupToItsOriginalAddressWithoutClaimingValidity()
        {
            using (var files = new ImportFiles())
            {
                string backup = files.Target + ".previous";
                Directory.CreateDirectory(backup);
                File.WriteAllText(Path.Combine(backup, "invalid"), "no archive");
                new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
                files.AssertOldTree();
                Assert.That(Directory.Exists(backup), Is.False, "A proven target can supersede an unusable obsolete backup.");
            }
            using (var files = new ImportFiles())
            {
                string backup = files.Target + ".previous";
                Directory.Move(files.Target, backup);
                new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
                files.AssertOldTree();
                Assert.That(Directory.Exists(backup), Is.False);
            }
            using (var files = new ImportFiles())
            {
                string backup = files.Target + ".previous";
                Directory.Delete(files.Target, recursive: true);
                Directory.CreateDirectory(backup);
                File.WriteAllText(Path.Combine(backup, "only-copy"), "unrecognized data must remain available");
                var before = ImportFiles.Tree(backup);
                new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
                Assert.That(Directory.Exists(backup), Is.False);
                Assert.That(ImportFiles.Tree(files.Target), Is.EquivalentTo(before),
                    "With no target to destroy, restoring an only backup means returning the original bytes, not approving them.");
                Assert.Throws<FileNotFoundException>(() => files.Validate(files.Target));
                var replacement = new ResourceDirectoryImporter(files.Target, files.Validate)
                    .Import((path, _) => files.CopySource(path), CancellationToken.None);
                Assert.That(ImportFiles.Payload(replacement), Is.EqualTo("NEW"));
            }
        }

        [Test, Category("LocalGameData")]
        public void ProductionImportedValidatorMountsTheRealVariantArchivesAndParsesItsActualDatabase()
        {
            string root = Environment.GetEnvironmentVariable(Constants.GameConstants.AppName + "_TEST_DATA_ROOT");
            Assert.That(root, Is.Not.Null.And.Not.Empty, "This finite resource qualification requires the real installed data, never Ignore.");
            Assert.That(Directory.Exists(root), Is.True);
            var crc = new Crc32Hash();
            crc.Init();
            ICpkFileSystem files = GameResourceInitializer.InitializeImportedCpkFileSystem(root, crc, 936);
            Assert.That(files, Is.Not.Null);
            Assert.That(files.GetRootPath().TrimEnd(Path.DirectorySeparatorChar),
                Is.EqualTo(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)));
            string database = FileConstants.CombatDataFolderVirtualPath + Constants.GameConstants.AppName + "_Softstar.gdb";
            Assert.That(files.ReadAllBytes(database).Length, Is.GreaterThan(128),
                "The production helper must actually parse the mounted GDB, not return a fake file-system success.");
            // This is a read-only real-root qualifier, not a multi-GB copy or Android/JNI execution.
        }

        [Test]
        public void FailedFinalValidationAndFailedRollbackRetainCheckedStageUntilFreshRecoveryPublishesIt()
        {
            using var files = new ImportFiles();
            var finalFailure = new IOException("Controlled final validation failure with a complete new tree.");
            var rollbackFailure = new IOException("Controlled old-backup rollback rename failure.");
            var importer = new ResourceDirectoryImporter(files.Target, path =>
            {
                ICpkFileSystem actual = files.Validate(path);
                if (path == files.Target && ImportFiles.Payload(actual) == "NEW")
                    throw finalFailure;
                return actual;
            }, (source, destination) =>
            {
                if (source == files.Target + ".previous" && destination == files.Target)
                    throw rollbackFailure;
                Directory.Move(source, destination);
            });
            var failure = Assert.Throws<AggregateException>(() => importer.Import(
                (path, _) => files.CopySource(path), CancellationToken.None));
            Assert.That(failure.InnerExceptions, Is.EquivalentTo(new Exception[] { finalFailure, rollbackFailure }));
            Assert.That(Directory.Exists(importer.TargetPath), Is.False);
            Assert.That(Directory.Exists(importer.StagePath), Is.True);
            Assert.That(Directory.Exists(importer.BackupPath), Is.True);
            Assert.That(File.Exists(importer.ReadyPath), Is.True);
            Assert.That(File.ReadAllText(importer.ReadyPath), Is.Not.Empty,
                "The actual importer must preserve its versioned checked-stage marker, not a test-authored substitute.");
            Assert.That(ImportFiles.Payload(files.Validate(importer.StagePath)), Is.EqualTo("NEW"));
            Assert.That(ImportFiles.Payload(files.Validate(importer.BackupPath)), Is.EqualTo("OLD"));

            // A genuinely fresh owner reads only retained directories and the on-disk marker.
            // The rejected final-root validator and failed move adapter are deliberately gone.
            var restarted = new ResourceDirectoryImporter(files.Target, files.Validate);
            restarted.Recover();
            Assert.That(ImportFiles.Payload(files.Validate(files.Target)), Is.EqualTo("NEW"),
                "Do not silently discard the fully copied, checked candidate as an unfinished stage.");
            Assert.That(Directory.Exists(restarted.StagePath), Is.False);
            Assert.That(Directory.Exists(restarted.BackupPath), Is.False);
            Assert.That(File.Exists(restarted.ReadyPath), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(files.Target, "optional", "readme.txt")), Is.EqualTo("new optional file"));
            var after = ImportFiles.Tree(files.Target);
            new ResourceDirectoryImporter(files.Target, files.Validate).Recover();
            Assert.That(ImportFiles.Tree(files.Target), Is.EquivalentTo(after));
        }

        [Test]
        public void SeparateOwnersForTheSameTargetSerializeBeforeEitherCanCleanTheOthersStage()
        {
            using var files = new ImportFiles();
            using var firstInside = new ManualResetEventSlim();
            using var releaseFirst = new ManualResetEventSlim();
            using var secondStarted = new ManualResetEventSlim();
            using var secondInside = new ManualResetEventSlim();
            var expected = new IOException("Controlled first owner failure after releasing its real copy barrier.");
            Exception firstError = null, secondError = null;
            ICpkFileSystem secondResult = null;
            int firstCopyActive = 0;
            var first = new ResourceDirectoryImporter(files.Target, files.Validate);
            var second = new ResourceDirectoryImporter(files.Target + Path.DirectorySeparatorChar, files.Validate);
            var firstThread = new Thread(() =>
            {
                try
                {
                    first.Import((path, _) =>
                    {
                        files.CopySource(path);
                        File.WriteAllText(Path.Combine(path, "first-owner"), "first copy still owns this stage");
                        Volatile.Write(ref firstCopyActive, 1);
                        firstInside.Set();
                        try
                        {
                            if (!releaseFirst.Wait(TimeSpan.FromSeconds(15)))
                                throw new TimeoutException("The test did not release its first resource-copy barrier.");
                            if (!File.Exists(Path.Combine(path, "first-owner")))
                                throw new InvalidOperationException("A second owner deleted the first owner's real stage.");
                            if (ImportFiles.Payload(files.Validate(path)) != "NEW")
                                throw new InvalidDataException("The first owner's actual copied archive changed while blocked.");
                        }
                        finally
                        {
                            Volatile.Write(ref firstCopyActive, 0);
                        }
                        throw expected;
                    }, CancellationToken.None);
                }
                catch (Exception error)
                {
                    firstError = error;
                }
            })
            {
                IsBackground = true
            };
            var secondThread = new Thread(() =>
            {
                secondStarted.Set();
                try
                {
                    secondResult = second.Import((path, _) =>
                    {
                        secondInside.Set();
                        if (Volatile.Read(ref firstCopyActive) != 0)
                            throw new InvalidOperationException("The second copy entered before the first owner released its active copy.");
                        if (File.Exists(Path.Combine(path, "first-owner")))
                            throw new InvalidOperationException("The second copy entered before the first Import finished failure cleanup.");
                        files.CopySource(path);
                    }, CancellationToken.None);
                }
                catch (Exception error)
                {
                    secondError = error;
                }
            })
            {
                IsBackground = true
            };
            bool firstLaunched = false, secondLaunched = false;
            try
            {
                firstThread.Start();
                firstLaunched = true;
                Assert.That(firstInside.Wait(TimeSpan.FromSeconds(10)), Is.True);
                secondThread.Start();
                secondLaunched = true;
                Assert.That(secondStarted.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(secondInside.Wait(TimeSpan.FromMilliseconds(250)), Is.False,
                    "The second real thread must queue at the shared target owner while the first copy is blocked.");
                Assert.That(File.Exists(Path.Combine(first.StagePath, "first-owner")), Is.True);
            }
            finally
            {
                releaseFirst.Set();
                bool firstJoined = !firstLaunched || firstThread.Join(TimeSpan.FromSeconds(15));
                bool secondJoined = !secondLaunched || secondThread.Join(TimeSpan.FromSeconds(15));
                Assert.That(firstJoined && secondJoined, Is.True, "Join both bounded workers before disposing events or deleting fixture directories.");
            }
            Assert.That(firstError, Is.SameAs(expected));
            Assert.That(secondError, Is.Null);
            Assert.That(secondInside.IsSet, Is.True);
            Assert.That(secondResult, Is.Not.Null);
            Assert.That(ImportFiles.Payload(secondResult), Is.EqualTo("NEW"));
            Assert.That(Directory.Exists(second.StagePath), Is.False);
            Assert.That(Directory.Exists(second.BackupPath), Is.False);
            Assert.That(File.Exists(second.ReadyPath), Is.False);
        }

        private sealed class ImportFiles : IDisposable
        {
            internal readonly string Root;
            internal readonly string Source;
            internal readonly string Target;
            private readonly string _saves;
            private readonly string _otherVariant;
            private readonly string _unrelated;
            private readonly Dictionary<string, string> _sourceBefore;
            private readonly Dictionary<string, string> _oldBefore;
            private readonly Dictionary<string, string> _savesBefore;
            private readonly Dictionary<string, string> _otherBefore;
            private readonly Dictionary<string, string> _unrelatedBefore;

            internal ImportFiles()
            {
                string artifacts = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                Assert.That(artifacts, Is.Not.Null.And.Not.Empty);
                Root = Path.Combine(artifacts, "ResourceImport-" + Guid.NewGuid().ToString("N"));
                Source = Path.Combine(Root, "provider-source");
                Target = Path.Combine(Root, "persistent", "PAL3");
                _saves = Path.Combine(Root, "persistent", "Saves", "PAL3");
                _otherVariant = Path.Combine(Root, "persistent", "PAL3A");
                _unrelated = Path.Combine(Root, "persistent", "another-job.importing");
                Archive(Source, "NEW");
                Archive(Target, "OLD");
                Directory.CreateDirectory(Path.Combine(Source, "optional"));
                File.WriteAllText(Path.Combine(Source, "optional", "readme.txt"), "new optional file");
                File.WriteAllText(Path.Combine(Target, "old-only.txt"), "old complete resource tree");
                foreach (string guard in new[] { _saves, _otherVariant, _unrelated })
                {
                    Directory.CreateDirectory(guard);
                    File.WriteAllText(Path.Combine(guard, "sentinel"), "must not be touched: " + guard);
                }
                _sourceBefore = Tree(Source);
                _oldBefore = Tree(Target);
                _savesBefore = Tree(_saves);
                _otherBefore = Tree(_otherVariant);
                _unrelatedBefore = Tree(_unrelated);
            }

            internal ICpkFileSystem Validate(string path)
            {
                var crc = new Crc32Hash();
                crc.Init();
                var fs = new CpkFileSystem(path, crc, 936);
                fs.Mount("proof.cpk", 936);
                if (!fs.FileExists("proof.cpk\\proof.bin"))
                    throw new InvalidDataException("The test's real archive must contain its proof.bin entry.");
                string payload = Payload(fs); // real payload, beyond the mount-only index check
                if (payload != "OLD" && payload != "NEW")
                    throw new InvalidDataException("Unexpected actual archive payload: " + payload);
                return fs;
            }

            internal void CopySource(string destination)
            {
                Directory.CreateDirectory(destination);
                foreach (string file in Directory.GetFiles(Source, "*", SearchOption.AllDirectories))
                {
                    string relative = file.Substring(Source.Length + 1);
                    string target = Path.Combine(destination, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target);
                }
            }

            internal void AssertOldTree()
            {
                Assert.That(ImportFiles.Payload(Validate(Target)), Is.EqualTo("OLD"));
                Assert.That(Tree(Target), Is.EquivalentTo(_oldBefore));
            }

            internal static string Payload(ICpkFileSystem fs) => Encoding.ASCII.GetString(fs.ReadAllBytes("proof.cpk\\proof.bin"));

            internal static Dictionary<string, string> Tree(string path)
            {
                Assert.That(Directory.Exists(path), Is.True, "A preserved tree must not disappear.");
                return Directory.GetFiles(path, "*", SearchOption.AllDirectories).ToDictionary(
                    file => file.Substring(path.Length + 1), file => Convert.ToBase64String(File.ReadAllBytes(file)));
            }

            private static void Archive(string directory, string value)
            {
                Directory.CreateDirectory(directory);
                var crc = new Crc32Hash();
                crc.Init();
                byte[] payload = Encoding.ASCII.GetBytes(value), name = Encoding.ASCII.GetBytes("proof.bin\0");
                using var file = File.Create(Path.Combine(directory, "proof.cpk"));
                using var writer = new BinaryWriter(file);
                // Fixed CPK v1 wire layout:128-byte header, one28-byte table row,
                // uncompressed payload at256 and the original NUL-terminated extra name.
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
                writer.Write(crc.Compute("proof.bin", 936));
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

            public void Dispose()
            {
                try
                {
                    Assert.That(Tree(Source), Is.EquivalentTo(_sourceBefore), "The provider source remains read-only.");
                    Assert.That(Tree(_saves), Is.EquivalentTo(_savesBefore), "Saves is a sibling, never the install target.");
                    Assert.That(Tree(_otherVariant), Is.EquivalentTo(_otherBefore));
                    Assert.That(Tree(_unrelated), Is.EquivalentTo(_unrelatedBefore), "Never wildcard-delete somebody else's import directory.");
                }
                finally
                {
                    if (Directory.Exists(Root))
                        Directory.Delete(Root, recursive: true);
                }
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using Core.Utilities;
    using NUnit.Framework;
    using State;

    public sealed class CompletionSaveTests
    {
        [Test]
        public void CompletionPublishesOnlyAfterTheApprovedArchiveAndRejectsAStaleCard()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3Completion-" + Guid.NewGuid().ToString("N"));
            try
            {
                var slots = new SaveSlotStore(root);
                var progress = new GlobalProgress(new InMemoryKeyValueStore());
                var card = slots.ReadPreview(98, _ => true).Revision;
                var snapshot = new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true };
                Assert.That(SaveManager.WriteCompletionSnapshot(slots, snapshot, _ => true, card, progress, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                Assert.That(progress.HasFinished, Is.True);
                Assert.That(slots.Read(98, _ => true).Snapshot.CompletionSave, Is.True);
                Assert.That(slots.GetVisibleSlotPath(99), Is.Null);
                var next = new GlobalProgress(new InMemoryKeyValueStore());
                Assert.That(SaveManager.WriteCompletionSnapshot(slots, snapshot, _ => true, card, next, out changed), Is.False);
                Assert.That(changed, Is.True);
                Assert.That(next.HasFinished, Is.False);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Test]
        public void ArchiveFailureCannotPublishFinish()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3Completion-" + Guid.NewGuid().ToString("N"));
            try
            {
                var slots = new SaveSlotStore(root);
                var progress = new GlobalProgress(new InMemoryKeyValueStore());
                var card = slots.ReadPreview(98, _ => true).Revision;
                File.WriteAllText(root, "A file prevents creating the save directory.");
                var snapshot = new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true };
                Assert.Throws<IOException>(() => SaveManager.WriteCompletionSnapshot(slots, snapshot, _ => true, card, progress, out _));
                Assert.That(progress.HasFinished, Is.False);
            }
            finally
            {
                File.Delete(root);
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Test]
        public void FinishCommitFailureRollsBackTheFlagAndCanRetryTheWrittenArchive()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3Completion-" + Guid.NewGuid().ToString("N"));
            var store = new CompletionCommitStore();
            try
            {
                var slots = new SaveSlotStore(root);
                var progress = new GlobalProgress(store);
                var ordinary = new GameSaveSnapshot { City = "q01", Scene = "q01", Money = 17 };
                Assert.That(slots.Write(98, ordinary, _ => true), Is.True);
                var card = slots.ReadPreview(98, _ => true).Revision;
                var snapshot = new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true };
                Assert.Throws<IOException>(() => SaveManager.WriteCompletionSnapshot(slots, snapshot, _ => true, card, progress, out _));
                Assert.That(progress.HasFinished, Is.False);
                Assert.That(store.Inner.TryGet("Progress.PAL3A.FINISH", out bool _), Is.False);
                Assert.That(slots.Read(98, _ => true).Snapshot, Is.Not.Null, "The archive itself was published before the preference failed.");
                store.Fail = false;
                card = slots.ReadPreview(98, _ => true).Revision;
                int opened = 0;
                Assert.That(SaveManager.WriteCompletionSnapshot(slots, snapshot, _ => true, card, progress, out _,
                    onPrimaryOpened: () => opened++), Is.True);
                Assert.That(opened, Is.EqualTo(1), "Retry must still publish the prepared archive history.");
                Assert.That(slots.ReadBackup(98, _ => true).Money, Is.EqualTo(17), "Retry must preserve the previous ordinary save.");
                Assert.That(new GlobalProgress(store).HasFinished, Is.True);
                Assert.That(new GlobalProgress(store, "PAL3").HasFinished, Is.False);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        private sealed class CompletionCommitStore : ITransactionalKeyValueStore
        {
            internal readonly InMemoryKeyValueStore Inner = new();
            internal bool Fail = true;

            public void Set<T>(string key, T value) => Inner.Set(key, value);

            public bool TryGet<T>(string key, out T value) => Inner.TryGet(key, out value);

            public void DeleteKey(string key) => Inner.DeleteKey(key);

            public void Commit()
            {
                if (Fail)
                    throw new IOException("Controlled completion preference failure");
            }
        }
    }
}
#endif

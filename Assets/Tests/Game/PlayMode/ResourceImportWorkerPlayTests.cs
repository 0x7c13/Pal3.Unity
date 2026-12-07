// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Reflection;
    using System.Threading;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed class ResourceImportWorkerPlayTests
    {
        [Test]
        public void DisabledThenReenabledInitializerCannotAdmitAnOldPickerRequest()
        {
            using var cancellation = new CancellationTokenSource();
            var owner = new GameObject("Retired resource initializer test");
            try
            {
                var initializer = owner.AddComponent<GameResourceInitializer>();
                typeof(GameResourceInitializer).GetField("_resourceImportCancellation", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(initializer, cancellation);
                initializer.enabled = false;
                Assert.That(cancellation.IsCancellationRequested, Is.True);
                initializer.enabled = true;
                Assert.That(initializer.isActiveAndEnabled, Is.True);
                bool called = false;
                Action<string, ICpkFileSystem, Exception> callback = (path, files, error) =>
                {
                    called = true;
                    Assert.That(path, Is.Null);
                    Assert.That(files, Is.Null);
                    Assert.That(error, Is.TypeOf<OperationCanceledException>());
                };
                bool pickerWasOpen = SimpleFileBrowser.FileBrowser.IsOpen;
                var routine = (IEnumerator)typeof(GameResourceInitializer)
                    .GetMethod("WaitForUserToPickGameDataFolderAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(initializer, new object[] { new Crc32Hash(), 936, callback });
                Assert.That(routine.MoveNext(), Is.False, "Retired owners must exit before opening a dialog or starting IO.");
                Assert.That(called, Is.True);
                Assert.That(SimpleFileBrowser.FileBrowser.IsOpen, Is.EqualTo(pickerWasOpen));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [UnityTest]
        public IEnumerator SlowResourceWorkLeavesFramesAvailableAndDeliversOnTheCallingThread()
        {
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            int mainThread = Thread.CurrentThread.ManagedThreadId;
            int workerThread = 0;
            int callbacks = 0;
            int callbackThread = 0;
            Exception failure = null;
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var routine = GameResourceInitializer.RunResourceOperationAsync(_ =>
            {
                workerThread = Thread.CurrentThread.ManagedThreadId;
                started.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Test worker was not released.");
                return null;
            }, CancellationToken.None, (_, error) =>
            {
                callbacks++;
                callbackThread = Thread.CurrentThread.ManagedThreadId;
                failure = error;
            });

            try
            {
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!started.IsSet)
                {
                    Assert.That(routine.MoveNext(), Is.True);
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }

                int frame = Time.frameCount;
                for (int i = 0; i < 3; i++)
                {
                    Assert.That(routine.MoveNext(), Is.True);
                    Assert.That(callbacks, Is.Zero);
                    yield return null;
                }

                Assert.That(Time.frameCount - frame, Is.GreaterThanOrEqualTo(3));
                Assert.That(workerThread, Is.Not.EqualTo(mainThread));
            }
            finally
            {
                release.Set();
            }

            while (routine.MoveNext())
                yield return null;
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(callbackThread, Is.EqualTo(mainThread));
            Assert.That(failure, Is.Null);
        }

        [UnityTest]
        public IEnumerator CopyFailureReachesTheCallerInsteadOfEndingTheInitializerCoroutine()
        {
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            var expected = new IOException("Controlled resource copy failure.");
            Exception observed = null;
            int callbacks = 0;
            yield return GameResourceInitializer.RunResourceOperationAsync(_ => throw expected,
                CancellationToken.None, (files, error) =>
                {
                    Assert.That(files, Is.Null);
                    callbacks++;
                    observed = error;
                });
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(observed, Is.SameAs(expected));
        }

        [UnityTest]
        public IEnumerator CancellationWaitsForTheWorkerToExitBeforeReportingCompletion()
        {
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            using var cancellation = new CancellationTokenSource();
            using var started = new ManualResetEventSlim();
            using var exited = new ManualResetEventSlim();
            Exception observed = null;
            var routine = GameResourceInitializer.RunResourceOperationAsync(token =>
            {
                started.Set();
                try
                {
                    token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("Test worker was not canceled.");
                }
                finally
                {
                    exited.Set();
                }
            }, cancellation.Token, (_, error) =>
            {
                Assert.That(exited.IsSet, Is.True);
                observed = error;
            });
            try
            {
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!started.IsSet)
                {
                    Assert.That(routine.MoveNext(), Is.True);
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
            }
            finally
            {
                cancellation.Cancel();
            }

            while (routine.MoveNext())
                yield return null;
            Assert.That(observed, Is.TypeOf<OperationCanceledException>());
        }
    }
}

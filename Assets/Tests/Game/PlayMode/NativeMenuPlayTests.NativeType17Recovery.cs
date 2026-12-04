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
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class Native17RecoveryLoadProbe : IDisposable, ICommandExecutor<ScenePostLoadingNotification>
        {
            internal Action<ScenePostLoadingNotification> Callback;

            internal Native17RecoveryLoadProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePostLoadingNotification command) => Callback?.Invoke(command);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17PostArchiveFailureRestoresThePreviousLegacyModeWithoutFlushingTheFailedBody()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (scene, target) = Native17Load(story: true);
            int id = target.ObjectInfo.Id;
            string city = scene.GetSceneInfo().CityName;
            string room = scene.GetSceneInfo().SceneName;
            Native17Save99();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var candidate = ObjectMovementRead99();
            var saved = candidate.World.Single(row => row.Id == id &&
                row.City.Equals(city, StringComparison.OrdinalIgnoreCase) &&
                row.Scene.Equals(room, StringComparison.OrdinalIgnoreCase)).State;
            saved.NativeType17Record.SubTime = 111.25f;
            Assert.That(store.Write(99, candidate, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            File.Delete(store.GetSlotPath(99) + ".bak");

            // Establish a genuinely loaded legacy session before the failing
            // native attempt. This is a controlled failure after archive copy,
            // not an unreadable-file or missing-scene rejection.
            var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            StripType17MetadataForLegacyFixture(legacy);
            Assert.That((bool)Call(saves, "ValidateSnapshot", legacy), Is.True);
            bool legacyLoaded = false;
            Call(saves, "RestoreWithRecovery", legacy, (Action)(() => { }),
                (Action)(() => legacyLoaded = true), null, false);
            yield return Wait(() => !saves.IsRestoring, "establish the legacy checkpoint before recovery");
            Assert.That(legacyLoaded, Is.True);
            Assert.That(Get<SceneStateManager>().NativeType17Semantics, Is.Null);
            Assert.That(((StaticOrAnimatedObject)Get<SceneManager>().GetCurrentScene().GetSceneObject(id)).UsesNativeType17, Is.False);

            using var probe = new Native17RecoveryLoadProbe();
            bool failedAfterArchive = false;
            bool? candidateMode = null;
            float observedSubTime = 0;
            StaticOrAnimatedObject failedBody = null;
            probe.Callback = notice =>
            {
                if (failedAfterArchive || !notice.NewSceneInfo.Is(city, room))
                    return;
                failedAfterArchive = true;
                candidateMode = Get<SceneStateManager>().NativeType17Semantics;
                failedBody = (StaticOrAnimatedObject)Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
                observedSubTime = failedBody.NativeType17Record.SubTime;
                failedBody.NativeType17Record.SubTime = 777.5f;
                throw new InvalidOperationException("Controlled native17 postArchive failure before previous-session recovery");
            };
            yield return ObjectMovementRestore99();
            Assert.That(failedAfterArchive, Is.True);
            Assert.That(candidateMode, Is.True, "The attempted native policy was selected before its scene was built.");
            Assert.That(observedSubTime, Is.EqualTo(111.25f), "The failing scene actually consumed its typed archive child.");
            Assert.That(Get<SceneStateManager>().NativeType17Semantics, Is.Null);
            var restoredScene = Get<SceneManager>().GetCurrentScene();
            Assert.That(restoredScene.GetSceneInfo().Is(city, room), Is.True);
            Assert.That(((StaticOrAnimatedObject)restoredScene.GetSceneObject(id)).UsesNativeType17, Is.False);
            failedBody.CaptureNativeType17State();
            Assert.That(Get<SceneStateManager>().GetSceneObjectStateOverrides().Values.All(value => value.NativeType17Record == null), Is.True,
                "Discarding or late-capturing the failed body must not insert native data into the recovered legacy World.");
            Native17Save99();
            var rewritten = ObjectMovementRead99();
            Assert.That(rewritten.NativeType17Semantics, Is.Null);
            Assert.That(rewritten.World.All(row => row.State.NativeType17Record == null), Is.True);
            AssertQaAudioMuted();
        }
    }
}

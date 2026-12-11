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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ContextNotesPreserveMapNamesAndNewerMessages()
        {
            yield return BootAndEnter();
            var information = Get<InformationManager>();
            var native = (NativeInformationView)Field(information, "_nativeInformation");
            var note = (RectTransform)Field(native, "_note");
            var text = (TextMeshProUGUI)Field(native, "_noteText");
            object owner = new();
            object otherOwner = new();
            native.Clear();
            information.ShowContextNote(owner, "升降提示");
            Assert.That(note.gameObject.activeSelf, Is.True);
            information.ClearContextNote(otherOwner);
            Assert.That(note.gameObject.activeSelf, Is.True, "Only the owner may dismiss its context hint.");
            information.ClearContextNote(owner);
            Assert.That(note.gameObject.activeSelf, Is.False);

            information.Execute(new UIDisplayNoteCommand("神树叁层"));
            information.ShowContextNote(owner, "升降提示");
            information.ClearContextNote(owner);
            Assert.That(note.gameObject.activeSelf, Is.True);
            Assert.That(text.text, Is.EqualTo("神树叁层"), "Arrival names have priority over a destination portal hint.");

            native.Clear();
            information.ShowContextNote(owner, "升降提示");
            information.Execute(new UIDisplayNoteCommand("新的地图消息"));
            information.ClearContextNote(owner);
            Assert.That(note.gameObject.activeSelf, Is.True);
            Assert.That(text.text, Is.EqualTo("新的地图消息"));
            information.Execute(new UIDisplayHeadMessageCommand("获得道具"));
            information.ShowContextNote(owner, "升降提示");
            information.ClearContextNote(owner);
            Assert.That(((RectTransform)Field(native, "_headBackdrop")).gameObject.activeSelf, Is.True,
                "A context hint must neither replace nor clear active reward messages.");
            native.Clear();
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalHintDoesNotRestartAndOnlyClearsItsOwnMessage()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "1");
            var portal = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().First(obj => obj.IsActivated);
            var player = scene.GetActorGameEntity(0);
            var information = Get<InformationManager>();
            var native = (NativeInformationView)Field(information, "_nativeInformation");
            var note = (RectTransform)Field(native, "_note");
            var text = (TextMeshProUGUI)Field(native, "_noteText");
            native.Clear();
            Call(portal, "OnPlayerActorEntered", null, player);
            object countdown = Field(portal, "_cancellationTokenSource");
            native.Update(1f);
            Call(portal, "OnPlayerActorEntered", null, player);
            Assert.That(Field(portal, "_cancellationTokenSource"), Is.SameAs(countdown), "Duplicate physics entries must not restart the three-second countdown.");
            Assert.That((float)Field(native, "_noteAge"), Is.EqualTo(1f));
            Call(portal, "OnPlayerActorExited", null, player);
            Assert.That(note.gameObject.activeSelf, Is.False, "Leaving early dismisses only the portal hint.");
            Assert.That(((System.Threading.CancellationTokenSource)countdown).IsCancellationRequested, Is.True);

            Call(portal, "OnPlayerActorEntered", null, player);
            information.Execute(new UIDisplayNoteCommand("神树壹层"));
            Call(portal, "OnPlayerActorExited", null, player);
            Assert.That(note.gameObject.activeSelf, Is.True);
            Assert.That(text.text, Is.EqualTo("神树壹层"));
            Call(portal, "OnPlayerActorEntered", null, player);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(portal.ObjectInfo.Id, 0));
            Assert.That(note.gameObject.activeSelf, Is.True);
            Assert.That(text.text, Is.EqualTo("神树壹层"), "Deactivation must preserve a newer general message.");
            native.Clear();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalRealFloorTransitionKeepsAuthoredArrivalName()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "1");
            var portal = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().First(obj => obj.IsActivated);
            var platform = portal.GetGameEntity().GetComponent<StandingPlatformController>();
            var information = Get<InformationManager>();
            var native = (NativeInformationView)Field(information, "_nativeInformation");
            var text = (TextMeshProUGUI)Field(native, "_noteText");
            var note = (RectTransform)Field(native, "_note");
            native.Clear();
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, platform.LayerIndex));
            Vector3 platformPosition = portal.GetGameEntity().Transform.Position;
            player.Transform.Position = new Vector3(platformPosition.x, platform.GetPlatformHeight(), platformPosition.z);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m16", "3"), "real lotus transport to floor three");
            yield return Wait(() => note.gameObject.activeSelf && text.text == "神树叁层", "authored script arrival floor name");

            GameScene destination = Get<SceneManager>().GetCurrentScene();
            var destinationPortal = destination.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>()
                .Single(obj => obj.ObjectInfo.Id == 6 && obj.IsActivated);
            var destinationPlatform = destinationPortal.GetGameEntity().GetComponent<StandingPlatformController>();
            var destinationPlayer = destination.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, destinationPlatform.LayerIndex));
            Vector3 destinationPosition = destinationPortal.GetGameEntity().Transform.Position;
            destinationPlayer.Transform.Position = new Vector3(destinationPosition.x,
                destinationPlatform.GetPlatformHeight(), destinationPosition.z);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That((bool)Field(destinationPortal, "_isCountdownPending"), Is.True,
                "The real destination lotus trigger must have entered its countdown while the arrival name is visible.");
            Assert.That(note.gameObject.activeSelf, Is.True, "Destination platform entry must preserve the visible arrival note.");
            Assert.That(text.text, Is.EqualTo("神树叁层"));

            for (int frame = 0; frame < 5; frame++)
                yield return null;
            Assert.That(note.gameObject.activeSelf, Is.True, "A hidden note's stale text must not pass the arrival-name regression.");
            Assert.That(text.text, Is.EqualTo("神树叁层"), "The destination lotus must not overwrite the script's real floor label.");
            string captures = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!Application.isBatchMode && !string.IsNullOrEmpty(captures))
            {
                yield return new WaitForEndOfFrame();
                Assert.That(note.gameObject.activeSelf, Is.True);
                Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    Directory.CreateDirectory(captures);
                    File.WriteAllBytes(Path.Combine(captures, $"{Constants.GameConstants.AppName}-F94-portal-arrival-m16-3.png"), frame.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.Destroy(frame);
                }
            }
            SceneStorageLoad("q01", "b");
        }
#endif
    }
}

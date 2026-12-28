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
        private static System.Collections.Generic.List<(UnityEngine.UIElements.VisualElement Band, float Age, bool Note, bool Field)> Notices(UI.Field.FieldHud.Notices notices) =>
            (System.Collections.Generic.List<(UnityEngine.UIElements.VisualElement, float, bool, bool)>)Field(notices, "_items");

        private static string NoticeText(UnityEngine.UIElements.VisualElement band) =>
            ((UnityEngine.UIElements.Label)band[0]).text;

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

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator StorySkillsShowOneHeadMessagePerNewSkill()
        {
            yield return BootAndEnter();
            var native = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
            var messages = (IList)Field(native, "_messages");
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            native.Clear();

#if PAL3
            // Q01 script 1806 and Q06 script 1204.
            const string first = "景天习得绣口锦心咒";
            const string second = "雪见习得绿波红露斩";
            const int secondSkill = 4201;
#elif PAL3A
            // Q02 script 1061 and Q09 script 3008.
            const string first = "南宫煌习得万剑诀";
            const string second = "温慧习得乾坤一掷";
            const int secondSkill = 4206;
#endif
            Pal3.Instance.Execute(new ActorAddSkillCommand(0, 4103));
            Assert.That(messages.Count, Is.EqualTo(1));
            Assert.That(((TextMeshProUGUI)Field(messages[0], "Text")).text, Is.EqualTo(first));
            Assert.That(progress.TrySetSkillUses(0, 4103, 3), Is.True);
            Pal3.Instance.Execute(new ActorAddSkillCommand(0, 4103));
            Pal3.Instance.Execute(new ActorAddSkillCommand(0, 99999));
            Pal3.Instance.Execute(new ActorAddSkillCommand(99, secondSkill));
            Assert.That(messages.Count, Is.EqualTo(1));
            Assert.That(progress.GetSkills(0).Single(skill => skill.Id == 4103).Uses, Is.EqualTo(3));

            Pal3.Instance.Execute(new ActorAddSkillCommand(1, secondSkill));
            Assert.That(messages.Count, Is.EqualTo(2));
            Assert.That(((TextMeshProUGUI)Field(messages[1], "Text")).text, Is.EqualTo(second));

            var saved = progress.CaptureProgress();
            native.Clear();
            progress.RestoreProgress(saved);
            Assert.That(messages.Count, Is.Zero);
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator StoryRecipeOnlyNotifiesAfterChoosingANewLearner()
        {
            yield return BootAndEnter();
            var native = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
            var messages = (IList)Field(native, "_messages");
            native.Clear();

            // Q06 script 1208. Select the last member in the test party (Zixuan).
            Pal3.Instance.Execute(new PlayerLearnComposeCommand(6202));
            Assert.That(messages.Count, Is.Zero);
            ButtonFor("学习").onClick.Invoke();
            Assert.That(Get<Dev.MainMenu>().IsServiceMenuOpen, Is.False);
            Assert.That(messages.Count, Is.EqualTo(1));
            Assert.That(((TextMeshProUGUI)Field(messages[0], "Text")).text, Is.EqualTo("紫萱习得金创药"));

            Pal3.Instance.Execute(new PlayerLearnComposeCommand(6202));
            ButtonFor("学习").onClick.Invoke();
            Assert.That(messages.Count, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TeamCommandsDuringFadeChangeMembershipWithoutQueueingMessages()
        {
            yield return BootAndEnter();
            var team = Get<GameSystems.Team.TeamManager>();
            var native = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
            var messages = (IList)Field(native, "_messages");
            var curtain = (UnityEngine.UI.Image)Field(Get<global::Pal3.Game.Camera.CameraManager>(), "_curtainImage");
            team.AddActor(Core.Contract.Enums.PlayerActorId.ChangQing);
            team.AddActor(Core.Contract.Enums.PlayerActorId.XueJian);
            native.Clear();

            // M15 script 1001 removes both actors between fade-out and fade-in.
            Pal3.Instance.Execute(new CameraFadeOutCommand());
            yield return Wait(() => curtain.color.a > .99f, "fade out");
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(4, 0));
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 0));
            Assert.That(team.IsActorInTeam(Core.Contract.Enums.PlayerActorId.ChangQing), Is.False);
            Assert.That(team.IsActorInTeam(Core.Contract.Enums.PlayerActorId.XueJian), Is.False);
            Assert.That(messages.Count, Is.Zero);

            Pal3.Instance.Execute(new CameraFadeInCommand());
            yield return Wait(() => curtain.color.a < .01f, "fade in");
            Assert.That(messages.Count, Is.Zero);
            Pal3.Instance.Execute(new TeamSetMembershipCommand(1, 1));
            Assert.That(messages.Count, Is.EqualTo(1));
            Assert.That(((TextMeshProUGUI)Field(messages[0], "Text")).text, Is.EqualTo("雪见加入队伍"));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TeamCommandsStackHeadMessagesInScriptOrder()
        {
            yield return BootAndEnter();
            var native = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
            native.Clear();

            var team = Get<GameSystems.Team.TeamManager>();
            team.AddActor(Core.Contract.Enums.PlayerActorId.ChangQing);
            Assert.That(((IList)Field(native, "_messages")).Count, Is.Zero);

            // Q08 script 123 replaces Changqing with Zixuan in consecutive instructions.
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(4, 0));
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(3, 1));
            Pal3.Instance.Execute(new TeamSetMembershipCommand(3, 1));

            var messages = (IList)Field(native, "_messages");
            Assert.That(messages.Count, Is.EqualTo(3));
            var leave = (TextMeshProUGUI)Field(messages[0], "Text");
            var join = (TextMeshProUGUI)Field(messages[1], "Text");
            Assert.That(leave.text, Is.EqualTo("长卿离开队伍"));
            Assert.That(join.text, Is.EqualTo("紫萱加入队伍"));
            Assert.That(leave.rectTransform.anchoredPosition.y, Is.GreaterThan(join.rectTransform.anchoredPosition.y));
            Assert.That(((TextMeshProUGUI)Field(messages[2], "Text")).text, Is.EqualTo(join.text));
            native.Update(5f);
            Assert.That(messages.Count, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalHintDoesNotRestartAndOnlyClearsItsOwnMessage()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "1");
            var portal = scene.GetAllSceneObjects().Values.OfType<DivineTreePortalObject>().First(obj => obj.IsActivated);
            var information = Get<InformationManager>();
            var native = (NativeInformationView)Field(information, "_nativeInformation");
            var note = (RectTransform)Field(native, "_note");
            var text = (TextMeshProUGUI)Field(native, "_noteText");
            native.Clear();
            portal.EnterPlatform();
            object countdown = Field(portal, "_cancellationTokenSource");
            native.Update(1f);
            portal.EnterPlatform();
            Assert.That(Field(portal, "_cancellationTokenSource"), Is.SameAs(countdown), "Duplicate physics entries must not restart the four-second countdown.");
            Assert.That((float)Field(native, "_noteAge"), Is.EqualTo(1f));
            portal.CancelCountdown();
            Assert.That(note.gameObject.activeSelf, Is.False, "Leaving early dismisses only the portal hint.");
            Assert.That(((System.Threading.CancellationTokenSource)countdown).IsCancellationRequested, Is.True);

            portal.EnterPlatform();
            information.Execute(new UIDisplayNoteCommand("神树壹层"));
            portal.CancelCountdown();
            Assert.That(note.gameObject.activeSelf, Is.True);
            Assert.That(text.text, Is.EqualTo("神树壹层"));
            portal.EnterPlatform();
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
            yield return Wait(() => (bool)Field(destinationPortal, "_isCountdownPending"),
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
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePortalQ02StillUsesThreeSecondPlatformEntry()
        {
            yield return BootAndEnter();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                GameScene scene = SceneStorageLoad("q02", "x");
                var portal = (DivineTreePortalObject)scene.GetSceneObject(14);
                var platform = portal.GetGameEntity().GetComponent<StandingPlatformController>();
                Vector3 center = portal.GetGameEntity().Transform.Position;
                scene.GetActorGameEntity(0).Transform.Position = new Vector3(center.x, platform.GetPlatformHeight(), center.z);
                Physics.SyncTransforms();
                yield return Wait(() => (bool)Field(portal, "_isCountdownPending"), "Q02 automatic trigger");
                var clock = Engine.Services.GameTimeProvider.Instance;
                double entered = clock.TimeSinceStartup;
                yield return Wait(() => (bool)Field(portal, "_isInteractionInProgress"), "Q02 automatic transport");
                Assert.That(clock.TimeSinceStartup - entered, Is.EqualTo(3d).Within(.1d));
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
                Pal3.Instance.Execute(new ResetGameStateCommand());
            }
        }
#endif
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        private static SkiSession SkiNativeSession(MiniGameScreen screen) => (SkiSession)screen.Tick.Target;

        private static Button SkiNativeModal(MiniGameScreen screen) => Pal3MiniGameSoundsButton(screen, "Ski message");

        private static IEnumerator SkiNativeBegin(MiniGameScreen screen)
        {
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Instructions));
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen, .625f);
            Assert.That(SkiNativeSession(screen).State.CanAcceptModal, Is.True);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Running));
            Assert.That(SkiNativeSession(screen).State.Seconds, Is.EqualTo(59));
        }

        private static IEnumerator SkiNativeShowResult(MiniGameScreen screen, bool finishInCourseTick = true)
        {
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            if (finishInCourseTick)
            {
                // The controlled .01 course callback has already advanced the newly queued effect by .01.
                // Stay safely before2.5, then cross it; do not invent an exact boundary by subtracting a rounded alpha.
                yield return Pal3MiniGameSoundsFrame(screen, 2);
                Assert.That(SkiNativeSession(screen).State.ExitFadeComplete, Is.False);
                Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
                yield return Pal3MiniGameSoundsFrame(screen, .5f);
            }
            else
            {
                // Actual button/Cancel callback outside Tick: no exit-age contribution preceded this exact2.5.
                yield return Pal3MiniGameSoundsFrame(screen, 2.5f);
                Assert.That(SkiNativeSession(screen).State.ExitFadeAlpha, Is.EqualTo(1));
                Assert.That(SkiNativeSession(screen).State.ExitFadeComplete, Is.False);
                Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
                yield return Pal3MiniGameSoundsFrame(screen, 1f / 64);
            }
            Assert.That((float)Field(SkiNativeSession(screen), "_speed"), Is.Zero);
            Assert.That(SkiNativeSession(screen).State.ExitFadeComplete, Is.True);
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Finishing), "The slider observes completion on its next callback, before the new effect update.");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Result));
            Assert.That(SkiNativeSession(screen).State.CanAcceptModal, Is.False);
        }

        private static IEnumerator SkiNativeResultReady(MiniGameScreen screen)
        {
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen, .5f);
            Assert.That(SkiNativeSession(screen).State.CanAcceptModal, Is.False);
            yield return Pal3MiniGameSoundsFrame(screen, .125f);
            Assert.That(SkiNativeSession(screen).State.CanAcceptModal, Is.True);
        }

        private static IEnumerator SkiNativeCollectFirstByRealOverlap(MiniGameScreen screen)
        {
            SkiSession session = SkiNativeSession(screen);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Running));
            var models = (GameObject[])Field(session, "_treasureModels");
            Pal3MiniGameSoundsSetSkiPosition(screen, 0);
            Bounds body = SkiMotionActorWorld(screen);
            Bounds item = SkiMotionFirstTreasureLocal(screen);
            Bounds cached = ((Bounds[])Field(session, "_treasureBounds"))[0];
            Assert.That(Vector3.Distance(cached.center, item.center), Is.LessThan(.00001));
            Assert.That(Vector3.Distance(cached.size, item.size), Is.LessThan(.00001));
            models[0].transform.position = body.center - item.center;
            Assert.That(body.Intersects(new Bounds(item.center + models[0].transform.position, item.size)), Is.True);
            yield return Pal3MiniGameSoundsFrame(screen, .001f);
            CollectionAssert.AreEqual(new[] { 6019 }, session.State.Collected);
            Assert.That(models[0].GetComponentsInChildren<Renderer>(true).All(renderer => !renderer.enabled), Is.True);
        }

        private static IEnumerator SkiNativeReachControlledFinish(MiniGameScreen screen)
        {
            var route = (SkiRoute)Field(SkiNativeSession(screen), "_route");
            // Controlled route-position fixture only. Real AdvanceCourse decides success; never call Finish or write its state.
            Pal3MiniGameSoundsSetSkiPosition(screen, route.Length - .001f);
            yield return Pal3MiniGameSoundsFrame(screen, .01f);
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            Assert.That(SkiNativeSession(screen).State.Success, Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiNativeFreshMouseInstructionAdmissionKeepsTheFullViewportCameraAndOriginalHudAtThreeRatios()
        {
            yield return BootAndEnter();
            yield return NaturalRouteFocusGameView();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            SkiSession session = SkiNativeSession(screen);
            Assert.That(screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.False);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Instructions));
            Assert.That(session.State.Seconds, Is.EqualTo(59));
            Assert.That(screen.Board.gameObject.activeSelf, Is.False);
            Assert.That(SkiNativeModal(screen).interactable, Is.False);
            Vector2 point = AppraisalNativePoint(SkiNativeModal(screen));
            yield return AppraisalNativeMouse(devices.Mouse, point, true);
            yield return Pal3MiniGameSoundsFrame(screen, .625f);
            Assert.That(session.State.CanAcceptModal, Is.True);
            yield return AppraisalNativeMouse(devices.Mouse, point, false);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Instructions), "A press before the gate cannot become an accepted release after it.");
            yield return Pal3MiniGameSoundsFrame(screen, 3);
            Assert.That(session.State.EntryFadeAlpha, Is.Zero);
            Assert.That((float)Field(session, "_distance"), Is.Zero);
            yield return SkiNativeCaptureThreeRatios(screen, "instructions");
            yield return Activate(SkiNativeModal(screen), "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Running));
            Assert.That((float)Field(session, "_distance"), Is.Zero);
            Assert.That((float)Field(session, "_jump"), Is.Zero, "The modal click must not also trigger the game beneath it.");
            yield return SkiNativeCaptureThreeRatios(screen, "running");
            yield return Pal3MiniGameSoundsFrame(screen, 1);
            Assert.That(session.State.Seconds, Is.EqualTo(59));
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 512);
            Assert.That(session.State.Seconds, Is.EqualTo(58));
            Image units = screen.Canvas.GetComponentsInChildren<Image>(true).Single(image => image.name == "Seconds units");
            Assert.That(units.sprite.name, Is.EqualTo(@"subgame\appraise\number\8.tga"));
            yield return Activate(Pal3MiniGameSoundsButton(screen, "Ski jump"), "touch");
            Assert.That((float)Field(session, "_jump"), Is.Zero, "A pointer event queues a request; it does not advance world motion.");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(SkiMotionSkier(screen).Action, Is.EqualTo("h05"));
            Assert.That((float)Field(session, "_jump"), Is.Zero, "Native StartJump begins at ground height in this callback.");
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 64);
            Assert.That((float)Field(session, "_jump"), Is.GreaterThan(0));
            var route = (SkiRoute)Field(session, "_route");
            Pal3MiniGameSoundsSetSkiPosition(screen, route.Length / 2); // Controlled producer position; real course Tick admits the warning.
            yield return Pal3MiniGameSoundsFrame(screen, .001f);
            Assert.That(session.State.WarningVisible, Is.True);
            Assert.That(session.State.WarningFrame, Is.Zero);
            yield return SkiNativeCaptureThreeRatios(screen, "warning-a");
            yield return Pal3MiniGameSoundsFrame(screen, .25f);
            Assert.That(session.State.WarningFrame, Is.EqualTo(1));
            yield return SkiNativeCaptureThreeRatios(screen, "warning-b");
            yield return Activate(Pal3MiniGameSoundsButton(screen, "Ski end"), "mouse");
            yield return SkiNativeShowResult(screen, finishInCourseTick: false);
            yield return SkiNativeCaptureThreeRatios(screen, "result");
            yield return SkiNativeResultReady(screen);
            yield return Activate(SkiNativeModal(screen), "mouse");
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiNativeWideViewResizesAndAcceptsInputBeyondTheOriginalFrame()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            using MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiSession session = SkiNativeSession(screen);
            var image = (RawImage)Field(Field(session, "_stage"), "_image");
            var original = (RenderTexture)image.texture;
            var size = new Vector2Int(2340, 1080);
            Action restore = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                yield return Pal3MiniGameSoundsFrame(screen);
                var wide = (RenderTexture)image.texture;
                Assert.That(new Vector2Int(wide.width, wide.height), Is.EqualTo(size));
                Assert.That(original == wide || original == null || !original.IsCreated(), Is.True);

                var route = (SkiRoute)Field(session, "_route");
                Pal3MiniGameSoundsSetSkiPosition(screen, route.Length / 2);
                yield return Pal3MiniGameSoundsFrame(screen, .001f);
                Assert.That(session.State.WarningVisible, Is.True);
                foreach (int x in new[] { 24, size.x - 24 })
                {
                    Vector2 point = new Vector2(x, size.y / 2);
                    yield return AppraisalNativeMouse(devices.Mouse, point, true);
                    Assert.That((bool)Field(session, "_accelerateRequested"), Is.True);
                    yield return AppraisalNativeMouse(devices.Mouse, point, false);
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That((bool)Field(session, "_accelerateRequested"), Is.False);
                }
                yield return Activate(Pal3MiniGameSoundsButton(screen, "Ski accelerate"), "touch");
                Assert.That((bool)Field(session, "_accelerateRequested"), Is.True);
                Assert.That(image.texture, Is.SameAs(wide));
            }
            finally
            {
                restore();
            }
            yield return AppraisalNativeUiReady();
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(new Vector2Int(image.texture.width, image.texture.height), Is.EqualTo(screen.ViewportPixels));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiNativeControlled107And129KeepTheirWaitersUntilAtomicOverflowRetryAndOneCallback()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            Get<MiniGameHost>().Runtime.Context.Options.SkiSpeedScale = .01f; // Controlled contact fixture, not a native course-speed claim.
            foreach (ushort opcode in new ushort[] { 107, 129 })
            {
                Pal3MiniGameSoundsSetQuantity(6019, int.MaxValue);
                var inventory = Get<InventoryManager>();
                var before = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                Func<bool> pausePolicy = Get<ScriptManager>().SuspendUpdates;
                using var owner = new SkiNativeScriptOwner(opcode);
                var host = Get<MiniGameHost>();
                yield return Wait(() => host.Current is { IsReady: true }, "controlled real Ski opcode opens its actual host");
                MiniGameScreen screen = host.Current;
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                Assert.That(Get<ScriptManager>().SuspendUpdates, Is.SameAs(pausePolicy));
                Assert.That(owner.Runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.Tail), Is.Zero);
                yield return SkiNativeBegin(screen);
                int sounds = scope.Sounds.Count;
                yield return SkiNativeCollectFirstByRealOverlap(screen);
                Assert.That(scope.Sounds.Skip(sounds), Is.EqualTo(new[] { "wa006" }));
                SkiNativeAssertPickupVisible(screen, 6019);
                yield return SkiNativeReachControlledFinish(screen);
                yield return SkiNativeShowResult(screen);
                yield return SkiNativeResultReady(screen);
                var oldModal = SkiNativeModal(screen).onClick;
                yield return Activate(SkiNativeModal(screen), opcode == 107 ? "mouse" : "touch");
                Assert.That(screen.IsOpen, Is.True);
                Assert.That(Pal3MiniGameSoundsButton(screen, "Ski abandon rewards").gameObject.activeInHierarchy, Is.True);
                CollectionAssert.AreEquivalent(before, inventory.GetAllItems());
                Assert.That(owner.Runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.CallbackCount), Is.Zero);
                Pal3MiniGameSoundsSetQuantity(6019, int.MaxValue - 1);
                yield return Activate(SkiNativeModal(screen), "mouse");
                yield return Wait(() => owner.Runner.IsCompleted && Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "actual caller tail and completion script");
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(inventory.GetQuantity(6019), Is.EqualTo(int.MaxValue));
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.Tail), Is.EqualTo(20));
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.CallbackCount), Is.EqualTo(1));
                Assert.That(owner.CallbackDispatches, Is.EqualTo(1));
                oldModal.Invoke();
                screen.Advance(20, new MiniGameInput { Primary = true });
                yield return null;
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.CallbackCount), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(6019), Is.EqualTo(int.MaxValue));
                Assert.That(owner.CallbackDispatches, Is.EqualTo(1));
                Assert.That(scope.Sounds.Skip(sounds), Is.EqualTo(new[] { "wa006" }));
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiNativeTitleListsCollectedItemsWithoutGrantingThemAndResetRetiresAPendingStoryOwner()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            using var devices = new AppraisalNativeDevices();
            var menu = Get<MainMenu>();
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Ski);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return Activate(ButtonFor("把臂同游"), "pad");
            yield return Activate(ButtonFor("滑雪"), "pad");
            yield return Activate(ButtonFor("开始游戏"), "pad");
            var runtime = menu.TitleReplays.Runtime;
            MiniGameScreen title = runtime.Current;
            yield return Wait(() => title.IsReady, "actual title Ski screen");
            title.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            title.Context.PlaySound = _ => { }; // Dispatch sink only; no audio forwarding.
            Assert.That(title.Context.SkiRewardsAllowed, Is.False);
            Assert.That(Get<SaveManager>().CanSave(), Is.False);
            var sandbox = (global::Pal3.MiniGames.MiniGameSandboxState)title.Context.Economy;
            var inventory = Get<InventoryManager>();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            yield return SkiNativeBegin(title);
            yield return SkiNativeCollectFirstByRealOverlap(title);
            yield return SkiNativeReachControlledFinish(title);
            yield return SkiNativeShowResult(title);
            Assert.That(title.Status.text, Does.Contain(title.Resources.GetGameItemInfos()[6019].Name));
            Assert.That(sandbox.Items, Is.Empty, "Title suppresses sandbox grants too, while keeping the original result list.");
            yield return SkiNativeResultReady(title);
            yield return Pal3MiniGameSoundsFrame(title, input: new MiniGameInput { Primary = true });
            yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen, "successful title Ski returns to its real selection");
            Assert.That(View().Title, Is.EqualTo("把臂同游"));
            Assert.That(sandbox.Items, Is.Empty);
            CollectionAssert.AreEquivalent(items, inventory.GetAllItems());
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);

            SceneStorageLoad("q01", "yn09a"); // Controlled valid-world lifecycle fixture, not a natural M22 route.
            using var scope = new Pal3MiniGameSoundScope();
            using var owner = new SkiNativeScriptOwner(107);
            var host = Get<MiniGameHost>();
            yield return Wait(() => host.Current is { IsReady: true }, "second real Ski owner");
            MiniGameScreen retired = host.Current;
            retired.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return SkiNativeBegin(retired);
            yield return SkiNativeCollectFirstByRealOverlap(retired);
            yield return SkiNativeReachControlledFinish(retired);
            yield return SkiNativeShowResult(retired);
            yield return SkiNativeResultReady(retired);
            var oldClaim = SkiNativeModal(retired).onClick;
            object stage = Field(SkiNativeSession(retired), "_stage");
            var preview = (global::Pal3.ResourceBrowser.ResourceModelPreview)Field(stage, "_preview");
            GameObject root = preview.Root;
            var texture = (RenderTexture)((RawImage)Field(stage, "_image")).texture;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return null;
            Assert.That(retired.IsOpen, Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(root == null, Is.True);
            Assert.That(texture == null || !texture.IsCreated(), Is.True);
            var resetItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int resetMoney = inventory.GetTotalMoney();
            oldClaim.Invoke();
            retired.Advance(10, new MiniGameInput { Primary = true });
            yield return null;
            CollectionAssert.AreEquivalent(resetItems, inventory.GetAllItems());
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(resetMoney));
            Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.CallbackCount), Is.Zero);
            Assert.That(owner.CallbackDispatches, Is.Zero, "The passive command observer survives Reset; cleared globals must not hide a callback that actually ran.");
            Assert.That(Get<IUserVariableStore<ushort, int>>().Get(SkiNativeScriptOwner.Tail), Is.Zero);
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            AssertQaAudioMuted();
        }

        private static string SkiNativeText(MiniGameScreen screen, int id)
        {
            Match match = Regex.Match(screen.Resources.ReadBaseDataText("AssisLang.lang"), $@"(?m)^\s*Lang{id:000}\s+\$([^&]+)&");
            Assert.That(match.Success, Is.True);
            return match.Groups[1].Value;
        }

        private static void SkiNativeAssertPickupVisible(MiniGameScreen screen, int id)
        {
            TextMeshProUGUI label = screen.Canvas.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(item => item.name == "Native ski pickup0");
            Assert.That(label.gameObject.activeInHierarchy && label.enabled, Is.True);
            Assert.That(label.text, Is.EqualTo(SkiNativeText(screen, 157) + screen.Resources.GetGameItemInfos()[id].Name));
            label.ForceMeshUpdate();
            Assert.That(label.isTextTruncated, Is.False);
            Assert.That(label.textInfo.characterCount, Is.EqualTo(label.text.Length));
            var frame = screen.Canvas.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Ski pickup frame");
            Assert.That(frame.gameObject.activeInHierarchy, Is.True);
            foreach (var glyph in label.textInfo.characterInfo.Take(label.textInfo.characterCount))
            {
                if (char.IsWhiteSpace(glyph.character))
                    continue;
                Assert.That(glyph.isVisible, Is.True, glyph.character.ToString());
                Assert.That(frame.rect.Contains(frame.InverseTransformPoint(label.transform.TransformPoint(glyph.bottomLeft))), Is.True);
                Assert.That(frame.rect.Contains(frame.InverseTransformPoint(label.transform.TransformPoint(glyph.topRight))), Is.True);
            }
            Assert.That(label.fontSize, Is.EqualTo(20));
            Assert.That(label.color.r, Is.EqualTo(1));
            Assert.That(label.color.g, Is.EqualTo(1));
            Assert.That(label.color.b, Is.EqualTo(1));
            Assert.That(label.color.a, Is.EqualTo(SkiNativeSession(screen).State.CollectionAlpha(0)).Within(.00001));
            Assert.That(label.color.a, Is.GreaterThan(0));
        }

        private static IEnumerator SkiNativeCaptureThreeRatios(MiniGameScreen screen, string phase)
        {
            object stage = Field(SkiNativeSession(screen), "_stage");
            var image = (RawImage)Field(stage, "_image");
            var preview = (global::Pal3.ResourceBrowser.ResourceModelPreview)Field(stage, "_preview");
            var camera = (Camera)Field(preview, "_camera");
            var route = (SkiRoute)Field(SkiNativeSession(screen), "_route");
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    yield return new WaitForEndOfFrame();
                    Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
                    Assert.That(image.rectTransform.parent, Is.SameAs(screen.Root));
                    var corners = new Vector3[4];
                    void AssertFullScreen(RectTransform rect)
                    {
                        rect.GetWorldCorners(corners);
                        Assert.That(Vector2.Distance(corners[0], Vector2.zero), Is.LessThan(1f), rect.name);
                        Assert.That(Vector2.Distance(corners[2], size), Is.LessThan(1f), rect.name);
                    }

                    AssertFullScreen(image.rectTransform);
                    AssertFullScreen((RectTransform)screen.Root.GetComponentsInChildren<MiniGamePointer>(true)
                        .Single(pointer => pointer.name == "Ski world input").transform);
                    AssertFullScreen((RectTransform)SkiNativeModal(screen).transform);
                    Assert.That(image.uvRect, Is.EqualTo(new Rect(0, 0, 1, 1)));
                    Assert.That(new Vector2Int(image.texture.width, image.texture.height), Is.EqualTo(size));
                    Assert.That(camera.aspect, Is.EqualTo(size.x / (float)size.y).Within(.00001));
                    Assert.That(camera.fieldOfView, Is.EqualTo(19.646858827520717).Within(.0001));
                    Assert.That(camera.nearClipPlane, Is.EqualTo(2.5f));
                    Assert.That(camera.farClipPlane, Is.EqualTo(300f));
                    Vector3 target = route.Sample((float)Field(SkiNativeSession(screen), "_distance")) + Vector3.up * 10;
                    Assert.That(Vector3.Distance(camera.transform.position, target), Is.EqualTo(39).Within(.001));
                    Assert.That(Vector3.Dot(camera.transform.forward, (target - camera.transform.position).normalized), Is.GreaterThan(.99999f));
                    Assert.That(camera.transform.forward.y, Is.EqualTo(-.8290375725550417).Within(.00001));
                    Image timer = screen.Canvas.GetComponentsInChildren<Image>(true).Single(item => item.name == "Native timer");
                    Assert.That(timer.rectTransform.sizeDelta, Is.EqualTo(new Vector2(119, 92)));
                    float halfWidth = Screen.safeArea.width / (2 * screen.Canvas.scaleFactor * screen.Root.localScale.x);
                    Assert.That(timer.rectTransform.anchoredPosition.x, Is.EqualTo(halfWidth - 59.5f).Within(.01f));
                    Assert.That(timer.rectTransform.anchoredPosition.y, Is.EqualTo(254).Within(.01f));
                    Assert.That(timer.sprite.name, Is.EqualTo(@"subgame\skee\skeetimebk.tga"));
                    Assert.That(timer.sprite.rect.size, Is.EqualTo(new Vector2(122, 92)));
                    Image warning = screen.Canvas.GetComponentsInChildren<Image>(true).Single(item => item.name == "Snowball warning");
                    Assert.That(warning.rectTransform.sizeDelta, Is.EqualTo(new Vector2(56, 64)));
                    Assert.That(warning.rectTransform.anchoredPosition.x, Is.EqualTo(halfWidth - 128).Within(.01f));
                    Assert.That(warning.rectTransform.anchoredPosition.y, Is.EqualTo(68));
                    if (phase is "instructions" or "result")
                    {
                        RectTransform card = screen.Root.GetComponentsInChildren<RectTransform>()
                            .Single(rect => rect.name == "Native note");
                        Assert.That(card.position.x, Is.EqualTo(Screen.safeArea.center.x).Within(1));
                        if (phase == "result")
                            Assert.That(card.position.y, Is.EqualTo(Screen.safeArea.center.y).Within(1));
                        Assert.That(screen.Status.alignment, Is.EqualTo(TMPro.TextAlignmentOptions.Center));
                    }
                    else
                    {
                        foreach (string name in new[] { "Ski jump", "Ski accelerate", "Ski end" })
                        {
                            var button = Pal3MiniGameSoundsButton(screen, name);
                            ((RectTransform)button.transform).GetWorldCorners(corners);
                            Assert.That(Screen.safeArea.Contains(corners[0]), Is.True, name);
                            Assert.That(Screen.safeArea.Contains(corners[2]), Is.True, name);
                        }
                        Assert.That(Pal3MiniGameSoundsButton(screen, "Ski accelerate").interactable,
                            Is.EqualTo(phase.StartsWith("warning", StringComparison.Ordinal)));
                    }
                    Assert.That(warning.sprite.rect.size, Is.EqualTo(new Vector2(64, 64)));
                    if (phase.StartsWith("warning", StringComparison.Ordinal))
                    {
                        Assert.That(warning.gameObject.activeInHierarchy, Is.EqualTo(!Application.isMobilePlatform));
                        Assert.That(warning.sprite.name, Is.EqualTo(@"subgame\skee\sb" + SkiNativeSession(screen).State.WarningFrame + ".tga"));
                    }
                    Color32[] worldPixels = AppraisalNativeRead((RenderTexture)image.texture, "ski-world-" + phase + "-" + size.x, write: true);
                    Assert.That(worldPixels.Count(pixel => pixel.r + pixel.g + pixel.b > 60), Is.GreaterThan(100), "The bound full-viewport world texture must contain actual rendered content.");
                    Texture2D capture = ScreenCapture.CaptureScreenshotAsTexture();
                    try
                    {
                        Assert.That(new Vector2Int(capture.width, capture.height), Is.EqualTo(size));
                        if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string directory, "SkiNative"))
                        {
                            string name = phase + "-" + size.x + "x" + size.y;
                            File.WriteAllBytes(Path.Combine(directory, name + ".png"), capture.EncodeToPNG());
                            File.WriteAllText(Path.Combine(directory, name + ".json"), Newtonsoft.Json.JsonConvert.SerializeObject(new
                            {
                                capture.width,
                                capture.height,
                                frame = Time.frameCount,
                                phase,
                                canvasMode = screen.Canvas.renderMode.ToString(),
                                scope = "Actual normal Overlay ScreenCapture after a real end-of-frame; no camera/canvas swap",
                                seconds = SkiNativeSession(screen).State.Seconds,
                                warningFrame = SkiNativeSession(screen).State.WarningFrame,
                                gameOnlyMuted = true,
                            }));
                        }
                    }
                    finally
                    {
                        Object.Destroy(capture);
                    }
                }
                finally
                {
                    restore();
                }
            }
            yield return AppraisalNativeUiReady();
            yield return Pal3MiniGameSoundsFrame(screen);
        }

        private sealed class SkiNativeScriptOwner : IDisposable, ICommandExecutor<ScriptVarAddValueCommand>
        {
            internal const ushort Tail = 0xF6B0;
            internal const ushort CallbackCount = 0xF6B1;
            private const uint OwnerId = 60107;
            private const uint CallbackId = 60129;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            internal readonly PalScriptRunner Runner;

            internal int CallbackDispatches
            {
                get; private set;
            }

            public void Execute(ScriptVarAddValueCommand command)
            {
                if (command.Variable == CallbackCount)
                    CallbackDispatches++;
            }

            internal SkiNativeScriptOwner(ushort opcode)
            {
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_file.ScriptBlocks.ContainsKey(OwnerId) || _file.ScriptBlocks.ContainsKey(CallbackId), Is.False);
                Get<IUserVariableStore<ushort, int>>().Set(Tail, 0);
                Get<IUserVariableStore<ushort, int>>().Set(CallbackCount, 0);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
                try
                {
                    _file.ScriptBlocks.Add(CallbackId, Block(CallbackId, 14, CallbackCount, 1));
                    using var stream = new MemoryStream();
                    using var writer = new BinaryWriter(stream);
                    writer.Write(opcode);
                    writer.Write((ushort)0);
                    writer.Write((int)CallbackId);
                    writer.Write(Block(OwnerId, 13, Tail, 20).ScriptData);
                    _file.ScriptBlocks.Add(OwnerId, new SceScriptBlock
                    {
                        Id = OwnerId,
                        Description = "Controlled real107/129 waiter and callback, not original M22/1001 natural entry",
                        ScriptData = stream.ToArray(),
                        UserVariables = Array.Empty<SceUserVarInfo>(),
                    });
                    Assert.That(_scripts.TryAddScript(OwnerId, false, out Runner), Is.True);
                }
                catch
                {
                    _file.ScriptBlocks.Remove(OwnerId);
                    _file.ScriptBlocks.Remove(CallbackId);
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    throw;
                }
            }

            private static SceScriptBlock Block(uint id, ushort opcode, ushort variable, int value)
            {
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write(opcode);
                writer.Write((ushort)1);
                writer.Write(value);
                writer.Write(variable);
                return new SceScriptBlock
                {
                    Id = id,
                    Description = "Controlled Ski marker/callback body",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                };
            }

            public void Dispose()
            {
                try
                {
                    Call(_scripts, "ClearScripts");
                    _file.ScriptBlocks.Remove(OwnerId);
                    _file.ScriptBlocks.Remove(CallbackId);
                }
                finally
                {
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                }
            }
        }
    }
}
#endif

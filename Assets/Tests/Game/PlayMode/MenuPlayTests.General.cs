// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Engine.Services;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ComboCatalogueRevealsOnlyPerformedFormations()
        {
            yield return BootAndEnter();
#if PAL3
            var progress = Get<GameSystems.Battle.BattleManager>().Progress;
#elif PAL3A
            var progress = Get<GameSystems.Special.TitleAchievementManager>();
#endif
            var slot = progress.Capture();
            slot.CombinedAttackFlags = 1;
            progress.Restore(slot);
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
            yield return null;
            var screen = Field(menu, "_party");
            var book = (UI.Party.CollectionMenu)Field(screen, "_book");
            Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, 3);
            var sheet = (VisualElement)Field(screen, "_comboSheet");
            var wheel = sheet.Q(className: "formation-wheel");
            Assert.That(wheel, Is.Not.Null);
            Assert.That(wheel.Query(className: "formation-member").ToList().Count,
                Is.EqualTo(book.Combos[0].Skill.MainActorRequirements.Count(id => id != 0)));
            Assert.That(wheel.Query().ToList().All(node => node.pickingMode == PickingMode.Ignore), Is.True);

            Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Right, null);
            Assert.That(sheet.Q(className: "formation-wheel"), Is.Null);
            Assert.That(sheet.Query<Label>().ToList().Select(label => label.text), Does.Contain("?"));
            var labels = sheet.parent.Query<Label>().ToList().Select(label => label.text).ToArray();
            Assert.That(labels, Does.Contain(book.Combos[0].Skill.Name));
            Assert.That(labels, Does.Not.Contain(book.Combos[1].Skill.Name));
            Assert.That(labels.Any(text => text.Contains(book.Combos[1].Trigger)), Is.False);
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CollectionOpensBeforeAcquiringTheJusticeBook()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<Settings.GameSettings>();
            var crafting = Get<GameSystems.Special.CraftingManager>();
            void SetOverride(bool enabled) => Assert.That(settings.TrySaveGlobalSettings(
                settings.IsTurnBasedCombatEnabled, settings.GameSpeed, settings.AllowMazeSaving, enabled, out _), Is.True);
#if PAL3A
            Pal3.Instance.Execute(new GameSwitchRenderingStateCommand(17));
            yield return null;
            var borrowed = Field(menu, "_party");
            Assert.That(Field(borrowed, "_entries"), Is.Not.Null);
            Assert.That(Field(borrowed, "_hall"), Is.EqualTo(0));
            Call(borrowed, "Back");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(crafting.JusticeBookEnabled, Is.False);
#endif
            menu.ShowMenu();
            try
            {
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                var screen = Field(menu, "_party");
                var cards = (UnityEngine.UIElements.VisualElement[])Field(screen, "_cards");
                Assert.That(cards[0].enabledInHierarchy, Is.False);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(1));
                Call(screen, "StepSection", -1);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(3));
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                var book = (UI.Party.CollectionMenu)Field(screen, "_book");
                Assert.That(book.Combos.Select(entry => entry.Skill.Id), Is.EqualTo(Enumerable.Range(501, 10)));
                for (int i = 0; i < book.Combos.Length; i++)
                {
                    Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, i);
                    Assert.That(Field(screen, "_index"), Is.EqualTo(i));
                }
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Right, null);
                Assert.That(Field(screen, "_index"), Is.Zero);
                Call(screen, "Back");
                Call(screen, "StepSection", 1);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(1));
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, 0);
                Assert.That(Field(screen, "_entries"), Is.Null);
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                Assert.That(Field(screen, "_entries"), Is.Not.Null);

                SetOverride(true);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(0));
                Assert.That(crafting.Capture().JusticeBookEnabled, Is.False);
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                Assert.That(Field(Field(menu, "_party"), "_hall"), Is.EqualTo(0));
                SetOverride(false);
                Assert.That(crafting.JusticeBookEnabled, Is.False);

                SetOverride(true);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
                SetOverride(false);
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                screen = Field(menu, "_party");
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(0));
                Assert.That(Field(screen, "_entries"), Is.Not.Null);
            }
            finally
            {
                menu.HideMenu();
                SetOverride(false);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(0));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToolkitPagesRenderAtFourResolutions()
        {
            yield return BootAndEnter();
#if PAL3A
            UnlockCrafting();
#endif
            Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var pages = new (string Name, string Owner, Action Open)[]
            {
                ("Status", "_party", () => menu.ShowPartyStatus()),
                ("Inventory", "_party", () => menu.ShowInventory()),
                ("Equipment", "_party", () => menu.ShowEquipment((PlayerActorId)0)),
                ("Skills", "_party", () => menu.ShowSpells((PlayerActorId)0)),
                ("Formation", "_party", () => menu.ShowFormation((PlayerActorId)0)),
                ("System", "_saves", () => Call(menu, "ShowSystem")),
                ("Settings", "_options", () => Call(menu, "ShowSettings")),
                ("Catalogue", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Catalogue)),
                ("Crafting", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Crafting)),
                ("Hotel", "_party", () => menu.ShowHotel("客栈", 200, "", "住宿", () => { }, () => { }, () => menu.ShowPartyStatus())),
#if PAL3
                ("Sword", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Sword)),
                ("Investment", "_party", () => menu.ShowPawnshopInvest(0, 0, 100000, 10000, 100000, _ => { }, () => menu.ShowPartyStatus())),
                ("PawnshopPolicy", "_party", () => menu.ShowPawnshopSettings(new[] { "综合", "装备", "药品" }, 0,
                    1, 1, 1, _ => { }, _ => { }, _ => { }, _ => { }, () => menu.ShowPartyStatus())),
#elif PAL3A
                ("Tasks", "_party", () => Call(Get<GameSystems.Special.CraftingManager>(), "ShowTasks", (Action)(() => { }))),
#endif
            };
            var originalSize = new Vector2Int(Screen.width, Screen.height);
            foreach (var size in new[] { new Vector2Int(1440, 1080), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restoreSize = SetRenderSize(size);
                try
                {
                    yield return null;
                    yield return null;
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));

                    foreach (var (page, owner, open) in pages)
                    {
                        open();
                        yield return null;
                        yield return null;
                        var screen = (MonoBehaviour)Field(menu, owner);
                        Assert.That(screen.isActiveAndEnabled, Is.True, page);
                        var root = screen.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
                        Assert.That(root.worldBound.width, Is.Positive, page);
                        Assert.That(root.worldBound.height, Is.Positive, page);
                        Assert.That(root.panel, Is.Not.Null, page);
                    }
                }
                finally
                {
                    restoreSize();
                }
                // The next resize must capture the restored size, not the last test viewport.
                yield return null;
                yield return null;
                Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(originalSize));
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptSystemMenuReplacesAnOpenPartyMenuAndCanClose()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var states = Get<GameStateManager>();
            menu.ShowMenu();
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));

            Pal3.Instance.Execute(new UIShowSystemMenuCommand());
            Assert.That(menu.IsOpen, Is.True);
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(saves.SystemMenuAllowsSave, Is.True);

            menu.CloseServiceMenu();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(saves.SystemMenuAllowsSave, Is.False);
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }
#endif

        private static IEnumerator DragMenuRow(Touchscreen touch, Vector2 origin, Vector2 end)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Began, position = origin });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = Vector2.Lerp(origin, end, .3f) });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = end });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = end });
            yield return null;
            yield return null;
        }

        private static IEnumerator BlockAndRestoreDuringTap(Touchscreen touch, Vector2 point)
        {
            var menu = Get<MainMenu>();
            var interactive = menu.GetType().GetField("_menuInteractive", Members);
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null;
            interactive.SetValue(menu, false);
            yield return null;
            interactive.SetValue(menu, true);
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            yield return null;
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OnlyThirteenCompletedTapsOnCreditsSignatureOpenSaveEditor()
        {
            yield return NaturalOpeningBootToTitle();
            var menu = Get<MainMenu>();
            yield return new WaitForSecondsRealtime(.7f);
            var touch = CreateTestDevice<Touchscreen>();
            yield return null;
            var home = (UI.Title.TitleScreen)Field(menu, "_titleScreen");
            var title = (UI.Title.TitlePresenter)Field(menu, "_title");
            var links = new System.Collections.Generic.List<string>();
            home.OpenUrl = links.Add;
            Vector2 point = SignaturePoint(home);
            yield return MoveTouchAndReturn(touch, point, Screen.width * .15f);
            yield return CancelMenuTap(touch, point);
            Assert.That(links, Is.Empty);
            yield return ActivatePoint(point, "mouse");
            Assert.That(links, Is.EqualTo(new[] { "https://space.bilibili.com/668441" }));
            links.Clear();
            for (int i = 0; i < 13; i++)
                yield return ActivatePoint(point, "touch");
            Assert.That(links, Has.Count.EqualTo(13).And.All.EqualTo("https://space.bilibili.com/668441"));
            Assert.That(Field(menu, "_titleScreen"), Is.SameAs(home));

            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => title.Intro && (float)Field(home, "_initialOpacity") >= .9f, "visible opening logo");
            links.Clear();
            yield return ActivatePoint(SignaturePoint(home), "touch");
            Assert.That(links, Is.Empty, "The opening logo must never open an external link.");
            yield return Wait(() => !title.Intro && (bool)Field(home, "_choicesVisible"), "opening signature tap enters the menu");

            yield return ClickTitleRow(UI.Title.TitleAction.Collection);
            yield return ClickTitleRow(UI.Title.TitleAction.Credits);
            var credits = (UI.Title.CreditsScreen)Field(menu, "_credits");
            yield return Wait(() => ((UI.Title.TitleLogo)Field(credits, "_logo")).Signature.worldBound.width > 0, "credits signature");
            point = SignaturePoint(credits);
            var gesture = Field(credits, "_editor");
            yield return MoveTouchAndReturn(touch, point, 50);
            yield return BlockAndRestoreDuringTap(touch, point);
            yield return CancelMenuTap(touch, point);
            Assert.That(Field(gesture, "_taps"), Is.Zero);
            for (int i = 0; i < 12; i++)
                yield return ActivatePoint(point, "touch");
            Assert.That(Field(menu, "_credits"), Is.SameAs(credits));
            Assert.That(Field(gesture, "_taps"), Is.EqualTo(12));
            yield return ActivatePoint(point, "touch");
            Assert.That(Field(menu, "_credits"), Is.Null);
            Assert.That(((UI.Toolkit.LibraryScreen)Field(menu, "_library")).CurrentPage.Title, Is.EqualTo("逆天改命"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ClosingWorldMapAndStartingTravelRestoreCutsceneInputWhileScriptsArePending()
        {
            yield return BootAndEnter();
            var map = Get<GameSystems.WorldMap.WorldMapManager>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
#if PAL3
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            InputAction move = EventSystem.current.GetComponent<InputSystemUIInputModule>().move.action;
            int[] rightStick = GetRightStickBindings(move);
            Assert.That(rightStick, Has.Length.EqualTo(4));
            string[] originalPaths = rightStick.Select(index => move.bindings[index].effectivePath).ToArray();
#endif
            int region = GameSystems.WorldMap.WorldMapDefinition.Regions.First(entry => entry.Texture != null).Id;
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);
            try
            {
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.All.Empty);
                Assert.That(move.bindings.Any(binding => binding.effectivePath == "<Gamepad>/leftStick/up"), Is.True);
#endif
                var pad = Gamepad.current ?? CreateTestDevice<Gamepad>();
                EventSystem.current.SetSelectedGameObject(null);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(pad));
                var view = (UI.Field.WorldMapView)Field(map, "_view");
                view.FocusRegion(region, true);
                Assert.That(Field(view, "_focus"), Is.EqualTo(region));
                Call(map, "SelectRegion", region);
                Assert.That(view.HasDialog, Is.True);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                Assert.That(view.HasDialog, Is.True);
                Assert.That(((UI.Field.WorldMapView)Field(map, "_view")).DismissDialog(), Is.True);

                Assert.That(scripts.AddScript((uint)(100 + region), true), Is.True);
                Call(map, "CloseForPlayer");
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.EqualTo(originalPaths));
#endif
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "Pending scripts must recover their input map");
                Assert.That(map.IsVisible(), Is.False);
                scripts.Execute(new ResetGameStateCommand());
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(map.TryOpenForPlayer(), Is.True);
                Call(map, "Arrive", region);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0));
                Assert.That(map.IsVisible(), Is.False);
            }
            finally
            {
                scripts.Execute(new ResetGameStateCommand());
                map.CloseScriptView();
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOverviewShowsOwnedCrystalAndOnlyPurifiedBands()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                var model = new UI.Party.SwordMenu
                {
                    FacesKnown = true,
                    HasSword = true,
                    SkillName = "残影剑",
                    LongjingshiCount = 1,
                    PurifiedFaces = 0x3fd
                };
                menu.ShowSwordMenu(() => model, menu.HideMenu);
                yield return null;
                ResourceModelPreview SwordAndCrystal()
                {
                    var screen = Field(menu, "_party");
                    Assert.That(Field(screen, "_crystalModel"), Is.Not.Null);
                    return (ResourceModelPreview)Field(screen, "_bladeModel");
                }

                var preview = SwordAndCrystal();
                const string folder = @"basedata.cpk\ui\GameMainUI\Sword\Data\";
                // Inspect the actual blade material. Looking up the atlas by name can load an unused texture.
                static Texture2D Blade(ResourceModelPreview model) =>
                    (Texture2D)model.Root.GetComponentInChildren<MeshRenderer>(true).sharedMaterial.mainTexture;

                var blade = Blade(preview);
                var textures = (System.Collections.IDictionary)Field(preview, "_textures");
                Assert.That(textures.Contains(folder + "J131Dst.tga"), Is.False,
                    "The marking sheet is only a pixel source and must not remain as a GPU texture.");
                var marks = preview.GetTexture(folder + "J131Dst.tga");
                var water = marks.GetPixels(0, 0, 110, 35);
                Assert.That(blade.GetPixels(326, 102, 110, 35), Is.EqualTo(water));
                Assert.That(blade.GetPixels(69, 102, 110, 35), Is.Not.EqualTo(water));
                Assert.That(blade.GetPixels(69, 213, 110, 24), Is.EqualTo(marks.GetPixels(0, 111, 110, 24)));
                model.LongjingshiCount = 0;
                model.PurifiedFaces = 0;
                menu.ShowSwordMenu(() => model, menu.HideMenu);
                yield return null;
                var original = SwordAndCrystal();
                Assert.That(Blade(original).GetPixels(326, 102, 110, 35), Is.Not.EqualTo(water));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOverviewKeepsOriginalOrthographicSizeDuringRotation()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            var size = new Vector2Int(2360, 1640);
            Action restoreSize = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                menu.ShowMenu();
                menu.ShowSwordMenu(() => new UI.Party.SwordMenu
                {
                    FacesKnown = true,
                    HasSword = true,
                    SkillName = "残影剑",
                    LongjingshiCount = 1
                }, menu.HideMenu);
                yield return null;
                var screen = Field(menu, "_party");
                var preview = (ResourceModelPreview)Field(screen, "_bladeModel");
                var bounds = (Bounds)Field(screen, "_bladeBounds");
                var render = screen.GetType().GetMethod("Render", BindingFlags.Static | BindingFlags.NonPublic);
                int height = (int)Field(screen, "_height");
                int width = height / 3;
                foreach (float yaw in new[] { 0f, 90f, 180f })
                {
                    var texture = (RenderTexture)render.Invoke(null, new object[] { preview, bounds, width, height, yaw });
                    Assert.That(texture.width, Is.EqualTo(width));
                    Assert.That(texture.height, Is.EqualTo(height));
                    var top = preview.ProjectReference(bounds.center + Vector3.up * bounds.extents.y, width, height);
                    var bottom = preview.ProjectReference(bounds.center - Vector3.up * bounds.extents.y, width, height);
                    Assert.That(Mathf.Abs(top.y - bottom.y), Is.EqualTo(height / 1.05f).Within(1));
                }
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
            }
        }

#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderSwitchAfterResetIgnoresInputUntilTheNextScene()
        {
            yield return BootAndEnter();
            var gameplay = Get<GamePlay.PlayerGamePlayManager>();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
            Assert.DoesNotThrow(() => gameplay.Execute(new SwitchPlayerActorRequest()));
            Assert.DoesNotThrow(() => gameplay.Execute(new PlayerInteractionRequest()));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
        }
    }
}

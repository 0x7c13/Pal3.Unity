// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using global::Pal3.Battle;
    using global::Pal3.ResourceBrowser;

    public sealed partial class NativeMenuPlayTests
    {
        private static NativeMenuModelPreview LatestTitlePreview() => View().Root.GetComponentsInChildren<NativeMenuModelPreview>()
            .Single(preview => preview.name.StartsWith("Latest title ", StringComparison.Ordinal));

        private static (int Count, RectInt Bounds) TitleOpaquePixels(RenderTexture target)
        {
            RenderTexture previous = RenderTexture.active;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                Color32[] colors = pixels.GetPixels32();
                int count = 0, left = target.width, bottom = target.height, right = -1, top = -1;
                for (int index = 0; index < colors.Length; index++)
                {
                    if (colors[index].a <= 16)
                        continue;
                    count++;
                    int x = index % target.width;
                    int y = index / target.width;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    bottom = Math.Min(bottom, y);
                    top = Math.Max(top, y);
                }
                return (count, count == 0 ? default : new RectInt(left, bottom, right - left + 1, top - bottom + 1));
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuEvaluatesOnlyWhenStatusActivatesAndRetainsItsLatestModelAcrossSaveRestore()
        {
            yield return BootAndEnter();
            using var scope = new TitleSaveSlotScope();
            var menu = Get<MainMenu>();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            titles.Restore(null);
            menu.ShowMenu();
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            inventory.RestoreInventory(9999999, inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value));
            menu.ShowNativeParty(1);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False, "Changing focused actor is not ACTIVE(true).");
            Transform focusedContent = View().Content;
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(View().Content, Is.SameAs(focusedContent), "The hotkey-opened party frame is already active too.");
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            yield return null;
            yield return Activate(ButtonFor("物品"), "mouse");
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.False);
            yield return Activate(ButtonFor("状态"), "pad");
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.True);
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
            Assert.That(LatestTitlePreview().name, Is.EqualTo("Latest title 6613"));
            Assert.That(View().Content.Find("Name 0"), Is.Null,
                "Keep the native sidebar name and remove the remake-only duplicate under the title.");
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            Assert.That(inventory.TryTake(6613, 1), Is.True);
            menu.HideMenu();
            menu.ShowMenu();
            Assert.That(LatestTitlePreview().name, Is.EqualTo("Latest title 6613"), "Native displays latest even after the item leaves the bag.");
            Assert.That(inventory.GetQuantity(6613), Is.Zero, "Opening the menu never regrants an earned title.");
            menu.HideMenu();
            var saves = Get<SaveManager>();
            var card = saves.GetSlotCardData(99);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "latest title restore");
            menu.ShowMenu();
            Assert.That(titles.Capture().LatestTitleIndex, Is.EqualTo(40));
            Assert.That(LatestTitlePreview().name, Is.EqualTo("Latest title 6613"));
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuScriptPartyFrameAlsoEvaluatesItsActualStatusActivation()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            titles.Restore(null);
            inventory.RestoreInventory(9999999, new Dictionary<int, int>());
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(menu.HasNativeToolbarSession, Is.True);
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 40), Is.True);
            Assert.That(inventory.GetQuantity(6613), Is.EqualTo(1));
            Assert.That(LatestTitlePreview().name, Is.EqualTo("Latest title 6613"));
            Get<FavorManager>().RestoreFavor(new Dictionary<int, int> { [1] = 71, [2] = 71 });
            Transform content = View().Content;
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(View().Content, Is.SameAs(content));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 41), Is.False, "Native repeated frame4 does not reactivate Status.");
            menu.ShowNativeInventory();
            content = View().Content;
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(View().Content, Is.SameAs(content));
            Assert.That((NativeMenuPage)Field(menu, "_nativePage"), Is.EqualTo(NativeMenuPage.Inventory));
            menu.HideMenu();
            Pal3.Instance.Execute(new Core.Command.SceCommands.GameSwitchRenderingStateCommand(4));
            Assert.That(TitleAchievementRules.HasTitle(titles.Capture(), 41), Is.True);
            Assert.That(inventory.GetQuantity(6614), Is.EqualTo(1));
            menu.HideMenu();
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuCollectsRealBaseBonusesAllFiveLoadoutsRecipesAndNativeSpellTiersThenActivatesTheStatue()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var actors = Get<PlayerProgressManager>();
            var favor = Get<FavorManager>();
            var crafting = Get<CraftingManager>();
            for (int actor = 0; actor < 5; actor++)
                actors.GetLevel(actor);
            var progress = actors.CaptureProgress();
            foreach (var pair in progress)
            {
                pair.Value.Level = 99;
                pair.Value.BaseAttributeAdjustments = new int[12];
                int[] basic = actors.GetBaseAttributes(pair.Key, 99);
                for (int vital = 0; vital < 3; vital++)
                {
                    pair.Value.BaseAttributeAdjustments[vital] = 999 - basic[vital];
                    pair.Value.AttributeOverrides[vital] = 1;
                }
            }
            var allSkills = resources.GetSkillInfos();
            int[] required = allSkills.Where(pair => (int)pair.Value.Type != 0 &&
                pair.Value.ElementAttributes.Count == 1 && !pair.Value.ElementAttributes.Contains(ObjectElementType.Water) &&
                pair.Value.ApplicableActors.Contains((PlayerActorId)0)).Select(pair => pair.Key).ToArray();
            Assert.That(required.Length, Is.EqualTo(20), "Validate against the installed GDB.");
            foreach (int id in required)
            {
                progress[0].SkillUses[id] = 0;
                progress[0].BattleSkills[id] = new BattleSkill { Id = id, Level = 4, Mastered = true };
            }
            actors.RestoreProgress(progress);
            favor.RestoreFavor(new Dictionary<int, int> { [1] = 71, [2] = 71, [3] = 40, [4] = 40 });
            var special = new SpecialGameplayState
            {
                KnownBlueprints = Enumerable.Range(6301, 40).ToHashSet(),
                CraftedBlueprints = Enumerable.Range(6301, 39).ToHashSet(),
            };
            var items = resources.GetGameItemInfos();
            var bag = items.Where(pair => (int)pair.Value.Type is not (4 or 5 or 6 or 12 or 13))
                .ToDictionary(pair => pair.Key, _ => 1);
            for (int actor = 0; actor < 5; actor++)
            {
                for (int slot = 0; slot < 6; slot++)
                    bag.Remove(actors.GetEquipment(actor, (EquipmentSlot)slot));
            }
            inventory.RestoreInventory(9999999, bag);
            var before = inventory.GetAllItems().ToArray();
            var collector = new TitleAchievementCollector(items, allSkills);
            var facts = collector.Capture(inventory, actors, favor, special, 360000);
            Assert.That(facts.BaseVitals.SelectMany(values => values), Is.All.EqualTo(999));
            Assert.That(facts.NativeFavor, Is.EqualTo(new[] { 91, 91, 60, 60 }));
            Assert.That(facts.CollectedItemKinds, Is.EqualTo(facts.CollectibleItemKinds));
            Assert.That(inventory.GetAllItems(), Is.EqualTo(before), "Temporarily borrowed equipment must not mutate the real bag.");
            Assert.That(facts.AllCrafted, Is.False);
            Assert.That(facts.MasteredSpells, Is.EqualTo(20));
            progress[0].BattleSkills[306].Level = 3;
            actors.RestoreProgress(progress);
            Assert.That(collector.Capture(inventory, actors, favor, special, 0).MasteredSpells, Is.Zero,
                "The first fire spell's displayed tier3 is native tier2 and stops the prefix.");
            progress[0].BattleSkills[306].Level = 4;
            actors.RestoreProgress(progress);
            special.CraftedBlueprints.Add(6340);
            crafting.Restore(special);
            var titles = Get<TitleAchievementManager>();
            titles.Restore(new TitleAchievementProgress { MainFlags = ((1UL << 28) - 2) | (1UL << 29) | (1UL << 43) });
            var time = (PlayTimeTracker)Field(Get<SaveManager>(), "_playTime");
            time.Restore(360000);
            Get<MainMenu>().ShowMenu();
            Assert.That(titles.IsGoldenStatueActive, Is.True);
            Assert.That(titles.Capture().LatestTitleIndex, Is.EqualTo(37));
            Assert.That(inventory.GetQuantity(6638), Is.EqualTo(1));
            Assert.That(LatestTitlePreview().name, Is.EqualTo("Latest title 6638"));
            Get<MainMenu>().HideMenu();
            var scene = Get<SceneManager>().LoadScene("q01", "q01");
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(scene.GetSceneObject(163).IsActivated, Is.True);
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleMenuRendersEveryOriginalTitleTextureAndKeepsNativeProjectionAndPageOwnership()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var titles = Get<TitleAchievementManager>();
            menu.ShowMenu();
            var restore = SetRenderSize(new Vector2Int(800, 600));
            try
            {
                yield return null;
                Vector2 referenceOrigin = default;
                foreach (int item in Enumerable.Range(1, 47).Select(TitleAchievementRules.ItemForTitle).Where(item => item > 0).Distinct())
                {
                    int index = Enumerable.Range(1, 47).First(flag => TitleAchievementRules.ItemForTitle(flag) == item);
                    titles.Restore(new TitleAchievementProgress { LatestTitleIndex = index });
                    menu.ShowNativeParty();
                    yield return null;
                    var component = LatestTitlePreview();
                    var preview = (ResourceModelPreview)Field(component, "_preview");
                    Assert.That(preview.Root.transform.position, Is.EqualTo(Vector3.zero));
                    Assert.That(preview.Root.transform.rotation, Is.EqualTo(Quaternion.identity));
                    var image = component.GetComponent<RawImage>();
                    Assert.That(image.raycastTarget, Is.False);
                    Assert.That(image.texture, Is.TypeOf<RenderTexture>());
                    Assert.That(new Vector2Int(image.texture.width, image.texture.height), Is.EqualTo(new Vector2Int(800, 600)));
                    CaptureLayoutScreenshot(View(), "TitleBadge-" + item + "-800x600");
                    var opaque = TitleOpaquePixels((RenderTexture)image.texture);
                    Assert.That(opaque.Count, Is.InRange(21, 800 * 600 / 2),
                        "Render the actual title while keeping the full-screen overlay background transparent: " + item);
                    Assert.That(opaque.Bounds.xMin, Is.GreaterThan(0), "Uncut left contour: " + item);
                    Assert.That(opaque.Bounds.xMax, Is.LessThan(800), "Uncut right contour: " + item);
                    Assert.That(opaque.Bounds.yMin, Is.GreaterThan(0), "Uncut bottom contour: " + item);
                    Assert.That(opaque.Bounds.yMax, Is.LessThan(600), "Uncut top contour: " + item);
                    Get<InventoryManager>().TryGetItemInfo(item, out var info);
                    Assert.That(preview.Root.GetComponentsInChildren<Renderer>().SelectMany(renderer => renderer.sharedMaterials)
                        .Any(material => material.mainTexture != null && material.mainTexture.name.Contains(info.ModelName + info.ImageId, StringComparison.OrdinalIgnoreCase)), Is.True);
                    referenceOrigin = preview.ProjectReference(Vector3.zero, 800, 600);
                    Assert.That(referenceOrigin.x, Is.GreaterThanOrEqualTo(33f - .01f));
                    Assert.That(referenceOrigin.y, Is.GreaterThanOrEqualTo(37.333333f - .01f));
                    Assert.That(Field(component, "_rotationSpeed"), Is.EqualTo(0f));
                }
                Capture(View(), "Latest-title-800x600");
                foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(720, 1280), new Vector2Int(1920, 1080) })
                {
                    var restoreSize = SetRenderSize(size);
                    try
                    {
                        yield return null;
                        yield return null;
                        Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
                        var component = LatestTitlePreview();
                        var preview = (ResourceModelPreview)Field(component, "_preview");
                        Vector2 point = preview.ProjectReference(Vector3.zero, 800, 600);
                        Assert.That(point.x, Is.EqualTo(referenceOrigin.x).Within(.01f));
                        Assert.That(point.y, Is.EqualTo(referenceOrigin.y).Within(.01f));
                        var image = component.GetComponent<RawImage>();
                        var texture = (RenderTexture)image.texture;
                        var opaque = TitleOpaquePixels(texture);
                        Assert.That(opaque.Count, Is.GreaterThan(20));
                        Assert.That(opaque.Bounds.xMin, Is.GreaterThan(0));
                        Assert.That(opaque.Bounds.xMax, Is.LessThan(texture.width));
                        Assert.That(opaque.Bounds.yMin, Is.GreaterThan(0));
                        Assert.That(opaque.Bounds.yMax, Is.LessThan(texture.height));
                        Rect rect = image.rectTransform.rect;
                        Vector2 ToScreen(float x, float y) => RectTransformUtility.WorldToScreenPoint(null,
                            image.rectTransform.TransformPoint(new Vector2(rect.xMin + x / texture.width * rect.width,
                                rect.yMin + y / texture.height * rect.height)));
                        Vector2 minimum = ToScreen(opaque.Bounds.xMin, opaque.Bounds.yMin);
                        Vector2 maximum = ToScreen(opaque.Bounds.xMax, opaque.Bounds.yMax);
                        Assert.That(Screen.safeArea.Contains(minimum), Is.True, "Title contour stays inside the fitted safe viewport.");
                        Assert.That(Screen.safeArea.Contains(maximum), Is.True);
                        Capture(View(), "Latest-title-" + size.x + "x" + size.y);
                    }
                    finally
                    {
                        restoreSize();
                    }
                }
                var old = LatestTitlePreview();
                menu.ShowNativeInventory();
                Assert.That(Field(old, "_preview"), Is.Null, "The former page releases its camera before deferred Destroy.");
                Assert.That(View().Root.GetComponentsInChildren<NativeMenuModelPreview>().Any(preview => preview.name.StartsWith("Latest title ")), Is.False);
            }
            finally
            {
                menu.HideMenu();
                restore();
            }
        }
    }
}
#endif

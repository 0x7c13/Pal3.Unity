// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Contract.Enums;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class PartyOrderSaveSlotScope : IDisposable
        {
            private readonly string _directory = Path.Combine(
                Application.persistentDataPath,
                "Saves",
                GameSaveSnapshot.CurrentGame);

            private readonly Dictionary<string, byte[]> _files;

            internal PartyOrderSaveSlotScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_99.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                {
                    File.Delete(path);
                }
            }

            public void Dispose()
            {
                Get<MainMenu>().HideMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_99.save*"))
                {
                    File.Delete(path);
                }

                foreach (KeyValuePair<string, byte[]> file in _files)
                {
                    File.WriteAllBytes(file.Key, file.Value);
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FormationStrategyEditsOnlySelectedIdentityAndSettingsShowMixedParty()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<Settings.GameSettings>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var progress = Get<BattleManager>().Progress;
            var original = progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                var saved = progress.Capture();
                saved.AiProfiles.Clear();
                saved.AiProfiles[0] = 47;
                saved.AiProfiles[2] = 16;
                saved.AiProfiles[4] = 63;
                progress.Restore(saved);
                menu.ShowMenu();
                menu.ShowNativeFormation((PlayerActorId)2);
                yield return null;
                AssertVisibleControlsFit(View(), "formation");
                Capture(View(), "Formation-Manual");
                yield return Activate(ButtonFor("战斗：手动"), "touch");
                yield return Activate(ButtonFor("个人自动：关"), "pad");
                Assert.That(progress.GetAiProfile((PlayerActorId)2), Is.EqualTo(49));
                yield return Activate(ButtonFor("使用仙术：关"), "mouse");
                yield return Activate(ButtonFor("优先救援：开"), "pad");
                AssertVisibleControlsFit(View(), "strategy");
                Capture(View(), "Formation-Strategy");
                yield return Activate(ButtonFor("返回队列"), "touch");
                Assert.That(progress.GetAiProfile((PlayerActorId)0), Is.EqualTo(47));
                Assert.That(progress.GetAiProfile((PlayerActorId)2), Is.EqualTo(35));
                yield return Activate(ButtonFor("战斗：自动"), "pad");
                yield return Activate(ButtonFor("普通攻击：开"), "touch");
                Assert.That(progress.GetAiProfile((PlayerActorId)2), Is.Zero);
                yield return Activate(ButtonFor("返回队列"), "pad");
                Call(menu, "ShowNativeSettings");
                yield return null;
                yield return Activate(ButtonFor("游戏"), "mouse");
                Capture(View(), "Formation-MixedSetting");
                yield return Activate(ButtonFor("自动战斗：1/4 人自动"), "touch");
                yield return Activate(ButtonFor("开启全队自动"), "pad");
                Assert.That(settings.IsAutomaticCombatEnabled, Is.True);
                yield return Activate(ButtonFor("自动战斗：开启"), "mouse");
                yield return Activate(ButtonFor("按队列设置行动 · 1/4 人自动"), "touch");
                Assert.That(settings.IsAutomaticCombatEnabled, Is.False);
                Assert.That(progress.GetAiProfile((PlayerActorId)0), Is.EqualTo(47));
                yield return Activate(ButtonFor("自动战斗：1/4 人自动"), "pad");
                yield return Activate(ButtonFor("全部手动（含离队角色）"), "mouse");
                Assert.That(progress.GetAiProfile((PlayerActorId)0), Is.EqualTo(15));
                Assert.That(progress.GetAiProfile((PlayerActorId)4), Is.EqualTo(31));
                Assert.That(ButtonFor("自动战斗：关闭"), Is.Not.Null);

                saved.AiProfiles.Remove(0);
                progress.Restore(saved);
                Call(menu, "ShowNativeSettings");
                yield return null;
                yield return Activate(ButtonFor("自动战斗：仅离队角色自动"), "mouse");
                yield return Activate(ButtonFor("全部手动（含离队角色）"), "touch");
                Assert.That(progress.HasPersonalAutomation, Is.False);
                Assert.That(ButtonFor("自动战斗：关闭"), Is.Not.Null);

                yield return Activate(ButtonFor("自动战斗：关闭"), "pad");
                menu.ShowNativeFormation((PlayerActorId)2);
                yield return null;
                yield return Activate(ButtonFor("战斗：全队自动"), "touch");
                string ActiveStrategy() => View().Content.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(label => label.name == "Active strategy").text;

                Assert.That(ActiveStrategy(), Is.EqualTo("全队自动允许 普攻、仙术、特技、物品、优先救援"));
                Assert.That(progress.GetAiProfile((PlayerActorId)2), Is.EqualTo(16));
                yield return Activate(ButtonFor("个人自动：关"), "pad");
                Assert.That(ActiveStrategy(), Is.EqualTo("全队自动允许 普攻、优先救援"));
                yield return Activate(ButtonFor("使用物品：关"), "mouse");
                Assert.That(ActiveStrategy(), Is.EqualTo("全队自动允许 普攻、物品、优先救援"));
                Assert.That(progress.GetAiProfile((PlayerActorId)2), Is.EqualTo(57));
                AssertVisibleControlsFit(View(), "global strategy");
                Capture(View(), "Formation-GlobalStrategy");
            }
            finally
            {
                progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PartyStatusShowsStackedFieldEffectsAboveFullSidebar()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var team = Get<TeamManager>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var original = team.GetActorsInTeam().ToList();
            var positions = original.ToDictionary(actor => actor, actor => team.GetFormationPosition(actor));
#if PAL3
            int[] items = { 6402, 6406, 6403, 6404 };
#elif PAL3A
            int[] items = { 6402, 6406, 6404 };
#endif
            try
            {
                ClearTeamMembers(team);
                for (int i = 0; i < 4; i++)
                    team.AddActor((PlayerActorId)i);
                foreach (int item in items)
                {
                    Assert.That(inventory.TryAdd(item, 1), Is.True);
                    Assert.That(progress.TryUseFieldItem(item, null), Is.True, $"Use field item {item}");
                }

                menu.ShowMenu();
                menu.ShowNativeParty();
                yield return null;
                Capture(View(), "Status-stacked-effects");
                var images = View().Content.GetComponentsInChildren<Image>();
                var portraits = images.Where(image => image.name.StartsWith("HeadBk ", StringComparison.Ordinal)).ToArray();
                Assert.That(portraits.Length, Is.EqualTo(4));
                float firstRow = portraits.Min(image => GetStageRect(image.rectTransform).yMin);
                var icons = images.Where(image => image.sprite != null &&
                        image.sprite.name.Contains(@"\state\state", StringComparison.OrdinalIgnoreCase))
                    .Select(image => GetStageRect(image.rectTransform)).OrderBy(rect => rect.xMin).ToArray();
                Assert.That(icons.Length, Is.EqualTo(items.Length));
                float previousRight = 646f;
                foreach (var icon in icons)
                {
                    Assert.That(icon.xMin, Is.GreaterThan(previousRight));
                    Assert.That(icon.xMax, Is.LessThan(784f));
                    Assert.That(icon.yMin, Is.GreaterThan(MainMenu.NativeTimeMoneyRect.yMax));
                    Assert.That(icon.yMax, Is.LessThan(firstRow));
                    previousRight = icon.xMax;
                }
            }
            finally
            {
                progress.UpdateFieldExperienceBoost(PlayerProgressManager.FieldEffectsDuration + 1f);
                RestoreTeamState(team, original, positions);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PartyMenuOrderMatchesOriginalIdentityAcrossOpeningJoinSwapRejoinAndMenuPages()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            TeamManager teamManager = Get<TeamManager>();

#if PAL3
            const PlayerActorId actor0 = PlayerActorId.JingTian;
            const PlayerActorId actor1 = PlayerActorId.XueJian;
            const PlayerActorId actor2 = PlayerActorId.LongKui;
            const PlayerActorId actor3 = PlayerActorId.ZiXuan;
            const PlayerActorId actor4 = PlayerActorId.ChangQing;
#elif PAL3A
            const PlayerActorId actor0 = PlayerActorId.NanGongHuang;
            const PlayerActorId actor1 = PlayerActorId.WenHui;
            const PlayerActorId actor2 = PlayerActorId.WangPengXu;
            const PlayerActorId actor3 = PlayerActorId.XingXuan;
            const PlayerActorId actor4 = PlayerActorId.LeiYuanGe;
#endif

            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam
                .ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));

            try
            {
                // 1. Opening join reproduction: protagonist starts in Wind (2), first companion fills Water (0).
                ClearTeamMembers(teamManager);
                teamManager.AddActor(actor0);
                Assert.That(teamManager.TrySetFormationPosition(actor0, ElementPosition.AllyWind), Is.True);
                teamManager.AddActor(actor1);

                Assert.That(teamManager.GetFormationPosition(actor0), Is.EqualTo(ElementPosition.AllyWind));
                Assert.That(teamManager.GetFormationPosition(actor1), Is.EqualTo(ElementPosition.AllyWater));
                Assert.That(teamManager.GetActorsInTeam(), Is.EqualTo(new[] { actor1, actor0 }),
                    "Formation order must remain untouched for battle/field semantics.");
                Assert.That(teamManager.GetActorsInMenuOrder(), Is.EqualTo(new[] { actor0, actor1 }));

                menu.ShowMenu();
                menu.ShowNativeParty((int)actor0);
                yield return null;

                AssertStatusColumnOrder(actor0, actor1);
                AssertPartySidebarOrder(actor0, actor1);
                Capture(View(), "C06-status-opening-join");

                menu.ShowNativeInventory();
                yield return null;
                AssertPartySidebarOrder(actor0, actor1);

                menu.ShowNativeEquipment(actor0, EquipmentSlot.Weapon);
                yield return null;
                AssertPartySidebarOrder(actor0, actor1);
                Capture(View(), "C06-equip-opening-join");

                menu.ShowNativeSkills(actor0);
                yield return null;
                AssertPartySidebarOrder(actor0, actor1);

                menu.ShowNativeFormation(actor0);
                yield return null;
                AssertFormationStripOrder(actor0, actor1);
                Assert.That(teamManager.GetFormationPosition(actor0), Is.EqualTo(ElementPosition.AllyWind));
                Assert.That(teamManager.GetFormationPosition(actor1), Is.EqualTo(ElementPosition.AllyWater));

                // 2. Four-actor party including 5th character (ChangQing / LeiYuanGe) with inverted battle formation.
                teamManager.AddActor(actor2);
                teamManager.AddActor(actor4);
                Assert.That(teamManager.TrySetFormationPosition(actor4, ElementPosition.AllyWater), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor2, ElementPosition.AllyFire), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor1, ElementPosition.AllyWind), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor0, ElementPosition.AllyCenter), Is.True);

                Assert.That(teamManager.GetActorsInTeam(), Is.EqualTo(new[] { actor4, actor2, actor1, actor0 }));
                PlayerActorId[] expectedWithFifth = { actor0, actor1, actor2, actor4 };
                Assert.That(teamManager.GetActorsInMenuOrder(), Is.EqualTo(expectedWithFifth));

                menu.ShowNativeParty((int)actor0);
                yield return null;
                AssertStatusColumnOrder(expectedWithFifth);
                AssertPartySidebarOrder(expectedWithFifth);
                Capture(View(), "C06-status-swapped-with-fifth-actor");

                AssertActorCycleOrder(menu, expectedWithFifth);

                menu.ShowNativeInventory();
                yield return null;
                AssertPartySidebarOrder(expectedWithFifth);
                CaptureLayoutScreenshot(View(), "C06-inventory-full-party");
                AssertActorCycleOrder(menu, expectedWithFifth);

                menu.ShowNativeEquipment(actor0, EquipmentSlot.Weapon);
                yield return null;
                AssertPartySidebarOrder(expectedWithFifth);
                AssertActorCycleOrder(menu, expectedWithFifth);

                menu.ShowNativeSkills(actor0);
                yield return null;
                AssertPartySidebarOrder(expectedWithFifth);
                AssertActorCycleOrder(menu, expectedWithFifth);

                menu.ShowNativeFormation(actor0);
                yield return null;
                AssertFormationStripOrder(expectedWithFifth);
                AssertActorCycleOrder(menu, expectedWithFifth);
                yield return null;

                // Repositioning actor 0 in the formation wheel must update battle slot without changing menu order.
                Button earthSlot = View().Content.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "FormationSlot 土");
                yield return Activate(earthSlot, "mouse");
                Assert.That(teamManager.GetFormationPosition(actor0), Is.EqualTo(ElementPosition.AllyEarth));
                AssertFormationStripOrder(expectedWithFifth);

                menu.ShowNativeParty((int)actor0);
                yield return null;
                AssertStatusColumnOrder(expectedWithFifth);
                AssertPartySidebarOrder(expectedWithFifth);

                // 3. Leave & rejoin: actor 1 leaves and rejoins last, yet remains second in menu order.
                teamManager.RemoveActor(actor1);
                teamManager.RemoveActor(actor4);
                teamManager.AddActor(actor3);
                teamManager.AddActor(actor1);

                PlayerActorId[] expectedAfterRejoin = { actor0, actor1, actor2, actor3 };
                Assert.That(teamManager.GetActorsInMenuOrder(), Is.EqualTo(expectedAfterRejoin));

                menu.ShowNativeParty((int)actor0);
                yield return null;
                AssertStatusColumnOrder(expectedAfterRejoin);
                AssertPartySidebarOrder(expectedAfterRejoin);
                AssertActorCycleOrder(menu, expectedAfterRejoin);

                menu.ShowNativeEquipment(actor0, EquipmentSlot.Weapon);
                yield return null;
                AssertPartySidebarOrder(expectedAfterRejoin);
            }
            finally
            {
                RestoreTeamState(teamManager, initialTeam, savedPositions);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PartyMenuOrderAndSavedFormationSurviveSaveLoadRoundTrip()
        {
            yield return BootAndEnter();
            using var saveScope = new PartyOrderSaveSlotScope();
            MainMenu menu = Get<MainMenu>();
            TeamManager teamManager = Get<TeamManager>();
            SaveManager saves = Get<SaveManager>();

#if PAL3
            const PlayerActorId actor0 = PlayerActorId.JingTian;
            const PlayerActorId actor1 = PlayerActorId.XueJian;
            const PlayerActorId actor2 = PlayerActorId.LongKui;
            const PlayerActorId actor4 = PlayerActorId.ChangQing;
#elif PAL3A
            const PlayerActorId actor0 = PlayerActorId.NanGongHuang;
            const PlayerActorId actor1 = PlayerActorId.WenHui;
            const PlayerActorId actor2 = PlayerActorId.WangPengXu;
            const PlayerActorId actor4 = PlayerActorId.LeiYuanGe;
#endif

            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            Dictionary<PlayerActorId, ElementPosition> savedPositions = initialTeam
                .ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));

            try
            {
                ClearTeamMembers(teamManager);
                teamManager.AddActor(actor0);
                teamManager.AddActor(actor1);
                teamManager.AddActor(actor2);
                teamManager.AddActor(actor4);

                Assert.That(teamManager.TrySetFormationPosition(actor4, ElementPosition.AllyWater), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor1, ElementPosition.AllyFire), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor2, ElementPosition.AllyThunder), Is.True);
                Assert.That(teamManager.TrySetFormationPosition(actor0, ElementPosition.AllyCenter), Is.True);

                Assert.That(saves.SaveGameStateToSlot(99), Is.True);

                // Mutate formation before loading to prove load genuinely restores saved slots.
                Assert.That(teamManager.TrySetFormationPosition(actor0, ElementPosition.AllyWater), Is.True);
                teamManager.RemoveActor(actor4);

                SaveManager.SaveSlotCardData card = saves.GetSlotCardData(99);
                Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "party-menu-order save-load restore");

                Assert.That(teamManager.GetFormationPosition(actor4), Is.EqualTo(ElementPosition.AllyWater));
                Assert.That(teamManager.GetFormationPosition(actor1), Is.EqualTo(ElementPosition.AllyFire));
                Assert.That(teamManager.GetFormationPosition(actor2), Is.EqualTo(ElementPosition.AllyThunder));
                Assert.That(teamManager.GetFormationPosition(actor0), Is.EqualTo(ElementPosition.AllyCenter));
                Assert.That(teamManager.GetActorsInTeam(), Is.EqualTo(new[] { actor4, actor1, actor2, actor0 }));

                PlayerActorId[] expectedMenuOrder = { actor0, actor1, actor2, actor4 };
                Assert.That(teamManager.GetActorsInMenuOrder(), Is.EqualTo(expectedMenuOrder));

                menu.ShowMenu();
                menu.ShowNativeParty((int)actor0);
                yield return null;
                AssertStatusColumnOrder(expectedMenuOrder);
                AssertPartySidebarOrder(expectedMenuOrder);

                menu.ShowNativeEquipment(actor0, EquipmentSlot.Weapon);
                yield return null;
                AssertPartySidebarOrder(expectedMenuOrder);

                menu.ShowNativeFormation(actor0);
                yield return null;
                AssertFormationStripOrder(expectedMenuOrder);
            }
            finally
            {
                RestoreTeamState(teamManager, initialTeam, savedPositions);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        private static void ClearTeamMembers(TeamManager teamManager)
        {
            foreach (PlayerActorId member in teamManager.GetActorsInTeam().ToList())
            {
                teamManager.RemoveActor(member);
            }
        }

        private static void AssertStatusColumnOrder(params PlayerActorId[] expected)
        {
            TextMeshProUGUI[] expLabels = View().Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Where(label => label.gameObject.name.StartsWith("Exp ", StringComparison.Ordinal))
                .ToArray();
            Assert.That(expLabels.Length, Is.EqualTo(expected.Length),
                "Status columns must match the visible party member count.");

            float previousX = float.NegativeInfinity;
            for (int i = 0; i < expected.Length; i++)
            {
                string expectedName = "Exp " + (int)expected[i];
                TextMeshProUGUI label = expLabels.Single(item => item.gameObject.name == expectedName);
                float x = GetStageRect(label.rectTransform).xMin;
                Assert.That(x, Is.GreaterThan(previousX),
                    $"Status column '{expectedName}' (x={x:F1}) must appear to the right of previous column (x={previousX:F1}).");
                previousX = x;
            }
        }

        private static void AssertPartySidebarOrder(params PlayerActorId[] expected)
        {
            Button[] sidebarButtons = View().Content.GetComponentsInChildren<Button>(true)
                .Where(button => button.gameObject.name.StartsWith("SidebarRole ", StringComparison.Ordinal))
                .ToArray();
            Assert.That(sidebarButtons.Length, Is.EqualTo(expected.Length),
                "Sidebar buttons must match the visible party member count.");

            Image[] headBackgrounds = View().Content.GetComponentsInChildren<Image>(true)
                .Where(image => image.gameObject.name.StartsWith("HeadBk ", StringComparison.Ordinal))
                .ToArray();
            Assert.That(headBackgrounds.Length, Is.EqualTo(expected.Length),
                "Sidebar HeadBk frames must match the visible party member count.");

            float previousButtonY = float.NegativeInfinity;
            float previousHeadBottom = float.NegativeInfinity;
            var vitals = View().Content.GetComponentsInChildren<TextMeshProUGUI>();
            for (int i = 0; i < expected.Length; i++)
            {
                int actorId = (int)expected[i];
                Button button = sidebarButtons.Single(item => item.gameObject.name == "SidebarRole " + actorId);
                Image headBk = headBackgrounds.Single(item => item.gameObject.name == "HeadBk " + actorId);
                float buttonY = GetStageRect((RectTransform)button.transform).yMin;
                Rect head = GetStageRect(headBk.rectTransform);
                Rect jing = GetStageRect(vitals.Single(label => label.name == "Jing " + actorId + "Val").rectTransform);

                Assert.That(buttonY, Is.GreaterThan(previousButtonY),
                    $"SidebarRole {actorId} (y={buttonY:F1}) must appear below previous row (y={previousButtonY:F1}).");
#if PAL3
                Assert.That(jing.yMin, Is.GreaterThanOrEqualTo(94f), "Keep the first value below the vertical page title.");
#endif
                Assert.That(Mathf.Min(head.yMin, jing.yMin) - previousHeadBottom, Is.GreaterThanOrEqualTo(9.5f),
                    $"Sidebar row {i} must leave a gap after the previous portrait.");
                Assert.That(head.yMax, Is.LessThanOrEqualTo(526.5f), "Leave room above the bottom toolbar.");
                previousButtonY = buttonY;
                previousHeadBottom = head.yMax;
            }
        }

        private static void AssertFormationStripOrder(params PlayerActorId[] expected)
        {
            Button[] stripButtons = View().Content.GetComponentsInChildren<Button>(true)
                .Where(button => button.gameObject.name.StartsWith("LineupRole ", StringComparison.Ordinal))
                .ToArray();
            Assert.That(stripButtons.Length, Is.EqualTo(expected.Length),
                "Formation top strip buttons must match the visible party member count.");

            float previousX = float.NegativeInfinity;
            for (int i = 0; i < expected.Length; i++)
            {
                string expectedName = "LineupRole " + (int)expected[i];
                Button button = stripButtons.Single(item => item.gameObject.name == expectedName);
                float x = GetStageRect((RectTransform)button.transform).xMin;
                Assert.That(x, Is.GreaterThan(previousX),
                    $"Formation strip '{expectedName}' (x={x:F1}) must appear to the right of previous slot (x={previousX:F1}).");
                previousX = x;
            }
        }

        private static void AssertActorCycleOrder(MainMenu menu, PlayerActorId[] expected)
        {
            Assert.That(View().ActorRequested, Is.Not.Null);
            Assert.That((int)Field(menu, "_nativeActor"), Is.EqualTo((int)expected[0]));

            for (int i = 1; i <= expected.Length; i++)
            {
                View().ActorRequested(1);
                PlayerActorId expectedActor = expected[i % expected.Length];
                Assert.That((int)Field(menu, "_nativeActor"), Is.EqualTo((int)expectedActor),
                    $"Actor cycle step {i} must advance in canonical menu order.");
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Text;
    using System.Threading;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
#if PAL3
    using Core.DataReader.Gdb;
#endif
    using Data;
    using Dev;
    using GameSystems.Inventory;
#if PAL3
    using GameSystems.Battle;
    using GameSystems.Special;
    using GameSystems.Team;
    using Scene;
#endif
    using GameSystems.Trading;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class OperationFeedbackSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<PlaySfxCommand>[] _original;
            internal readonly List<PlaySfxCommand> Commands = new();

            internal OperationFeedbackSoundProbe()
            {
                _original = _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray();
                Assert.That(_original, Is.Not.Empty,
                    "Boot must register the real PlaySfxCommand executor before the dispatch-only spy replaces it.");
                try
                {
                    foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                    {
                        _registry.UnRegister<PlaySfxCommand>(handler);
                    }

                    _registry.Register<PlaySfxCommand>(this);
                    Assert.That(_registry.GetRegisteredExecutors<PlaySfxCommand>().Single(), Is.SameAs(this));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(PlaySfxCommand command)
            {
                // Observe synchronous command dispatch only. Never forward to AudioManager or an AudioSource.
                Commands.Add(command);
            }

            internal string[] Names() => Commands.Select(command => command.SfxName).ToArray();

            internal void ExpectOnce(string name)
            {
                CollectionAssert.AreEqual(new[] { name }, Names());
                Assert.That(Commands[0].LoopCount, Is.EqualTo(1));
                Commands.Clear();
            }

            public void Dispose()
            {
                _registry.UnRegister<PlaySfxCommand>(this);
                foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                {
                    _registry.Register<PlaySfxCommand>(handler);
                }

                CollectionAssert.AreEquivalent(_original, _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioFieldPortraitOpensMenuOnce()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var hud = Get<UI.TouchControlUIManager>();
            hud.Update();
            var portrait = ((UI.FieldControlView)Field(hud, "_view")).MenuButton;
            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                yield return Activate(portrait, "touch");
                Assert.That(menu.IsOpen, Is.True);
                sounds.ExpectOnce("wa001");
                portrait.onClick.Invoke();
                Assert.That(sounds.Commands, Is.Empty);
                Assert.That(menu.IsOpen, Is.True);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioToolbarAndLockedButtonsDispatchOnce()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
#if PAL3
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(0));
            Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(0));
#endif
            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                menu.ShowMenu();
                yield return null;
                Assert.That(sounds.Commands, Is.Empty);
                var retired = ButtonFor("装备").onClick;
                yield return Activate(ButtonFor("装备"), "mouse");
                sounds.ExpectOnce("wa001");
                retired.Invoke();
                Assert.That(sounds.Commands, Is.Empty);
                yield return Activate(NamedRow("EquipTab 防具"), "touch");
                sounds.ExpectOnce("wa001");
                Transform clothing = View().Content;
                // The action button below the preview also has the label 装备.
                Button equipTab = clothing.GetComponentsInChildren<Button>().First(button => button.name == "装备");
                yield return Activate(equipTab, "mouse");
                sounds.ExpectOnce("wa004");
                Assert.That(View().Content, Is.SameAs(clothing));
#if PAL3
                Transform page = View().Content;
                foreach (string label in new[] { "魔剑", "降妖谱" })
                {
                    Button locked = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == label);
                    Assert.That(locked.interactable, Is.False);
                    yield return ActivatePointer((RectTransform)locked.transform, "touch");
                    sounds.ExpectOnce("wa004");
                    Assert.That(View().Content, Is.SameAs(page));
                }

                Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
#endif
                View().TabRequested(1);
                yield return null;
                sounds.ExpectOnce("wa001");
                foreach (string label in new[]
                {
                    "队列", "状态", "物品", "仙术",
#if PAL3
                    "魔剑", "降妖谱",
#elif PAL3A
                    "任务",
#endif
                    "系统",
                })
                {
                    yield return Activate(ButtonFor(label), "touch");
                    sounds.ExpectOnce("wa001");
#if PAL3
                    if (label == "魔剑")
                    {
                        Transform overview = View().Content;
                        foreach (string face in new[] { "水 · 阴面", "水 · 阳面" })
                        {
                            Button locked = overview.GetComponentsInChildren<Button>().Single(button => button.name == face);
                            Assert.That(locked.interactable, Is.False);
                            yield return ActivatePointer((RectTransform)locked.transform, "touch");
                            sounds.ExpectOnce("wa004");
                            Assert.That(View().Content, Is.SameAs(overview));
                        }
                    }
#endif
                }

                yield return Activate(ButtonFor("读取进度"), "pad");
                sounds.ExpectOnce("wa016");
                yield return Activate(ButtonFor("返回游戏"), "mouse");
                sounds.ExpectOnce("wa001");
                Assert.That(menu.IsOpen, Is.False);
            }
            finally
            {
                menu.HideMenu();
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioSwordFacesReflectLongjingshiAvailability()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var original = crafting.Capture();
            var progress = Get<PlayerProgressManager>();
            var actors = progress.CaptureProgress();
            var inventory = Get<InventoryManager>();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            try
            {
                var state = crafting.Capture();
                state.SwordPurifyingEnabled = true;
                state.SwordFacesKnown = true;
                state.PurifiedFaces = 0;
                crafting.Restore(state);
                progress.Execute(new PlayerSetProgressCommand(0, 60, 6603));
                inventory.RestoreInventory(money, new Dictionary<int, int>());
                menu.ShowMenu();
                yield return null;
                using var sounds = new OperationFeedbackSoundProbe();
                yield return Activate(ButtonFor("魔剑"), "touch");
                sounds.ExpectOnce("wa001");
                foreach (string face in new[] { "水 · 阴面", "水 · 阳面" })
                {
                    yield return Activate(ButtonFor(face), "touch");
                    sounds.ExpectOnce("wa003");
                    Assert.That(View().Title, Is.EqualTo(face));
                    Assert.That(View().Content.GetComponentsInChildren<Button>()
                        .Single(button => button.name == "确认净化").interactable, Is.False);
                    if (face == "水 · 阳面")
                    {
                        Assert.That(inventory.TryAdd(6408, 1), Is.True);
                    }
                    yield return Activate(ButtonFor("返回魔剑"), "mouse");
                    sounds.ExpectOnce("wa001");
                }

                yield return Activate(ButtonFor("水 · 阴面"), "mouse");
                sounds.ExpectOnce("wa001");
                Assert.That(inventory.GetQuantity(6408), Is.EqualTo(1));
            }
            finally
            {
                menu.HideMenu();
                inventory.RestoreInventory(money, items);
                progress.RestoreProgress(actors);
                crafting.Restore(original);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioGhostCityFlightStaysDisabledWithPopupSound()
        {
            yield return BootAndEnter();
            Get<SceneManager>().LoadScene("q14", "q14");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            try
            {
                menu.ShowMenu();
                yield return null;
                using var sounds = new OperationFeedbackSoundProbe();
                yield return Activate(ButtonFor("魔剑"), "touch");
                sounds.ExpectOnce("wa001");
                Transform page = View().Content;
                Button flight = page.GetComponentsInChildren<Button>().Single(button => button.name == "御剑飞行");
                Assert.That(flight.interactable, Is.False);
                yield return ActivatePointer((RectTransform)flight.transform, "mouse");
                sounds.ExpectOnce("wa003");
                Assert.That(View().Content, Is.SameAs(page));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioCatalogueDisabledArrowsStayOnPage()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var battle = Get<BattleManager>().Progress;
            var original = battle.Capture();
            Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
            try
            {
                var recorded = battle.Capture();
                recorded.DefeatedMonsters.Clear();
                recorded.RecordMonsters(Get<GameResourceProvider>().GetCombatActorInfos().Values
                    .Where(actor => actor.Type == CombatActorType.Demon).Take(2).Select(actor => (int)actor.Id));
                Assert.That(recorded.DefeatedMonsters.Count, Is.EqualTo(2));
                battle.Restore(recorded, recalculateAttributes: false);
                menu.ShowMenu();
                yield return null;
                using var sounds = new OperationFeedbackSoundProbe();
                yield return Activate(ButtonFor("降妖谱"), "touch");
                sounds.ExpectOnce("wa001");
                foreach (var (race, label, input) in new[] { ("神", "上一页", "touch"), ("魔", "下一页", "mouse") })
                {
                    Button tab = View().Content.GetComponentsInChildren<Button>()
                        .Single(button => button.name.StartsWith(race + "（", StringComparison.Ordinal));
                    yield return Activate(tab, "mouse");
                    sounds.ExpectOnce("wa016");
                    if (race == "魔")
                    {
                        yield return Activate(ButtonFor("下一页"), "touch");
                        sounds.ExpectOnce("wa016");
                    }

                    Transform page = View().Content;
                    Button arrow = page.GetComponentsInChildren<Button>().Single(button => button.name == label);
                    Assert.That(arrow.interactable, Is.False);
                    yield return ActivatePointer((RectTransform)arrow.transform, input);
                    sounds.ExpectOnce("wa004");
                    Assert.That(View().Content, Is.SameAs(page));
                }
            }
            finally
            {
                menu.HideMenu();
                battle.Restore(original, recalculateAttributes: false);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioPawnshopInvestmentChangesAfterSpendingLastCoin()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            var pawnshop = Get<PawnshopManager>();
            PawnshopState original = pawnshop.Capture();
            try
            {
                pawnshop.Restore(new PawnshopState { Investment = 124999 });
                inventory.RestoreInventory(1, items);
                Pal3.Instance.Execute(new MiniGameStartPawnshopCommand(0));
                yield return null;
                yield return null;
                using var sounds = new OperationFeedbackSoundProbe();
                yield return Activate(ButtonFor("投资"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("确认投资 1 文"), "mouse");
                sounds.ExpectOnce("wa001");
                Assert.That(inventory.GetTotalMoney(), Is.Zero);
                Assert.That(View().Title, Is.EqualTo("当铺升至 D 级"));
                Assert.That(View().Content.GetComponentsInChildren<UnityEngine.UI.Button>().Single(),
                    Is.SameAs(ButtonFor("返回当铺")));
                yield return Activate(ButtonFor("返回当铺"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("投资"), "touch");
                sounds.ExpectOnce("wa003");
                Assert.That(View().Content.GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                    .Any(text => text.text.Contains("当前金钱不足")), Is.True);
                Assert.That(pawnshop.Capture().Investment, Is.EqualTo(125000));
            }
            finally
            {
                menu.CloseServiceMenu();
                pawnshop.Restore(original);
                inventory.RestoreInventory(money, items);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioSwordTabReturnsFromLegacyNotice()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var original = crafting.Capture();
            try
            {
                var legacy = crafting.Capture();
                legacy.SwordPurifyingEnabled = true;
                legacy.SwordFacesKnown = false;
                crafting.Restore(legacy);
                menu.ShowMenu();
                yield return null;
                using var sounds = new OperationFeedbackSoundProbe();
                yield return Activate(ButtonFor("魔剑"), "mouse");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("净化记录说明"), "touch");
                sounds.ExpectOnce("wa001");
                Assert.That(View().Title, Is.EqualTo("旧档净化记录"));
                yield return Activate(ButtonFor("魔剑"), "mouse");
                sounds.ExpectOnce("wa001");
                Assert.That(View().Title, Is.EqualTo("魔剑养成"));
                yield return Activate(ButtonFor("魔剑"), "touch");
                sounds.ExpectOnce("wa004");
            }
            finally
            {
                menu.HideMenu();
                crafting.Restore(original);
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioTitleAndSubmenusDispatchOnce()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                menu.ShowInitView();
                yield return null;
                Assert.That(sounds.Commands, Is.Empty);
                foreach (string label in new[]
                {
                    "旧的回忆", "返回",
#if PAL3
                    "制作群", "返回", "把臂同游", "返回标题",
#elif PAL3A
                    "游戏信息", "关闭设置",
#endif
                    "离开游戏", "取消",
                })
                {
                    ButtonFor(label).onClick.Invoke();
                    sounds.ExpectOnce("wa001");
                }

#if PAL3
                ButtonFor("前尘忆梦").onClick.Invoke();
#elif PAL3A
                ButtonFor("仙剑图目").onClick.Invoke();
                sounds.ExpectOnce("wa001");
                View().Back();
                sounds.ExpectOnce("wa001");
                ButtonFor("前尘听梦").onClick.Invoke();
#endif
                sounds.ExpectOnce("wa001");
                View().Back();
                sounds.ExpectOnce("wa001");
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioRealSfxPathsResolveExistingWavFiles()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            string[] ids =
            {
                MainMenu.NativeSfxSave,
                "wa002", "wa003", "wa004", "wa005", "wa016", "wa030",
#if PAL3
                "wa026", "wa027",
#endif
                TradingManager.NativeTradeSuccessSfxName,
                InventoryManager.NativeItemObtainSfxName,
            };

            foreach (string id in ids)
            {
                string path = resources.GetSfxFilePath(id);
                Assert.That(File.Exists(path), Is.True, $"Resolved SFX file must exist on disk: {path}");
                byte[] header = File.ReadAllBytes(path);
                Assert.That(header.Length, Is.GreaterThanOrEqualTo(44), path);
                Assert.That(Encoding.ASCII.GetString(header, 0, 4), Is.EqualTo("RIFF"), path);
                Assert.That(Encoding.ASCII.GetString(header, 8, 4), Is.EqualTo("WAVE"), path);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioSavePlaysWa029OnlyOnConfirmedSuccessfulSaveNotCancelFailureOrAutoSave()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            using var slots = new SceneStorageSlotScope();
            using var sounds = new OperationFeedbackSoundProbe();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();

            try
            {
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
                menu.ShowMenu();
                yield return null;
                yield return Activate(ButtonFor("系统"), "mouse");
                yield return Activate(ButtonFor("存档 01–09"), "pad");
                yield return Activate(ButtonFor("90–99"), "touch");
                sounds.Commands.Clear();

                // Empty manual slot save plays wa029 once after I/O succeeds.
                Button slot99 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                yield return Activate(slot99, "pad");
                Assert.That(saves.SaveSlotExists(99), Is.True);
                CollectionAssert.AreEqual(new[] { MainMenu.NativeSfxSave }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // The overwrite prompt has its own cue. Cancelling never plays the save cue.
                sounds.Commands.Clear();
                slot99 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                yield return Activate(slot99, "pad");
                Assert.That(View().Title, Is.EqualTo("覆盖存档"));
                sounds.ExpectOnce("wa003");
                yield return Activate(ButtonFor("取消"), "touch");
                Assert.That(sounds.Commands, Is.Empty);

                // Confirming overwrite plays wa029 once after I/O succeeds.
                slot99 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                yield return Activate(slot99, "pad");
                Assert.That(View().Title, Is.EqualTo("覆盖存档"));
                sounds.ExpectOnce("wa003");
                yield return Activate(ButtonFor("覆盖存档"), "touch");
                CollectionAssert.AreEqual(new[] { MainMenu.NativeSfxSave }, sounds.Names());

                // Failed save (saving disallowed) plays nothing.
                sounds.Commands.Clear();
                SaveManager.SaveSlotCardData card = saves.GetSlotCardData(99);
                saves.IsTitleReplayActive = true;
                try
                {
                    Call(menu, "SaveSlot", 99, card.Revision);
                }
                finally
                {
                    saves.IsTitleReplayActive = false;
                }

                Assert.That(sounds.Commands, Is.Empty);

                // Low-level SaveGameStateToSlot and TryAutoSave outside user save UI stay silent.
                Call(menu, "ToggleMainMenu");
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                sounds.Commands.Clear();
                Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
                Assert.That(sounds.Commands, Is.Empty);
#if PAL3A
                using (var completion = new CompletionSaveScope())
                {
                    // Cancelling the initial completion prompt stays silent.
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    Pal3.Instance.Execute(new GameCompleteCommand());
                    yield return null;
                    sounds.Commands.Clear();
                    yield return Activate(ButtonFor("取消"), "mouse");
                    Assert.That(sounds.Commands, Is.Empty);

                    // Opening slot 98 and cancelling confirmation stays silent.
                    Pal3.Instance.Execute(new GameCompleteCommand());
                    yield return null;
                    yield return Activate(ButtonFor("保存通关进度"), "pad");
                    sounds.Commands.Clear();

                    Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Activate(slot98, "pad");
                    yield return Activate(ButtonFor("取消"), "touch");
                    Assert.That(sounds.Commands, Is.Empty);

                    // Real I/O lock failure during completion save keeps menu open and stays silent.
                    slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Activate(slot98, "pad");
                    using (var locked = new FileStream(completion.Path98 + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        yield return Activate(ButtonFor("保存通关档"), "mouse");
                    }

                    Assert.That(menu.IsServiceMenuOpen, Is.True);
                    Assert.That(File.Exists(completion.Path98), Is.False);
                    Assert.That(sounds.Commands, Is.Empty);

                    // Stale slot revision during completion save keeps menu open and stays silent.
                    slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Activate(slot98, "pad");
                    File.WriteAllText(completion.Path98, "stale");
                    try
                    {
                        yield return Activate(ButtonFor("保存通关档"), "mouse");
                        Assert.That(menu.IsServiceMenuOpen, Is.True);
                        Assert.That(sounds.Commands, Is.Empty);
                    }
                    finally
                    {
                        if (File.Exists(completion.Path98))
                        {
                            File.Delete(completion.Path98);
                        }
                    }

                    // Clean retry succeeds and dispatches exactly one wa029.
                    Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Completion);
                    yield return null;
                    slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Activate(slot98, "pad");
                    yield return Activate(ButtonFor("保存通关档"), "touch");
                    CollectionAssert.AreEqual(new[] { MainMenu.NativeSfxSave }, sounds.Names());
                }
#endif
            }
            finally
            {
                saves.IsTitleReplayActive = false;
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
                if (menu.IsServiceMenuOpen)
                {
                    menu.CloseServiceMenu();
                }

                if (menu.IsOpen)
                {
                    Call(menu, "ToggleMainMenu");
                }

                if (Get<GameStateManager>().GetCurrentState() != GameState.Gameplay)
                {
                    Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                }
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioNewStoryBindsAcrossReset()
        {
            if (!UsesMutedMusicBindingProfile())
            {
                Assert.Ignore($"Requires the dedicated {MutedMusicProfile} silent native-audio binding profile.");
            }

            yield return BootAndEnter();
            using var unlocks = new UnlockPreferences();
#if PAL3A
            using var completion = new CompletionSaveScope();
#endif
            var audio = Get<AudioManager>();
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            try
            {
                ButtonFor("新的故事").onClick.Invoke();
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                // Keep the opening movie out of this audio test.
                Call(Get<ScriptManager>(), "ClearScripts");
                var click = audio.ActiveUiFeedbackPlaybacks.Single();
                Assert.That(click.SfxName, Is.EqualTo("wa001").IgnoreCase);
                yield return Wait(() => click.IsPlaying, "new game click binds after the game state reset");
                Assert.That(click.Source.clip, Is.Not.Null);
                Assert.That(click.Source.volume, Is.Zero);
                Assert.That(click.Duration, Is.Positive);
                AssertQaAudioMuted();
                yield return Wait(() => click.IsCompleted, "new game click finishes");
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator OperationFeedbackAudioSaveUiFeedbackSurvivesImmediateTitleResetColdAndWarmAndCleansUp()
        {
            if (!UsesMutedMusicBindingProfile())
            {
                Assert.Ignore($"Requires the dedicated {MutedMusicProfile} silent native-audio binding profile.");
            }

            yield return BootAndEnter();
            AssertQaAudioMuted();

            var audio = Get<AudioManager>();
            var resources = Get<GameResourceProvider>();
            var settings = Get<GameSettings>();
            var menu = Get<MainMenu>();
            var clipCache = (Dictionary<string, AudioClip>)Field(resources, "_audioClipCache");
            string saveClipCacheKey = resources.GetSfxFilePath(MainMenu.NativeSfxSave).ToLower();

            try
            {
                // Phase 1: Cold clip load across immediate GameSwitchToMainMenuCommand / ResetGameStateCommand.
                clipCache.Remove(saveClipCacheKey);
                Pal3.Instance.Execute(new PlaySfxCommand("wa002", 0));
                yield return Wait(() => FindActive2DLoopAudioSource(audio, "wa002") != null,
                    "regular world 2D loop starts before title reset");

                AudioManager.UiFeedbackPlayback coldPlayback;
#if PAL3A
                using (new CompletionSaveScope())
                {
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    Pal3.Instance.Execute(new GameCompleteCommand());
                    yield return null;
                    var waiter = (WaitUntilCanceled)Field(menu, "_serviceWaiter");
                    Assert.That(waiter.ShouldWait(), Is.True);
                    yield return Activate(ButtonFor("保存通关进度"), "pad");
                    Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Wait(() => slot98.enabled && slot98.interactable, "save slot 98 finishes loading");
                    yield return Activate(slot98, "pad");

                    // Confirm completion save and execute script 147 (GameSwitchToMainMenuCommand) on the same frame.
                    ButtonFor("保存通关档").onClick.Invoke();
                    Assert.That(menu.IsServiceMenuOpen, Is.False, "Completion menu must close immediately.");
                    Assert.That(waiter.ShouldWait(), Is.False, "Completion waiter must release immediately for script 147.");
                    Assert.That(audio.ActiveUiFeedbackPlaybacks.Count, Is.EqualTo(1));
                    coldPlayback = audio.ActiveUiFeedbackPlaybacks[0];
                    Assert.That(coldPlayback.SfxName, Is.EqualTo(MainMenu.NativeSfxSave).IgnoreCase);

                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                }
#elif PAL3
                using (new SceneStorageSlotScope())
                {
                    menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
                    menu.ShowMenu();
                    yield return null;
                    yield return Activate(ButtonFor("系统"), "mouse");
                    yield return Activate(ButtonFor("存档 01–09"), "pad");
                    yield return Activate(ButtonFor("90–99"), "touch");

                    Button slot99 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                    yield return Wait(() => slot99.enabled && slot99.interactable, "save slot 99 finishes loading");
                    yield return Wait(() => audio.ActiveUiFeedbackPlaybacks.Count == 0, "navigation cues finish before timing the save");
                    slot99.onClick.Invoke();
                    Assert.That(audio.ActiveUiFeedbackPlaybacks.Count, Is.EqualTo(1));
                    coldPlayback = audio.ActiveUiFeedbackPlaybacks[0];
                    Assert.That(coldPlayback.SfxName, Is.EqualTo(MainMenu.NativeSfxSave).IgnoreCase);

                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                }
#endif
                // World SFX must be destroyed by ResetGameStateCommand, while UI feedback survives.
                Assert.That(coldPlayback.IsCompleted, Is.False,
                    "Cold wa029 UI feedback must survive immediate GameSwitchToMainMenuCommand / ResetGameStateCommand.");

                yield return Wait(() => coldPlayback.IsPlaying || coldPlayback.IsCompleted,
                    "cold wa029 finishes decoding and binds its AudioSource after title reset");
                yield return null;
                Assert.That(FindActive2DLoopAudioSource(audio, "wa002"), Is.Null,
                    "World SFX must not persist across GameSwitchToMainMenuCommand.");
                Assert.That(coldPlayback.IsPlaying, Is.True);
                Assert.That(coldPlayback.Source, Is.Not.Null);
                Assert.That(coldPlayback.Source.clip, Is.Not.Null);
                Assert.That(coldPlayback.Duration, Is.GreaterThan(1f), "WA029/wa029 is ~1.533s.");
                Assert.That(coldPlayback.Source.spatialBlend, Is.EqualTo(0f));
                Assert.That(coldPlayback.Source.ignoreListenerPause, Is.False);
                Assert.That(coldPlayback.Source.ignoreListenerVolume, Is.False);

                // Verify live SfxVolume and user mute propagation on the real AudioSource while QA stays muted.
                try
                {
                    settings.SfxVolume = 0.4f;
                    Pal3.Instance.Execute(new SettingChangedNotification(nameof(GameSettings.SfxVolume)));
                    Assert.That(coldPlayback.Source.volume, Is.EqualTo(0.4f).Within(0.001f));
                }
                finally
                {
                    settings.SfxVolume = 0f;
                    Pal3.Instance.Execute(new SettingChangedNotification(nameof(GameSettings.SfxVolume)));
                }

                Assert.That(coldPlayback.Source.volume, Is.Zero);
                audio.SetWorldSfxUserMuted(true);
                Assert.That(coldPlayback.Source.mute, Is.True);
                audio.SetWorldSfxUserMuted(false);
                Assert.That(coldPlayback.Source.mute, Is.False);

                // Wait for full intended clip lifetime and verify cleanup.
                yield return Wait(() => coldPlayback.IsCompleted,
                    "cold wa029 finishes full clip lifetime and cleans up");
                Assert.That(coldPlayback.Source, Is.Null);
                Assert.That(coldPlayback.Entity, Is.Null);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);

                // Phase 2: Warm (already-cached) source across immediate GameSwitchToMainMenuCommand / ResetGameStateCommand.
                yield return BootAndEnter();
                Assert.That(clipCache.ContainsKey(saveClipCacheKey), Is.True, "Phase 1 must have cached wa029.");
                Pal3.Instance.Execute(new PlaySfxCommand("wa002", 0));
                yield return Wait(() => FindActive2DLoopAudioSource(audio, "wa002") != null,
                    "regular world 2D loop starts before warm title reset");

                AudioManager.UiFeedbackPlayback warmPlayback;
                double afterHitchBeforePlay;
#if PAL3A
                using (new CompletionSaveScope())
                {
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    Pal3.Instance.Execute(new GameCompleteCommand());
                    yield return null;
                    yield return Activate(ButtonFor("保存通关进度"), "pad");
                    Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
                    yield return Wait(() => slot98.enabled && slot98.interactable, "save slot 98 finishes loading");
                    yield return Activate(slot98, "pad");

                    // Simulate a ~1.65s synchronous pre-play hitch in the same frame before clicking confirm.
                    // The next frame's Time.unscaledDeltaTime includes this pre-play hitch (> wa029's ~1.533s).
                    BlockCurrentFrameForSeconds(1.65d);
                    afterHitchBeforePlay = Time.realtimeSinceStartupAsDouble;
                    ButtonFor("保存通关档").onClick.Invoke();
                    Assert.That(audio.ActiveUiFeedbackPlaybacks.Count, Is.EqualTo(1));
                    warmPlayback = audio.ActiveUiFeedbackPlaybacks[0];
                    Assert.That(warmPlayback.IsPlaying, Is.True, "Cached clip must bind synchronously.");
                    Assert.That(warmPlayback.Source, Is.Not.Null);
                    Assert.That(warmPlayback.Source.clip, Is.Not.Null);
                    Assert.That(warmPlayback.StartedAt, Is.GreaterThanOrEqualTo(afterHitchBeforePlay),
                        "Warm UI feedback lifetime must anchor to monotonic playback start, not a frame-cached timestamp.");

                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                }
#elif PAL3
                using (new SceneStorageSlotScope())
                {
                    menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
                    menu.ShowMenu();
                    yield return null;
                    yield return Activate(ButtonFor("系统"), "mouse");
                    yield return Activate(ButtonFor("存档 01–09"), "pad");
                    yield return Activate(ButtonFor("90–99"), "touch");

                    Button slot99 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                    yield return Wait(() => slot99.enabled && slot99.interactable, "save slot 99 finishes loading");
                    yield return Wait(() => audio.ActiveUiFeedbackPlaybacks.Count == 0, "navigation cues finish before timing the save");
                    // Simulate a ~1.65s synchronous pre-play hitch in the same frame before clicking save.
                    // The next frame's Time.unscaledDeltaTime includes this pre-play hitch (> wa029's ~1.533s).
                    BlockCurrentFrameForSeconds(1.65d);
                    afterHitchBeforePlay = Time.realtimeSinceStartupAsDouble;
                    slot99.onClick.Invoke();
                    Assert.That(audio.ActiveUiFeedbackPlaybacks.Count, Is.EqualTo(1));
                    warmPlayback = audio.ActiveUiFeedbackPlaybacks[0];
                    Assert.That(warmPlayback.IsPlaying, Is.True, "Cached clip must bind synchronously.");
                    Assert.That(warmPlayback.Source, Is.Not.Null);
                    Assert.That(warmPlayback.Source.clip, Is.Not.Null);
                    Assert.That(warmPlayback.StartedAt, Is.GreaterThanOrEqualTo(afterHitchBeforePlay),
                        "Warm UI feedback lifetime must anchor to monotonic playback start, not a frame-cached timestamp.");

                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                }
#endif
                Assert.That(warmPlayback.IsPlaying, Is.True);
                Assert.That(warmPlayback.Source, Is.Not.Null);
                Assert.That(warmPlayback.Source.clip, Is.Not.Null);
                yield return null;
                Assert.That(Time.unscaledDeltaTime, Is.GreaterThan(warmPlayback.Duration),
                    "The same-frame pre-play hitch must produce a frame delta exceeding wa029 duration.");
                Assert.That(FindActive2DLoopAudioSource(audio, "wa002"), Is.Null,
                    "World SFX must still be destroyed by ResetGameStateCommand.");
                Assert.That(warmPlayback.IsPlaying, Is.True,
                    "Pre-play hitch in the starting frame must not prematurely destroy warm wa029.");
                Assert.That(warmPlayback.Source, Is.Not.Null);
                Assert.That(warmPlayback.Source.clip, Is.Not.Null);

                yield return Wait(() => warmPlayback.IsCompleted,
                    "warm wa029 finishes full clip lifetime and cleans up");
                double warmElapsed = Time.realtimeSinceStartupAsDouble - warmPlayback.StartedAt;
                Assert.That(warmElapsed, Is.GreaterThanOrEqualTo(warmPlayback.Duration - 0.05d),
                    "Warm wa029 must play for its full clip duration after source.Play() despite a pre-play hitch.");
                Assert.That(warmElapsed, Is.LessThan(warmPlayback.Duration + 3.0d),
                    "Warm wa029 must clean up within reasonable frame tolerance after its clip duration.");
                Assert.That(warmPlayback.Source, Is.Null);
                Assert.That(warmPlayback.Entity, Is.Null);
                Assert.That(audio.ActiveUiFeedbackPlaybacks, Is.Empty);
            }
            finally
            {
                audio.SetWorldSfxUserMuted(false);
                settings.SfxVolume = 0f;
                Pal3.Instance.Execute(new SettingChangedNotification(nameof(GameSettings.SfxVolume)));
                Pal3.Instance.Execute(new PlaySfxCommand("wa002", -1));
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioTradeSeparatesNavigationFromCommittedPurchaseAndSale()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            Dictionary<int, int> savedItems = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
            int savedMoney = inventory.GetTotalMoney();

            using var catalog = ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            var shops = catalog.Entries
                .Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => (Path: entry.Path[(entry.Path.IndexOf('\\') + 1)..],
                    Script: ServiceScript.Read(resources, entry.Path[(entry.Path.IndexOf('\\') + 1)..])))
                .Where(entry => entry.Script != null)
                .ToArray();

            var propShop = shops.First(entry => entry.Script.Stock.Any(id =>
                inventory.TryGetItemInfo(id, out var info) && info.Type == ItemType.Healing && info.Price > 0));
            int itemId = propShop.Script.Stock.First(id =>
                inventory.TryGetItemInfo(id, out var info) && info.Type == ItemType.Healing && info.Price > 0);
            inventory.TryGetItemInfo(itemId, out var itemInfo);

            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                inventory.RestoreInventory(itemInfo.Price * 2, new Dictionary<int, int>());
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(propShop.Path));
                yield return null;
                yield return null;
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                sounds.Commands.Clear();

                // Only the Buy button has a cue. Item selection does not commit a purchase.
                yield return Activate(ButtonFor("购买"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(itemInfo.Name), "touch");
                Assert.That(sounds.Commands, Is.Empty);

                // Only funds cap this order at two. Reaching two still plays a normal step.
                Button increase = ButtonFor("增加 1");
                yield return Activate(increase, "touch");
                sounds.ExpectOnce("wa005");
                Assert.That(increase.interactable, Is.False);
                yield return Activate(ButtonFor("减少 1"), "mouse");
                sounds.ExpectOnce("wa005");

                // Successful single purchase dispatches exactly one wa001 and no wa006.
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity(itemId), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(itemInfo.Price));
                CollectionAssert.AreEqual(new[] { TradingManager.NativeTradeSuccessSfxName }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // Failed purchase (insufficient funds when committing) stays silent.
                sounds.Commands.Clear();
                inventory.RestoreInventory(0, new Dictionary<int, int> { [itemId] = 1 });
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity(itemId), Is.EqualTo(1));
                Assert.That(sounds.Commands, Is.Empty);

                // Back and Sell each play their own click before the user sells anything.
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("出售"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(itemInfo.Name), "pad");
                Assert.That(sounds.Commands, Is.Empty);

                // Successful single sale dispatches exactly one wa001.
                yield return Activate(ButtonFor("确认出售"), "pad");
                Assert.That(inventory.GetQuantity(itemId), Is.Zero);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(itemInfo.Price / 2));
                CollectionAssert.AreEqual(new[] { TradingManager.NativeTradeSuccessSfxName }, sounds.Names());

                // Closing the sale and leaving are distinct button clicks.
                sounds.Commands.Clear();
                yield return Activate(ButtonFor("确定"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("离开"), "pad");
                sounds.ExpectOnce("wa001");
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(sounds.Commands, Is.Empty);

#if PAL3
                var equipShop = shops.First(entry => entry.Script.AllowsBargaining &&
                    entry.Script.Stock.Any(id => entry.Script.SellsEquipment(id) &&
                        inventory.TryGetItemInfo(id, out var info) && info.Price > 0));
                int equipId = equipShop.Script.Stock.First(id => equipShop.Script.SellsEquipment(id) &&
                    inventory.TryGetItemInfo(id, out var info) && info.Price > 0);
                inventory.TryGetItemInfo(equipId, out var equipInfo);

                inventory.RestoreInventory(100000, new Dictionary<int, int>());
                Pal3.Instance.Execute(new UIShowDealerMenuCommand(equipShop.Path));
                yield return null;
                yield return null;
                sounds.Commands.Clear();

                yield return Activate(ButtonFor("购买"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(equipInfo.Name), "touch");
                Button emptyCheckout = View().Content.GetComponentsInChildren<Button>()
                    .Single(button => button.name.StartsWith("结算待购", StringComparison.Ordinal));
                Assert.That(emptyCheckout.interactable, Is.False);
                yield return ActivatePointer((RectTransform)emptyCheckout.transform, "touch");
                sounds.ExpectOnce("wa004");
                yield return Activate(ButtonFor("加入待购"), "touch");
                sounds.ExpectOnce("wa001");
                Button checkoutBtn = View().Selectables.OfType<Button>()
                    .Single(button => button.name.StartsWith("结算待购", StringComparison.Ordinal));
                yield return Activate(checkoutBtn, "touch");
                sounds.ExpectOnce("wa001");
                Assert.That(sounds.Commands, Is.Empty);

                // An unaffordable offer still gets the original button cue. It cannot buy anything.
                inventory.RestoreInventory(0, new Dictionary<int, int>());
                Button discount = View().Selectables.OfType<Button>()
                    .First(button => button.interactable && button.name.Contains("折 ·"));
                yield return Activate(discount, "touch");
                sounds.ExpectOnce("wa001");
                Assert.That(inventory.GetQuantity(equipId), Is.Zero);
                Button unavailable = View().Content.GetComponentsInChildren<Button>()
                    .Single(button => button.name.StartsWith("按原价购买", StringComparison.Ordinal));
                Assert.That(unavailable.interactable, Is.False);
                yield return ActivatePointer((RectTransform)unavailable.transform, "mouse");
                sounds.ExpectOnce("wa004");

                inventory.RestoreInventory(100000, new Dictionary<int, int>());
                yield return Activate(ButtonFor("返回选购"), "touch");
                sounds.ExpectOnce("wa001");
                checkoutBtn = View().Selectables.OfType<Button>()
                    .Single(button => button.name.StartsWith("结算待购", StringComparison.Ordinal));
                yield return Activate(checkoutBtn, "touch");
                sounds.ExpectOnce("wa001");
                Button fullPriceBtn = View().Selectables.OfType<Button>()
                    .Single(button => button.name.StartsWith("按原价购买", StringComparison.Ordinal));
                yield return Activate(fullPriceBtn, "touch");
                Assert.That(inventory.GetQuantity(equipId), Is.EqualTo(1));
                CollectionAssert.AreEqual(new[] { TradingManager.NativeTradeSuccessSfxName }, sounds.Names());

                sounds.Commands.Clear();
                yield return Activate(ButtonFor("离开"), "touch");
                sounds.ExpectOnce("wa001");
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(sounds.Commands, Is.Empty);
#endif
            }
            finally
            {
                menu.CloseServiceMenu();
                inventory.RestoreInventory(savedMoney, savedItems);
            }

            AssertQaAudioMuted();
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioPawnshopSeparatesNavigationFromCommittedPurchaseAndSale()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var pawnshop = Get<PawnshopManager>();
            var menu = Get<MainMenu>();
            Dictionary<int, int> savedItems = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
            int savedMoney = inventory.GetTotalMoney();
            PawnshopState savedPawnshop = pawnshop.Capture();

            var rules = (PawnshopRules)Field(pawnshop, "_rules");
            double buyDiscount = rules.Get(4, "BuyDiscount");
            GameItemInfo[] candidates = resources.GetGameItemInfos().Values
                .Where(item => item.Id > 0 &&
                    !string.IsNullOrWhiteSpace(item.Name) &&
                    item.Type == ItemType.Healing &&
                    item.Price >= 100 &&
                    PawnshopManager.IsAllowedStock((int)item.Id) &&
                    PawnshopManager.CanSellItem((int)item.Id, item) &&
                    (int)(item.Price * buyDiscount) > 0 &&
                    item.Price / 2 > 0)
                .GroupBy(item => item.Name)
                .Select(group => group.OrderBy(item => item.Id).First())
                .Take(2)
                .ToArray();
            Assert.That(candidates.Length, Is.EqualTo(2));

            GameItemInfo buyItem1 = candidates[0];
            GameItemInfo buyItem2 = candidates[1];
            int expectedBuyPrice1 = Math.Max(0, (int)(buyItem1.Price * buyDiscount));
            int expectedBuyPrice2 = Math.Max(0, (int)(buyItem2.Price * buyDiscount));
            int startingMoney = Math.Max(200000, expectedBuyPrice1 + expectedBuyPrice2 + 1000);

            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                pawnshop.Restore(new PawnshopState
                {
                    Investment = 500000,
                    Manage = 0,
                    Stock = new Dictionary<int, List<int>>
                    {
                        [0] = new() { (int)buyItem1.Id, (int)buyItem2.Id },
                    },
                    Purchased = new Dictionary<int, HashSet<int>>
                    {
                        [0] = new(),
                    },
                });
                inventory.RestoreInventory(startingMoney, new Dictionary<int, int>());

                Pal3.Instance.Execute(new MiniGameStartPawnshopCommand(0));
                yield return null;
                yield return null;
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                sounds.Commands.Clear();

                // Opening stock and returning each play once.
                yield return Activate(ButtonFor("收购死当物"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(buyItem1.Name), "touch");
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                Assert.That(sounds.Commands, Is.Empty);

                // Committed pawnshop purchase dispatches exactly one wa001 and no wa006.
                yield return Activate(ButtonFor("收购死当物"), "touch");
                sounds.ExpectOnce("wa001");
                Assert.That(View().Content.GetComponentsInChildren<UnityEngine.UI.Button>()
                    .Any(button => button.name.StartsWith("数量 ") || button.name is "增加 1" or "减少 1" or "最大 1"), Is.False);
                yield return Activate(ButtonFor(buyItem1.Name), "touch");
                Assert.That(sounds.Commands, Is.Empty);
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity((int)buyItem1.Id), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(startingMoney - expectedBuyPrice1));
                CollectionAssert.AreEqual(new[] { TradingManager.NativeTradeSuccessSfxName }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // Failed pawnshop purchase (insufficient money at commit time) stays silent.
                sounds.Commands.Clear();
                yield return Activate(ButtonFor(buyItem2.Name), "touch");
                inventory.RestoreInventory(0, new Dictionary<int, int> { [(int)buyItem1.Id] = 1 });
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity((int)buyItem2.Id), Is.Zero);
                Assert.That(sounds.Commands, Is.Empty);

                // Failed pawnshop purchase (stack capacity reached at commit time) stays silent.
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                inventory.RestoreInventory(startingMoney, new Dictionary<int, int>());
                yield return Activate(ButtonFor("收购死当物"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(buyItem2.Name), "touch");
                sounds.Commands.Clear();
                inventory.RestoreInventory(startingMoney, new Dictionary<int, int> { [(int)buyItem2.Id] = 99 });
                yield return Activate(ButtonFor("确认购买"), "touch");
                Assert.That(inventory.GetQuantity((int)buyItem2.Id), Is.EqualTo(99));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(startingMoney));
                Assert.That(sounds.Commands, Is.Empty);

                // Check navigation, quantity changes and cancellation independently of the sale.
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                inventory.RestoreInventory(0, new Dictionary<int, int> { [(int)buyItem1.Id] = 2 });
                sounds.Commands.Clear();
                yield return Activate(ButtonFor("出售物品"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("恢复"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("全部"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(buyItem1.Name), "pad");
                yield return Activate(ButtonFor("数量 1/2"), "touch");
                sounds.ExpectOnce("wa003");
                yield return Activate(ButtonFor("+1"), "touch");
                sounds.ExpectOnce("wa005");
                yield return Activate(ButtonFor("取消"), "touch");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                Assert.That(sounds.Commands, Is.Empty);

                // Committed pawnshop sale dispatches exactly one wa001 and no wa006.
                yield return Activate(ButtonFor("出售物品"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(buyItem1.Name), "pad");
                Assert.That(sounds.Commands, Is.Empty);
                yield return Activate(ButtonFor("确认出售"), "pad");
                Assert.That(inventory.GetQuantity((int)buyItem1.Id), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(buyItem1.Price / 2));
                CollectionAssert.AreEqual(new[] { TradingManager.NativeTradeSuccessSfxName }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // Zero-commit sale (item removed before commit so maxQty == 0) stays silent.
                sounds.Commands.Clear();
                inventory.RestoreInventory(buyItem1.Price / 2, new Dictionary<int, int>());
                yield return Activate(ButtonFor("确认出售"), "pad");
                Assert.That(inventory.GetQuantity((int)buyItem1.Id), Is.Zero);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(buyItem1.Price / 2));
                Assert.That(sounds.Commands, Is.Empty);

                // Zero-commit sale (money at int.MaxValue overflow boundary) stays silent.
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                inventory.RestoreInventory(0, new Dictionary<int, int> { [(int)buyItem1.Id] = 1 });
                yield return Activate(ButtonFor("出售物品"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor(buyItem1.Name), "pad");
                sounds.Commands.Clear();
                inventory.RestoreInventory(int.MaxValue, new Dictionary<int, int> { [(int)buyItem1.Id] = 1 });
                yield return Activate(ButtonFor("确认出售"), "pad");
                Assert.That(inventory.GetQuantity((int)buyItem1.Id), Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(int.MaxValue));
                Assert.That(sounds.Commands, Is.Empty);

                // Returning and leaving each play one click.
                yield return Activate(ButtonFor("返回"), "pad");
                sounds.ExpectOnce("wa001");
                yield return Activate(ButtonFor("离开"), "pad");
                sounds.ExpectOnce("wa001");
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(sounds.Commands, Is.Empty);

                // Low-level InventoryManager.TryTrade outside UI stays silent.
                inventory.RestoreInventory(startingMoney, new Dictionary<int, int>());
                Assert.That(inventory.TryTrade((int)buyItem1.Id, 1, expectedBuyPrice1, purchase: true), Is.True);
                Assert.That(inventory.TryTrade((int)buyItem1.Id, 1, buyItem1.Price / 2, purchase: false), Is.True);
                Assert.That(sounds.Commands, Is.Empty);
            }
            finally
            {
                menu.CloseServiceMenu();
                pawnshop.Restore(savedPawnshop);
                inventory.RestoreInventory(savedMoney, savedItems);
            }

            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioKeyItemObtainPlaysWa006OnceAtVisibleBoundaryWithoutLayering()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            Dictionary<int, int> savedItems = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
            int savedMoney = inventory.GetTotalMoney();

            int[] sampleIds = resources.GetGameItemInfos().Values
                .Where(item => item.Id > 0 && !string.IsNullOrWhiteSpace(item.Name) &&
                    InventoryManager.GetScriptRewardCompanions((int)item.Id).Length == 0)
                .OrderByDescending(item => item.Type == ItemType.Plot)
                .ThenBy(item => item.Id)
                .Select(item => (int)item.Id)
                .Take(2)
                .ToArray();
            Assert.That(sampleIds.Length, Is.EqualTo(2));

            MethodInfo executeScriptCommand = typeof(ScriptManager)
                .GetMethod("ExecuteScriptCommand", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(executeScriptCommand, Is.Not.Null);

            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                // Single visible key-item grant dispatches wa006 once.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // Same-frame multi-item + money batch deduplicates to one wa006.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[1], 1));
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(50));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Next frame positive money grant dispatches wa006 once.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(25));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Negative money command stays silent.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(-10));
                Assert.That(sounds.Commands, Is.Empty);

                // Low-level TryAdd and RestoreInventory stay silent.
                yield return null;
                sounds.Commands.Clear();
                Assert.That(inventory.TryAdd(sampleIds[0], 1), Is.True);
                inventory.RestoreInventory(savedMoney, savedItems);
                Assert.That(sounds.Commands, Is.Empty);

                // Faded-out screen suppresses wa006; fade-in restores it.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new CameraFadeOutCommand());
                Assert.That(camera.IsScreenFadedOut, Is.True);
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(10));
                Assert.That(sounds.Commands, Is.Empty);
                yield return camera.FadeForRest(fadeIn: true, out _);
                Assert.That(camera.IsScreenFadedOut, Is.False);

                // Explicit script PlaySfxCommand("wa006", 1) + InventoryAddItemCommand never double-layers in either order.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[1], 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Pure script-owned PlaySfxCommand calls without an inventory grant are not suppressed.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                CollectionAssert.AreEqual(
                    new[] { InventoryManager.NativeItemObtainSfxName, InventoryManager.NativeItemObtainSfxName },
                    sounds.Names());

                // Script LoopCount == 0 (start loop) passes through and prevents same-frame inventory wa006 layering.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 0) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                Assert.That(sounds.Commands.Count, Is.EqualTo(1));
                Assert.That(sounds.Commands[0].SfxName, Is.EqualTo(InventoryManager.NativeItemObtainSfxName));
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(0));

                // Script LoopCount == -1 (stop loop) passes through and does NOT suppress subsequent same-frame inventory wa006.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, -1) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[1], 1) });
                Assert.That(sounds.Commands.Count, Is.EqualTo(2));
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(-1));
                Assert.That(sounds.Commands[1].LoopCount, Is.EqualTo(1));

                // Inventory one-shot does NOT swallow subsequent script loop-start (0) or stop (-1) in the same frame.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 0) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, -1) });
                Assert.That(sounds.Commands.Select(command => command.LoopCount).ToArray(), Is.EqualTo(new[] { 1, 0, -1 }));
            }
            finally
            {
                if (camera.IsScreenFadedOut)
                {
                    camera.CancelRestFade();
                    Pal3.Instance.Execute(new CameraFadeInCommand());
                }

                inventory.RestoreInventory(savedMoney, savedItems);
            }

            AssertQaAudioMuted();
        }

        private static void BlockCurrentFrameForSeconds(double seconds)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed.TotalSeconds < seconds)
            {
                int remainingMs = (int)Math.Ceiling((seconds - stopwatch.Elapsed.TotalSeconds) * 1000d);
                if (remainingMs > 1)
                {
                    Thread.Sleep(Math.Min(remainingMs, 10));
                }
            }
        }
    }
}

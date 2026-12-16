// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private InheritanceMenuScope _activeInheritanceScope;

        [TearDown]
        public void DisposeActiveInheritanceMenuScope()
        {
            InheritanceMenuScope scope = _activeInheritanceScope;
            _activeInheritanceScope = null;
            scope?.Dispose();
        }

        private sealed class InheritanceMenuScope : IDisposable
        {
            private readonly NativeMenuPlayTests _owner;
            private readonly CompletionSaveScope _completion;
            private readonly UnlockPreferences _unlocks;
            private readonly ScriptManager _scripts;
            private readonly Func<bool> _previousSuspend;
            private bool _disposed;

            internal InheritanceMenuScope(NativeMenuPlayTests owner)
            {
                if (owner == null)
                    throw new ArgumentNullException(nameof(owner));
                if (owner._activeInheritanceScope != null)
                    throw new InvalidOperationException("An active InheritanceMenuScope is already registered on this fixture.");

                _completion = new CompletionSaveScope();
                try
                {
                    _unlocks = new UnlockPreferences();
                    _scripts = Get<ScriptManager>();
                    _previousSuspend = _scripts.SuspendUpdates;
                    _scripts.SuspendUpdates = () => true;
                    _owner = owner;
                    _owner._activeInheritanceScope = this;
                }
                catch
                {
                    try
                    {
                        _unlocks?.Dispose();
                    }
                    finally
                    {
                        _completion.Dispose();
                    }

                    throw;
                }
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                if (ReferenceEquals(_owner._activeInheritanceScope, this))
                    _owner._activeInheritanceScope = null;

                List<Exception> errors = null;
                try
                {
                    try
                    {
                        Get<MainMenu>().HideMenu();
                    }
                    catch (Exception exception)
                    {
                        (errors ??= new List<Exception>()).Add(exception);
                    }

                    try
                    {
                        Call(_scripts, "ClearScripts");
                    }
                    catch (Exception exception)
                    {
                        (errors ??= new List<Exception>()).Add(exception);
                    }
                }
                finally
                {
                    _scripts.SuspendUpdates = _previousSuspend;
                    try
                    {
                        _unlocks.Dispose();
                    }
                    catch (Exception exception)
                    {
                        (errors ??= new List<Exception>()).Add(exception);
                    }

                    try
                    {
                        _completion.Dispose();
                    }
                    catch (Exception exception)
                    {
                        (errors ??= new List<Exception>()).Add(exception);
                    }
                }

                if (errors != null)
                {
                    if (errors.Count == 1)
                        ExceptionDispatchInfo.Capture(errors[0]).Throw();

                    throw new AggregateException(errors);
                }
            }
        }

        private static GameSaveSnapshot SeedRemakeInheritance()
        {
            var progress = Get<PlayerProgressManager>();
            int oldWeapon = Get<GameResourceProvider>().GetGameItemInfos().Keys.First(id =>
                id != 82101 && progress.CanEquip(0, EquipmentSlot.Weapon, id));
            progress.Execute(new PlayerSetProgressCommand(0, 60, oldWeapon));
            var snapshot = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            snapshot.CompletionSave = true;
            snapshot.Items = new Dictionary<int, int>
            {
                [oldWeapon] = 2,
                [82101] = 1,
                [6601] = 1,
                [6201] = 8,
                [6205] = 6,
                [8152] = 4,
                [8159] = 1,
                [6409] = 1,
                [6301] = 1,
            };
            snapshot.Money = 61234;
            snapshot.PlayTimeSeconds = 123456.75;
            snapshot.Battle.DefeatedMonsters.Add(7412);
            snapshot.Battle.SpiritWheelUseCount = 999;
            snapshot.Special.KnownBlueprints.Add(6301);
            snapshot.Special.CraftedBlueprints.Add(6301);
            snapshot.Favor[1] = 70;
            snapshot.Titles = new TitleAchievementProgress { MainFlags = 1UL << 45, GoldenStatue = 0x10, LatestTitleIndex = 45 };
            snapshot.Titles.Counters[18] = 123;
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var card = saves.GetSlotCardData(98);
            Assert.That(SaveManager.WriteCompletionSnapshot(slots, snapshot,
                save => (bool)Call(saves, "ValidateSnapshot", save), card.Revision, Get<GameSettings>().Progress, out _), Is.True);
            return snapshot;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceRepeatedSubmitWhileLoadingDoesNotChangeGroup()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            yield return null;
            View().Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
            ButtonFor("新的故事").onClick.Invoke();
            yield return ReadyInheritanceChoice();

            // Keep the worker waiting while the input gate reopens.
            object sync = typeof(SaveSlotStore).GetField("SlotLock", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            System.Threading.Monitor.Enter(sync);
            try
            {
                EventSystem.current.SetSelectedGameObject(ButtonFor("继承通关进度").gameObject);
                yield return InheritanceKey(Key.Enter);
                yield return ReadyInheritanceChoice();
                Assert.That(View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_98").enabled, Is.False);
                var load = (Button)Field(menu, "_inheritanceLoadButton");
                Assert.That(load.enabled, Is.False, "Load must not accept a click handler before slot 98 is ready.");
                using var sounds = new OperationFeedbackSoundProbe();
                yield return InheritanceKey(Key.Enter);
                Assert.That(sounds.Commands, Is.Empty);
                Assert.That(Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));
            }
            finally
            {
                System.Threading.Monitor.Exit(sync);
            }
            yield return WaitForSaveRows();
            Assert.That(ButtonFor("读取进度").isActiveAndEnabled, Is.True);
            Assert.That(EventSystem.current.currentSelectedGameObject?.name, Is.EqualTo("SaveSlot_98"));
            using (var sounds = new OperationFeedbackSoundProbe())
            {
                yield return InheritanceKey(Key.Enter);
                yield return ReadyInheritanceChoice();
                Assert.That(ButtonFor("继承并开始"), Is.Not.Null);
                sounds.ExpectOnce("wa016");
            }
        }

        private static IEnumerator ReadyInheritanceChoice() =>
            Wait(() => ((CanvasGroup)Field(Get<MainMenu>(), "_mainMenuCanvasGroup")).interactable, "native600ms inheritance input gate");

        private static bool IsConfirmButtonRaycastReady(string label)
        {
            NativeMenuView view = View();
            if (view == null || view.Content == null)
                return false;

            Button button = view.Content.GetComponentsInChildren<NativeMenuControl>()
                .Where(control => control.Label == label)
                .Select(control => control.GetComponent<Button>())
                .LastOrDefault(candidate => candidate != null && candidate.gameObject.activeInHierarchy &&
                    candidate.interactable && candidate.IsInteractable());
            if (button == null || button.transform is not RectTransform rectTransform || EventSystem.current == null)
                return false;

            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rectTransform.TransformPoint(rectTransform.rect.center));
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            return hits.Count > 0 && (hits[0].gameObject == button.gameObject || hits[0].gameObject.transform.IsChildOf(button.transform));
        }

        private static IEnumerator InheritanceKey(Key key)
        {
            var keyboard = Keyboard.current;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private static IEnumerator OpenInheritanceFilePage()
        {
            Get<MainMenu>().ShowInitView();
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承通关进度"), "pad");
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceUsesCompletionBackupBehindOrdinaryPrimary()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            var ordinary = SeedRemakeInheritance();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            ordinary.CompletionSave = false;
            ordinary.Money = 5;
            Assert.That(slots.Write(98, ordinary, _ => true), Is.True);
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.False);
            yield return OpenInheritanceFilePage();
            yield return WaitForSaveRows();
            Assert.That(ButtonFor("读取进度").interactable, Is.True);
            using var sounds = new OperationFeedbackSoundProbe();
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            Assert.That(ButtonFor("继承并开始"), Is.Not.Null);
            sounds.ExpectOnce("wa016");
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceConfirmedRemakeRecordKeepsOnlyNativeFieldsBeforeIntroRuns()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            GameSaveSnapshot completed = SeedRemakeInheritance();
            yield return OpenInheritanceFilePage();
            Assert.That((int)Field(Get<MainMenu>(), "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98"), "touch");
            Assert.That(View().Title, Is.EqualTo("继承通关进度"), "Selecting a row is not confirming inheritance.");
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            var inventory = Get<InventoryManager>();
            int oldWeapon = completed.Progress[0].Equipment[(int)EquipmentSlot.Weapon];
            Assert.That(inventory.GetAllItems(), Is.EquivalentTo(new Dictionary<int, int>
            {
                [oldWeapon] = 2,
                [82101] = 1,
                [6601] = 1,
            }));
            Assert.That(inventory.GetQuantity(82101), Is.EqualTo(1), "Default weapon must not consume an inherited bag copy.");
            Assert.That(inventory.GetQuantity(6201), Is.Zero);
            Assert.That(inventory.GetQuantity(6205), Is.Zero);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(61234));
            Assert.That(Get<SaveManager>().PlayTimeSeconds, Is.EqualTo(123456.75).Within(.5));
            Assert.That(Get<PlayerProgressManager>().GetLevel(0), Is.EqualTo(Get<PlayerProgressManager>().CreateInitialProgress(0).Level));
            Assert.That(Get<PlayerProgressManager>().GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(82101));
            Assert.That(Get<BattleManager>().Progress.IsMonsterRecorded(7412), Is.True);
            Assert.That(Get<BattleManager>().Progress.SpiritWheelUseCount, Is.Zero);
            Assert.That(Get<CraftingManager>().Capture().KnownBlueprints, Is.Empty);
            Assert.That(Get<FavorManager>().GetAllActorFavorInfo()[1], Is.Zero);
            Assert.That(Get<TitleAchievementManager>().Capture().Counters[18], Is.EqualTo(123));
            Assert.That(Get<TitleAchievementManager>().Capture().GoldenStatue, Is.EqualTo(0x10));
            Call(Get<ScriptManager>(), "ClearScripts");
            GameScene first = Get<SceneManager>().LoadScene("q01", "q01");
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(first.GetSceneObject(163).IsActivated, Is.True, "Inherited byte must exist before the first scene creates objects.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceNoAndFileCloseStartNormalStoryWhileSecondCancelStaysOnFiles()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            Get<TitleAchievementManager>().Restore(new TitleAchievementProgress { GoldenStatue = 0x11 });
            yield return OpenInheritanceFilePage();
            yield return WaitForSaveRows();
            yield return Activate(ButtonFor("读取进度"), "mouse");
            yield return ReadyInheritanceChoice();
            yield return InheritanceKey(Key.Escape);
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            yield return InheritanceKey(Key.Escape);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(200));
            Assert.That(Get<InventoryManager>().GetQuantity(6201), Is.EqualTo(3));
            Assert.That(Get<InventoryManager>().GetQuantity(6205), Is.EqualTo(3));
            Assert.That(Get<BattleManager>().Progress.IsMonsterRecorded(7412), Is.False);
            Assert.That(Get<TitleAchievementManager>().Capture().GoldenStatue, Is.EqualTo(0x11));
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritancePromptDropsQueuedClicksWhenInputResumes()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            using var input = FieldInputScope.Begin();
            var mouse = input.AddDevice<Mouse>();
            var touch = input.AddDevice<Touchscreen>(makeActive: false);
            SeedRemakeInheritance();
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            yield return null;
            ButtonFor("新的故事").onClick.Invoke();
            yield return ReadyInheritanceChoice();
            var yes = ButtonFor("继承通关进度");
            Vector2 first = MenuButtonCenter(ButtonFor("不继承"));
            Vector2 second = MenuButtonCenter(yes);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = second });
            yield return null;

            // Reopen the input gate after the UI update but before LateUpdate.
            // Neither the queued click nor a held press can cross that boundary.
            foreach (bool hold in new[] { false, true })
            {
                Call(menu, "PauseInheritanceInput", 0f, false);
                SendContact(touch, 1, first, UnityEngine.InputSystem.TouchPhase.Began);
                SendContact(touch, 1, first, UnityEngine.InputSystem.TouchPhase.Ended);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = second, buttons = 1 });
                if (hold)
                    yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = second });
                yield return null;
                yield return null;
                Assert.That(yes != null && yes.isActiveAndEnabled, Is.True, $"Early press, held = {hold}");
            }
            yield return Activate(yes, "touch");
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritancePromptGatesEarlyInputAndSpaceSelectsYesEvenWhenNoHasFocus()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            Get<MainMenu>().ShowInitView();
            yield return null;
            ButtonFor("新的故事").onClick.Invoke();
            Assert.That(((CanvasGroup)Field(Get<MainMenu>(), "_mainMenuCanvasGroup")).interactable, Is.False);
            ButtonFor("继承通关进度").onClick.Invoke();
            Assert.That(View().Selectables.OfType<Button>().Any(button => button.name == "SaveSlot_98"), Is.False);
            yield return ReadyInheritanceChoice();
            EventSystem.current.SetSelectedGameObject(ButtonFor("不继承").gameObject);
            yield return InheritanceKey(Key.Space);
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            Assert.That((int)Field(Get<MainMenu>(), "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.Not.EqualTo(200), "Space must choose Yes instead of the focused No.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceSpaceHonorsDebugInputOwnershipAndKeepsNativeFileConfirmation()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();
            menu.ShowInitView();
            yield return null;
            ButtonFor("新的故事").onClick.Invoke();
            yield return ReadyInheritanceChoice();
            Transform prompt = View().Content;
            try
            {
                states.EnterDebugState();
                yield return InheritanceKey(Key.Space);
                Assert.That(View().Content, Is.SameAs(prompt), "Typing Space in the console must not confirm the underlying prompt.");
            }
            finally
            {
                states.LeaveDebugState();
            }
            yield return InheritanceKey(Key.Space);
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            yield return ReadyInheritanceChoice();
            yield return WaitForSaveRows();
            Transform files = View().Content;
            try
            {
                states.EnterDebugState();
                yield return InheritanceKey(Key.Space);
                Assert.That(View().Content, Is.SameAs(files), "Typing Space in the console must not load the selected archive.");
            }
            finally
            {
                states.LeaveDebugState();
            }
            EventSystem.current.SetSelectedGameObject(ButtonFor("不继承").gameObject);
            using var sounds = new OperationFeedbackSoundProbe();
            yield return InheritanceKey(Key.Space);
            sounds.ExpectOnce("wa016");
            Assert.That(ButtonFor("继承并开始"), Is.Not.Null, "The FILE page keeps native global Space confirmation outside debug input.");
            Assert.That(menu.IsOpen, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceFilePageEnterActivatesFocusedGroupAndImportControls()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            yield return OpenInheritanceFilePage();
            var menu = Get<MainMenu>();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int money = Get<InventoryManager>().GetTotalMoney();
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));

            EventSystem.current.SetSelectedGameObject(ButtonFor("存档 90–99").gameObject);
            yield return null;
            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("选择存档分组"));
            EventSystem.current.SetSelectedGameObject(ButtonFor("80–89").gameObject);
            yield return null;
            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            Assert.That((int)Field(menu, "_nativeSaveGroup"), Is.EqualTo(8));
            EventSystem.current.SetSelectedGameObject(ButtonFor("下一组").gameObject);
            yield return null;
            yield return InheritanceKey(Key.Enter);
            Assert.That((int)Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));

            try
            {
                EventSystem.current.SetSelectedGameObject(ButtonFor("导入通关档").gameObject);
                yield return null;
                yield return InheritanceKey(Key.Enter);
                Assert.That(FileBrowser.IsOpen, Is.True, "Enter must activate the focused import button instead of loading slot98.");
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
                yield return InheritanceKey(Key.Escape);
                Assert.That(FileBrowser.IsOpen, Is.False);
                Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            }
            finally
            {
                if (FileBrowser.IsOpen)
                    FileBrowser.HideDialog(invokeCancelCallback: true);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceStaleConfirmationPreservesCurrentProgressAndMissingFileClearsFinish()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            yield return OpenInheritanceFilePage();
            yield return WaitForSaveRows();
            yield return Activate(ButtonFor("读取进度"), "mouse");
            yield return ReadyInheritanceChoice();
            int oldLevel = Get<PlayerProgressManager>().GetLevel(0);
            var source = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 17 } };
            Assert.That(slots.WriteOriginalCompletion(source, _ => true, saves.GetSlotCardData(98).Revision), Is.True);
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            Assert.That(Get<PlayerProgressManager>().GetLevel(0), Is.EqualTo(oldLevel));
            Get<MainMenu>().HideMenu();
            foreach (string path in Directory.GetFiles(Path.GetDirectoryName(slots.GetSlotPath(98)), "slot_98.save*"))
                File.Delete(path);
            Get<MainMenu>().ShowInitView();
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(200));
        }

        private static byte[] NativeCompletionFixture()
        {
            const int players = 0x2C4, bag = players + 0x1F91, misc = bag + 4 + 24 + 4 + 4 + 4;
            var bytes = new byte[misc + 0x368];
            bytes[0] = (byte)'P';
            bytes[1] = (byte)'A';
            bytes[2] = (byte)'L';
            bytes[4] = 1;
            void I32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
            I32(0xA0, 0xE0);
            I32(0xA4, players);
            I32(0xB4, misc);
            I32(0x98, 43210);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x48), BitConverter.DoubleToInt64Bits(54321.5));
            I32(bag, 2);
            I32(bag + 4, 82101);
            I32(bag + 8, 2);
            I32(bag + 16, 6601);
            I32(bag + 20, 1);
            I32(bag + 28, 999);
            I32(bag + 32, 1);
            I32(bag + 36, 7412);
            bytes[misc + 0x284] = 0x10;
            return bytes;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceFilePickerOwnsEnterAndDoesNotStartTheUnderlyingInheritance()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            yield return OpenInheritanceFilePage();
            var menu = Get<MainMenu>();
            int level = Get<PlayerProgressManager>().GetLevel(0);
            var address = Get<SceneManager>().CurrentSceneAddress;
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "Inheritance-enter-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(folder);
            try
            {
                string path = Path.Combine(folder, "pal3a98.arc");
                File.WriteAllBytes(path, NativeCompletionFixture());
                yield return Activate(ButtonFor("导入通关档"), "mouse");
                object browser = typeof(FileBrowser).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                browser.GetType().GetProperty("CurrentPath", Members).SetValue(browser, folder);
                ((InputField)Field(browser, "filenameInputField")).text = Path.GetFileName(path);
                Button submit = ((Button[])Field(browser, "allButtons"))[0];
                // Establish the file dialog's submit-button focus, then submit
                // through the real keyboard action rather than its callback.
                EventSystem.current.SetSelectedGameObject(submit.gameObject);
                yield return null;
                yield return InheritanceKey(Key.Enter);
                yield return Wait(() => Field(menu, "_releaseOriginalSaveReadMenu") == null, "picker retains Enter ownership");
                Assert.That(FileBrowser.IsOpen, Is.False);
                Assert.That(View().Title, Is.EqualTo("导入通关档"));
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(Get<PlayerProgressManager>().GetLevel(0), Is.EqualTo(level));
                Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
                Assert.That(((SaveSlotStore)Field(Get<SaveManager>(), "_slots")).ReadCompletionPreview(_ => true).Original, Is.Null);
                yield return Activate(ButtonFor("取消"), "mouse");
                yield return Activate(ButtonFor("导入通关档"), "mouse");
                yield return InheritanceKey(Key.Escape);
                Assert.That(FileBrowser.IsOpen, Is.False);
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            }
            finally
            {
                menu.HideMenu();
                Directory.Delete(folder, true);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceOriginalPickerImportsWithoutLoadingWorldThenNewStoryUsesItsPartialFields()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            menu.ShowInitView();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            var address = Get<SceneManager>().CurrentSceneAddress;
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "Inheritance-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(folder);
            try
            {
                foreach (bool valid in new[] { false, true })
                {
                    string path = Path.Combine(folder, valid ? "pal3a98.arc" : "broken.arc");
                    File.WriteAllBytes(path, valid ? NativeCompletionFixture() : new byte[32]);
                    yield return null;
                    yield return Activate(ButtonFor("导入通关档"), "mouse");
                    Assert.That(FileBrowser.IsOpen, Is.True);
                    object browser = typeof(FileBrowser).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                    browser.GetType().GetProperty("CurrentPath", Members).SetValue(browser, folder);
                    ((InputField)Field(browser, "filenameInputField")).text = Path.GetFileName(path);
                    yield return null;
                    yield return Activate(((Button[])Field(browser, "allButtons"))[0], "mouse");
                    yield return Wait(() => Field(menu, "_releaseOriginalSaveReadMenu") == null, "completion archive async read");
                    Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
                    Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
                    Assert.That(saves.SaveSlotExists(98), Is.False);
                    if (valid)
                        yield return Activate(ButtonFor("导入通关档"), "mouse");
                }
                Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
                Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.True);
                Assert.That(saves.GetSlotCardData(98).Party, Is.Empty);
                Assert.That(saves.TryLoadSlot(98, saves.GetSlotCardData(98).Revision, () => Assert.Fail("Native completion must not restore old scene."), out _), Is.False);
                Call(menu, "ShowNativeTitle");
                yield return null;
                yield return Activate(ButtonFor("新的故事"), "mouse");
                yield return ReadyInheritanceChoice();
                yield return InheritanceKey(Key.Enter);
                yield return WaitForSaveRows();
                yield return Activate(ButtonFor("读取进度"), "pad");
                yield return ReadyInheritanceChoice();
                yield return Activate(ButtonFor("继承并开始"), "mouse");
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(43210));
                Assert.That(Get<InventoryManager>().GetQuantity(82101), Is.EqualTo(2));
                Assert.That(Get<InventoryManager>().GetQuantity(6601), Is.EqualTo(1));
                Assert.That(Get<SaveManager>().PlayTimeSeconds, Is.EqualTo(54321.5).Within(.5));
                Assert.That(Get<BattleManager>().Progress.IsMonsterRecorded(7412), Is.True);
                Assert.That(Get<TitleAchievementManager>().Capture().GoldenStatue, Is.EqualTo(0x10));
            }
            finally
            {
                menu.HideMenu();
                Directory.Delete(folder, true);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritanceRealOriginalCompletionUsesThePickerAndStartsWithOnlyInheritedFields()
        {
            yield return BootAndEnter();
            string folder = Path.GetFullPath(Path.Combine(Get<GameResourceProvider>().DataRoot,
                "..", "..", "others", "游戏存档", "PAL3A", "save"));
            string path = Path.Combine(folder, "pal3a98.arc");
            if (!File.Exists(path))
                Assert.Ignore("The real local PAL3A completion archive is required.");
            using var scope = new InheritanceMenuScope(this);
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var inventory = Get<InventoryManager>();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int money = inventory.GetTotalMoney();
            menu.ShowInitView();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            yield return null;
            yield return Activate(ButtonFor("导入通关档"), "mouse");
            Assert.That(FileBrowser.IsOpen, Is.True);
            object browser = typeof(FileBrowser).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            browser.GetType().GetProperty("CurrentPath", Members).SetValue(browser, folder);
            ((InputField)Field(browser, "filenameInputField")).text = Path.GetFileName(path);
            yield return null;
            yield return Activate(((Button[])Field(browser, "allButtons"))[0], "mouse");
            yield return Wait(() => Field(menu, "_releaseOriginalSaveReadMenu") == null, "real completion archive async read");
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            Assert.That(saves.SaveSlotExists(98), Is.False);
            yield return Wait(() => IsConfirmButtonRaycastReady("导入通关档"), "real completion confirm button raycast ready");
            yield return Activate(ButtonFor("导入通关档"), "mouse");
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.True);
            Assert.That(saves.GetSlotCardData(98).Party, Is.Empty);
            Assert.That(saves.TryLoadSlot(98, saves.GetSlotCardData(98).Revision,
                () => Assert.Fail("The native completion must not restore its m19 scene."), out _), Is.False);
            Call(menu, "ShowNativeTitle");
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承通关进度"), "pad");
            yield return WaitForSaveRows();
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.Not.EqualTo(("m19", "4")));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(1298796));
            Assert.That(saves.PlayTimeSeconds, Is.EqualTo(139471.66152561334).Within(.5));
            Assert.That(inventory.GetQuantity(82101), Is.EqualTo(1), "An inherited bag weapon is not consumed as initial equipment.");
            Assert.That(inventory.GetQuantity(84116), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6612), Is.EqualTo(1));
            foreach (int excluded in new[] { 6201, 6205, 6123, 6427, 8156, 6301 })
                Assert.That(inventory.GetQuantity(excluded), Is.Zero, "Native inheritance excludes item " + excluded);
            var titles = Get<TitleAchievementManager>().Capture();
            Assert.That(titles.MainFlags, Is.EqualTo(0x820000140000UL));
            Assert.That(titles.LatestTitleIndex, Is.EqualTo(20));
            Assert.That(titles.GoldenStatue, Is.Zero);
            Assert.That(Get<BattleManager>().Progress.Capture().DefeatedMonsters.Count, Is.EqualTo(121));
            var progress = Get<PlayerProgressManager>();
            Assert.That(progress.GetLevel(0), Is.EqualTo(progress.CreateInitialProgress(0).Level));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(82101));
            Assert.That(Get<BattleManager>().Progress.SpiritWheelUseCount, Is.Zero);
            Assert.That(Get<CraftingManager>().Capture().KnownBlueprints, Is.Empty);
            Assert.That(Get<FavorManager>().GetAllActorFavorInfo()[1], Is.Zero);
        }
    }
}
#endif

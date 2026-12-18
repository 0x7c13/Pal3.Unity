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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Data;
    using Dev;
    using GamePlay;
    using GameSystems.Caption;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
#if PAL3A
    using GameSystems.Task;
#endif
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(900000)]
        public IEnumerator FirstChapterContinuesNaturallyAfterOpeningAndItsFirstSave()
        {
            yield return RunFirstChapterAndSecondSave();
        }

        private IEnumerator RunFirstChapterAndSecondSave(Func<IEnumerator> continuation = null)
        {
            yield return RunNaturalOpeningAndFirstSave(() => FirstChapterFromFirstSave(continuation));
        }

        private IEnumerator FirstChapterFromFirstSave(Func<IEnumerator> continuation)
        {
            using var events = new NaturalOpeningEvents();
            var story = Get<IUserVariableStore<ushort, int>>();
            var scenes = Get<SceneManager>();
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.SuspendUpdates?.Invoke() == true, Is.False);
            Assert.That(NaturalOpeningCanControl(), Is.True);
#if PAL3
            Assert.That(story.Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(10200));
            var bed = scenes.GetCurrentScene().GetSceneObject(3);
            Assert.That(bed.ObjectInfo.ScriptId, Is.EqualTo(1002));
            Assert.That(bed.IsActivated, Is.True);
            yield return FirstChapterWalkWithKeyboard(bed.GetRendererBounds().center, 1.8f, events);
            Assert.That(NaturalOpeningCanControl(), Is.True);
            yield return NaturalOpeningKey(Key.Space);
            const int completedStory = 10201;
            const string completedRoom = "yn09";
#elif PAL3A
            Assert.That(story.Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(10101));
            var trigger = scenes.GetCurrentScene().GetSceneObject(35);
            Assert.That(trigger.ObjectInfo.ScriptId, Is.EqualTo(2002));
            Assert.That(trigger.IsActivated, Is.True);
            var rectangle = trigger.ObjectInfo.TileMapTriggerRect;
            Assert.That(rectangle.IsEmpty, Is.False);
            var targetTile = new Vector2Int((rectangle.Left + rectangle.Right) / 2, (rectangle.Top + rectangle.Bottom) / 2);
            Vector3 target = scenes.GetCurrentScene().GetTilemap().GetWorldPosition(targetTile, trigger.ObjectInfo.LayerIndex);
            yield return FirstChapterWalkWithKeyboard(target, .1f, events);
            const int completedStory = 10102;
            const string completedRoom = "q01";
#endif
            NaturalOpeningTrace("first-chapter-interaction-input", events);
            yield return FirstChapterAdvanceUntil(() =>
                story.Get(ScriptConstants.MainStoryVariableId) == completedStory &&
                NaturalOpeningCanControl() && scripts.GetNumberOfRunningScripts() == 0, events);
            Assert.That(events.Dialogues, Is.Positive, "The actual next story interaction must execute, rather than bypassing its trigger.");
            Assert.That(scenes.CurrentSceneAddress, Is.EqualTo(("q01", completedRoom)));
#if PAL3
            Assert.That(events.Scenes, Does.Contain("q01/yn09"));
#elif PAL3A
            Assert.That(Get<TaskManager>().GetOpenedTaskIds(), Does.Contain("072"));
#endif
            NaturalOpeningTrace("first-chapter-ready-to-save", events);
            NaturalOpeningAssertVideoClosed();
            yield return NaturalOpeningMoveWithKeyboard();
            var menu = Get<MainMenu>();
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => menu.IsOpen, "first chapter gameplay menu");
            Assert.That((bool)Field(menu, "_isInInitView"), Is.False);
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True, "Do not bypass the actual next scene's save rules.");
            int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
            int money = Get<InventoryManager>().GetTotalMoney();
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            FirstChapterAssertScreenshot(saves.GetSlotCardData(slot).Screenshot);
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(money == int.MaxValue ? -1 : 1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.Not.EqualTo(money));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && (bool)Field(menu, "_isInInitView"), "first chapter returns to real title");
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(ButtonFor("新的故事").isActiveAndEnabled, Is.True);
            int dialogueCount = events.Dialogues;
            int movieCount = events.Movies.Count;
            Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && NaturalOpeningCanControl() && scripts.GetNumberOfRunningScripts() == 0,
                "first chapter checkpoint restores normal control");
            Assert.That(story.Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(completedStory));
            Assert.That(scenes.CurrentSceneAddress, Is.EqualTo(("q01", completedRoom)));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
#if PAL3A
            Assert.That(Get<TaskManager>().GetOpenedTaskIds(), Does.Contain("072"));
#endif
            NaturalOpeningAssertVideoClosed();
#if PAL3
            yield return NaturalOpeningMoveWithKeyboard();
#elif PAL3A
            // Another forward run from this Q01 save hits a collider at (135, 117).
            // Retrace the approach so collision recovery cannot move the idle player.
            yield return NaturalOpeningMoveWithKeyboard(retrace: true);
#endif
            Assert.That(events.Dialogues, Is.EqualTo(dialogueCount), "Reloading the completed story must not play the interaction again.");
            Assert.That(events.Movies.Count, Is.EqualTo(movieCount));
            NaturalOpeningTrace("first-chapter-checkpoint-restored", events);
            AssertQaAudioMuted();
            if (continuation != null)
                yield return continuation();
        }

        private static IEnumerator FirstChapterWalkWithKeyboard(Vector3 target, float range, NaturalOpeningEvents events)
        {
            var actor = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            float deadline = Time.realtimeSinceStartup + 60f;
            float nextTrace = 0f;
            try
            {
                while (NaturalOpeningCanControl())
                {
                    Vector3 direction = target - actor.Transform.Position;
                    direction.y = 0f;
                    if (direction.magnitude <= range)
                        break;
                    if (Time.realtimeSinceStartup >= nextTrace)
                    {
                        NaturalOpeningTrace("first-chapter-walking", events);
                        Debug.Log($"First chapter keyboard approach: player={actor.Transform.Position}, target={target}, distance={direction.magnitude}.");
                        nextTrace = Time.realtimeSinceStartup + 5f;
                    }
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Normal keyboard approach timed out; preserve the actual position/trigger diagnostics.");
                    Vector3 forward = Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized;
                    Vector3 right = Vector3.ProjectOnPlane(Camera.main.transform.right, Vector3.up).normalized;
                    float alongForward = Vector3.Dot(direction, forward);
                    float alongRight = Vector3.Dot(direction, right);
                    Key key = Mathf.Abs(alongForward) >= Mathf.Abs(alongRight)
                        ? alongForward >= 0 ? Key.UpArrow : Key.DownArrow
                        : alongRight >= 0 ? Key.RightArrow : Key.LeftArrow;
                    InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            }
            yield return null;
        }

        private static IEnumerator FirstChapterAdvanceUntil(Func<bool> completed, NaturalOpeningEvents events)
        {
            float deadline = Time.realtimeSinceStartup + 300f;
            float nextTrace = 0f;
            var states = Get<GameStateManager>();
            var dialogue = Get<DialogueManager>();
            var caption = Get<CaptionRenderer>();
            while (!completed())
            {
                if (Time.realtimeSinceStartup >= nextTrace)
                {
                    NaturalOpeningTrace("first-chapter-advancing", events);
                    nextTrace = Time.realtimeSinceStartup + 5f;
                }
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Natural first chapter timed out; see runner/waiter diagnostics.");
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(Get<ScriptManager>().SuspendUpdates?.Invoke() == true, Is.False);
                if (states.GetCurrentState() == GameState.VideoPlaying)
                    yield return NaturalOpeningKey(Key.Escape);
                else if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    var choices = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    Button choice = choices.Select(item => item.GetComponentInChildren<Button>())
                        .FirstOrDefault(button => button != null && button.isActiveAndEnabled && button.interactable);
                    if (choice != null)
                        yield return Activate(choice, "mouse");
                    else
                        yield return null;
                }
                else if (states.GetCurrentState() == GameState.Cutscene &&
                    (((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f || Field(caption, "_page") is GameObject))
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
            yield return null;
        }

        private static void FirstChapterAssertScreenshot(byte[] bytes)
        {
            Assert.That(bytes, Is.Not.Null);
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(image, bytes), Is.True);
                Assert.That(image.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Count(), Is.GreaterThan(8));
                string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(Path.Combine(directory, GameSaveSnapshot.CurrentGame + "-first-chapter-world.jpg"), bytes);
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(image);
            }
        }
    }
}

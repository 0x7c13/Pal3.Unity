// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using Actor.Controllers;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Dialogue;
    using GameSystems.Team;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NpcScaleSurvivesReactivationButResetsOnRoomReload()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "q07";
            const string room = "q07";
            const int actor = 38;
            const float target = 0.1f;
#elif PAL3A
            const string city = "m09";
            const string room = "2";
            const int actor = 42;
            const float target = 0.5f;
#endif
            GameScene scene = SceneStorageLoad(city, room);
            Pal3.Instance.Execute(new ActorActivateCommand(actor, 1));
            Pal3.Instance.Execute(new ActorChangeScaleCommand(actor, target));
            yield return Wait(() => scene.GetActorGameEntity(actor).Transform.LocalScale.x == target,
                "the scene NPC reaches the script's target scale");
            Pal3.Instance.Execute(new ActorActivateCommand(actor, 0));
            Pal3.Instance.Execute(new ActorActivateCommand(actor, 1));
            Assert.That(scene.GetActorGameEntity(actor).Transform.LocalScale.x, Is.EqualTo(target));
            scene = SceneStorageLoad(city, room);
            Assert.That(scene.GetActorGameEntity(actor).Transform.LocalScale.x, Is.EqualTo(1f));
            AssertQaAudioMuted();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator PengXuScaleSurvivesOriginalStoryRoomTransitionsAndSaveLoads()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var scenes = Get<SceneManager>();
            var story = Get<IUserVariableStore<ushort, int>>();
            const ushort storyId = ScriptConstants.MainStoryVariableId;
            int pengXu = (int)PlayerActorId.WangPengXu;
            float Scale() => scenes.GetCurrentScene().GetActorGameEntity(pengXu).Transform.LocalScale.x;
            bool Validate(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateSnapshot", snapshot);

            Get<TeamManager>().RemoveActor(PlayerActorId.XingXuan);
            story.Set(storyId, 41200);
            SceneStorageLoad("q04", "wn");
            yield return PlayPengXuStoryScript(1029);
            Assert.That(story.Get(storyId), Is.EqualTo(41300));
            Assert.That(Scale(), Is.EqualTo(0.3f));
            yield return PlayPengXuStoryScript(1030);
            Assert.That(scenes.CurrentSceneAddress.Scene, Is.EqualTo("wn").IgnoreCase);
            Assert.That(Scale(), Is.EqualTo(0.3f));
            Assert.That(scenes.GetCurrentScene().GetActorGameEntity(pengXu).GetComponent<ActorController>().IsActive, Is.False);

            Assert.That(saves.SaveGameStateToSlot(99), Is.True, "the search is a normal saveable segment");
            GameSaveSnapshot checkpoint = slots.Read(99, Validate).Snapshot;
            Assert.That(checkpoint.Actors[pengXu].Scale, Is.EqualTo(0.3f));
            Assert.That(checkpoint.Actors[pengXu].Active, Is.False);
            yield return LoadPengXuCheckpoint(saves);
            Assert.That(Scale(), Is.EqualTo(0.3f));

            SceneStorageLoad("q04", "wb");
            yield return PlayPengXuStoryScript(2003);
            Assert.That(story.Get(storyId), Is.EqualTo(41400));
            SceneStorageLoad("q04", "wn");
            Assert.That(Scale(), Is.EqualTo(0.3f));
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            checkpoint = slots.Read(99, Validate).Snapshot;
            Assert.That(checkpoint.Actors[pengXu].Scale, Is.EqualTo(0.3f));

            checkpoint.Actors[pengXu].Scale = 1f;
            Assert.That(slots.Write(99, checkpoint, Validate), Is.True);
            yield return LoadPengXuCheckpoint(saves);
            Assert.That(Scale(), Is.EqualTo(1f), "explicit scale takes precedence over history");

            JObject legacy = JObject.FromObject(checkpoint);
            ((JObject)legacy["Actors"][pengXu.ToString()]).Remove("Scale");
            WriteBattlePlayerMemoryEnvelope(slots.GetSlotPath(99), legacy);
            yield return LoadPengXuCheckpoint(saves);
            Assert.That(Scale(), Is.EqualTo(0.3f), "old 41400 save recreates the story's small form");

            var observer = new PengXuStoryDialogue();
            var settings = Get<GameSettings>();
            bool combatEnabled = settings.IsTurnBasedCombatEnabled;
            CommandExecutorRegistry<ICommand>.Instance.Register(observer);
            try
            {
                // The encounter before Pengxu appears only needs its victory result for this test.
                settings.IsTurnBasedCombatEnabled = false;
                yield return PlayPengXuStoryScript(2004);
                Assert.That(observer.ScaleAtReport, Is.EqualTo(0.3f));
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = combatEnabled;
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(observer);
            }
            Assert.That(story.Get(storyId), Is.EqualTo(41600));
            yield return Wait(() => Scale() == 1f, "the second authored 206 returns Pengxu to normal");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            yield return LoadPengXuCheckpoint(saves);
            Assert.That(Scale(), Is.EqualTo(1f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PengXuScaleIsReconstructedFromOriginalArchive()
        {
            string path = Environment.GetEnvironmentVariable("PAL3A_PENGXU_ARC");
            if (!File.Exists(path))
                Assert.Ignore("Set PAL3A_PENGXU_ARC to the original q04 41300 archive.");
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var checkpoint = OriginalSaveImporter.Read(File.ReadAllBytes(path), Get<GameResourceProvider>(),
                Get<PlayerProgressManager>());
            Assert.That(checkpoint.Variables[ScriptConstants.MainStoryVariableId], Is.EqualTo(41300));
            int pengXu = (int)PlayerActorId.WangPengXu;
            Assert.That(checkpoint.Actors[pengXu].Scale, Is.EqualTo(0.3f));
            Assert.That(slots.Write(99, checkpoint, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            yield return LoadPengXuCheckpoint(saves);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetActorGameEntity(pengXu).Transform.LocalScale.x,
                Is.EqualTo(0.3f));
            AssertQaAudioMuted();
        }

        private static IEnumerator LoadPengXuCheckpoint(SaveManager saves)
        {
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, Get<MainMenu>().HideMenu,
                out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "Pengxu checkpoint restored");
        }

        private static IEnumerator PlayPengXuStoryScript(uint scriptId)
        {
            var scripts = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            Assert.That(scripts.TryAddCurrentSceneScript(scriptId), Is.True);
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            float deadline = Time.realtimeSinceStartup + 140f;
            float timeScale = Time.timeScale;
            try
            {
                Time.timeScale = 2f;
                while (scripts.GetNumberOfRunningScripts() != 0)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), $"q04 script {scriptId} timed out");
                    if (canvas.alpha > 0.9f)
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return null;
                }
            }
            finally
            {
                Time.timeScale = timeScale;
            }
        }

        private sealed class PengXuStoryDialogue : ICommandExecutor<DialogueRenderTextCommand>
        {
            internal float? ScaleAtReport
            {
                get; private set;
            }

            public void Execute(DialogueRenderTextCommand command)
            {
                if (command.DialogueText.Contains("我变不回原状了", StringComparison.Ordinal))
                {
                    ScaleAtReport = Get<SceneManager>().GetCurrentScene()
                        .GetActorGameEntity((int)PlayerActorId.WangPengXu).Transform.LocalScale.x;
                }
            }
        }
#endif
    }
}

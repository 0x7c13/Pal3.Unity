// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Team;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldAttributesWarmDuringLoadWithoutPersistingTheCache()
        {
            yield return BootAndEnter();
            Get<Dev.MainMenu>().HideMenu();
            Pal3.Instance.Execute(new Command.Extensions.ResetGameStateCommand());
            var progress = Get<PlayerProgressManager>();
            var actors = (Dictionary<int, PlayerProgressManager.ActorProgress>)Field(progress, "_progress");
            Assert.That(actors, Is.Empty);
            progress.PrepareFieldAttributes(0);
            Assert.That(actors, Is.Empty);

            Get<TeamManager>().AddActor((Core.Contract.Enums.PlayerActorId)0);
            progress.PrepareFieldAttributes(0);
            Assert.That(actors[0].MaximumAttributes, Is.Not.Null);
            actors[0].MaximumAttributes = null;
#if PAL3
            SceneStorageLoad("m18", "1");
#elif PAL3A
            SceneStorageLoad("m08", "1");
#endif
            Assert.That(actors.ContainsKey(0), Is.True);
            Assert.That(actors[0].MaximumAttributes, Is.Not.Null);
            Assert.That(actors[0].MaximumAttributes, Is.EqualTo(progress.CalculateMaximumAttributes(0, actors[0])));

            var save = progress.CaptureProgress();
            Assert.That(save[0].MaximumAttributes, Is.Null);
            save[0].Level++;
            progress.RestoreProgress(save);
            Assert.That(actors[0].MaximumAttributes, Is.Null);
            progress.PrepareFieldAttributes(0);
            Assert.That(actors[0].MaximumAttributes, Is.EqualTo(progress.CalculateMaximumAttributes(0, save[0])));

            // Check the final restore callback before the HUD can populate the cache.
            const int leader = 1;
            Get<TeamManager>().AddActor((Core.Contract.Enums.PlayerActorId)leader);
            Pal3.Instance.Execute(new ActorActivateCommand(leader, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(leader));
            progress.PrepareFieldAttributes(leader);
            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(snapshot.Player, Is.EqualTo(leader));
            Assert.That(snapshot.Progress[leader].MaximumAttributes, Is.Null);
            bool prepared = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => prepared = actors[leader].MaximumAttributes != null),
                (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "field attribute restore");
            Assert.That(prepared, Is.True);
            var maximum = progress.GetMaximumAttributes(leader);
            actors[leader].AttributeOverrides[0] = 1;
            actors[leader].AttributeOverrides[2] = 0;
            Assert.That(progress.GetFieldVitals(leader), Is.EqualTo((1, maximum[0], 0, maximum[2])));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DisposedMovementSourceCannotBeReusedDuringTheSameFrame()
        {
            yield return BootAndEnter();
            var actor = GameEntityFactory.Create("QA movement emitter", Get<SceneManager>().GetSceneRootGameEntity(), false);
            const string sourceName = Core.Contract.Constants.AudioConstants.PlayerActorMovementSfxAudioSourceName;
            try
            {
                var prior = GameEntityFactory.Create(sourceName, actor, false).GetOrAddComponent<AudioSource>();
                Pal3.Instance.Execute(new Command.Extensions.StopSfxPlayingAtGameEntityRequest(actor, sourceName, true));
                Assert.That(actor.FindChild(sourceName), Is.Null);
                var replacement = GameEntityFactory.Create(sourceName, actor, false).GetOrAddComponent<AudioSource>();
                yield return null;
                Assert.That(prior == null, Is.True);
                Assert.That(actor.FindChild(sourceName).GetComponentInChildren<AudioSource>(), Is.SameAs(replacement));
            }
            finally
            {
                actor.Destroy();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeMenuButtonSubmissionRespectsDebugInputOwnership()
        {
            yield return BootAndEnter();
            var menu = Get<Dev.MainMenu>();
            var states = Get<State.GameStateManager>();
            menu.ShowMenu();
            int activated = 0;
            var view = View();
            var button = view.Button("Input ownership check", new Rect(300, 200, 180, 40), () => activated++);
            view.Complete(button);
            var events = UnityEngine.EventSystems.EventSystem.current;
            try
            {
                states.EnterDebugState();
                UnityEngine.EventSystems.ExecuteEvents.Execute(button.gameObject,
                    new UnityEngine.EventSystems.BaseEventData(events), UnityEngine.EventSystems.ExecuteEvents.submitHandler);
                Assert.That(activated, Is.Zero, "uGUI submission cannot activate an underlying menu while the console owns input.");
                states.LeaveDebugState();
                UnityEngine.EventSystems.ExecuteEvents.Execute(button.gameObject,
                    new UnityEngine.EventSystems.BaseEventData(events), UnityEngine.EventSystems.ExecuteEvents.submitHandler);
                Assert.That(activated, Is.EqualTo(1), "Ordinary menu submission resumes when the console releases input.");
            }
            finally
            {
                states.LeaveDebugState();
                menu.HideMenu();
                states.TryGoToState(State.GameState.Gameplay);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldLeaderFaceTracksTerrainPoisonAndRecovery()
        {
            yield return BootAndEnter();
            SceneStorageLoad("m18", "1");
            var team = Get<GameSystems.Team.TeamManager>();
            team.AddActor(Core.Contract.Enums.PlayerActorId.LongKui);
            Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            int before = progress.GetCurrentAttributes(2)[0];
            using var sounds = new OperationFeedbackSoundProbe();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 114, 123));
            yield return null;
            var hud = Get<UI.TouchControlUIManager>();
            var view = (UI.FieldControlView)Field(hud, "_view");
            var face = view.MenuButton.targetGraphic;
            Get<PlayerGamePlayManager>().Update(0f);
            hud.Update();
            Assert.That(progress.GetFieldPoison(2), Is.EqualTo(Core.Contract.Enums.ActorCombatStateType.PoisonWater));
            int after = progress.GetCurrentAttributes(2)[0];
            Assert.That(after, Is.LessThan(before));
            var damage = (TMPro.TextMeshProUGUI)Field(Pal3.Instance, "_fieldDamageText");
            Assert.That(damage.text, Is.EqualTo("-" + (before - after)));
            Assert.That(sounds.Names().Count(name => name == "we017"), Is.EqualTo(1));
            Get<PlayerGamePlayManager>().Update(4.1f);
            Assert.That(progress.GetCurrentAttributes(2)[0], Is.EqualTo(1));
            Assert.That(damage.text, Is.EqualTo("-" + (after - 1)));
            Assert.That(sounds.Names().Count(name => name == "we017"), Is.EqualTo(1));
            Assert.That((Color32)face.color, Is.EqualTo(new Color32(57, 154, 173, 255)));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            hud.Update();
            Assert.That(face.color, Is.EqualTo(Color.white));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            hud.Update();
            Assert.That((Color32)face.color, Is.EqualTo(new Color32(57, 154, 173, 255)));
            var saved = progress.CaptureProgress();
            saved[2].SetFieldPoison(null);
            progress.RestoreProgress(saved);
            hud.Update();
            Assert.That(face.color, Is.EqualTo(Color.white));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingMenuExemptsOnlyItsOwnControlLockAndPausesTheBoat()
        {
            yield return BootAndEnter();
            var sailing = Get<GameSystems.MiniGames.SailingMiniGame>();
            var scripts = Get<Script.ScriptManager>();
            var menu = Get<Dev.MainMenu>();
            var player = Get<PlayerActorManager>();
            var states = Get<State.GameStateManager>();
            var otherOwner = System.Guid.NewGuid();
            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0);
                yield return Wait(() => sailing.CanOpenMenu, "The boat owns field movement and is ready for menu input.");
                Assert.That(player.IsPlayerActorControlEnabled(), Is.False);
                player.AddControlLocker(otherOwner);
                Assert.That(sailing.CanOpenMenu, Is.False);
                Pal3.Instance.Execute(new Command.Extensions.ToggleMainMenuRequest());
                Assert.That(menu.IsOpen, Is.False, "An unrelated action owner still blocks the menu during sailing.");
                player.RemoveControlLocker(otherOwner);
                Pal3.Instance.Execute(new Command.Extensions.ToggleMainMenuRequest());
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(State.GameState.UI));
                var ship = (Engine.Core.Abstraction.IGameEntity)Field(sailing, "_ship");
                Vector3 before = ship.Transform.Position;
                sailing.Update(.5f);
                Assert.That(ship.Transform.Position, Is.EqualTo(before), "The inventory menu pauses sailing.");
                Pal3.Instance.Execute(new Command.Extensions.ToggleMainMenuRequest());
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(State.GameState.Gameplay));
                Assert.That(sailing.CanOpenMenu, Is.True);
            }
            finally
            {
                player.RemoveControlLocker(otherOwner);
                menu.HideMenu();
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(State.GameState.Gameplay);
            }
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldPoisonShowsEachLossAndPlaysNangongHurtVoiceOnlyOnFirstHit()
        {
            yield return BootAndEnter();
            SceneStorageLoad("q01", "n03");
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            int before = progress.GetCurrentAttributes(0)[0];
            Assert.That(before, Is.GreaterThan(5));
            // A fresh wind poison halves current HP, then costs one HP per tick.
            // Restore it on ordinary ground so no terrain can reapply the status.
            var saved = progress.CaptureProgress();
            saved[0].SetFieldPoison(Core.Contract.Enums.ActorCombatStateType.PoisonWind);
            progress.RestoreProgress(saved);
            using var sounds = new OperationFeedbackSoundProbe();

            gameplay.Update(0f);
            int after = progress.GetCurrentAttributes(0)[0];
            Assert.That(after, Is.EqualTo(before / 2));
            var damage = (TMPro.TextMeshProUGUI)Field(Pal3.Instance, "_fieldDamageText");
            Assert.That(damage, Is.Not.Null);
            Assert.That(damage.gameObject.activeSelf, Is.True);
            Assert.That(damage.text, Is.EqualTo("-" + (before - after)));
            Assert.That(sounds.Names().Count(name => name == "we002"), Is.EqualTo(1));

            gameplay.Update(3f);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(after));
            gameplay.Update(1f);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(after - 1));
            Assert.That(damage.gameObject.activeSelf, Is.True);
            Assert.That(damage.text, Is.EqualTo("-1"));
            Assert.That(sounds.Names().Count(name => name == "we002"), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RareChestStillWorksWhenNativeEntryHeightIsUnknown()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(1, out _);
            NativeMainActorPoseState.Process.InvalidateLogicalY(1);
            Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.Null);
            RareChestRunFormalCoordinator(chest);
            yield return Wait(() => chest.NativeChestRecord.SubState == 3 || !chest.HasNativeChestAction,
                "The admitted real chest either starts its skill or rejects the approach");
            Assert.That(chest.NativeChestRecord.SubState, Is.EqualTo(3),
                "Missing proof of native entry height must not block an admitted physical chest interaction.");
            Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.Null,
                "The gameplay interaction must not fabricate an exact pose for native-frame entry.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RareChestControlLockBlocksManualMainMenu()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(1, out _);
            RareChestRunFormalCoordinator(chest);
            yield return Wait(() => chest.NativeChestRecord.SubState == 3,
                "The real chest owns player control while its skill animation runs");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            var menu = Get<Dev.MainMenu>();
            Call(menu, "ToggleMainMenu");
            try
            {
                Assert.That(menu.IsOpen, Is.False,
                    "The manual menu cannot interrupt a scene mechanism that owns player control.");
                Assert.That(Get<State.GameStateManager>().GetCurrentState(), Is.EqualTo(State.GameState.Gameplay));
            }
            finally
            {
                if (menu.IsOpen)
                {
                    menu.HideMenu();
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RareChestStillRejectsKnownOutOfRangeNativeHeight()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(1, out _);
            NativeMainActorPoseState.Process.SetLogicalY(1, 300f);
            RareChestRunFormalCoordinator(chest);
            yield return Wait(() => !chest.HasNativeChestAction,
                "The known native height must fail the approach distance check.");
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Assert.That(chest.NativeChestLastDecision, Is.Null);
            Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.EqualTo(300f));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SuspendedPlatformKeepsRelativePose()
        {
            yield return BootAndEnter();
            var scenes = Get<SceneManager>();
            var scene = scenes.GetCurrentScene();
            var player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            var movement = player.GetComponent<ActorMovementController>();
            var platform = Engine.Core.Implementation.GameEntityFactory.Create("QA standing platform", scenes.GetSceneRootGameEntity(), worldPositionStays: false);
            platform.Transform.Position = player.Transform.Position + Vector3.up * .05f;
            platform.AddComponent<Scene.SceneObjects.Common.StandingPlatformController>().Init(
                new Bounds(Vector3.down * .5f, new Vector3(4, 1, 4)), movement.GetCurrentLayerIndex());
            Call(movement, "OnTriggerEnterGameEntity", platform);
            Vector3 before = player.Transform.LocalPosition;
            var states = Get<State.GameStateManager>();
            var previousHold = states.HoldsCombatState;
            try
            {
                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(State.GameState.Combat), Is.True);
                scenes.SuspendOverworldForBattle(scene);
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(Vector3.Distance(player.Transform.LocalPosition, before), Is.LessThan(.01f),
                    "Hiding the overworld must not move the actor relative to the standing platform.");
            }
            finally
            {
                scenes.ResumeOverworldAfterBattle(scene, true);
                states.HoldsCombatState = () => false;
                states.TryGoToState(State.GameState.Gameplay);
                states.HoldsCombatState = previousHold;
                Call(movement, "OnTriggerExitGameEntity", platform);
                platform.Destroy();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator BattleDoesNotCountHiddenSceneOffsetAsPoisonTravel()
        {
            yield return BootAndEnter();
            var scenes = Get<SceneManager>();
            var scene = scenes.GetCurrentScene();
            var players = Get<PlayerActorManager>();
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            var saved = progress.CaptureProgress();
            saved[players.GetPlayerActorId()].SetFieldPoison(Core.Contract.Enums.ActorCombatStateType.PoisonThunder);
            progress.RestoreProgress(saved);
            var gameplay = Get<PlayerGamePlayManager>();
            gameplay.Update(0);
            var states = Get<State.GameStateManager>();
            var previousHold = states.HoldsCombatState;
            try
            {
                states.HoldsCombatState = () => true;
                Assert.That(states.TryGoToState(State.GameState.Combat), Is.True);
                scenes.SuspendOverworldForBattle(scene);
                yield return null;
                yield return null;
                scenes.ResumeOverworldAfterBattle(scene, true);
                states.HoldsCombatState = () => false;
                Assert.That(states.TryGoToState(State.GameState.Gameplay), Is.True);
                gameplay.Update(.02f);
                Assert.That(progress.GetFieldPoison(players.GetPlayerActorId()),
                    Is.EqualTo(Core.Contract.Enums.ActorCombatStateType.PoisonThunder),
                    "Returning from combat without walking must not consume the poison travel limit.");
            }
            finally
            {
                scenes.ResumeOverworldAfterBattle(scene, true);
                states.HoldsCombatState = () => false;
                states.TryGoToState(State.GameState.Gameplay);
                states.HoldsCombatState = previousHold;
            }
        }

        [UnityTest]
        public IEnumerator OffscreenPreviewDoesNotInheritWorldFog()
        {
            bool fog = RenderSettings.fog;
            FogMode mode = RenderSettings.fogMode;
            Color color = RenderSettings.fogColor;
            float start = RenderSettings.fogStartDistance;
            float end = RenderSettings.fogEndDistance;
            float reduction = Shader.GetGlobalFloat("_Pal3FogReduction");
            var material = new Material(Shader.Find("Pal3/Opaque"));
            using var preview = new ResourceBrowser.ResourceModelPreview(null, false);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var filter = cube.GetComponent<MeshFilter>();
            filter.sharedMesh = Object.Instantiate(filter.sharedMesh);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cube, preview.Root.scene);
            cube.transform.SetParent(preview.Root.transform, false);
            cube.transform.localScale = Vector3.one * 3;
            cube.GetComponent<MeshRenderer>().sharedMaterial = material;
            try
            {
                Shader.SetGlobalFloat("_Pal3FogReduction", 0);
                RenderSettings.fog = false;
                yield return null;
                Color32[] clear = ReadPreview(preview);
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = Color.red;
                RenderSettings.fogStartDistance = 0;
                RenderSettings.fogEndDistance = 1;
                RenderSettings.fog = true;
                yield return null;
                Color32[] foggy = ReadPreview(preview);
                long difference = clear.Zip(foggy, (a, b) => (long)System.Math.Abs(a.r - b.r) +
                    System.Math.Abs(a.g - b.g) + System.Math.Abs(a.b - b.b)).Sum();
                TestContext.WriteLine("World fog preview pixel difference: " + difference);
                Assert.That(difference, Is.LessThanOrEqualTo(64), "The world scene's fog must not change an isolated model preview.");
                Assert.That(RenderSettings.fog, Is.True, "Drawing the preview must preserve the overworld fog setting.");
                preview.PostComposite += (_, _) => throw new System.InvalidOperationException("Composite callback failed");
                Assert.Throws<System.InvalidOperationException>(() => preview.RenderIsolated(96, 96));
                Assert.That(RenderSettings.fog, Is.True,
                    "Post-composite callback failure must restore overworld fog too.");
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.fogMode = mode;
                RenderSettings.fogColor = color;
                RenderSettings.fogStartDistance = start;
                RenderSettings.fogEndDistance = end;
                Shader.SetGlobalFloat("_Pal3FogReduction", reduction);
            }
        }

        private static Color32[] ReadPreview(ResourceBrowser.ResourceModelPreview preview)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(96, 96, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = preview.RenderIsolated(96, 96);
                image.ReadPixels(new Rect(0, 0, 96, 96), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.Destroy(image);
            }
        }

        [Test]
        public void PreviewRestoresWorldFogAfterRenderingCallbackFailure()
        {
            bool original = RenderSettings.fog;
            using var preview = new ResourceBrowser.ResourceModelPreview(null, false);
            try
            {
                RenderSettings.fog = true;
                preview.Rendering += _ => throw new System.InvalidOperationException("Rendering callback failed");
                Assert.Throws<System.InvalidOperationException>(() => preview.Render(96, 96));
                Assert.That(RenderSettings.fog, Is.True);
            }
            finally
            {
                RenderSettings.fog = original;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator HiddenPetFlightKeepsItsModelHidden()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            var pet = scene.GetActorGameEntity(5);
            var flight = pet.GetComponent<HuaYingController>();
            int mode = flight.GetCurrentMode();
            try
            {
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(0));
                pet.Transform.Position = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId()).Transform.Position + Vector3.up;
                var renderer = pet.GetComponent<Mv3ModelRenderer>();
                Assert.That(renderer.IsInitialized, Is.False);
                var target = (pet.Transform.Position + Vector3.right * .5f).ToGameBoxPosition();
                Pal3.Instance.Execute(new FlyingActorFlyToCommand(target.X, target.Y, target.Z));
                Assert.That(pet.GetComponent<ActorController>().IsActive, Is.False);
                Assert.That(renderer.IsInitialized, Is.False, "Flying an inactive pet must not recreate its visible model.");
                yield return Wait(() => Vector3.Distance(pet.Transform.Position, target.ToUnityPosition()) < .001f,
                    "Hidden pet still reaches the authored destination");
                yield return null;
                Assert.That(renderer.IsInitialized, Is.False, "The hidden pet must stay hidden at the destination.");
            }
            finally
            {
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(mode));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PetHiddenDuringFlightStaysHiddenAtArrival()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            var pet = scene.GetActorGameEntity(5);
            var flight = pet.GetComponent<HuaYingController>();
            int mode = flight.GetCurrentMode();
            try
            {
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(2));
                pet.Transform.Position = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId()).Transform.Position + Vector3.up;
                var target = (pet.Transform.Position + Vector3.right * .5f).ToGameBoxPosition();
                Pal3.Instance.Execute(new FlyingActorFlyToCommand(target.X, target.Y, target.Z));
                Pal3.Instance.Execute(new ActorActivateCommand(5, 0));
                var renderer = pet.GetComponent<Mv3ModelRenderer>();
                Assert.That(renderer.IsInitialized, Is.False);
                yield return Wait(() => Vector3.Distance(pet.Transform.Position, target.ToUnityPosition()) < .001f,
                    "Flight completes after the actor becomes inactive");
                yield return null;
                Assert.That(pet.GetComponent<ActorController>().IsActive, Is.False);
                Assert.That(renderer.IsInitialized, Is.False, "The arrival idle action must not reactivate the hidden model.");
            }
            finally
            {
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(mode));
            }
        }
    }
}

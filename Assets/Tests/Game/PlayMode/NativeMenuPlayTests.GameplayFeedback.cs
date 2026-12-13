// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using BattleEditor;
    using System.IO;
    using System.Collections;
    using System.Collections.Generic;
    using GameSystems.Team;
    using GameSystems.Special;
    using GameSystems.Inventory;
    using GameSystems.Trading;
    using Script;
    using UI;
    using UnityEngine.UI;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using Scene.SceneObjects;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Navigation;
    using GamePlay;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private static IEnumerator GameplayFeedbackFocusGameView()
        {
#if UNITY_EDITOR
            Assert.That(Application.isBatchMode, Is.False, "Battle touch input is verified in a real focused QA Game view.");
            Type type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            var view = UnityEditor.EditorWindow.GetWindow(type);
            view.Show();
            view.Focus();
#endif
            yield return null;
            yield return Wait(() => Application.isFocused, "QA Game view focus");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackSkippedEncounterRetiresBlockingContactBeforeTheNextPhysicsTick()
        {
            yield return GameplayFeedbackFocusGameView();
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            var settings = Get<GameSettings>();
            bool previous = settings.IsTurnBasedCombatEnabled;
            var coordinator = Get<BattleCoordinator>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            try
            {
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                var entity = scene.GetActorGameEntity(enemy.Id);
                var collider = entity.GetComponent<Collider>();
                Assert.That(collider.enabled, Is.True);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex()));
                Vector3 center = collider.bounds.center;
                float playerCenterOffset = player.GetComponent<ActorActionController>().GetRendererBounds().center.y - player.Transform.Position.y;
                player.Transform.Position = new Vector3(center.x, center.y - playerCenterOffset, center.z);
                Vector3 destination = player.Transform.Position;
                Call(movement, "OnCollisionEnterGameEntity", entity);
                Assert.That((bool)Call(movement, "IsNewPositionInsideCollisionCollider", player.Transform.Position, destination), Is.True);
                settings.IsTurnBasedCombatEnabled = false;
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(enemy.IsActive, Is.False);
                Assert.That(collider.enabled, Is.False);
                Assert.That((bool)Call(movement, "IsNewPositionInsideCollisionCollider", player.Transform.Position, destination), Is.False);
                settings.IsTurnBasedCombatEnabled = true;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(Get<BattleManager>().Session, Is.Not.Null);
                Assert.That(coordinator.HasActiveBattle, Is.True);
                var manager = Get<BattleManager>();
                var allies = manager.Session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Ally && actor.Alive).ToArray();
                Assert.That(allies.Length, Is.GreaterThan(1));
                manager.Session.SetAiProfile(allies[1].Id, 63);
                Assert.That(manager.AutomaticBattleEnabled, Is.False, "One AI ally does not turn the whole party automatic.");
                var overlayForMixed = (BattleGameOverlay)Field(manager, "_overlay");
                Call(overlayForMixed, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel));
                Assert.That(manager.Session.GetAiProfile(allies[1].Id), Is.EqualTo(63), "Manual navigation does not clear another ally's AI profile.");
                var stored = manager.Progress.Capture();
                stored.AiProfiles[0] = 63;
                manager.Progress.Restore(stored);
                manager.SetAutomaticBattle(false);
                Assert.That(manager.Progress.Capture().AiProfiles[0], Is.EqualTo(31), "An explicit off setting also clears stored AI enable flags.");
                manager.SetAutomaticBattle(true);
                Assert.That(manager.AutomaticBattleEnabled, Is.True);
                manager.Progress.StoreAiProfiles(manager.Session, globalAutomaticBattle: true);
                var savedAutomatic = manager.Progress.Capture();
                Assert.That(savedAutomatic.AiProfiles.Values.All(profile => (profile & 32) == 0), Is.True,
                    "A global override must not reenable itself after loading a save with the setting off.");
                manager.SetAutomaticBattle(false);
                manager.Progress.Restore(savedAutomatic);
                manager.Progress.ApplyAiProfiles(manager.Session);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                var profiles = manager.Session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Ally)
                    .ToDictionary(actor => actor.Id, actor => manager.Session.GetAiProfile(actor.Id) & 31);
                manager.SetAutomaticBattle(true);
                var overlayForFocus = (BattleGameOverlay)Field(manager, "_overlay");
                typeof(BattleGameOverlay).GetField("_automaticToggleFinger", Members).SetValue(overlayForFocus, (int?)0);
                Call(overlayForFocus, "OnApplicationFocus", false);
                Assert.That(Field(overlayForFocus, "_automaticToggleFinger"), Is.Null);
                Call(overlayForFocus, "OnApplicationFocus", true);
                manager.SetAutomaticBattle(false);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                foreach (var profile in profiles)
                    Assert.That(manager.Session.GetAiProfile(profile.Key), Is.EqualTo(profile.Value), "Turning off AI retains capability choices.");
                var touch = InputSystem.AddDevice<Touchscreen>();
                try
                {
                    yield return GameplayFeedbackFocusGameView();
                    var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                    Rect toggle = (Rect)typeof(BattleGameOverlay).GetMethod("AutomaticToggleRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
                    Vector2 point = new(toggle.center.x, Screen.height - toggle.center.y);
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 210, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                    yield return null;
                    Assert.That(manager.AutomaticBattleEnabled, Is.False, "The hidden automatic battle button must not enable AI.");
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 210, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                    yield return null;
                    manager.SetAutomaticBattle(true);
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 211, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                    yield return null;
                    Assert.That(manager.AutomaticBattleEnabled, Is.False, "Actual EnhancedTouch input reaches the visible stop button.");
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 211, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                    yield return null;
                    manager.Session.SetAiProfile(allies[1].Id, 47);
                    Assert.That(manager.AutomaticBattleEnabled, Is.False);
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 212, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                    yield return null;
                    Assert.That(manager.Session.HasAutomaticAlly, Is.False, "Touch must stop a mixed party too.");
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 212, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                    yield return null;
                }
                finally
                {
                    InputSystem.RemoveDevice(touch);
                    manager.SetAutomaticBattle(false);
                }
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previous;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackFieldHealthAndMagicFollowCurrentActorVitals()
        {
            yield return BootAndEnter();
            var progress = Get<PlayerProgressManager>();
            var controls = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(controls, "_view");
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            int[] maximum = progress.GetMaximumAttributes(actor);
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Hp, maximum[0] / 2));
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Mp, maximum[2] / 4));
            controls.Update();
            var health = (Image)Field(view, "_health");
            var magic = (Image)Field(view, "_magic");
            Assert.That(health.sprite, Is.Not.Null);
            Assert.That(magic.sprite, Is.Not.Null);
            Assert.That(health.raycastTarget || magic.raycastTarget, Is.False);
            Assert.That(health.fillAmount, Is.EqualTo((maximum[0] / 2) / (float)maximum[0]).Within(.001));
            Assert.That(magic.fillAmount, Is.EqualTo((maximum[2] / 4) / (float)maximum[2]).Within(.001));
            Canvas canvas = (Canvas)Field(view, "_roleCanvas");
            Camera camera = Camera.main;
            Assert.That(canvas.enabled, Is.True);
            int previousMask = camera.cullingMask;
            float previousPlane = canvas.planeDistance;
            RenderMode previousMode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            try
            {
                camera.cullingMask |= 1 << canvas.gameObject.layer;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = camera.nearClipPlane + 1;
                Canvas.ForceUpdateCanvases();
                var target = new RenderTexture(Screen.width, Screen.height, 24);
                try
                {
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    ScreenEffectsPlayTests.Read(target, "Field-native-vitals");
                    Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Hp, maximum[0]));
                    Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Mp, maximum[2]));
                    controls.Update();
                    Canvas.ForceUpdateCanvases();
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    ScreenEffectsPlayTests.Read(target, "Field-native-vitals-full");
                }
                finally
                {
                    UnityEngine.Object.Destroy(target);
                }
            }
            finally
            {
                canvas.renderMode = previousMode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = previousPlane;
                camera.cullingMask = previousMask;
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackPatrolCanDetectAndResumeWithoutOffscreenAnimationReset()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = SceneStorageLoad("m02", "1");
#elif PAL3A
            GameScene scene = SceneStorageLoad("m12", "1");
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetAllActors().Values.First(actor => actor.IsActive && actor.Info.Type == ActorType.CombatNpc &&
                actor.Info.InitBehaviour == ActorBehaviourType.PathFollow && actor.Info.Path.NumberOfWaypoints > 0);
            var entity = scene.GetActorGameEntity(enemy.Id);
            var movement = entity.GetComponent<ActorMovementController>();
            var animation = entity.GetComponent<ActorActionController>();
            var player = scene.GetActorGameEntity(0);
            Vector3 oldPlayer = player.Transform.Position;
            int oldLayer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            Camera camera = Camera.main;
            Vector3 oldCamera = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var returns = (IDictionary)Field(gameplay, "_returningMonsters");
            try
            {
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Vector3 home = entity.Transform.Position;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, movement.GetCurrentLayerIndex()));
                player.Transform.Position = home + Vector3.right * 200;
                camera.transform.position = home + new Vector3(0, 15, 15);
                camera.transform.LookAt(home);
                camera.transform.Rotate(0, 180, 0);
                string walking = animation.GetCurrentAction();
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking), "Off-screen authored patrol animation is preserved.");
                camera.transform.Rotate(0, 180, 0);
                Call(movement, "ReachingToEndOfPath", true);
                Assert.That(movement.IsWaitingToResumePath, Is.True);
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsWaitingToResumePath, Is.True);
                Assert.That(movement.IsMovementInProgress(), Is.False, "The endpoint pause must not restart from the first waypoint.");
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.True, "An in-flight authored patrol must still detect the nearby player.");
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Assert.That(movement.IsWaitingToResumePath, Is.False, "Pursuit cancels the deferred reverse route too.");
                pursuits.Clear();
                returns.Clear();
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "The original authored route resumes after field ownership ends.");

                Call(movement, "BeginScriptedMovement");
                Assert.That(movement.HasScriptedMovement, Is.True);
                entity.GetComponent<ActorController>().ResumeAuthoredPatrol();
                Assert.That(movement.IsMovementInProgress(), Is.False, "An active script waiter keeps ownership before its path starts.");
                movement.SetupPath(new[] { home }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.False, "Field pursuit must not replace an active scripted route.");
                Call(movement, "ReachingToEndOfPath", true);
                Assert.That(Field(movement, "_movementWaiter"), Is.Not.Null);
                Assert.That(movement.HasScriptedMovement, Is.False, "Arrival releases script ownership even while the completed waiter remains allocated.");
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "A completed scripted route permits authored patrol to resume.");
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.True, "Resumed patrol can detect the player after a completed script movement.");

                pursuits.Clear();
                returns.Clear();
                Call(movement, "BeginScriptedMovement");
                Assert.That(movement.HasScriptedMovement, Is.True);
                Call(movement, "CompletePathSearch", EndOfPathActionType.Idle, false);
                Assert.That(Field(movement, "_movementWaiter"), Is.Not.Null);
                Assert.That(movement.HasScriptedMovement, Is.False, "An unsuccessful path search releases script ownership too.");
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "An unsuccessful script search permits authored patrol to resume.");
            }
            finally
            {
                pursuits.Clear();
                returns.Clear();
                player.Transform.Position = oldPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, oldLayer));
                camera.transform.position = oldCamera;
                camera.transform.rotation = oldRotation;
            }
            yield return null;
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackHiddenAntiqueAndWishPoolRespectTheirFieldGates()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var treasure = scene.GetAllSceneObjects().Values.OfType<CollectableObject>().First(item => item.ObjectInfo.Parameters[1] == 1);
            Assert.That(treasure.IsActivated, Is.True);
            Assert.That(treasure.GetCvdModelRenderer(), Is.Null);
            Assert.That(treasure.GetPolyModelRenderer(), Is.Null);
            Assert.That(treasure.IsDirectlyInteractable(0), Is.True);
            byte attempts = treasure.ObjectInfo.Times;
            var updatedInfo = treasure.ObjectInfo;
            updatedInfo.Times = 1;
            treasure.ObjectInfo = updatedInfo;
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.True);
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.True);
            Assert.That(treasure.ObjectInfo.Times, Is.EqualTo(1), "Seeking eligibility must never consume a pickup attempt.");
            var updatedInfo2 = treasure.ObjectInfo;
            updatedInfo2.Times = attempts;
            treasure.ObjectInfo = updatedInfo2;
            Pal3.Instance.Execute(new InventoryAddItemCommand(treasure.ObjectInfo.Parameters[0], 1));
            Assert.That(treasure.IsDirectlyInteractable(0), Is.False);
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.False, "Seeking Mouse must not point at an antique already owned.");
            scene = SceneStorageLoad("q02", "n05");
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
            Get<IUserVariableStore<ushort, int>>().Set(0x8009, 0);
            Assert.That(pool.IsDirectlyInteractable(0), Is.False);
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            Assert.That(pool.IsDirectlyInteractable(0), Is.False, "Flight must not unlock the Binhua side quest.");
            Get<IUserVariableStore<ushort, int>>().Set(0x8009, 1);
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
            Assert.That(pool.IsDirectlyInteractable(0), Is.True);
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackRareChestRetriesAwardReducedExperienceAndDestroyedChestsGiveNothing()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var states = Get<SceneStateManager>();
            var chest = scene.GetAllSceneObjects().Values.OfType<RareChestObject>().First();
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            int before = progress.GetExperience(actor);
            for (int attempt = 0; attempt < 2; attempt++)
                yield return GameplayFeedbackChestAttempt(chest, scene, 99);
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before));
            Assert.That(states.TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName, chest.ObjectInfo.Id, out var state), Is.True);
            Assert.That(state.RareChestFailures, Is.EqualTo(2));
            int chestId = chest.ObjectInfo.Id;
            scene = SceneStorageLoad("m02", "1");
            chest = (RareChestObject)scene.GetSceneObject(chestId);
            int item = chest.ObjectInfo.Parameters.First(value => value != 0);
            int items = inventory.GetQuantity(item);
            int count = chest.ObjectInfo.Parameters.Count(value => value == item);
            yield return GameplayFeedbackChestAttempt(chest, scene, 0);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before + 11));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(items + count));
            var rewardView = Field(Get<UI.InformationManager>(), "_nativeInformation");
            var rewardRoot = (RectTransform)Field(rewardView, "_root");
            var rewardMessages = rewardRoot.GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                .Where(text => text.name == "Head message").Select(text => text.text).ToArray();
            Assert.That(rewardMessages, Does.Contain("得到" + Get<Data.GameResourceProvider>().GetGameItemInfos()[item].Name),
                "The experience notification must preserve the chest's visible item reward messages.");
            Assert.That(rewardMessages, Does.Contain("获得经验 11"));
            Assert.That(chest.IsActivated, Is.False);
            yield return chest.InteractAsync(new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = scene.GetActorGameEntity(actor), StartedByPlayer = true });
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before + 11));
            scene = SceneStorageLoad("m02", "2");
            chest = scene.GetAllSceneObjects().Values.OfType<RareChestObject>().First();
            before = progress.GetExperience(actor);
            item = chest.ObjectInfo.Parameters.First(value => value != 0);
            items = inventory.GetQuantity(item);
            for (int attempt = 0; attempt < 3; attempt++)
                yield return GameplayFeedbackChestAttempt(chest, scene, 99);
            Assert.That(chest.IsActivated, Is.False);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(items));
        }

        private static IEnumerator GameplayFeedbackChestAttempt(RareChestObject chest, GameScene scene, int roll)
        {
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            var context = new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = chest.ObjectInfo.Id,
                PlayerActorGameEntity = scene.GetActorGameEntity(actor),
                StartedByPlayer = true
            };
            // Walk the real production iterators to seed CRT immediately after the approach/check
            // animation, so unrelated animated props cannot consume the controlled draw.
            IEnumerator outer = chest.InteractAsync(context);
            Assert.That(outer.MoveNext(), Is.True);
            IEnumerator body = (IEnumerator)outer.Current;
            try
            {
                Assert.That(body.MoveNext(), Is.True);
                yield return body.Current;
                uint seed = 1;
                while (((unchecked(seed * 214013u + 2531011u) >> 16) & 32767u) % 100 != roll)
                    seed++;
                NativeType17Random.Seed(seed);
                while (body.MoveNext())
                    yield return body.Current;
            }
            finally
            {
                (body as IDisposable)?.Dispose();
                (outer as IDisposable)?.Dispose();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackEmptySaleConfirmationClearsMerchantRefusalWithoutSellingItems()
        {
            yield return BootAndEnter();
            var resources = Get<Data.GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var trading = Get<TradingManager>();
            using var catalog = global::Pal3.ResourceBrowser.ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            string path = catalog.Entries.Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => entry.Path[(entry.Path.IndexOf('\\') + 1)..])
                .First(path => ServiceScript.Read(resources, path) is { Stock: { Count: > 0 } });
            var refusal = typeof(TradingManager).GetField("_refusingDealer", Members);
            refusal.SetValue(trading, path);
            var items = inventory.GetAllItems().ToArray();
            int money = inventory.GetTotalMoney();
            Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
            yield return null;
            yield return Activate(ButtonFor("出售"), "touch");
            yield return Activate(ButtonFor("确定"), "touch");
            Assert.That(refusal.GetValue(trading), Is.Null);
            Assert.That(inventory.GetAllItems(), Is.EqualTo(items));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
            Get<Dev.MainMenu>().CloseServiceMenu();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackSaleConfirmationRemainsSeparateFromExitAndItsRightEdgeReceivesClicks()
        {
            yield return BootAndEnter();
            var menu = Get<Dev.MainMenu>();
            int confirmed = 0;
            int exited = 0;
            try
            {
                Assert.That(menu.TryOpenServiceMenu(() => menu.NativeRenderTradeBrowser(new Dev.MainMenu.NativeTradeBrowseModel
                {
                    ShopName = "商铺",
                    Purchase = false,
                    Money = 1000,
                    Offers = Array.Empty<Dev.MainMenu.NativeTradeOffer>(),
                    ConfirmSale = () => confirmed++,
                    Back = () => exited++,
                }), waitForScript: false), Is.True);
                yield return null;
                Canvas.ForceUpdateCanvases();
                Button confirm = ButtonFor("确定");
                Button exit = ButtonFor("离开");
                RectTransform confirmTransform = (RectTransform)confirm.transform;
                RectTransform exitTransform = (RectTransform)exit.transform;
                Bounds confirmBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(View().Content, confirmTransform);
                Bounds exitBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(View().Content, exitTransform);
                Assert.That(exitBounds.min.x - confirmBounds.max.x, Is.EqualTo(16f).Within(.01f),
                    "The sale confirmation keeps a 16-unit gap before either game's exit button.");

                // The former placement let Exit cover the confirmation's right edge.
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, confirmTransform.TransformPoint(
                    new Vector2(Mathf.Lerp(confirmTransform.rect.xMin, confirmTransform.rect.xMax, .95f), confirmTransform.rect.center.y)));
                var pointer = new PointerEventData(EventSystem.current)
                {
                    position = point,
                    button = PointerEventData.InputButton.Left,
                };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, hits);
                Assert.That(hits, Is.Not.Empty);
                Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(confirm),
                    "A tap near the confirmation's right edge must reach Confirm, rather than Exit.");
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerClickHandler);
                Assert.That(confirmed, Is.EqualTo(1));
                Assert.That(exited, Is.Zero);
            }
            finally
            {
                menu.CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackBattleMenuMemoryCarriesAcrossBattlesAndClearsOnReset()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var resources = Get<Data.GameResourceProvider>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            string expectedController = $"party:{playerId}";

            // Ensure the active player actor has at least two skills, two spells in a magic category, and two healing items.
            var skillInfos = resources.GetSkillInfos().Values
                .Where(skill => skill.Id > 0 && (int)skill.Type is >= 0 and <= 3 &&
                    skill.ApplicableActors != null && skill.ApplicableActors.Contains((PlayerActorId)playerId))
                .OrderBy(skill => skill.Id)
                .ToArray();
            var nonMagicSkills = skillInfos
                .Where(skill => (int)skill.Type == 0)
                .Take(3)
                .ToArray();
            var magicSkills = skillInfos
                .Where(skill => (int)skill.Type is 1 or 2 or 3)
                .Take(12)
                .ToArray();
            var healingItems = resources.GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing)
                .OrderBy(item => item.Id)
                .Take(3)
                .ToArray();
            foreach (var skill in nonMagicSkills.Concat(magicSkills))
                Pal3.Instance.Execute(new ActorAddSkillCommand(playerId, checked((int)skill.Id)));
            foreach (var item in healingItems)
                Pal3.Instance.Execute(new InventoryAddItemCommand(checked((int)item.Id), 5));

            void AdvanceUntilPlayerWaiting(global::Pal3.Battle.BattleSession session, global::Pal3.Battle.Presentation.BattleHudPresenter presenter)
            {
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Ally, false);
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Enemy, false);
                for (int tick = 0; tick < 3000; tick++)
                {
                    presenter.Synchronize(session);
                    if (session.WaitingActor == expectedController && presenter.Controller == expectedController)
                        return;
                    if (session.WaitingActor is { } other && other != expectedController)
                        session.Submit(other, global::Pal3.Battle.BattleAction.Defend);
                    session.Step();
                }

                presenter.Synchronize(session);
                Assert.That(presenter.Controller, Is.EqualTo(expectedController));
            }

            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                manager.ClearMenuMemory();

                // Battle 1: select concrete Magic category + spell, concrete Skill, and concrete Item.
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);

                var overlay1 = (BattleGameOverlay)Field(manager, "_overlay");
                var hud1 = (BattleHudView)Field(overlay1, "_hud");
                var presenter1 = hud1.Presenter;
                AdvanceUntilPlayerWaiting(manager.Session, presenter1);

                int chosenMagicCategory = -1;
                string chosenMagicControl = null;
                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Magic);
                for (int cat = 5; cat >= 0; cat--)
                {
                    presenter1.SetCategory(cat);
                    var rows = presenter1.Abilities();
                    if (rows.Count >= 2 || rows.Count == 1 && chosenMagicControl == null)
                    {
                        chosenMagicCategory = presenter1.Category;
                        chosenMagicControl = rows[rows.Count - 1].ControlId;
                        if (rows.Count >= 2)
                            break;
                    }
                }
                Assert.That(chosenMagicControl, Is.Not.Null, "Expected at least one mastered magic spell for the active player.");
                presenter1.SetCategory(chosenMagicCategory);
                var chosenMagicRows = presenter1.Abilities();
                for (int step = 0; step < chosenMagicRows.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == chosenMagicControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(chosenMagicControl));
                presenter1.Back();

                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Skills);
                var skillRows1 = presenter1.Abilities();
                Assert.That(skillRows1.Count, Is.GreaterThanOrEqualTo(1));
                string chosenSkillControl = skillRows1[skillRows1.Count - 1].ControlId;
                for (int step = 0; step < skillRows1.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == chosenSkillControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(chosenSkillControl));
                presenter1.Back();

                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Items);
                var itemRows1 = presenter1.Abilities();
                Assert.That(itemRows1.Count, Is.GreaterThanOrEqualTo(2));
                string initialItemFocus = presenter1.FocusedId;
                string otherItemControl = itemRows1.First(row => row.ControlId != initialItemFocus).ControlId;
                for (int step = 0; step < itemRows1.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == otherItemControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(otherItemControl));
                presenter1.Back();

                // Exit Battle 1: BattleManager captures cross-battle memory (Magic + Skills only, never Items).
                Call(coordinator, "CancelActiveBattle", true, false);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                Assert.That(manager.MagicCategories[expectedController], Is.EqualTo(chosenMagicCategory));
                Assert.That(manager.MenuMemory.AbilityRows.Keys.Any(key => key.Page == global::Pal3.Battle.Presentation.BattleHudPage.Items), Is.False);
                Assert.That(manager.MenuMemory.AbilityRows[new global::Pal3.Battle.Presentation.BattleHudAbilityMemoryKey(
                    expectedController, global::Pal3.Battle.Presentation.BattleHudPage.Magic, chosenMagicCategory)],
                    Is.EqualTo(int.Parse(chosenMagicControl[8..])));
                Assert.That(manager.MenuMemory.AbilityRows[new global::Pal3.Battle.Presentation.BattleHudAbilityMemoryKey(
                    expectedController, global::Pal3.Battle.Presentation.BattleHudPage.Skills, 0)],
                    Is.EqualTo(int.Parse(chosenSkillControl[8..])));

                // Battle 2: BattleGameOverlay.Bind restores Magic category + Magic/Skill rows, and resets Items.
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(coordinator.HasActiveBattle, Is.True);

                var overlay2 = (BattleGameOverlay)Field(manager, "_overlay");
                var hud2 = (BattleHudView)Field(overlay2, "_hud");
                var presenter2 = hud2.Presenter;
                AdvanceUntilPlayerWaiting(manager.Session, presenter2);

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Magic);
                Assert.That(presenter2.Category, Is.EqualTo(chosenMagicCategory));
                Assert.That(presenter2.FocusedId, Is.EqualTo(chosenMagicControl));
                presenter2.Back();

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Skills);
                Assert.That(presenter2.FocusedId, Is.EqualTo(chosenSkillControl));
                presenter2.Back();

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Items);
                Assert.That(presenter2.Category, Is.EqualTo(0));
                Assert.That(presenter2.FocusedId, Is.EqualTo(initialItemFocus),
                    "Next battle must not carry over the previous battle's Items cursor.");
                presenter2.Back();

                // ResetGameStateCommand must clear both MagicCategories and AbilityRows via BattleManager.ClearMenuMemory().
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(manager.MagicCategories, Is.Empty);
                Assert.That(manager.MenuMemory.MagicCategories, Is.Empty);
                Assert.That(manager.MenuMemory.AbilityRows, Is.Empty);
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            yield return null;
        }
    }
}

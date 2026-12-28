// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldMenuRemainsInsideAsymmetricSafeAreas()
        {
            yield return BootAndEnter();
            // The live manager reapplies the screen bounds every frame.
            using var view = new FieldControlView(Get<GameResourceProvider>(), Pal3.Instance.transform, false);
            view.SetVisible(true, false);
            foreach (var size in new[] { new Vector2Int(1600, 900), new Vector2Int(2532, 1170), new Vector2Int(1170, 2532) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    foreach (var safe in new[]
                    {
                        new Rect(0, 0, size.x, size.y),
                        new Rect(size.x * .03f, size.y * .04f, size.x * .90f, size.y * .89f),
                        new Rect(size.x * .07f, size.y * .03f, size.x * .90f, size.y * .91f),
                    })
                    {
                        view.UpdateLayout(safe);
                        yield return null;
                        Rect bounds = view.MenuButton.Bounds;
                        Assert.That(bounds.xMin, Is.GreaterThanOrEqualTo(safe.xMin - 1f));
                        Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(safe.yMin - 1f));
                        Assert.That(bounds.xMax, Is.EqualTo(safe.xMax - 20 * view.Hud.Unit).Within(1f));
                        Assert.That(bounds.yMax, Is.EqualTo(safe.yMax - 22 * view.Hud.Unit).Within(1f));
                        Assert.That(view.IsOverMenu(bounds.center), Is.True);
                    }
                    Rect inset = FieldControlView.MobilePortraitArea(default, size.x, size.y);
                    view.UpdateLayout(inset);
                    yield return null;
                    Assert.That(view.MenuButton.Bounds.xMax, Is.LessThanOrEqualTo(inset.xMax));
                    Assert.That(view.MenuButton.Bounds.yMax, Is.LessThanOrEqualTo(inset.yMax));
                    Assert.That(view.IsOverMenu(view.MenuButton.Bounds.center), Is.True);
                    var cutout = new Rect(0, 0, size.x * .92f, size.y * .94f);
                    Assert.That(FieldControlView.MobilePortraitArea(cutout, size.x, size.y), Is.EqualTo(cutout));
                    view.UpdateLayout(default);
                    yield return null;
                    Assert.That(view.MenuButton.Bounds.xMax, Is.EqualTo(size.x - 20 * view.Hud.Unit).Within(1f));
                    Assert.That(view.MenuButton.Bounds.yMax, Is.EqualTo(size.y - 22 * view.Hud.Unit).Within(1f));
                }
                finally
                {
                    restore();
                    view.UpdateLayout();
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldEffectsHudFollowsItemUseClockVisibilityAndSafeAreas()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = SceneStorageLoad("m02", "1");
#elif PAL3A
            GameScene scene = SceneStorageLoad("m12", "1");
#endif
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze),
                "Luring powder (紫幽粉) requires an actual maze scene.");

            var camera = Get<CameraManager>();
            if (camera.IsScreenFadedOut)
                yield return camera.FadeForRest(fadeIn: true, out _);

            // Prevent patrolling maze enemies from triggering a random battle mid-assertion.
            var battleEnemy = scene.GetAllActors().Values.First(actor =>
                actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            foreach (var enemy in scene.GetAllActors().Values.Where(actor => actor.IsActive && actor.Info.Type == ActorType.CombatNpc).ToArray())
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 0));

            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var controls = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(controls, "_view");
            var menu = Get<MainMenu>();
            var stateManager = Get<GameStateManager>();
            var gameplay = Get<PlayerGamePlayManager>();
            var coordinator = Get<BattleCoordinator>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var settings = Get<GameSettings>();
            var info = Get<InformationManager>();
            var debug = (UnityEngine.UIElements.Label)Field(info, "_debugInfo");
            var minimap = Get<MinimapManager>();
            var minimapView = (NativeMinimapView)Field(minimap, "_view");
            var clock = GameTimeProvider.Instance;

            Func<bool> previousPause = clock.PauseRequested;
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousDebugEnabled = settings.IsDebugInfoEnabled;
            bool previousDebugDetailed = settings.IsDebugInfoDetailed;
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;

            var badges = (UnityEngine.UIElements.Label[])Field(view.Hud, "_effects");
            var shown = UnityEngine.UIElements.DisplayStyle.Flex;
            string[] VisibleBadgeTexts() => badges.Where(label => label.style.display.value == shown)
                .Select(label => label.text).ToArray();

            float EffectAlpha() => badges.FirstOrDefault(label => label.style.display.value == shown)?.style.opacity.value ?? 0f;

            Rect BadgeBounds()
            {
                var badge = badges.First(label => label.style.display.value == shown);
                var r = badge.worldBound;
                return new Rect(r.x * view.Hud.Unit, Screen.height - r.yMax * view.Hud.Unit,
                    r.width * view.Hud.Unit, r.height * view.Hud.Unit);
            }

            void StepClock(float seconds)
            {
                clock.Tick(seconds);
                gameplay.Update(clock.DeltaTime);
                controls.Update();
            }

            IEnumerator UseTreasureFromInventory(params int[] itemIds)
            {
                foreach (int itemId in itemIds)
                    Assert.That(inventory.TryAdd(itemId, 1), Is.True, $"Failed to prepare field item {itemId}.");

                menu.ShowMenu();
                yield return Wait(() => menu.IsOpen, "open native main menu");
                yield return Activate(ButtonFor("物品"), "mouse");
                yield return Activate(NamedRow("PropTab 仙宝"), "mouse");

                foreach (int itemId in itemIds)
                {
                    int quantityBefore = inventory.GetQuantity(itemId);
                    yield return Activate(NamedRow("ItemRow " + itemId), "mouse");
                    yield return Activate(ButtonFor("使用"), "mouse");
                    yield return Activate(ButtonFor("全队"), "mouse");
                    Assert.That(inventory.GetQuantity(itemId), Is.EqualTo(quantityBefore - 1),
                        $"Inventory item {itemId} must be consumed on use.");
                    Assert.That(view.MenuButton.Enabled, Is.False, "Field portrait canvas must stay hidden while menu is open.");
                    Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False, "Field effects HUD must stay hidden while menu is open.");
                }
                Call(menu, "CloseNativeMenu");
                yield return Wait(() => !menu.IsOpen && stateManager.GetCurrentState() == GameState.Gameplay,
                    "close menu back to field gameplay");
                controls.Update();
                yield return null;
            }

            void AssertFieldHudPlacementAndNoOverlap(Vector2Int expectedSize)
            {
                var safe = new Rect(0, 0, expectedSize.x, expectedSize.y);
                Rect portraitRect = view.MenuButton.Bounds;
                Rect effectsRect = BadgeBounds();
                Assert.That(portraitRect.xMax, Is.LessThanOrEqualTo(safe.xMax));
                Assert.That(portraitRect.yMax, Is.LessThanOrEqualTo(safe.yMax));
                Assert.That(effectsRect.width, Is.GreaterThan(40f));
                Assert.That(effectsRect.height, Is.GreaterThan(15f));
                Assert.That(effectsRect.xMin, Is.GreaterThanOrEqualTo(safe.xMin - 1f),
                    $"Field effects HUD {effectsRect} must stay inside safe area {safe}.");
                Assert.That(effectsRect.yMin, Is.GreaterThanOrEqualTo(safe.yMin - 1f),
                    $"Field effects HUD {effectsRect} must stay above safe bottom {safe}.");
                Assert.That(effectsRect.yMax, Is.LessThanOrEqualTo(safe.yMax + 1f),
                    $"Field effects HUD {effectsRect} must stay below safe top {safe}.");
                Assert.That(effectsRect.Overlaps(portraitRect), Is.False,
                    $"Field effects HUD {effectsRect} must not overlap portrait/vitals {portraitRect}.");

                float gap = (portraitRect.yMin - effectsRect.yMax) / view.Hud.Unit;
                Assert.That(gap, Is.InRange(4f, 16f));

                if (debug.visible && !string.IsNullOrEmpty(debug.text))
                {
                    Rect bounds = debug.worldBound;
                    Rect debugRect = new Rect(bounds.x, Screen.height - bounds.yMax, bounds.width, bounds.height);
                    Assert.That(effectsRect.Overlaps(debugRect), Is.False,
                        $"Field effects HUD {effectsRect} must not overlap compact diagnostics {debugRect} at {expectedSize.x}x{expectedSize.y}.");
                }

                if (minimapView?.Probe != null && minimapView.Probe.gameObject.activeInHierarchy)
                {
                    Rect minimapRect = GetScreenRect((RectTransform)minimapView.Probe.transform);
                    Assert.That(effectsRect.Overlaps(minimapRect), Is.False,
                        $"Field effects HUD {effectsRect} must not overlap minimap probe {minimapRect}.");
                }
            }

            try
            {
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                settings.IsDebugInfoEnabled = true;
                settings.IsDebugInfoDetailed = false;

                // Ensure clean initial state with no active field effects.
                progress.UpdateFieldExperienceBoost(PlayerProgressManager.FieldEffectsDuration + 1f);
                controls.Update();
                Assert.That(progress.TryGetActiveFieldEffects(out _, out _), Is.False);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False);
                Assert.That(EffectAlpha(), Is.Zero);

                // 1. Activate 神炼水 (6406) through the actual inventory UI.
                yield return UseTreasureFromInventory(6406);
                Assert.That(view.MenuButton.Enabled, Is.True);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.True);
                Assert.That(progress.TryGetActiveFieldEffects(out var singleEffects, out float singleRemaining), Is.True);
                Assert.That(singleEffects, Is.EqualTo(PlayerProgressManager.FieldEffects.ExperienceBoost));
                Assert.That(singleRemaining, Is.InRange(55f, PlayerProgressManager.FieldEffectsDuration));
                string[] singleTexts = VisibleBadgeTexts();
                Assert.That(singleTexts.Length, Is.EqualTo(1));
                Assert.That(singleTexts[0], Does.StartWith("神炼经验 "));
                Assert.That(singleTexts[0], Does.EndWith("s"));
                float alphaInitial = EffectAlpha();
                Assert.That(alphaInitial, Is.GreaterThan(0.9f));

                // Non-interactive & touch-pass-through invariants.
                Assert.That(badges.All(badge => badge.pickingMode == UnityEngine.UIElements.PickingMode.Ignore), Is.True);
                Vector2 effectCenter = BadgeBounds().center;
                Assert.That(view.IsOverMenu(effectCenter), Is.False,
                    "Field effects HUD must not expand the portrait menu hit target.");
                Assert.That(controls.AllowsCameraDrag(effectCenter), Is.True,
                    "Dragging over the field effects HUD must still allow right-half touch camera drag.");

                // 2. Step game clock down 24s -> monotonic fade, then activate 紫幽粉 (6405) (+ PAL3 极目水 6403)
                //    through actual inventory UI to verify shared-timer refresh and multi-effect stacking.
                StepClock(24f);
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float after24Remaining), Is.True);
                Assert.That(after24Remaining, Is.LessThan(singleRemaining - 20f));
                float alphaAfter24 = EffectAlpha();
                Assert.That(alphaAfter24, Is.LessThan(alphaInitial - 0.05f),
                    "Field effect HUD alpha must fade monotonically as countdown decreases.");

#if PAL3
                yield return UseTreasureFromInventory(PlayerProgressManager.LuringPowderItemId, 6403);
#elif PAL3A
                yield return UseTreasureFromInventory(PlayerProgressManager.LuringPowderItemId);
#endif
                Assert.That(progress.TryGetActiveFieldEffects(out var multiEffects, out float refreshedRemaining), Is.True);
                Assert.That(refreshedRemaining, Is.GreaterThan(after24Remaining + 15f),
                    "Using another field item must refresh the single shared 60s timer.");
                Assert.That(EffectAlpha(), Is.GreaterThan(alphaAfter24 + 0.05f),
                    "Refreshing the shared timer must restore full HUD opacity.");
                string[] multiTexts = VisibleBadgeTexts();
#if PAL3
                Assert.That(multiEffects, Is.EqualTo(
                    PlayerProgressManager.FieldEffects.ExperienceBoost |
                    PlayerProgressManager.FieldEffects.LureMoreMonsters |
                    PlayerProgressManager.FieldEffects.RevealEnemyCount));
                Assert.That(multiTexts.Length, Is.EqualTo(3));
                Assert.That(multiTexts[0], Does.StartWith("紫幽诱敌 "));
                Assert.That(multiTexts[1], Does.StartWith("极目探敌 "));
                Assert.That(multiTexts[2], Does.StartWith("神炼经验 "));
#elif PAL3A
                Assert.That(multiEffects, Is.EqualTo(
                    PlayerProgressManager.FieldEffects.ExperienceBoost |
                    PlayerProgressManager.FieldEffects.LureMoreMonsters));
                Assert.That(multiTexts.Length, Is.EqualTo(2));
                Assert.That(multiTexts[0], Does.StartWith("紫幽诱敌 "));
                Assert.That(multiTexts[1], Does.StartWith("神炼经验 "));
                Assert.That(multiTexts.Any(text => text.Contains("极目", StringComparison.Ordinal)), Is.False,
                    "PAL3A must not display PAL3-only RevealEnemyCount.");
#endif

                var fieldItems = Get<GameResourceProvider>().GetGameItemInfos();
                Assert.That(fieldItems[PlayerProgressManager.LuringPowderItemId].Name, Is.EqualTo("紫幽粉"));
                Assert.That(fieldItems[6404].Name, Is.EqualTo("狂龙香"));
                yield return UseTreasureFromInventory(6404);
                multiEffects |= PlayerProgressManager.FieldEffects.Evade;
                Assert.That(progress.TryGetActiveFieldEffects(out var withEvade, out _), Is.True);
                Assert.That(withEvade, Is.EqualTo(multiEffects));
                multiTexts = VisibleBadgeTexts();
                Assert.That(multiTexts.Last(), Does.StartWith("退魔驱敌 "));
                Assert.That(multiTexts.Count(text => text.StartsWith("紫幽诱敌 ", StringComparison.Ordinal)), Is.EqualTo(1));

                // 3. Keep the timer still while checking wide and portrait layouts.
                clock.PauseRequested = () => true;
                try
                {
                    foreach (Vector2Int size in new[] { new Vector2Int(1600, 900), new Vector2Int(2532, 1170), new Vector2Int(1170, 2532) })
                    {
                        Action restoreSize = SetRenderSize(size);
                        try
                        {
                            yield return WaitForRenderSize(size);
                            yield return null;
                            AssertFieldHudPlacementAndNoOverlap(size);
                        }
                        finally
                        {
                            restoreSize();
                            view.UpdateLayout();
                        }
                        yield return null;
                    }
                }
                finally
                {
                    clock.PauseRequested = previousPause;
                }

                // 4. Pause/resume behavior via GameTimeProvider.
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float beforePause), Is.True);
                float alphaBeforePause = EffectAlpha();
                clock.PauseRequested = () => true;
                StepClock(5f);
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float duringPause), Is.True);
                Assert.That(duringPause, Is.EqualTo(beforePause).Within(0.001f),
                    "Paused game clock must freeze field effect countdown.");
                Assert.That(EffectAlpha(), Is.EqualTo(alphaBeforePause).Within(0.001f),
                    "Paused game clock must freeze field effect HUD fade.");

                // Resume and advance ~42s down to ~18s remaining to check the faded HUD.
                clock.PauseRequested = () => false;
                float stepToFaded = Mathf.Max(1f, beforePause - 18f);
                StepClock(stepToFaded);
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float fadedRemaining), Is.True);
                Assert.That(fadedRemaining, Is.InRange(15f, 20f));
                float alphaFaded = EffectAlpha();
                Assert.That(alphaFaded, Is.LessThan(alphaBeforePause - 0.1f),
                    "Field effect HUD must visibly fade as countdown nears expiry.");
                Assert.That(alphaFaded, Is.GreaterThan(0.2f));

                // 5. Cutscene and real Battle/Combat visibility transitions (Combat also freezes field timer).
                Assert.That(stateManager.TryGoToState(GameState.Cutscene), Is.True);
                controls.Update();
                Assert.That(view.MenuButton.Enabled, Is.False);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False, "Cutscene must hide field effects HUD.");
                Assert.That(stateManager.TryGoToState(GameState.Gameplay), Is.True);
                controls.Update();
                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(view.MenuButton.Enabled, Is.True);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.True, "Returning from Cutscene to Gameplay must restore field effects HUD.");

                settings.IsTurnBasedCombatEnabled = true;
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float beforeCombat), Is.True);
                Pal3.Instance.Execute(new ActorActivateCommand(battleEnemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(battleEnemy.Id, playerId));
                Assert.That(coordinator.HasActiveBattle, Is.True,
                    "Colliding with an active maze CombatNpc must start a real battle.");
                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Combat),
                    "Starting a real battle must transition GameStateManager into Combat.");
                clock.PauseRequested = () => false;
                StepClock(5f);
                Assert.That(view.MenuButton.Enabled, Is.False);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False, "Battle must hide field effects HUD.");
                Assert.That(progress.TryGetActiveFieldEffects(out _, out float afterCombat), Is.True);
                Assert.That(afterCombat, Is.EqualTo(beforeCombat).Within(0.001f),
                    "Battle must not tick down field effect timer.");

                Call(coordinator, "CancelActiveBattle", true, false);
                Pal3.Instance.Execute(new ActorActivateCommand(battleEnemy.Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.False);
                Assert.That(stateManager.TryGoToState(GameState.Gameplay), Is.True);
                controls.Update();
                Assert.That(stateManager.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(view.MenuButton.Enabled, Is.True);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.True, "Returning to Gameplay must restore field effects HUD.");

                // 6. Save/Restore roundtrip (preserving existing FieldExperienceBoostRemaining schema) and Expiry.
                var saved = progress.CaptureProgress();
                JObject savedJson = JObject.Parse(JsonConvert.SerializeObject(saved[0]));
                Assert.That((float)savedJson["FieldExperienceBoostRemaining"], Is.EqualTo(afterCombat).Within(0.01f));
                Assert.That((int)savedJson["ActiveFieldEffects"], Is.EqualTo((int)multiEffects));

                StepClock(afterCombat + 1f);
                Assert.That(progress.TryGetActiveFieldEffects(out _, out _), Is.False,
                    "Field effects must clear at expiry.");
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False,
                    "Field effects HUD must completely disappear at expiry.");
                Assert.That(EffectAlpha(), Is.Zero);
                Assert.That(VisibleBadgeTexts(), Is.Empty);
                Assert.That(view.MenuButton.Enabled, Is.True,
                    "Expiring field effects must leave top-right field portrait visible and interactive.");

                progress.RestoreProgress(saved);
                controls.Update();
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.True,
                    "Restoring a save with active field effects must restore the HUD.");
                Assert.That(VisibleBadgeTexts().Length, Is.EqualTo(multiTexts.Length));
                Assert.That(EffectAlpha(), Is.EqualTo(Mathf.Lerp(.76f, 1f, FieldControlView.ComputeFieldEffectAlpha(
                    saved[0].FieldExperienceBoostRemaining, PlayerProgressManager.FieldEffectsDuration))).Within(0.002f));

                // 7. ResetGameStateCommand clears field effects and hides HUD.
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(progress.TryGetActiveFieldEffects(out _, out _), Is.False);
                Assert.That(view.MenuButton.Enabled && EffectAlpha() > 0, Is.False);
                Assert.That(EffectAlpha(), Is.Zero);
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                clock.PauseRequested = previousPause;
                settings.IsDebugInfoEnabled = previousDebugEnabled;
                settings.IsDebugInfoDetailed = previousDebugDetailed;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                if (menu.IsOpen)
                    menu.HideMenu();
#if PAL3
                SceneStorageLoad("q01", "b");
#elif PAL3A
                SceneStorageLoad("q01", "n04");
#endif
                stateManager.TryGoToState(GameState.Gameplay);
                view.UpdateLayout();
            }
        }
    }
}

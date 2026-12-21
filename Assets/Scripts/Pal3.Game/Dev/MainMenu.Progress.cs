// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private const int NavigationBeeItemId = 6401;
        private const int EarthOrbItemId = 6427;
#if PAL3
        private const int SeekingMouseItemId = 6407;
        private const uint EarthOrbScriptId = 2101;
#elif PAL3A
        private const uint EarthOrbScriptId = 1601;
#endif

        private readonly PlayerProgressManager _progress;
        private readonly InventoryManager _inventory;
        private readonly GameResourceProvider _partyResources;

        private static readonly string[] EquipmentLabels = { "武器", "头部", "衣服", "鞋子", "饰品一", "饰品二" };
        private static readonly string[] FormationLabels = { "水", "火", "风", "雷", "土", "中" };

        private void ShowPartyMenu()
        {
            ShowNativeParty(_nativeActor);
        }

        private void SetupMainMenu()
        {
            RestoreNativeSavePermission();
            SetupMainMenuButtons();
        }

        private bool IsInMaze() => _sceneManager.GetCurrentScene()?.GetSceneInfo().SceneType == SceneType.Maze;

        private bool CanUseEarthOrb()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene ||
                !_scriptManager.HasCurrentSceneScript(EarthOrbScriptId))
                return false;

            string city = scene.CityName.ToUpperInvariant();
#if PAL3
            return city != "M22";
#elif PAL3A
            const int lockedMountShuStory = 170900;
            return city is not ("M08" or "M10" or "M11" or "M18") &&
                (city != "M02" || _userVariableStore.Get(ScriptConstants.MainStoryVariableId) != lockedMountShuStory);
#endif
        }

        private void UseEarthOrb()
        {
            if (!CanUseEarthOrb() || _inventory.GetQuantity(EarthOrbItemId) == 0 ||
                !_scriptManager.TryAddCurrentSceneScript(EarthOrbScriptId))
                return;
#if PAL3A
            // Script 1601 is queued at this point. Record the departure
            // room before it transfers the party, only if queuing succeeded.
            ServiceLocator.Instance.Get<SceneStateManager>().EarthOrb.Schedule(_sceneManager.GetCurrentScene().GetSceneInfo());
#endif

            HideMenu();
            _gameStateManager.TryGoToState(GameState.Cutscene);
        }

#if PAL3
        private void UseSeekingMouse()
        {
            if (_sceneManager.GetCurrentScene() == null || !_inventory.TryTake(SeekingMouseItemId, 1))
                return;

            HideMenu();
            var gameplay = ServiceLocator.Instance.Get<PlayerGamePlayManager>();
            if (!gameplay.TryShowSeekingMouse())
                _gameStateManager.TryGoToState(GameState.Gameplay);
        }
#endif

        private bool TryUseNavigationBee()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene ||
                !_inventory.HaveItem(NavigationBeeItemId) ||
                !_scriptManager.TryAddCurrentSceneScript($"_ylf_{scene.CityName}_{scene.SceneName}"))
                return false;

            _inventory.TryTake(NavigationBeeItemId, 1);
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Cutscene);
            return true;
        }

        internal void DrawRecoveryTargets(string title, TargetRangeType range, Action back,
            Func<PlayerActorId?, bool> canUse,
            Func<PlayerActorId?, (bool Used, string Upgrade, PlayerActorId[] EffectTargets)> use,
            Color32? itemTint = null, PlayerActorId? previousTarget = null, PlayerActorId[] effectTargets = null, string upgrade = null, int? itemId = null)
        {
            NativeBegin(UI.NativeMenus.NativeMenuPage.Dialog, title, back, navigation: false);
            NativePanel(new Rect(60, 120, 680, 370));
            _nativeView.Text("Target title", upgrade == null ? title + " · 选择使用目标" : "仙术升级",
                new Rect(95, 142, itemId.HasValue ? 445 : 610, 38), 24, NativeLight).alignment = TextAlignmentOptions.MidlineLeft;
            if (itemId.HasValue)
                _nativeView.Text("Target quantity", $"持有 {_inventory.GetQuantity(itemId.Value)}",
                    new Rect(550, 142, 145, 38), 20, NativeAccentGold).alignment = TextAlignmentOptions.MidlineRight;
            Button preferred = null;
            var team = _teamManager.GetActorsInMenuOrder();
            float step = 600f / Math.Max(1, team.Count);
            for (int i = 0; i < team.Count; i++)
            {
                PlayerActorId actor = team[i];
                float x = 100 + step * i;
                _nativeView.Text("Target name", _progress.GetName((int)actor), new Rect(x, 191, step - 10, 27), 19, NativeLight).alignment = TextAlignmentOptions.Center;
                int[] current = _progress.GetCurrentAttributes((int)actor);
                int[] maximum = _progress.GetMaximumAttributes((int)actor);
                string portrait = $@"ui\gamemainui\communal\rolehead{NativePortraitIndex(actor)}";
                var bounds = new Rect(x + (step - 75) * .5f, 224, 65, 86);
                if (range == TargetRangeType.FirstPartyAll || upgrade != null)
                    _nativeView.Picture(portrait + "0.tga", bounds);
                else
                    AddTarget(_progress.GetName((int)actor), actor, bounds, portrait);
                if (effectTargets != null && Array.IndexOf(effectTargets, actor) >= 0)
                    UI.NativeMenus.NativeRecoverySparks.Play(_nativeView, bounds, (int)actor, itemTint);
                if (upgrade != null)
                    continue;
                _nativeView.Text("Target vitals", $"精 {current[0]}/{maximum[0]}\n气 {current[1]}/{maximum[1]}\n神 {current[2]}/{maximum[2]}",
                    new Rect(x, 320, step - 10, 80), 17, NativeLight).alignment = TextAlignmentOptions.Center;
            }
            if (upgrade != null)
            {
                _nativeView.Text("Skill upgrade", upgrade, new Rect(95, 320, 610, 90), 22, NativeLight)
                    .alignment = TextAlignmentOptions.Center;
                NativeComplete(NativeButton("确定", new Rect(310, 426, 180, 40), back));
                return;
            }
            if (range == TargetRangeType.FirstPartyAll)
                AddTarget("全队", null, new Rect(155, 426, 180, 40), null);
            Button cancel = NativeButton("返回", new Rect(465, 426, 180, 40), back);
            NativeComplete(preferred ?? cancel);

            void AddTarget(string label, PlayerActorId? target, Rect bounds, string art)
            {
                bool usable = canUse(target);
                var button = NativeButton(label, bounds, () =>
                {
                    var result = use(target);
                    PlayNativeSfx(result.Used ? NativeSfxOk : NativeSfxError);
                    DrawRecoveryTargets(title, range, back, canUse, use, itemTint, target, result.EffectTargets, result.Upgrade, itemId);
                }, art, enabled: usable);
                if (usable && (preferred == null || target == previousTarget))
                    preferred = button;
            }
        }

        private string Vitals(PlayerActorId actor)
        {
            int[] current = _progress.GetCurrentAttributes((int)actor);
            int[] maximum = _progress.GetMaximumAttributes((int)actor);
            string status = _progress.GetRolePoison((int)actor) switch
            {
                ActorCombatStateType.PoisonWind => " · 风毒",
                ActorCombatStateType.PoisonThunder => " · 雷毒",
                ActorCombatStateType.PoisonWater => " · 水毒",
                ActorCombatStateType.PoisonFire => " · 火毒",
                ActorCombatStateType.PoisonEarth => " · 土毒",
                _ => string.Empty,
            };
            return $"精 {current[0]}/{maximum[0]}  气 {current[1]}/{maximum[1]}  神 {current[2]}/{maximum[2]}{status}";
        }

        private bool CheckPartyMember(PlayerActorId actor)
        {
            if (_teamManager.IsActorInTeam(actor))
                return true;

            ShowPartyMenu();
            return false;
        }

        private string ItemName(int itemId) =>
            _inventory.TryGetItemInfo(itemId, out var item) && itemId != 0 ? item.Name : "空";
    }
}

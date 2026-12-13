// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private readonly struct NativeFormationSlotSpec
        {
            public readonly ElementPosition Position;
            public readonly string ElementName;
            public readonly Vector2 Center;
            public readonly Color Accent;

            public NativeFormationSlotSpec(ElementPosition position, string elementName, Vector2 center, Color accent)
            {
                Position = position;
                ElementName = elementName;
                Center = center;
                Accent = accent;
            }
        }

        private static readonly NativeFormationSlotSpec[] NativeFormationWheelSlots =
        {
            new NativeFormationSlotSpec(ElementPosition.AllyWater, "水", new Vector2(348f, 168f), new Color32(114, 206, 245, 255)),
            new NativeFormationSlotSpec(ElementPosition.AllyFire, "火", new Vector2(524f, 274f), new Color32(246, 134, 118, 255)),
            new NativeFormationSlotSpec(ElementPosition.AllyThunder, "雷", new Vector2(464f, 464f), new Color32(198, 162, 255, 255)),
            new NativeFormationSlotSpec(ElementPosition.AllyWind, "风", new Vector2(232f, 464f), new Color32(138, 232, 174, 255)),
            new NativeFormationSlotSpec(ElementPosition.AllyEarth, "土", new Vector2(172f, 274f), new Color32(238, 206, 128, 255)),
            new NativeFormationSlotSpec(ElementPosition.AllyCenter, "中", new Vector2(348f, 326f), new Color32(255, 238, 176, 255)),
        };

#if PAL3
        private static readonly string[] NativeLineupLeadArt =
        {
            @"ui\GameMainUI\Lineup\jingtian_lead.tga",
            @"ui\GameMainUI\Lineup\xuejian_lead.tga",
            @"ui\GameMainUI\Lineup\longkui_lead.tga",
            @"ui\GameMainUI\Lineup\zixuan_lead.tga",
            @"ui\GameMainUI\Lineup\changqing_lead.tga",
        };
#elif PAL3A
        private static readonly string[] NativeLineupLeadArt =
        {
            @"ui\gamemainui\lineup\zngh_lead.tga",
            @"ui\gamemainui\lineup\zwh_lead.tga",
            @"ui\gamemainui\lineup\zpx_lead.tga",
            @"ui\gamemainui\lineup\zxx_lead.tga",
            @"ui\gamemainui\lineup\zlyg_lead.tga",
        };
#endif

        internal void ShowNativeFormation(PlayerActorId actor) => DrawFormation(actor, focusStrategy: false);

        private void DrawFormation(PlayerActorId actor, bool focusStrategy)
        {
            if (!CheckPartyMember(actor))
            {
                return;
            }

            int actorId = (int)actor;
            _nativeActor = actorId;
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();
            PlayerActorManager playerActorManager = TryGetNativeService<PlayerActorManager>();
            int leaderActorId = playerActorManager != null ? playerActorManager.GetPlayerActorId() : (int)team[0];

            NativeMenuView view = NativeBegin(NativeMenuPage.Formation, "队列", CloseNativePartyPage);

#if PAL3
            DrawNativePicture(view, @"ui\GameMainUI\Lineup\Frame.tga", new Rect(631f, 41f, 153f, 501f));
            DrawNativePicture(view, @"ui\GameMainUI\Communal\Frame_Line.tga", new Rect(784f, 41f, 16f, 501f));

            DrawNativePicture(view, @"ui\GameMainUI\Lineup\RoleFrame.tga", new Rect(0f, 0f, 485f, 108f));

            DrawNativePicture(view, @"ui\GameMainUI\Lineup\zhenlie.tga", new Rect(18f, 122f, 43f, 209f));
            float[] headX = { 46f, 128f, 210f, 292f, 374f };
            const float headY = 22f;
            float rightPanelX = 636f;
            float rightPanelW = 148f;
#elif PAL3A
            DrawNativePicture(view, @"ui\gamemainui\communal\frame1.tga", new Rect(638f, 41f, 162f, 501f));

            DrawNativePicture(view, @"ui\gamemainui\lineup\roleframe.tga", new Rect(6f, 4f, 378f, 96f));

            DrawNativePicture(view, @"ui\gamemainui\lineup\zhenlie.tga", new Rect(6f, 110f, 62f, 360f), preserveAspect: true);
            float[] headX = { 26f, 96f, 166f, 236f, 306f };
            const float headY = 20f;
            float rightPanelX = 642f;
            float rightPanelW = 152f;

            DrawNativePal3AFavorPanel(view);
#endif

            // Top party member strip (click to select active actor for formation swap/leader).
            int visibleCount = Math.Min(4, team.Count);
            for (int i = 0; i < 4; i++)
            {
                Rect slotRect = new Rect(headX[i], headY, 54f, 57f);
                if (i < visibleCount)
                {
                    PlayerActorId member = team[i];
                    int memberId = (int)member;
                    int portrait = NativePortraitIndex(member);
                    bool isLeader = memberId == leaderActorId;
                    bool isSelected = member == actor;

                    string headArt = isLeader && portrait < NativeLineupLeadArt.Length
                        ? NativeLineupLeadArt[portrait]
                        : $@"ui\GameMainUI\Lineup\Head{portrait}";

                    Button roleBtn = NativeButton(_progress.GetName(memberId), slotRect, () =>
                    {
                        PlayNativeSfx(NativeSfxLineup);
                        ShowNativeFormation(member);
                    }, headArt);
                    roleBtn.gameObject.name = "LineupRole " + memberId;

                    if (isSelected)
                    {
                        DrawNativeOutline(view, new Rect(slotRect.x - 2f, slotRect.y - 2f, slotRect.width + 4f, slotRect.height + 4f),
                            NativeGoldBorder, 2f);
                    }

                    string tag = isLeader ? "带队" : _progress.GetName(memberId);
                    TextMeshProUGUI tagLabel = view.Text("RoleTag " + memberId, tag,
                        new Rect(slotRect.x - 8f, slotRect.yMax + 1f, slotRect.width + 16f, 16f), 11,
                        isSelected ? NativeCyan : NativeLight);
                    tagLabel.alignment = TextAlignmentOptions.Center;
                    tagLabel.raycastTarget = false;
                }
                else
                {
                    DrawNativePicture(view, @"ui\GameMainUI\Lineup\NoBody.tga", slotRect);
                }
            }

            // Center Five-Element Formation Wheel.
            DrawNativeFormationWheelGeometry(view);
            Dictionary<ElementPosition, PlayerActorId> occupants =
                team.ToDictionary(member => _teamManager.GetFormationPosition(member));
            ElementPosition activePosition = _teamManager.GetFormationPosition(actor);

            Button preferred = null;
            for (int i = 0; i < NativeFormationWheelSlots.Length; i++)
            {
                NativeFormationSlotSpec spec = NativeFormationWheelSlots[i];
                bool occupied = occupants.TryGetValue(spec.Position, out PlayerActorId occupant);
                bool isCurrentActorSlot = spec.Position == activePosition;

                const float cardW = 118f;
                const float cardH = 84f;
                Rect cardRect = new Rect(spec.Center.x - cardW * 0.5f, spec.Center.y - cardH * 0.5f, cardW, cardH);

                Button slotBtn = NativeButton(string.Empty, cardRect, () =>
                {
                    if (spec.Position == activePosition)
                    {
                        PlayNativeSfx(NativeSfxSelect);
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("请选择其他阵位以移动或互换"));
                        return;
                    }

                    if (_teamManager.TrySetFormationPosition(actor, spec.Position))
                    {
                        PlayNativeSfx(NativeSfxLineup);
                        string actionMsg = occupied
                            ? $"{_progress.GetName(actorId)} 与 {_progress.GetName((int)occupant)} 互换阵位"
                            : $"{_progress.GetName(actorId)} 移至 {spec.ElementName} 位";
                        Pal3.Instance.Execute(new UIDisplayNoteCommand(actionMsg));
                    }
                    else
                    {
                        PlayNativeSfx(NativeSfxError);
                    }

                    ShowNativeFormation(actor);
                });
                slotBtn.gameObject.name = "FormationSlot " + spec.ElementName;

                Color bgTint = isCurrentActorSlot
                    ? new Color(0.24f, 0.34f, 0.28f, 0.92f)
                    : new Color(0.11f, 0.16f, 0.21f, 0.88f);
                if (slotBtn.targetGraphic is Image slotImg)
                {
                    slotImg.color = bgTint;
                }

                DrawNativeOutline(view, new Rect(0f, 0f, cardW, cardH),
                    isCurrentActorSlot ? NativeGoldBorder : spec.Accent,
                    isCurrentActorSlot ? 3f : 2f, slotBtn.transform);

                TextMeshProUGUI elemBadge = view.Text("Elem", spec.ElementName,
                    new Rect(6f, 4f, 24f, 22f), 16, spec.Accent, slotBtn.transform);
                elemBadge.alignment = TextAlignmentOptions.Center;
                elemBadge.raycastTarget = false;

                if (occupied)
                {
                    int occId = (int)occupant;
                    int occPortrait = NativePortraitIndex(occupant);
                    DrawNativePicture(view, $@"ui\GameMainUI\Lineup\Head{occPortrait}0.tga",
                        new Rect(8f, 24f, 46f, 48f), slotBtn.transform,
                        preserveAspect: true, color: GetNativePoisonTint(_progress.GetFieldPoison(occId)));

                    TextMeshProUGUI occName = view.Text("Occupant", _progress.GetName(occId),
                        new Rect(56f, 22f, 58f, 22f), 14, NativeLight, slotBtn.transform);
                    occName.alignment = TextAlignmentOptions.MidlineLeft;
                    occName.raycastTarget = false;

                    string roleStatus = isCurrentActorSlot
                        ? "已选定"
                        : occId == leaderActorId ? "带队" : "点击互换";
                    TextMeshProUGUI occState = view.Text("OccState", roleStatus,
                        new Rect(56f, 46f, 58f, 18f), 11,
                        isCurrentActorSlot ? NativeCyan : spec.Accent, slotBtn.transform);
                    occState.alignment = TextAlignmentOptions.MidlineLeft;
                    occState.raycastTarget = false;
                }
                else
                {
                    DrawNativePicture(view, @"ui\GameMainUI\Lineup\NoBody.tga",
                        new Rect(8f, 24f, 46f, 48f), slotBtn.transform,
                        preserveAspect: true, color: new Color(1f, 1f, 1f, 0.55f));

                    TextMeshProUGUI emptyLabel = view.Text("Empty", "空位",
                        new Rect(56f, 24f, 58f, 20f), 13, NativeLight, slotBtn.transform);
                    emptyLabel.alignment = TextAlignmentOptions.MidlineLeft;
                    emptyLabel.raycastTarget = false;

                    TextMeshProUGUI moveHint = view.Text("MoveHint", "点击移入",
                        new Rect(56f, 46f, 58f, 18f), 11, spec.Accent, slotBtn.transform);
                    moveHint.alignment = TextAlignmentOptions.MidlineLeft;
                    moveHint.raycastTarget = false;
                }

                if (isCurrentActorSlot || preferred == null)
                {
                    preferred = slotBtn;
                }
            }

            // Right-side selected actor & leader control panel.
            Button strategy = DrawNativeFormationRightPanel(view, rightPanelX, rightPanelW, team, actor, leaderActorId, activePosition);
            WireNativeActorCycle(team, actor, ShowNativeFormation);

            NativeComplete(focusStrategy ? strategy : preferred);
        }

        private static void DrawNativeFormationWheelGeometry(NativeMenuView view)
        {
            DrawNativeSolidBox(view, "WheelBackdrop", new Rect(84f, 114f, 530f, 412f), NativeDarkCard);
            DrawNativeOutline(view, new Rect(84f, 114f, 530f, 412f), new Color32(156, 134, 88, 160), 1.5f);

            Vector2 center = NativeFormationWheelSlots[5].Center;
            Color spokeColor = new Color32(170, 152, 108, 120);
            Color ringColor = new Color32(126, 178, 186, 140);

            for (int i = 0; i < 5; i++)
            {
                Vector2 outer = NativeFormationWheelSlots[i].Center;
                Vector2 nextOuter = NativeFormationWheelSlots[(i + 1) % 5].Center;
                DrawNativeLine(view, "Spoke " + i, center, outer, 2f, spokeColor);
                DrawNativeLine(view, "Pentagon " + i, outer, nextOuter, 2f, ringColor);
            }

            TextMeshProUGUI title = view.Text("WheelCaption", "五灵阵型",
                new Rect(94f, 118f, 120f, 22f), 14, NativeLight);
            title.alignment = TextAlignmentOptions.MidlineLeft;
            title.raycastTarget = false;
        }

        private static void DrawNativeLine(NativeMenuView view, string name, Vector2 start, Vector2 end,
            float thickness, Color color)
        {
            Vector2 delta = end - start;
            float length = delta.magnitude;
            if (length < 1f)
            {
                return;
            }

            Vector2 midpoint = (start + end) * 0.5f;
            RectTransform rect = view.Rect(name,
                new Rect(midpoint.x - length * 0.5f, midpoint.y - thickness * 0.5f, length, thickness));
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(midpoint.x, -midpoint.y);

            // Screen Y points downward, so negate delta.y for Unity Z rotation.
            float angle = Mathf.Atan2(-delta.y, delta.x) * Mathf.Rad2Deg;
            rect.localEulerAngles = new Vector3(0f, 0f, angle);

            Image line = rect.gameObject.AddComponent<Image>();
            line.color = color;
            line.raycastTarget = false;
        }

        private Button DrawNativeFormationRightPanel(NativeMenuView view, float panelX, float panelW,
            IReadOnlyList<PlayerActorId> team, PlayerActorId actor, int leaderActorId, ElementPosition activePosition)
        {
            int actorId = (int)actor;
            int portrait = NativePortraitIndex(actor);
            int[] cur = _progress.GetCurrentAttributes(actorId);
            int[] max = _progress.GetMaximumAttributes(actorId);

#if PAL3
            // RoleHead is cut to fit the right-hand bezel of the inventory frame.
            float left = Mathf.Round(panelX + (panelW - 115f) * .5f);
            const float top = 94f;
            DrawNativePicture(view, @"ui\GameMainUI\Communal\HeadBk.tga", new Rect(left, top, 115f, 100f));
            DrawNativePicture(view, $@"ui\GameMainUI\Communal\RoleHead{portrait}0.tga",
                new Rect(left + 25f, top + 10f, 65f, 86f),
                color: GetNativePoisonTint(_progress.GetFieldPoison(actorId)));
            DrawNativeCenteredPicture(view, NativeRoleNameArt[portrait],
                new Rect(left + 85f, top + 36.5f, 14f, 32f));
#elif PAL3A
            DrawNativePicture(view, @"ui\GameMainUI\Lineup\PlankUP.tga",
                new Rect(panelX + (panelW - 65f) * 0.5f, 68f, 65f, 43f));

            TextMeshProUGUI actorTitle = view.Text("LineupActorName", _progress.GetName(actorId),
                new Rect(panelX + 8f, 91f, panelW - 16f, 24f), 16, NativeCyan);
            actorTitle.alignment = TextAlignmentOptions.Center;
            actorTitle.raycastTarget = false;

            DrawNativePicture(view, $@"ui\GameMainUI\Communal\RoleHead{portrait}0.tga",
                new Rect(panelX + (panelW - 65f) * 0.5f, 118f, 65f, 86f),
                color: GetNativePoisonTint(_progress.GetFieldPoison(actorId)));
#endif

            TextMeshProUGUI slotInfo = view.Text("LineupActorSlot",
                $"当前阵位：{FormationLabels[(int)activePosition]}",
                new Rect(panelX + 8f, 212f, panelW - 16f, 22f), 14, NativeInk);
            slotInfo.alignment = TextAlignmentOptions.Center;
            slotInfo.raycastTarget = false;

            TextMeshProUGUI vitals = view.Text("LineupActorVitals",
                $"精 {cur[0]}/{max[0]}\n气 {cur[1]}/{max[1]}\n神 {cur[2]}/{max[2]}",
                new Rect(panelX + 10f, 238f, panelW - 20f, 58f), 12, NativeInk);
            vitals.alignment = TextAlignmentOptions.Center;
            vitals.raycastTarget = false;

            bool isLeader = actorId == leaderActorId;
            bool sailing = IsSailingActive();
            bool canSwitchLeader = CanSwitchFormationLeader() && !isLeader;
            string leaderBtnText = isLeader
                ? "当前带队"
                : canSwitchLeader
                    ? "设为带队"
                    : sailing
                        ? "航行不可换"
                        : "迷宫换带队";
            Button leaderBtn = NativeButton(leaderBtnText,
                new Rect(panelX + 10f, 308f, panelW - 20f, 32f),
                () =>
                {
                    if (!CanSwitchFormationLeader() || !CheckPartyMember(actor))
                    {
                        PlayNativeSfx(NativeSfxError);
                        return;
                    }

                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(actorId));
                    PlayNativeSfx(NativeSfxLineup);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"{_progress.GetName(actorId)} 成为带队角色"));
                    ShowNativeFormation(actor);
                }, enabled: canSwitchLeader);
            leaderBtn.gameObject.name = "LineupLeaderButton";

            NativeButton("切换角色",
                new Rect(panelX + 10f, 348f, panelW - 20f, 32f),
                () =>
                {
                    if (team.Count <= 1)
                    {
                        PlayNativeSfx(NativeSfxError);
                        return;
                    }

                    int idx = 0;
                    for (int i = 0; i < team.Count; i++)
                    {
                        if (team[i] == actor)
                        {
                            idx = i;
                            break;
                        }
                    }

                    PlayNativeSfx(NativeSfxOk);
                    ShowNativeFormation(team[(idx + 1) % team.Count]);
                }, enabled: team.Count > 1);

            var progress = ServiceLocator.Instance.Get<BattleManager>().Progress;
            string mode = _gameSettings.IsAutomaticCombatEnabled ? "全队自动" :
                (progress.GetAiProfile(actor) & 32) != 0 ? "自动" : "手动";
            Button strategy = NativeButton("战斗：" + mode, new Rect(panelX + 10f, 388f, panelW - 20f, 32f),
                () => ShowFormationStrategy(actor, progress));

            DrawNativeSolidBox(view, "Formation help divider",
                new Rect(panelX + 18, 434, panelW - 36, 1), new Color(0, .4f, .35f, .25f));

            TextMeshProUGUI help = view.Text("LineupHelp",
                "先选择上方角色，\n再点击五灵阵位\n即可移入或互换。",
                new Rect(panelX + 8f, 442f, panelW - 16f, 68f), 12, NativeInk);
            help.alignment = TextAlignmentOptions.Center;
            help.raycastTarget = false;
            return strategy;
        }

        private void ShowFormationStrategy(PlayerActorId actor, BattleProgress progress, int focus = 5)
        {
            if (!CheckPartyMember(actor))
            {
                return;
            }

            void Back() => DrawFormation(actor, focusStrategy: true);

            NativeMenuView view = NativeBegin(NativeMenuPage.Dialog, "战斗策略", Back, navigation: false);
            NativePanel(new Rect(142, 94, 516, 412));
            view.Text("Strategy title", _progress.GetName((int)actor) + " · 战斗策略",
                new Rect(178, 122, 444, 34), 23, NativeLight).alignment = TextAlignmentOptions.Center;

            int flags = progress.GetAiProfile(actor);
            bool automatic = (flags & 32) != 0;
            if (_gameSettings.IsAutomaticCombatEnabled)
            {
                int effective = BattleManager.GlobalAutomaticProfile(flags);
                var actions = new List<string> { "普攻" };
                if ((effective & 2) != 0)
                    actions.Add("仙术");
                if ((effective & 4) != 0)
                    actions.Add("特技");
                if ((effective & 8) != 0)
                    actions.Add("物品");
                if ((effective & 16) != 0)
                    actions.Add("优先救援");
                view.Text("Active strategy", "全队自动允许 " + string.Join("、", actions),
                    new Rect(158, 157, 484, 24), 16, NativeLight).alignment = TextAlignmentOptions.Center;
            }

            string hint = "开启个人自动后，可调整允许使用的行动。";
            if (automatic)
            {
                hint = _gameSettings.IsAutomaticCombatEnabled
                    ? "关闭普攻会取消个人自动，全队自动将允许所有行动（含物品）。"
                    : "关闭普攻会同时关闭个人自动、仙术、特技和物品。";
            }
            view.Text("Strategy hint", hint, new Rect(158, 385, 484, 26), 15, NativeLight).alignment = TextAlignmentOptions.Center;
            view.Text("Personal strategy", "个人设置", new Rect(158, 182, 484, 24), 15, NativeLight).alignment = TextAlignmentOptions.Center;

            Button preferred = null;
            void Option(string name, int bit, int column, int row)
            {
                bool on = (flags & (1 << bit)) != 0;
                bool enabled = bit == 5 || automatic;
                Button button = NativeButton(name + (on ? "：开" : "：关"),
                    new Rect(176 + 232 * column, 210 + 62 * row, 216, 46), () =>
                    {
                        progress.ToggleStrategy(actor, bit);
                        ShowFormationStrategy(actor, progress, bit);
                    }, enabled: enabled);
                if (bit == 5 || bit == focus && enabled)
                {
                    preferred = button;
                }
            }

            Option("个人自动", 5, 0, 0);
            Option("优先救援", 4, 1, 0);
            Option("普通攻击", 0, 0, 1);
            Option("使用仙术", 1, 1, 1);
            Option("使用特技", 2, 0, 2);
            Option("使用物品", 3, 1, 2);
            NativeButton("返回队列", new Rect(310, 424, 180, 44), Back);
            NativeComplete(preferred);
        }

        private bool CanSwitchFormationLeader()
        {
            return IsInMaze() && !IsSailingActive();
        }

        private static bool IsSailingActive()
        {
#if PAL3
            return TryGetNativeService<GameSystems.MiniGames.SailingMiniGame>()?.IsRunning == true;
#elif PAL3A
            return false;
#endif
        }

#if PAL3A
        private void DrawNativePal3AFavorPanel(NativeMenuView view)
        {
            FavorManager favorManager = TryGetNativeService<FavorManager>();
            DrawNativePicture(view, @"ui\gamemainui\lineup\yhdt.tga", new Rect(388f, 2f, 206f, 96f));

            int wenHuiFavor = favorManager != null ? favorManager.GetFavorByActor((int)PlayerActorId.WenHui) : 20;
            int pengXuFavor = favorManager != null ? favorManager.GetFavorByActor((int)PlayerActorId.WangPengXu) : 20;

            DrawNativePal3AFavorRow(view, "WenHuiFavor", "温慧", wenHuiFavor, 26f,
                @"ui\gamemainui\lineup\yhwh");
            DrawNativePal3AFavorRow(view, "PengXuFavor", "王蓬絮", pengXuFavor, 58f,
                @"ui\gamemainui\lineup\yhpx");
        }

        private static void DrawNativePal3AFavorRow(NativeMenuView view, string name, string actorLabel,
            int favor, float y, string iconPrefix)
        {
            int mood = favor >= 60 ? 1 : favor >= 30 ? 2 : 3;
            DrawNativePicture(view, $"{iconPrefix}{mood}.tga", new Rect(400f, y, 26f, 26f), preserveAspect: true);

            TextMeshProUGUI label = view.Text(name + "Label", $"{actorLabel} {favor}",
                new Rect(428f, y - 2f, 68f, 16f), 11, NativeInk);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;

            DrawNativePicture(view, @"ui\gamemainui\lineup\progressbar.tga", new Rect(428f, y + 12f, 152f, 16f));

            float ratio = Mathf.Clamp01(favor / 100f);
            float fillW = 122f * ratio;
            if (fillW > 0.5f)
            {
                DrawNativePicture(view, @"ui\gamemainui\lineup\progress.tga", new Rect(442f, y + 17f, fillW, 6f));
            }
        }
#endif
    }
}

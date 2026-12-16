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
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Ini;
    using Engine.Services;
    using Engine.Extensions;
    using State;
    using GameSystems.Team;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        // PAL3 ui/UISoundDefine.h
        private const string NativeSfxOk = "wa001";
        private const string NativeSfxSelect = "wa002";
        private const string NativeSfxPopup = "wa003";
        private const string NativeSfxError = "wa004";
        private const string NativeSfxQuantity = "wa005";
        private const string NativeSfxPage = "wa016";
        private const string NativeSfxEquip = "wa024";
        private const string NativeSfxLineup = "wa028";
        private const string NativeSfxLoad = "wa030";
#if PAL3
        // Original PAL3 UISoundDefine.h:23 & SystemUI.cpp:1075 (SND_SYS_SAVE).
        internal const string NativeSfxSave = "wa029";
#elif PAL3A
        // Original PAL3A SystemUI (pal3a-virtual-image.bin 0x174f60 -> 0x4a3019, SND_SYS_SAVE).
        internal const string NativeSfxSave = "wa029";
#endif

        private static readonly Color NativeCyan = new Color32(31, 251, 255, 255);
        private static readonly Color NativeStatUp = new Color32(220, 48, 125, 255);
        private static readonly Color NativeStatDown = new Color32(50, 0, 75, 255);
        private static readonly Color NativeMutedInk = new Color32(64, 84, 70, 255);
        // Original PAL3 MainEquipUI::FillEquipList (mainequipui.cpp:1956) uses gbColorQuad(127, 127, 127, 255)
        // for rows that the current actor cannot equip.
        internal static readonly Color NativeDisabledRowInk = new Color32(127, 127, 127, 255);
        private static readonly Color NativeDisabledRowIconTint = new(0.6f, 0.6f, 0.6f, 0.65f);
        private static readonly Color NativeGoldBorder = new Color32(245, 206, 108, 220);
        private static readonly Color NativeRowHighlight = new Color32(255, 236, 168, 130);
        private static readonly Color NativeDarkCard = new Color32(18, 28, 34, 175);

#if PAL3
        private static readonly string[] NativeRoleNameArt =
        {
            @"ui\GameMainUI\Communal\jt_name.tga",
            @"ui\GameMainUI\Communal\xj_name.tga",
            @"ui\GameMainUI\Communal\lk_name.tga",
            @"ui\GameMainUI\Communal\zx_name.tga",
            @"ui\GameMainUI\Communal\cq_name.tga",
        };
#elif PAL3A
        private static readonly string[] NativeRoleNameArt =
        {
            @"ui\gamemainui\communal\wz_ngh.tga",
            @"ui\gamemainui\communal\wz_wh.tga",
            @"ui\gamemainui\communal\wz_px.tga",
            @"ui\gamemainui\communal\wz_xx.tga",
            @"ui\gamemainui\communal\wz_lyg.tga",
        };
#endif

        private int[] _nativeLevelExperienceTable;

        internal void ShowNativeParty(int actor = 0)
        {
#if PAL3A
            bool activating = !IsOpen || _nativeView == null || !_nativeView.IsVisible || _nativePage != NativeMenuPage.Status;
#endif
            _progress.RecalculatePartyAttributes();
#if PAL3A
            if (activating && HasNativeToolbarSession && !_isInInitView)
                EvaluateNativeTitles();
#endif
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId focused = ResolveNativePartyActor(actor, team);
            _nativeActor = (int)focused;

            NativeMenuView view = NativeBegin(NativeMenuPage.Status, "状态", CloseNativePartyPage);
            DrawNativePartyRightFrame(view, @"ui\GameMainUI\State\Frame.tga");

            int visibleCount = Math.Min(4, team.Count);
            if (visibleCount == 0)
            {
                NativePanel(new Rect(140, 180, 320, 140));
                TextMeshProUGUI empty = view.Text("Empty party", "当前队伍中没有成员",
                    new Rect(156, 224, 288, 40), 20, NativeLight);
                empty.alignment = TextAlignmentOptions.Center;
            }
            else
            {
                for (int column = 0; column < 4; column++)
                {
                    float colX = column * 148f;
                    if (column < visibleCount)
                    {
                        PlayerActorId member = team[column];
                        DrawNativeStatusColumn(view, member, colX, member == focused);
                    }
                    else
                    {
                        DrawNativeEmptyStatusColumn(view, colX);
                    }
                }
            }

            Button preferred = DrawNativePartySidebar(view, team, focused, selected =>
            {
                PlayNativeSfx(NativeSfxOk);
                ShowNativeParty((int)selected);
            });

            WireNativeActorCycle(team, focused, selected => ShowNativeParty((int)selected));
#if PAL3A
            DrawNativeLatestTitle();
#endif
            NativeComplete(preferred);
        }

        private void DrawNativeStatusColumn(NativeMenuView view, PlayerActorId member, float colX, bool isFocused)
        {
            int actorId = (int)member;
            int portraitIndex = NativePortraitIndex(member);
            int level = _progress.GetLevel(actorId);
            int exp = _progress.GetExperience(actorId);
            int[] current = _progress.GetCurrentAttributes(actorId);
            ActorCombatStateType? poison = _progress.GetRolePoison(actorId);

#if PAL3
            const float shadeHeight = 530f;
#elif PAL3A
            const float shadeHeight = 533f;
#endif

            DrawNativePicture(view, @"ui\GameMainUI\State\Shade.tga", new Rect(colX, 0f, 148f, shadeHeight));

            if (isFocused)
            {
                DrawNativeOutline(view, new Rect(colX + 2f, 2f, 144f, 526f), NativeGoldBorder, 2f);
            }

#if PAL3
            Rect portraitRect = portraitIndex switch
            {
                2 => new Rect(colX + 10f, 28f, 128f, 256f),
                4 => new Rect(colX + 10f, 18f, 128f, 266f),
                _ => new Rect(colX + 10f, 26f, 128f, 258f),
            };
#elif PAL3A
            Rect portraitRect = new Rect(colX + 10f, 16f, 128f, 268f);
#endif

            DrawNativePicture(view, $@"ui\GameMainUI\State\Portrait{portraitIndex}.tga", portraitRect,
                preserveAspect: true, color: GetNativePoisonTint(poison));

#if PAL3
            TextMeshProUGUI nameLabel = view.Text("Name " + actorId, _progress.GetName(actorId),
                new Rect(colX + 18f, 6f, 68f, 22f), 15,
                NativeInk);
            nameLabel.alignment = TextAlignmentOptions.MidlineLeft;
            nameLabel.raycastTarget = false;

            TextMeshProUGUI levelLabel = view.Text("Level " + actorId, $"Lv.{level}",
                new Rect(colX + 86f, 6f, 44f, 22f), 15,
                NativeInk);
            levelLabel.alignment = TextAlignmentOptions.MidlineRight;
#elif PAL3A
            // The fitted portrait carries the narrow level plaque; Shade.tga carries the wider name plaque.
            DrawNativeCenteredPicture(view, NativeRoleNameArt[portraitIndex],
                new Rect(colX + 121.5f, 28f, 15f, 83f));
            // The openings occupy rows 28..110; the portrait's plaque scales with its fitted artwork.
            float portraitScale = portraitRect.height / 329f;
            TextMeshProUGUI levelLabel = view.Text("Level " + actorId, FormatNativeVerticalLevel(level),
                new Rect(colX + 100.75f, portraitRect.y + 28f * portraitScale, 12f, 83f * portraitScale), 11, NativeInk);
            levelLabel.alignment = TextAlignmentOptions.Midline;
#endif
            levelLabel.textWrappingMode = TextWrappingModes.NoWrap;
            levelLabel.raycastTarget = false;

#if PAL3
            const float experienceY = 451;
            const float nextExperienceY = 485;
#elif PAL3A
            const float experienceY = 478;
            const float nextExperienceY = 501;
#endif
            string nextExpText = FormatNextLevelExperience(level, exp);
            TextMeshProUGUI expLabel = view.Text("Exp " + actorId, $"经验 {exp}",
                new Rect(colX + 18, experienceY, 112, 20), 14,
                NativeInk
                );
            expLabel.alignment = TextAlignmentOptions.MidlineLeft;
            expLabel.raycastTarget = false;

            TextMeshProUGUI nextLabel = view.Text("NextExp " + actorId, $"升级 {nextExpText}",
                new Rect(colX + 18, nextExperienceY, 112, 20), 14,
                NativeInk
                );
            nextLabel.alignment = TextAlignmentOptions.MidlineLeft;
            nextLabel.raycastTarget = false;

            // Center each five-element value cleanly below its baked-in element character and above the lower divider.
#if PAL3
            DrawNativeStatCell(view, "Water " + actorId, current[7].ToString(),
                new Rect(colX + 56f, 343f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Earth " + actorId, current[11].ToString(),
                new Rect(colX + 6f, 377f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Fire " + actorId, current[8].ToString(),
                new Rect(colX + 108f, 377f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Wind " + actorId, current[9].ToString(),
                new Rect(colX + 26f, 430f, 34f, 15f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Thunder " + actorId, current[10].ToString(),
                new Rect(colX + 85f, 430f, 34f, 15f), TextAlignmentOptions.Midline);
#elif PAL3A
            DrawNativeStatCell(view, "Water " + actorId, current[7].ToString(),
                new Rect(colX + 57f, 373f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Earth " + actorId, current[11].ToString(),
                new Rect(colX + 10f, 406f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Fire " + actorId, current[8].ToString(),
                new Rect(colX + 102f, 406f, 34f, 16f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Wind " + actorId, current[9].ToString(),
                new Rect(colX + 25f, 459f, 34f, 15f), TextAlignmentOptions.Midline);
            DrawNativeStatCell(view, "Thunder " + actorId, current[10].ToString(),
                new Rect(colX + 87f, 459f, 34f, 15f), TextAlignmentOptions.Midline);
#endif
        }

#if PAL3A
        private static string FormatNativeVerticalLevel(int level)
        {
            const string digits = "零一二三四五六七八九";
            int value = Math.Clamp(level, 1, 100);
            string number = value == 100 ? "一百" : value < 10 ? digits[value].ToString() :
                (value < 20 ? string.Empty : digits[value / 10].ToString()) + "十" +
                (value % 10 == 0 ? string.Empty : digits[value % 10].ToString());
            return string.Join("\n", (number + "级").ToCharArray());
        }
#endif

        private static void DrawNativeEmptyStatusColumn(NativeMenuView view, float colX)
        {
#if PAL3
            DrawNativePicture(view, @"ui\GameMainUI\State\NoBodyFrame.tga", new Rect(colX + 1f, 0f, 146f, 176f));
#elif PAL3A
            DrawNativePicture(view, @"ui\gamemainui\state\nobodyframe.tga", new Rect(colX, 0f, 148f, 42f));
            DrawNativePicture(view, @"ui\gamemainui\state\bian.tga", new Rect(colX + 42f, 42f, 64f, 16f));
#endif
        }

        private void DrawNativeFieldEffects(NativeMenuView view)
        {
            var icons = new List<string>();
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RepelDetection))
            {
                icons.Add(@"ui\GameMainUI\State\state0.tga");
            }

            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.ExperienceBoost))
            {
                icons.Add(@"ui\GameMainUI\State\state1.tga");
            }

#if PAL3
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RevealEnemyCount))
            {
                icons.Add(@"ui\GameMainUI\State\state2.tga");
            }
#endif

            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.Evade))
            {
                icons.Add(@"ui\GameMainUI\State\state3.tga");
            }

            // Use the strip between the time display and the first portrait.
            // Keep the vertical page title clear when several effects are active.
#if PAL3
            const float size = 24f;
            const float top = 66f;
#elif PAL3A
            const float size = 19f;
            const float top = 43f;
#endif
            const float stride = size + 5f;
            float left = 772f - size - (icons.Count - 1) * stride;
            for (int i = 0; i < icons.Count; i++)
            {
                DrawNativePicture(view, icons[i], new Rect(left + i * stride, top, size, size), preserveAspect: true);
            }
        }

        private static void DrawNativeStatCell(NativeMenuView view, string name, string text,
            Rect bounds, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = view.Text(name, text, bounds, 12,
#if PAL3
                NativeInk
#elif PAL3A
                NativeLight
#endif
                );
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
        }

        private void DrawNativePartyRightFrame(NativeMenuView view, string pal3FramePath)
        {
#if PAL3
            DrawNativePicture(view, pal3FramePath, new Rect(592f, 41f, 194f, 501f));
            DrawNativePicture(view, @"ui\GameMainUI\Communal\Frame_Line.tga", new Rect(784f, 41f, 16f, 501f));
#elif PAL3A
            DrawNativePicture(view, @"ui\gamemainui\communal\frame.tga", new Rect(597f, 0f, 203f, 549f));
#endif
        }

        private Button DrawNativePartySidebar(NativeMenuView view, IReadOnlyList<PlayerActorId> team,
            PlayerActorId activeActor, Action<PlayerActorId> onSelect,
            IReadOnlyCollection<PlayerActorId> needArrowTargets = null)
        {
            Button preferred = null;
            int count = Math.Min(4, team.Count);
            for (int i = 0; i < count; i++)
            {
                PlayerActorId member = team[i];
                int actorId = (int)member;
                int portrait = NativePortraitIndex(member);
                int[] cur = _progress.GetCurrentAttributes(actorId);
                int[] max = _progress.GetMaximumAttributes(actorId);
                ActorCombatStateType? poison = _progress.GetRolePoison(actorId);

#if PAL3
                // The vertical page title is baked into the frame. Leave it clear
                // and keep four 100px portraits above the bottom toolbar at y=542.
                float top = 94f + i * 110f;
                Rect headBkRect = new(686f, top, 115f, 100f);
                Rect jingBarRect = new(614f, top + 21f, 86f, 12f);
                Rect qiBarRect = new(606f, top + 49f, 86f, 12f);
                Rect shenBarRect = new(616f, top + 77f, 86f, 12f);
                Rect jingValRect = new(616f, top + 3f, 92f, 18f);
                Rect qiValRect = new(616f, top + 31f, 92f, 18f);
                Rect shenValRect = new(616f, top + 59f, 92f, 18f);
                Rect roleHeadRect = new(711f, top + 10f, 65f, 86f);
                Rect poisonRect = new(614f, top + 90f, 78f, 15f);
#elif PAL3A
                // STATIC-ASSET-DERIVED LAYOUT CORRECTION calibrated from PAL3A HeadBk.tga (114x97) bezel centers
                // (22.5, 50.5, 77.5) and Bar.tga (86x12, fill trough rows 3..8, center +5.5).
                float top = 64f + i * 118f;
                Rect headBkRect = new(686f, top, 114f, 97f);
                Rect jingBarRect = new(613f, top + 17f, 86f, 12f);
                Rect qiBarRect = new(605f, top + 45f, 86f, 12f);
                Rect shenBarRect = new(614f, top + 72f, 86f, 12f);
                Rect jingValRect = new(614f, top + 0f, 92f, 17f);
                Rect qiValRect = new(614f, top + 28f, 92f, 17f);
                Rect shenValRect = new(614f, top + 55f, 92f, 17f);
                // Align intrinsic 64x90 RoleHead right-clipped portrait edge (opaque x=61..62, rows 13..77) flush with
                // PAL3A HeadBk.tga nameplate bezel (x=776..778) and vertical cavity center (top+48.0), outside cavity [779..797].
                Rect roleHeadRect = new(715f, top + 3f, 64f, 90f);
                Rect poisonRect = new(613f, top + 85f, 78f, 15f);
#endif

                // The original PAL3 sidebar labels the orange fill S and the purple fill J.
#if PAL3
                const string jingFill = @"ui\GameMainUI\Communal\S_BarProgress.tga";
                const string shenFill = @"ui\GameMainUI\Communal\J_BarProgress.tga";
#elif PAL3A
                const string jingFill = @"ui\GameMainUI\Communal\J_BarProgress.tga";
                const string shenFill = @"ui\GameMainUI\Communal\S_BarProgress.tga";
#endif
                // Draw vital bars BEFORE HeadBk so each bar sockets cleanly behind its circular medallion bezel.
                DrawNativeVitalBarTrack(view, "Jing " + actorId, cur[0], max[0],
                    jingBarRect, jingFill);
                DrawNativeVitalBarTrack(view, "Qi " + actorId, cur[1], max[1],
                    qiBarRect, @"ui\GameMainUI\Communal\Q_BarProgress.tga");
                DrawNativeVitalBarTrack(view, "Shen " + actorId, cur[2], max[2],
                    shenBarRect, shenFill);

                Image headBk = DrawNativePicture(view, @"ui\GameMainUI\Communal\HeadBk.tga", headBkRect);
                if (headBk != null)
                {
                    headBk.gameObject.name = "HeadBk " + actorId;
                }

                string headArt = $@"ui\GameMainUI\Communal\RoleHead{portrait}";
                Button headBtn = NativeButton(_progress.GetName(actorId),
                    roleHeadRect, () => onSelect(member), headArt);
                headBtn.gameObject.name = "SidebarRole " + actorId;
                if (headBtn.targetGraphic is Image headImage)
                {
                    Color tint = GetNativePoisonTint(poison);
                    headImage.color = member == activeActor ? tint : Color.Lerp(tint, new Color(0.82f, 0.82f, 0.82f), 0.25f);
                }

                if (member == activeActor)
                {
                    preferred = headBtn;
                }

                if (needArrowTargets != null && needArrowTargets.Contains(member))
                {
                    DrawNativePicture(view, @"ui\GameMainUI\Communal\NeedArrow.tga",
                        new Rect(headBkRect.x + 30f, headBkRect.yMax + 2f, 22f, 22f));
                }

                if (portrait >= 0 && portrait < NativeRoleNameArt.Length)
                {
#if PAL3
                    // Calibrated to PAL3 HeadBk.tga nameplate inner cavity [769..787] x [top+34..top+71] (center 778.0, top+52.5).
                    DrawNativeCenteredPicture(view, NativeRoleNameArt[portrait],
                        new Rect(771f, top + 36.5f, 14f, 32f));
#elif PAL3A
                    // Calibrated to PAL3A HeadBk.tga nameplate inner cavity [779..797] x [top+23..top+73] (center 788.0, top+48.0).
                    DrawNativeCenteredPicture(view, NativeRoleNameArt[portrait],
                        new Rect(780f, top + 25f, 16f, 46f));
#endif
                }

                DrawNativeVitalValue(view, "Jing " + actorId, cur[0], max[0], jingValRect);
                DrawNativeVitalValue(view, "Qi " + actorId, cur[1], max[1], qiValRect);
                DrawNativeVitalValue(view, "Shen " + actorId, cur[2], max[2], shenValRect);

                string poisonLabel = GetNativePoisonLabel(poison);
                if (!string.IsNullOrEmpty(poisonLabel))
                {
                    TextMeshProUGUI tag = view.Text("Poison " + actorId, poisonLabel,
                        poisonRect, 11, GetNativePoisonTint(poison));
                    tag.alignment = TextAlignmentOptions.MidlineLeft;
                    tag.raycastTarget = false;
                }
            }

            return preferred;
        }

        private static void DrawNativeVitalBarTrack(NativeMenuView view, string name,
            int current, int maximum, Rect barBounds, string fillPath)
        {
            Image track = DrawNativePicture(view, @"ui\GameMainUI\Communal\Bar.tga", barBounds);
            if (track != null)
            {
                track.gameObject.name = name + "Bar";
            }

            float ratio = maximum > 0 ? Mathf.Clamp01((float)current / maximum) : 0f;
            if (ratio > 0f)
            {
                // Match each variant's native opening and end-cap shape at full value (rows 3..8 of 12px Bar.tga).
#if PAL3
                Rect fillBounds = new(barBounds.x + 5f, barBounds.y + 3f, 80f, 6f);
#elif PAL3A
                Rect fillBounds = new(barBounds.x + 7f, barBounds.y + 3f, 78f, 6f);
#endif
                Image fill = DrawNativePicture(view, fillPath, fillBounds);
                if (fill != null)
                {
                    fill.gameObject.name = name + "Fill";
                    fill.type = Image.Type.Filled;
                    fill.fillMethod = Image.FillMethod.Horizontal;
                    fill.fillOrigin = (int)Image.OriginHorizontal.Right;
                    fill.fillAmount = ratio;
                }
            }
        }

        private static void DrawNativeVitalValue(NativeMenuView view, string name,
            int current, int maximum, Rect bounds)
        {
            TextMeshProUGUI valueText = view.Text(name + "Val", $"{current}/{maximum}", bounds, 14, NativeInk);
            valueText.alignment = TextAlignmentOptions.MidlineLeft;
            valueText.textWrappingMode = TextWrappingModes.NoWrap;
            valueText.enableAutoSizing = false;
            valueText.raycastTarget = false;
        }

        private TopAttributeLabels DrawNativeTopAttributeFrame(NativeMenuView view, PlayerActorId actor,
            string pal3RightMidPath, string pal3ARightPath)
        {
            int actorId = (int)actor;
            int portrait = NativePortraitIndex(actor);
            int[] current = _progress.GetCurrentAttributes(actorId);
            ActorCombatStateType? poison = _progress.GetRolePoison(actorId);

#if PAL3
            DrawNativePicture(view, @"ui\GameMainUI\Communal\EquipTopFrame\TopFrameL.tga", new Rect(12f, 0f, 29f, 119f));
            DrawNativePicture(view, @"ui\GameMainUI\Communal\EquipTopFrame\TopFrameLM.tga", new Rect(41f, 0f, 240f, 119f));
            DrawNativePicture(view, @"ui\GameMainUI\Communal\EquipTopFrame\TopFrameM.tga", new Rect(281f, 0f, 14f, 119f));
            DrawNativePicture(view, pal3RightMidPath, new Rect(295f, 0f, 256f, 119f));
            DrawNativePicture(view, @"ui\GameMainUI\Communal\EquipTopFrame\TopFrameR.tga", new Rect(551f, 0f, 32f, 119f));

            DrawNativePicture(view, $@"ui\GameMainUI\Communal\AttFrameHead{portrait}.tga",
                new Rect(52f, 16f, 65f, 86f), color: GetNativePoisonTint(poison));
            float leftColX = 122f;
            float midColX = 214f;
            const float elementWidth = 64;
#elif PAL3A
            DrawNativePicture(view, @"ui\gamemainui\communal\topframe.tga", new Rect(5f, 0f, 333f, 122f));
            DrawNativePicture(view, pal3ARightPath, new Rect(337f, 0f, 256f, 122f));

            DrawNativePicture(view, $@"ui\gamemainui\communal\attframehead{portrait}.tga",
                new Rect(10f, 1f, 102f, 118f), preserveAspect: true, color: GetNativePoisonTint(poison));
            float leftColX = 118f;
            float midColX = 232f;
            const float elementWidth = 88;
#endif

            TextMeshProUGUI MakeStat(string key, string text, float x, float y, float width)
            {
                TextMeshProUGUI label = view.Text("Top" + key, text, new Rect(x, y, width, 20f), 14, NativeInk);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.raycastTarget = false;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.enableAutoSizing = true;
                label.fontSizeMin = 12;
                label.fontSizeMax = 14;
                return label;
            }

            var labels = new TopAttributeLabels
            {
                Attack = MakeStat("Wu", $"武 {current[3]}", leftColX, 8f, 112f),
                Defense = MakeStat("Fang", $"防 {current[4]}", leftColX, 27f, 112f),
                Speed = MakeStat("Su", $"速 {current[5]}", leftColX, 46f, 112f),
                Luck = MakeStat("Yun", $"运 {current[6]}", leftColX, 65f, 112f),
                Level = MakeStat("Lv", $"{_progress.GetName(actorId)} Lv.{_progress.GetLevel(actorId)}", leftColX, 84f, 116f),
                Water = MakeStat("Shui", $"水 {current[7]}", midColX, 8f, elementWidth),
                Fire = MakeStat("Huo", $"火 {current[8]}", midColX, 27f, elementWidth),
                Thunder = MakeStat("Lei", $"雷 {current[10]}", midColX, 46f, elementWidth),
                Wind = MakeStat("Feng", $"风 {current[9]}", midColX, 65f, elementWidth),
                Earth = MakeStat("Tu", $"土 {current[11]}", midColX, 84f, elementWidth),
            };
            return labels;
        }

        private void WireNativeActorCycle(IReadOnlyList<PlayerActorId> team, PlayerActorId current,
            Action<PlayerActorId> onSelect)
        {
            if (_nativeView == null)
            {
                return;
            }

            _nativeView.ActorRequested = delta =>
            {
                if (team.Count <= 1)
                {
                    return;
                }

                int index = 0;
                for (int i = 0; i < team.Count; i++)
                {
                    if (team[i] == current)
                    {
                        index = i;
                        break;
                    }
                }

                PlayerActorId next = team[(index + team.Count + delta) % team.Count];
                PlayNativeSfx(NativeSfxOk);
                onSelect(next);
            };
        }

        private PlayerActorId ResolveNativePartyActor(int actor, IReadOnlyList<PlayerActorId> team)
        {
            if (team.Count == 0)
            {
                return 0;
            }

            foreach (PlayerActorId member in team)
            {
                if ((int)member == actor)
                {
                    return member;
                }
            }

            if (actor >= 0 && actor < team.Count)
            {
                return team[actor];
            }

            return team[0];
        }

        private void CloseNativePartyPage()
        {
            PlayNativeSfx(NativeSfxOk);
            if (IsServiceMenuOpen)
            {
                CloseServiceMenu();
            }
            else
            {
                CloseNativeMenu();
            }
        }

        private string FormatNextLevelExperience(int level, int currentExp)
        {
            if (level >= 99)
            {
                return "----";
            }

            if (_nativeLevelExperienceTable == null)
            {
                CombatConfigFile config = _partyResources.GetGameResourceFile<CombatConfigFile>(
                    FileConstants.DataScriptFolderVirtualPath + "combat.ini");
                _nativeLevelExperienceTable = config?.LevelExperienceTable ?? Array.Empty<int>();
            }

            int nextIndex = level + 1;
            if (nextIndex >= 0 && nextIndex < _nativeLevelExperienceTable.Length)
            {
                int remaining = Math.Max(0, _nativeLevelExperienceTable[nextIndex] - currentExp);
                return remaining.ToString();
            }

            return "----";
        }

        private static Color GetNativePoisonTint(ActorCombatStateType? poison)
        {
            return poison switch
            {
                ActorCombatStateType.PoisonWind => new Color32(82, 182, 107, 255),
                ActorCombatStateType.PoisonThunder => new Color32(222, 117, 189, 255),
                ActorCombatStateType.PoisonWater => new Color32(57, 154, 173, 255),
                ActorCombatStateType.PoisonFire => new Color32(222, 117, 49, 255),
                ActorCombatStateType.PoisonEarth => new Color32(214, 174, 90, 255),
                _ => Color.white,
            };
        }

        private static string GetNativePoisonLabel(ActorCombatStateType? poison)
        {
            return poison switch
            {
                ActorCombatStateType.PoisonWind => "风毒",
                ActorCombatStateType.PoisonThunder => "雷毒",
                ActorCombatStateType.PoisonWater => "水毒",
                ActorCombatStateType.PoisonFire => "火毒",
                ActorCombatStateType.PoisonEarth => "土毒",
                _ => string.Empty,
            };
        }

        private static Image DrawNativePicture(NativeMenuView view, string path, Rect bounds,
            Transform parent = null, bool preserveAspect = false, Color? color = null)
        {
            Image image = view.Picture(path, bounds, parent);
            if (image == null)
            {
                return null;
            }

            image.preserveAspect = preserveAspect;
            if (color.HasValue)
            {
                image.color = color.Value;
            }

            image.raycastTarget = false;
            return image;
        }

        private static Image DrawNativeCenteredPicture(NativeMenuView view, string path, Rect bounds)
        {
            Image image = view.Picture(path, bounds, trim: true);
            if (image == null)
                return null;

            // uGUI fits preserved-aspect sprites around the pivot, so a top-left pivot also top-aligns the ink.
            image.preserveAspect = true;
            image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            image.rectTransform.anchoredPosition = new Vector2(bounds.center.x, -bounds.center.y);
            return image;
        }

        internal const string NativeUiAdditiveMaterialResourcePath = "UI/Pal3NativeUiAdditive";

        private readonly struct NativeListLayoutSpec
        {
            public readonly Rect ScrollRect;
            public readonly float RowWidth;
            public readonly float RowHeight;
            public readonly float RowStride;
            public readonly int MinVisibleRows;
            public readonly Rect IconRect;
            public readonly Rect NameRect;
            public readonly Rect QuantityRect;
            public readonly string SelectionArtPath;
            public readonly Rect SelectionRect;
            public readonly Rect? SelectionCrop;
            public readonly float FocusInsetLeft;
            public readonly float FocusInsetRight;

            public NativeListLayoutSpec(
                Rect scrollRect,
                float rowWidth,
                float rowHeight,
                float rowStride,
                int minVisibleRows,
                Rect iconRect,
                Rect nameRect,
                Rect quantityRect,
                string selectionArtPath,
                Rect selectionRect,
                Rect? selectionCrop,
                float focusInsetLeft,
                float focusInsetRight)
            {
                ScrollRect = scrollRect;
                RowWidth = rowWidth;
                RowHeight = rowHeight;
                RowStride = rowStride;
                MinVisibleRows = minVisibleRows;
                IconRect = iconRect;
                NameRect = nameRect;
                QuantityRect = quantityRect;
                SelectionArtPath = selectionArtPath;
                SelectionRect = selectionRect;
                SelectionCrop = selectionCrop;
                FocusInsetLeft = focusInsetLeft;
                FocusInsetRight = focusInsetRight;
            }
        }

        private static NativeListLayoutSpec GetNativeListLayout(bool equipment = false)
        {
#if PAL3
            const float rowWidth = 256f;
            const float rowHeight = 24f;
            const float rowStride = 23f;
            float divider = equipment ? 201f : 219f;
            return new NativeListLayoutSpec(
                new Rect(269f, 201f, 286f, 277f),
                rowWidth,
                rowHeight,
                rowStride,
                12,
                new Rect(4f, 2f, 20f, 20f),
                new Rect(26f, 0f, divider - 30f, rowHeight),
                new Rect(divider + 2f, 0f, rowWidth - divider - 4f, rowHeight),
                @"ui\assistant\communal\listboxselpic.tga",
                new Rect(0f, 1f, rowWidth, 22f),
                // ListBoxSelPic.tga (256x32, 24-bit RGB) stores its symmetric 22px glow in bottom Unity rows 0..22.
                new Rect(0f, 0f, 256f, 22f),
                0f,
                0f);
#elif PAL3A
            const float rowWidth = 291f;
            const float rowHeight = 24f;
            const float rowStride = 24f;
            float divider = equipment ? 202f : 199f;
            float selLeft = equipment ? 11f : 8f;
            return new NativeListLayoutSpec(
                new Rect(264f, 196f, 315f, 288f),
                rowWidth,
                rowHeight,
                rowStride,
                12,
                new Rect(6f, 2f, 20f, 20f),
                new Rect(30f, 0f, divider - 34f, rowHeight),
                new Rect(divider + 2f, 0f, 275f - divider - 4f, rowHeight),
                @"ui\gamemainui\communal\listboxselpic2.tga",
                new Rect(selLeft, 2f, 274f - selLeft, 20f),
                null,
                selLeft,
                17f);
#endif
        }

        private Button CreateNativeListRow(
            NativeMenuView view,
            Transform contentParent,
            NativeListLayoutSpec layout,
            string gridArtPath,
            string rowName,
            int itemId,
            int count,
            float rowY,
            bool isSelected,
            Action onClick,
            out Image highlight,
            bool dimmed = false)
        {
            Button row = NativeButton(
                string.Empty,
                new Rect(0f, rowY, layout.RowWidth, layout.RowHeight),
                onClick,
                artPrefix: null,
                parent: contentParent);
            row.gameObject.name = rowName;
            row.transition = Selectable.Transition.None;
            if (row.targetGraphic is Image hit)
            {
                hit.sprite = null;
                hit.color = Color.clear;
            }

            highlight = view.Picture(layout.SelectionArtPath, layout.SelectionRect, row.transform, crop: layout.SelectionCrop) ??
                DrawNativeSolidBox(view, "SelectHighlight", layout.SelectionRect, NativeRowHighlight, row.transform);
            highlight.gameObject.name = "SelectHighlight";
            highlight.enabled = isSelected;
#if PAL3
            // Original PAL3 UIListBox renders ListBoxSelPic.tga via UIRenderQuadList + gfxscript\ui_tex_color.gbf
            // (SrcBlend=SRCALPHA, DestBlend=ONE) with m_seltexcolor=(168,168,168,200) (uilistbox.cpp:51,437; uibase.cpp:555).
            Material additiveMaterial = Resources.Load<Material>(NativeUiAdditiveMaterialResourcePath);
            if (highlight.sprite != null && additiveMaterial != null)
            {
                highlight.material = additiveMaterial;
                highlight.color = new Color32(168, 168, 168, 200);
            }
#elif PAL3A
            // PAL3A ListBoxSelPic2.tga carries an alpha channel and renders via standard UI alpha blending.
#endif

            Image gridArt = DrawNativePicture(view, gridArtPath,
                new Rect(0f, 0f, layout.RowWidth, layout.RowHeight), row.transform);
            if (gridArt != null)
            {
                gridArt.gameObject.name = "GridArt";
            }

            NativeItemIcon(itemId, layout.IconRect, row.transform);
            if (dimmed && row.transform.Find("Item " + itemId)?.GetComponent<RawImage>() is RawImage icon)
            {
                icon.color = NativeDisabledRowIconTint;
            }

            Color textColor = dimmed ? NativeDisabledRowInk : NativeInk;
            TextMeshProUGUI nameTxt = view.Text("Name", ItemName(itemId),
                layout.NameRect, 16, textColor, row.transform);
            nameTxt.alignment = TextAlignmentOptions.MidlineLeft;
            nameTxt.textWrappingMode = TextWrappingModes.NoWrap;
            nameTxt.overflowMode = TextOverflowModes.Ellipsis;
            nameTxt.enableAutoSizing = false;
            nameTxt.raycastTarget = false;

            TextMeshProUGUI countTxt = view.Text("Qty", count.ToString(),
                layout.QuantityRect, 16, textColor, row.transform);
            countTxt.alignment = TextAlignmentOptions.Midline;
            countTxt.enableAutoSizing = false;
            countTxt.textWrappingMode = TextWrappingModes.NoWrap;
            countTxt.raycastTarget = false;

            SetNativeListRowSelected(highlight, isSelected);
            NativeMenuView.SetFocusVisualInsets(row, layout.FocusInsetLeft, layout.FocusInsetRight, 1f, 1f);
            return row;
        }

        private static void SetNativeListRowSelected(Image highlight, bool selected)
        {
            if (highlight == null)
            {
                return;
            }

            highlight.enabled = selected;
        }

        private static void DrawNativeEmptyListGridRows(
            NativeMenuView view,
            Transform contentParent,
            NativeListLayoutSpec layout,
            string gridArtPath,
            int filledRowCount)
        {
            for (int rowIndex = filledRowCount; rowIndex < layout.MinVisibleRows; rowIndex++)
            {
                Image emptyGrid = DrawNativePicture(
                    view,
                    gridArtPath,
                    new Rect(0f, rowIndex * layout.RowStride, layout.RowWidth, layout.RowHeight),
                    contentParent);
                if (emptyGrid != null)
                {
                    emptyGrid.gameObject.name = "EmptyGridRow " + rowIndex;
                }
            }
        }

        private static void DrawNativeHeaderPaper(NativeMenuView view)
        {
            DrawNativeSolidBox(view, "Header paper", new Rect(344, 9, 230, 96), new Color32(222, 243, 238, 232));
        }

        private static void DrawNativeOutline(NativeMenuView view, Rect bounds, Color color,
            float thickness = 2f, Transform parent = null)
        {
            DrawNativeSolidBox(view, "BorderTop", new Rect(bounds.x, bounds.y, bounds.width, thickness), color, parent);
            DrawNativeSolidBox(view, "BorderBottom", new Rect(bounds.x, bounds.yMax - thickness, bounds.width, thickness), color, parent);
            DrawNativeSolidBox(view, "BorderLeft", new Rect(bounds.x, bounds.y, thickness, bounds.height), color, parent);
            DrawNativeSolidBox(view, "BorderRight", new Rect(bounds.xMax - thickness, bounds.y, thickness, bounds.height), color, parent);
        }

        private static Image DrawNativeSolidBox(NativeMenuView view, string name, Rect bounds, Color color,
            Transform parent = null)
        {
            RectTransform rect = view.Rect(name, bounds, parent);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static void ClearNativeChildren(Transform parent)
        {
            if (parent == null)
            {
                return;
            }

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                child.Destroy();
            }
        }

        private static string FormatNativeDescription(string description)
        {
            return string.IsNullOrWhiteSpace(description)
                ? "无详细说明。"
                : description.Trim().Replace('$', '\n');
        }

        private static void PlayNativeSfx(string sfxName)
        {
            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlaySfxCommand(sfxName, 1));
            }
        }

        private static void PlayNativeUiFeedbackSfx(string sfxName)
        {
            if (Pal3.Instance == null)
            {
                return;
            }

            Audio.AudioManager audio = TryGetNativeService<Audio.AudioManager>();
            if (audio != null)
            {
                audio.RunWithUiFeedbackLifetime(() => Pal3.Instance.Execute(new PlaySfxCommand(sfxName, 1)));
            }
            else
            {
                Pal3.Instance.Execute(new PlaySfxCommand(sfxName, 1));
            }
        }

        private static T TryGetNativeService<T>() where T : class
        {
            try
            {
                return ServiceLocator.Instance.Get<T>();
            }
            catch
            {
                return null;
            }
        }

        private bool CanActivateNativeRow()
        {
            return IsOpen &&
                _nativeView != null &&
                _nativeView.IsVisible &&
                _mainMenuCanvasGroup != null &&
                _mainMenuCanvasGroup.gameObject.activeInHierarchy &&
                _mainMenuCanvasGroup.interactable &&
                _mainMenuCanvasGroup.alpha > 0f &&
                !_gameStateManager.IsDebugging &&
                _gameStateManager.GetCurrentState() == GameState.UI;
        }

        private void AttachNativeRowHook(GameObject target, Action onHover,
            Action onSelect = null, Action onHoverExit = null, Action onMouseDoubleClick = null,
            Action onDeselect = null, Action onSubmit = null,
            bool previewOnTouchPress = false, Action onTouchInspect = null)
        {
            NativeMenuRowHook hook = target.AddComponent<NativeMenuRowHook>();
            hook.Control = target.GetComponent<NativeMenuControl>();
            hook.Control.EndMousePreview = onHoverExit;
            if (!previewOnTouchPress)
                hook.Control.PreviewTouchRow = onTouchInspect ?? onHover;
            hook.OnHover = onHover;
            hook.OnFocus = onSelect ?? onHover;
            hook.OnHoverExit = onHoverExit;
            hook.OnMouseDoubleClick = onMouseDoubleClick;
            hook.SubmitAction = onSubmit;
            hook.CanActivate = CanActivateNativeRow;
            hook.OnFocusExit = onDeselect;
            if (previewOnTouchPress)
            {
                hook.PreviewButton = target.GetComponent<MenuHighlight>();
                hook.PreviewButton.PressCanceled = hook.EndTouchPreview;
            }
            hook.OnTouchInspect = onTouchInspect;
            if (onMouseDoubleClick != null || onTouchInspect != null)
                target.GetComponent<NativeMenuButton>().RowAction = hook.GetClickAction;
        }

        private void AttachNativeWestKeyHandler(Transform parent, Action onWestPressed)
        {
            RectTransform host = _nativeView.Rect("WestKeyListener", new Rect(0f, 0f, 1f, 1f), parent);
            NativeMenuKeyAction listener = host.gameObject.AddComponent<NativeMenuKeyAction>();
            listener.Initialize(() => _mainMenuCanvasGroup != null && _mainMenuCanvasGroup.interactable &&
                !_gameStateManager.IsDebugging && _gameStateManager.GetCurrentState() == GameState.UI, onWestPressed);
        }

        private struct TopAttributeLabels
        {
            public TextMeshProUGUI Attack;
            public TextMeshProUGUI Defense;
            public TextMeshProUGUI Speed;
            public TextMeshProUGUI Luck;
            public TextMeshProUGUI Level;
            public TextMeshProUGUI Water;
            public TextMeshProUGUI Fire;
            public TextMeshProUGUI Thunder;
            public TextMeshProUGUI Wind;
            public TextMeshProUGUI Earth;
        }

        private sealed class NativeMenuRowHook : MonoBehaviour,
            IPointerDownHandler,
            IPointerUpHandler,
            IPointerMoveHandler,
            IPointerEnterHandler,
            IPointerExitHandler,
            ISelectHandler,
            IDeselectHandler,
            ISubmitHandler
        {
            public NativeMenuControl Control;
            public Action OnHover;
            public Action OnFocus;
            public Action OnHoverExit;
            public Action OnFocusExit;
            public Action OnMouseDoubleClick;
            public Action SubmitAction;
            public Func<bool> CanActivate;
            public MenuHighlight PreviewButton;
            public Action OnTouchInspect;
            private (int Id, int Serial)? _previewPointer;

            private bool OwnsPreviewPress(PointerEventData data) =>
                PreviewButton != null && data.IsTouch() && PreviewButton.Group.Presses.OwnsPress(PreviewButton, data);

            public void OnPointerDown(PointerEventData eventData)
            {
                if (OwnsPreviewPress(eventData))
                {
                    Activate(() =>
                    {
                        _previewPointer = eventData.PressId();
                        OnHover?.Invoke();
                    });
                }
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (_previewPointer.HasValue && _previewPointer == eventData.PressId())
                    EndTouchPreview();
            }

            public void EndTouchPreview()
            {
                if (!_previewPointer.HasValue)
                    return;
                _previewPointer = null;
                OnHoverExit?.Invoke();
            }

            private void OnDisable()
            {
                _previewPointer = null;
                if (Control != null && Control.View.MousePreview == Control)
                    Control.View.MousePreview = null;
            }

            private void EndMousePreview()
            {
                Control.View.MousePreview = null;
                OnHoverExit?.Invoke();
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                // A real mouse can resume inside a row without another Enter.
                if (!eventData.IsTouch() && Control.View.MousePreview != Control && eventData.MovedOver(transform))
                    OnPointerEnter(eventData);
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (_previewPointer.HasValue && _previewPointer == eventData.PressId() && OwnsPreviewPress(eventData))
                    Activate(OnHover);
                else if (!_previewPointer.HasValue && !eventData.IsTouch())
                {
                    // Scrolling beneath a stationary mouse also generates Enter.
                    if (eventData is ExtendedPointerEventData { device: Mouse } && !Control.View.AcceptsMouseHover)
                        return;
                    Control.View.MousePreview = Control;
                    OnHover?.Invoke();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                // Keep ownership until Up. A finger can return and still click.
                if (_previewPointer.HasValue && _previewPointer == eventData.PressId() && OwnsPreviewPress(eventData))
                    OnHoverExit?.Invoke();
                else if (!eventData.IsTouch() && Control.View.MousePreview == Control)
                    EndMousePreview();
            }

            public void OnSelect(BaseEventData eventData)
            {
                if (eventData is not PointerEventData)
                    OnFocus?.Invoke();
            }

            public void OnDeselect(BaseEventData eventData) => OnFocusExit?.Invoke();

            public void OnSubmit(BaseEventData eventData)
            {
                if (!eventData.used && eventData.selectedObject == gameObject)
                    Activate(SubmitAction);
            }

            public Action GetClickAction(PointerEventData data)
            {
                if (OnTouchInspect != null && data.IsTouch())
                    return Inspect;
                if (OnMouseDoubleClick != null && data is ExtendedPointerEventData { device: Mouse, clickCount: >= 2 })
                    return DoubleClick;
                return null;
            }

            private void DoubleClick() => Activate(OnMouseDoubleClick);

            private void Inspect()
            {
                // Disabled gallery tracks can still be inspected after a tap.
                if (isActiveAndEnabled && CanActivate() && AreAncestorCanvasGroupsInteractable())
                    OnTouchInspect();
            }

            private void Activate(Action action)
            {
                if (action == null)
                    return;

                if (!isActiveAndEnabled || !gameObject.activeInHierarchy)
                {
                    return;
                }

                if (CanActivate != null && !CanActivate())
                {
                    return;
                }

                if (TryGetComponent(out Selectable selectable) &&
                    (!selectable.isActiveAndEnabled || !selectable.IsInteractable()))
                {
                    return;
                }

                if (!AreAncestorCanvasGroupsInteractable())
                {
                    return;
                }

                action();
            }

            private bool AreAncestorCanvasGroupsInteractable()
            {
                Transform cursor = transform;
                while (cursor != null)
                {
                    if (cursor.TryGetComponent(out CanvasGroup group))
                    {
                        if (!group.interactable)
                        {
                            return false;
                        }

                        if (group.ignoreParentGroups)
                        {
                            break;
                        }
                    }

                    cursor = cursor.parent;
                }

                return true;
            }
        }

        private sealed class NativeMenuKeyAction : MonoBehaviour
        {
            private Func<bool> _isActive;
            private Action _onWestPressed;
            private int _createdFrame;

            public void Initialize(Func<bool> isActive, Action onWestPressed)
            {
                _isActive = isActive;
                _onWestPressed = onWestPressed;
                _createdFrame = Time.frameCount;
            }

            private void Update()
            {
                if (Time.frameCount <= _createdFrame || _isActive == null || !_isActive())
                {
                    return;
                }

                bool keyPressed = Keyboard.current != null && Keyboard.current.xKey.wasPressedThisFrame;
                bool padPressed = Gamepad.current != null && Gamepad.current.buttonWest.wasPressedThisFrame;
                if (keyPressed || padPressed)
                {
                    _onWestPressed?.Invoke();
                }
            }
        }
    }
}

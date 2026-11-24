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
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private const string NativeSfxOk = "wa001";
        private const string NativeSfxSelect = "wa002";
        private const string NativeSfxError = "wa004";
        private const string NativeSfxEquip = "wa024";
        private const string NativeSfxLineup = "wa028";

        private static readonly Color NativeCyan = new Color32(31, 251, 255, 255);
        private static readonly Color NativeStatUp = new Color32(220, 48, 125, 255);
        private static readonly Color NativeStatDown = new Color32(50, 0, 75, 255);
        private static readonly Color NativeMutedInk = new Color32(64, 84, 70, 255);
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
            _progress.RecalculatePartyAttributes();
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInTeam();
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
            NativeComplete(preferred);
        }

        private void DrawNativeStatusColumn(NativeMenuView view, PlayerActorId member, float colX, bool isFocused)
        {
            int actorId = (int)member;
            int portraitIndex = NativePortraitIndex(member);
            int level = _progress.GetLevel(actorId);
            int exp = _progress.GetExperience(actorId);
            int[] current = _progress.GetCurrentAttributes(actorId);
            ActorCombatStateType? poison = _progress.GetFieldPoison(actorId);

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

            TextMeshProUGUI nameLabel = view.Text("Name " + actorId, _progress.GetName(actorId),
                new Rect(colX + 8f, 6f, 84f, 22f), 15,
#if PAL3
                NativeInk
#elif PAL3A
                NativeLight
#endif
                );
            nameLabel.alignment = TextAlignmentOptions.MidlineLeft;
            nameLabel.raycastTarget = false;

            TextMeshProUGUI levelLabel = view.Text("Level " + actorId, $"Lv.{level}",
                new Rect(colX + 88f, 6f, 52f, 22f), 15,
#if PAL3
                NativeInk
#elif PAL3A
                NativeLight
#endif
                );
            levelLabel.alignment = TextAlignmentOptions.MidlineRight;
            levelLabel.raycastTarget = false;

#if PAL3
            const float experienceY = 451;
            const float nextExperienceY = 485;
            const float elementYOffset = 0;
#elif PAL3A
            const float experienceY = 478;
            const float nextExperienceY = 501;
            const float elementYOffset = 26;
#endif
            string nextExpText = FormatNextLevelExperience(level, exp);
            TextMeshProUGUI expLabel = view.Text("Exp " + actorId, $"经验 {exp}",
                new Rect(colX + 10, experienceY, 128, 20), 14,
                NativeInk
                );
            expLabel.alignment = TextAlignmentOptions.MidlineLeft;
            expLabel.raycastTarget = false;

            TextMeshProUGUI nextLabel = view.Text("NextExp " + actorId, $"升级 {nextExpText}",
                new Rect(colX + 10, nextExperienceY, 128, 20), 14,
                NativeInk
                );
            nextLabel.alignment = TextAlignmentOptions.MidlineLeft;
            nextLabel.raycastTarget = false;

            // The elemental names are baked into Shade.tga; only the values are overlaid.
            DrawNativeStatCell(view, "Water " + actorId, current[7].ToString(),
                new Rect(colX + 63, 335 + elementYOffset, 34, 24), TextAlignmentOptions.MidlineLeft);
            DrawNativeStatCell(view, "Earth " + actorId, current[11].ToString(),
                new Rect(colX + 17, 370 + elementYOffset, 34, 24), TextAlignmentOptions.MidlineLeft);
            DrawNativeStatCell(view, "Fire " + actorId, current[8].ToString(),
                new Rect(colX + 113, 370 + elementYOffset, 32, 24), TextAlignmentOptions.MidlineLeft);
            DrawNativeStatCell(view, "Wind " + actorId, current[9].ToString(),
                new Rect(colX + 36, 420 + elementYOffset, 34, 24), TextAlignmentOptions.MidlineLeft);
            DrawNativeStatCell(view, "Thunder " + actorId, current[10].ToString(),
                new Rect(colX + 95, 420 + elementYOffset, 34, 24), TextAlignmentOptions.MidlineLeft);
        }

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

            for (int i = 0; i < icons.Count; i++)
            {
                DrawNativePicture(view, icons[i], new Rect(
#if PAL3
                    626, 14, 48, 54
#elif PAL3A
                    600, 15, 48, 55
#endif
                    ), preserveAspect: true);
            }
        }

        private static void DrawNativeStatCell(NativeMenuView view, string name, string text,
            Rect bounds, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI label = view.Text(name, text, bounds, 13,
#if PAL3
                NativeInk
#elif PAL3A
                NativeLight
#endif
                );
            label.alignment = alignment;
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
            PlayerActorId activeActor, Action<PlayerActorId> onSelect)
        {
            Button preferred = null;
            int count = Math.Min(4, team.Count);
            for (int i = 0; i < count; i++)
            {
                PlayerActorId member = team[i];
                int actorId = (int)member;
                int portrait = NativePortraitIndex(member);
                float top = 64f + i * 118f;

                int[] cur = _progress.GetCurrentAttributes(actorId);
                int[] max = _progress.GetMaximumAttributes(actorId);
                ActorCombatStateType? poison = _progress.GetFieldPoison(actorId);

                DrawNativePicture(view, @"ui\GameMainUI\Communal\HeadBk.tga", new Rect(686f, top, 110f, 96f));

                string headArt = $@"ui\GameMainUI\Communal\RoleHead{portrait}";
                Button headBtn = NativeButton(_progress.GetName(actorId),
                    new Rect(711f, top + 6f, 64f, 86f), () => onSelect(member), headArt);
                headBtn.gameObject.name = "SidebarRole " + actorId;
                if (headBtn.targetGraphic is Image headImage)
                {
                    Color tint = GetNativePoisonTint(poison);
                    headImage.color = member == activeActor ? tint : Color.Lerp(tint, new Color(0.82f, 0.82f, 0.82f), 0.25f);
                }

                if (member == activeActor)
                {
                    preferred = headBtn;
                    DrawNativePicture(view, @"ui\GameMainUI\Communal\NeedArrow.tga", new Rect(684f, top + 34f, 22f, 24f));
                }

                if (portrait >= 0 && portrait < NativeRoleNameArt.Length)
                {
                    DrawNativePicture(view, NativeRoleNameArt[portrait],
                        new Rect(766f, top + 34f, 18f, 44f), preserveAspect: true);
                }

                DrawNativeVitalBar(view, "Jing " + actorId, "精", cur[0], max[0],
                    new Rect(602f, top + 2f, 86f, 28f), @"ui\GameMainUI\Communal\J_BarProgress.tga");
                DrawNativeVitalBar(view, "Qi " + actorId, "气", cur[1], max[1],
                    new Rect(602f, top + 32f, 86f, 28f), @"ui\GameMainUI\Communal\Q_BarProgress.tga");
                DrawNativeVitalBar(view, "Shen " + actorId, "神", cur[2], max[2],
                    new Rect(602f, top + 62f, 86f, 28f), @"ui\GameMainUI\Communal\S_BarProgress.tga");

                string poisonLabel = GetNativePoisonLabel(poison);
                if (!string.IsNullOrEmpty(poisonLabel))
                {
                    TextMeshProUGUI tag = view.Text("Poison " + actorId, poisonLabel,
                        new Rect(602f, top + 90f, 86f, 16f), 11, GetNativePoisonTint(poison));
                    tag.alignment = TextAlignmentOptions.MidlineRight;
                    tag.raycastTarget = false;
                }
            }

            return preferred;
        }

        private static void DrawNativeVitalBar(NativeMenuView view, string name, string prefix,
            int current, int maximum, Rect bounds, string fillPath)
        {
            TextMeshProUGUI valueText = view.Text(name + "Val", $"{prefix} {current}/{maximum}",
                new Rect(bounds.x, bounds.y, bounds.width, 15f), 11, NativeInk);
            valueText.alignment = TextAlignmentOptions.MidlineRight;
            valueText.raycastTarget = false;

            DrawNativePicture(view, @"ui\GameMainUI\Communal\Bar.tga", new Rect(bounds.x, bounds.y + 15f, 86f, 12f));

            float ratio = maximum > 0 ? Mathf.Clamp01((float)current / maximum) : 0f;
            float fillWidth = 78f * ratio;
            if (fillWidth > 0.5f)
            {
                DrawNativePicture(view, fillPath,
                    new Rect(bounds.x + 4f + (78f - fillWidth), bounds.y + 18f, fillWidth, 6f));
            }
        }

        private TopAttributeLabels DrawNativeTopAttributeFrame(NativeMenuView view, PlayerActorId actor,
            string pal3RightMidPath, string pal3ARightPath)
        {
            int actorId = (int)actor;
            int portrait = NativePortraitIndex(actor);
            int[] current = _progress.GetCurrentAttributes(actorId);
            ActorCombatStateType? poison = _progress.GetFieldPoison(actorId);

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
                TextMeshProUGUI label = view.Text("Top" + key, text, new Rect(x, y, width, 21f), 14, NativeInk);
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

        private static void DrawNativePaperRows(NativeMenuView view, Rect bounds, string art, float rowHeight)
        {
            RectTransform paper = view.Rect("List paper", bounds);
            paper.gameObject.AddComponent<RectMask2D>();
            for (float y = 0; y < bounds.height; y += rowHeight)
                view.Picture(art, new Rect(0, y, bounds.width, rowHeight), paper);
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

        private static void AttachNativeRowHook(GameObject target, Action onHover,
            Action onSelect = null, Action onHoverExit = null, Action onMouseDoubleClick = null,
            Action onDeselect = null)
        {
            NativeMenuRowHook hook = target.AddComponent<NativeMenuRowHook>();
            hook.OnHover = onHover;
            hook.OnFocus = onSelect ?? onHover;
            hook.OnHoverExit = onHoverExit;
            hook.OnMouseDoubleClick = onMouseDoubleClick;
            hook.OnFocusExit = onDeselect;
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
            IPointerEnterHandler,
            IPointerExitHandler,
            ISelectHandler,
            IDeselectHandler,
            IPointerClickHandler
        {
            public Action OnHover;
            public Action OnFocus;
            public Action OnHoverExit;
            public Action OnFocusExit;
            public Action OnMouseDoubleClick;

            public void OnPointerEnter(PointerEventData eventData) => OnHover?.Invoke();

            public void OnPointerExit(PointerEventData eventData) => OnHoverExit?.Invoke();

            public void OnSelect(BaseEventData eventData)
            {
                if (eventData is not PointerEventData)
                    OnFocus?.Invoke();
            }

            public void OnDeselect(BaseEventData eventData) => OnFocusExit?.Invoke();

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData is ExtendedPointerEventData
                    { device: Mouse, button: PointerEventData.InputButton.Left, clickCount: >= 2 })
                {
                    OnMouseDoubleClick?.Invoke();
                }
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

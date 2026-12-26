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
    using Core.Contract.Constants;
    using Core.DataReader.Gdb;
    using Engine.Services;
    using Engine.Extensions;
    using GameSystems.Special;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private NativeMenuView _nativeView;
        private NativeMenuPage _nativePage;
        private NativeMenuPage _nativeServicePage = NativeMenuPage.Dialog;
        private int _nativeActor;
        private RectTransform _nativeTimeMoneyHeader;

        internal static readonly Rect NativeTimeMoneyRect =
#if PAL3
            new(596f, 0f, 204f, 64f);
#elif PAL3A
            new(597f, 0f, 203f, 41f);
#endif

        internal static readonly Color NativeInk = new(0, 31 / 255f, 12 / 255f);
        private static readonly Color NativeLight = new(1, 234 / 255f, 177 / 255f);

        private NativeMenuView EnsureNativeView() =>
            _nativeView ??= new NativeMenuView(_partyResources, _menuFont, _eventSystem, _mainMenuCanvasGroup);

        private NativeMenuView NativeBegin(NativeMenuPage page, string title, Action back, bool navigation = true,
            bool darkBackdrop = true, bool preserveTradeScroll = false, bool opaqueBackdrop = false, bool toolbarSubpage = false)
        {
            CloseSaves();
            CloseTitleScreen();
            CancelNativeMedicinePresentation();
            if (!preserveTradeScroll)
            {
                ResetNativeTradeScrollState();
            }

            if (page is not (NativeMenuPage.Settings or NativeMenuPage.Save or NativeMenuPage.Load or
                NativeMenuPage.System or NativeMenuPage.Dialog))
            {
                _settingsSaveBrowser = false;
            }
            _nativeFrameRateButton = null;
            _frameRateChoices = null;
            _nativeVSyncButton = null;
#if PAL3A
            _nativePaperweightInventoryPage = null;
#endif
            _cancelOriginalDocuments?.Invoke();
            _originalDocumentCancelButton = null;
            _originalImportSourcePage = null;
            _gameDataLocationPage = null;
            _nativeTimeMoneyHeader = null;
#if PAL3A
            CancelInheritancePrompt();
#endif
            EnsureNativeView();
            _mainMenuCanvasGroup.enabled = true;
            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _mainMenuCanvasGroup.interactable = true;
            _nativePage = page;
            _pageBack = back;
            _nativeView.Begin(title, back, opaqueBackdrop: _isInInitView || opaqueBackdrop, darkBackdrop: darkBackdrop);
            if (page is not (NativeMenuPage.Save or NativeMenuPage.Load or NativeMenuPage.System))
                _nativeView.ReleasePreviousImages();
            _nativeView.TabRequested = null;
            _nativeView.ActorRequested = null;
            if (navigation)
                NativeToolbar(page, toolbarSubpage);
            return _nativeView;
        }

        // These pages rebuild their rows when a selection changes. Read the offset
        // before NativeBegin clears the old view, and only carry it across that rebuild.
        private float? NativeListOffset(string name) =>
            _nativeView?.Scrolls.FirstOrDefault(scroll => scroll.name == name)?.content.anchoredPosition.y;

        private void CompleteNativeList(ScrollRect list, Button preferred, float? offset, bool revealSelection = false)
        {
            if (offset.HasValue)
            {
                float limit = Mathf.Max(0f, list.content.rect.height - list.viewport.rect.height);
                list.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(offset.Value, 0f, limit));
            }

            NativeComplete(preferred, revealInitial: !offset.HasValue || revealSelection);
        }

        private void NativeComplete(Button preferred = null, bool revealInitial = true)
        {
            if (_nativePage == NativeMenuPage.Status)
            {
                DrawNativeFieldEffects(_nativeView);
            }

            _nativeTimeMoneyHeader = null;
            if ((!_isInInitView || _editDraft != null) && _nativePage is (NativeMenuPage.Status or NativeMenuPage.Inventory or NativeMenuPage.Equipment or
                NativeMenuPage.Skills or NativeMenuPage.Formation or NativeMenuPage.Catalogue or NativeMenuPage.System or
                NativeMenuPage.Save or NativeMenuPage.Load or NativeMenuPage.Settings))
            {
                Image header = _nativeView.Picture(@"ui\gamemainui\communal\timemoney.tga", NativeTimeMoneyRect);
                TextMeshProUGUI money = _nativeView.Text("Money", (_editDraft?.Save.Money ?? _inventory.GetTotalMoney()).ToString(), new Rect(621, 0, 129, 22), 17,
                    new Color(31 / 255f, 251 / 255f, 1));
                money.alignment = TextAlignmentOptions.Right;
                _nativeView.Text("Play time", PlayTimeTracker.Format(_editDraft?.Save.PlayTimeSeconds ?? _saveManager.PlayTimeSeconds),
                    new Rect(646, 21, 104, 20), 14, NativeLight).alignment = TextAlignmentOptions.Right;
                _nativeTimeMoneyHeader = header != null ? header.rectTransform : money.rectTransform;
            }

            // A pointer can leave a row clipped, but keyboard and gamepad focus must be readable.
            _nativeView.Complete(preferred, revealInitial: revealInitial || _nativeView.ShouldSelectInitial());
        }

        internal bool TryGetTopRightHeaderScreenRect(out Rect screenRect)
        {
            if (!IsOpen ||
                _nativeView is not { IsVisible: true } ||
                _nativeTimeMoneyHeader == null ||
                !_nativeTimeMoneyHeader.gameObject.activeInHierarchy)
            {
                screenRect = default;
                return false;
            }

            Rect safe = Screen.safeArea;
            if (safe.width <= 0f || safe.height <= 0f)
            {
                safe = new Rect(0f, 0f, Mathf.Max(1f, Screen.width), Mathf.Max(1f, Screen.height));
            }

            Rect fitted = NativeMenuView.FitViewport(safe);
            float scale = fitted.width / NativeMenuView.LogicalWidth;
            if (scale <= 0f)
            {
                screenRect = default;
                return false;
            }

            Rect header = NativeTimeMoneyRect;
            screenRect = Rect.MinMaxRect(
                fitted.x + header.xMin * scale,
                fitted.yMax - header.yMax * scale,
                fitted.x + header.xMax * scale,
                fitted.yMax - header.yMin * scale);
            return true;
        }

        private Button NativeButton(string label, Rect bounds, Action action, string artPrefix = null,
            bool enabled = true, Transform parent = null)
        {
            return _nativeView.Button(label, bounds, action, artPrefix, enabled, parent);
        }

        // Bind feedback to accepted input, so rebuilding a page or restoring focus stays silent.
        private static Action NativeClick(Action action, string sound = NativeSfxOk)
        {
            if (action == null)
            {
                return null;
            }

            return () =>
            {
                PlayNativeUiFeedbackSfx(sound);
                action();
            };
        }

        private void NativePanel(Rect bounds)
        {
            RectTransform backdrop = _nativeView.Rect("Panel backdrop", bounds);
            NativeMenuSkin.Frame(backdrop, _nativeView.Art);
            backdrop.GetComponent<Image>().raycastTarget = false;
        }

        private TextMeshProUGUI NativeDescription(
            string name, Rect bounds, int size, out ScrollRect scroll, bool focusScrollbar = true)
        {
            scroll = _nativeView.Scroll(name + " scroll", bounds, bounds.height, focusScrollbar: focusScrollbar);
            return _nativeView.Text(name, string.Empty,
                new Rect(6, 4, scroll.content.sizeDelta.x - 12, bounds.height - 8), size, NativeInk, scroll.content);
        }

        private void ResizeNativeDescription(TextMeshProUGUI text, ScrollRect scroll)
        {
            float height = Mathf.Max(scroll.viewport.rect.height,
                text.GetPreferredValues(text.text, text.rectTransform.rect.width, float.PositiveInfinity).y + 12);
            text.rectTransform.sizeDelta = new Vector2(text.rectTransform.sizeDelta.x, height - 8);
            _nativeView.SetScrollContentHeight(scroll, height);
            scroll.StopMovement();
            scroll.verticalNormalizedPosition = 1;
        }

        private void NativeRoleTabs(PlayerActorId current, Action<PlayerActorId> select, Rect bounds)
        {
            var team = _teamManager.GetActorsInMenuOrder().ToArray();
            float step = bounds.width / Math.Max(1, team.Length);
            for (int i = 0; i < team.Length; i++)
            {
                PlayerActorId actor = team[i];
                int portrait = NativePortraitIndex(actor);
                var rect = new Rect(bounds.x + step * i + (step - 65) * .5f, bounds.y, 65, Math.Min(86, bounds.height));
                string art = $@"ui\gamemainui\communal\rolehead{portrait}";
                var button = NativeButton(_progress.GetName((int)actor), rect, () => select(actor), art);
                if (actor == current)
                    button.GetComponent<Image>().color = new Color(1, 1, .7f);
            }
            _nativeView.ActorRequested = delta =>
            {
                if (team.Length == 0)
                    return;
                int index = Array.IndexOf(team, current);
                select(team[(Math.Max(0, index) + team.Length + delta) % team.Length]);
            };
        }

        private static int NativePortraitIndex(PlayerActorId actor)
        {
#if PAL3
            // Hua Ying is the flying companion; Chang Qing owns the fifth native portrait.
            return (int)actor == 5 ? 4 : Math.Clamp((int)actor, 0, 4);
#elif PAL3A
            return Math.Clamp((int)actor, 0, 4);
#endif
        }

        private void NativeItemIcon(int itemId, Rect bounds, Transform parent = null, bool defer = false)
        {
            if (!_inventory.TryGetItemInfo(itemId, out var item) || string.IsNullOrEmpty(item.ModelName))
                return;
            string model = FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
            if (!_partyResources.FileExists(model) && item.Type == ItemType.Weapon)
                model = FileConstants.GetWeaponModelFileVirtualPath(item.ModelName);
            if (!_partyResources.FileExists(model))
                return;

            string textureOverride = item.ModelName + item.ImageId + ".tga";
            if (bounds.width >= 70 && bounds.height >= 70)
            {
                var host = _nativeView.Rect("Item model " + itemId, bounds, parent);
                if (!NativeMenuModelPreview.TryCreateItem(_partyResources, _nativeView.Art, model, host, textureOverride))
                {
                    host.gameObject.SetActive(false);
                    host.gameObject.Destroy();
                }
                return;
            }

            _nativeView.ItemThumbnail(itemId, bounds, parent, model, textureOverride, defer);
        }

        private bool NativeModel(string path, Rect bounds, int? swordFaces = null, bool crystal = false)
        {
            var host = _nativeView.Rect("Native model " + path, bounds);
            if (NativeMenuModelPreview.TryCreate(_partyResources, _nativeView.Art, path, host,
                rotationSpeed: crystal ? 98f : 24f,
                textureOverride: swordFaces.HasValue ? "J131Src.tga" : null,
                swordProjection: crystal ? (bounds, 460f, 152f) : swordFaces.HasValue ? (bounds, 100f, 400f) : null,
                purifiedFaces: swordFaces))
                return true;
            host.gameObject.SetActive(false);
            host.gameObject.Destroy();
            return false;
        }

        private bool NativeBookModel(string path, Rect bounds)
        {
            var host = _nativeView.Rect("Original book", bounds);
            if (NativeMenuModelPreview.TryCreate(_partyResources, _nativeView.Art, path, host,
                rotationSpeed: 0, freezeAtEnd: true, book: true))
                return true;
            host.gameObject.SetActive(false);
            host.gameObject.Destroy();
            return false;
        }

        private void NativeMonsterModel(CombatActorInfo actor, Rect bounds)
        {
            if (string.IsNullOrEmpty(actor.ModelId) || string.Equals(actor.ModelId, "Null", StringComparison.OrdinalIgnoreCase))
                return;
            var config = _partyResources.GetActorActionConfig(actor.ModelId, actor.ModelId + ".ini");
            if (config == null)
                return;
            foreach (string idle in new[] { "z1", "z0", "z01", "z2", "c01" })
            {
                var action = config.ActorActions.FirstOrDefault(action => string.Equals(action.ActionName, idle, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(action.ActionFileName))
                {
                    NativeModel(FileConstants.GetActorFolderVirtualPath(actor.ModelId) + action.ActionFileName, bounds);
                    return;
                }
            }
        }

        private void NativeMessage(string title, string message, Action back)
        {
            NativeBegin(NativeMenuPage.Dialog, title, back, navigation: false);
            DrawNativeMessage(title, message, back);
        }

        private void DrawNativeMessage(string title, string message, Action back)
        {
            NativePanel(new Rect(160, 165, 480, 260));
            _nativeView.Text("Dialog title", title, new Rect(190, 183, 420, 34), 24, NativeLight);
            NativeDialogBody(message, new Rect(190, 231, 420, 118), 20);
            NativeButton("确定", new Rect(340, 367, 120, 40), back);
            NativeComplete();
        }

        private void NativeDialogBody(string message, Rect bounds, int size)
        {
            var text = NativeDescription("Dialog body", bounds, size, out ScrollRect scroll, focusScrollbar: false);
            text.color = NativeLight;
            text.text = message;
            ResizeNativeDescription(text, scroll);
        }

        private void NativeToolbar(NativeMenuPage selected, bool subpage)
        {
            const string folder = @"ui\gamemainui\communal\stpctl\";
#if PAL3
            _nativeView.Picture(folder + "StpBarL.tga", new Rect(0, 543, 256, 57));
            _nativeView.Picture(folder + "StpBarM.tga", new Rect(256, 543, 512, 57));
            _nativeView.Picture(folder + "StpBarR.tga", new Rect(768, 543, 32, 57));
#elif PAL3A
            _nativeView.Picture(folder + "StpBarL.tga", new Rect(0, 536, 64, 64));
            _nativeView.Picture(folder + "StpBarM.tga", new Rect(64, 547, 704, 53), crop: new Rect(0, 0, 98, 53));
            _nativeView.Picture(folder + "StpBarR.tga", new Rect(768, 536, 32, 64));
#endif
            var crafting = ServiceLocator.Instance.Get<CraftingManager>().Capture();
            var tabs = new List<(string Label, string Art, NativeMenuPage Page, bool Enabled)>
            {
                ("状态", "State", NativeMenuPage.Status, true),
                ("物品", "Prop", NativeMenuPage.Inventory, true),
                ("装备", "Equip", NativeMenuPage.Equipment, true),
                ("仙术", "Magic", NativeMenuPage.Skills, true),
                ("队列", "Battle_Array", NativeMenuPage.Formation, true),
            };
#if PAL3
            tabs.Add(("魔剑", "Sword", NativeMenuPage.Sword, crafting.SwordPurifyingEnabled));
            tabs.Add(("降妖谱", "JusticeBook", NativeMenuPage.Catalogue, crafting.JusticeBookEnabled));
#elif PAL3A
            tabs.Add(("任务", "rwts", NativeMenuPage.Tasks, true));
#endif
            tabs.Add(("系统", "System", NativeMenuPage.System, true));
            NativeMenuPage owningTab = selected switch
            {
                NativeMenuPage.Save or NativeMenuPage.Load or NativeMenuPage.Settings => NativeMenuPage.System,
                NativeMenuPage.Crafting => NativeMenuPage.Inventory,
#if PAL3A
                NativeMenuPage.Catalogue => NativeMenuPage.Tasks,
#endif
                _ => selected,
            };
            // A highlighted tab still navigates back from a child page, e.g. crafting or sword details.
            bool atTabRoot = !subpage && (selected == owningTab || selected is NativeMenuPage.Save or NativeMenuPage.Load);
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                bool current = tab.Page == owningTab;
#if PAL3
                var rect = new Rect(38 + 88 * i, 546, 110, 50);
#elif PAL3A
                var rect = new Rect(39 + 98 * i, 547, 121, 53);
#endif
                string art = current ? folder + "Un" + tab.Art + ".tga" : folder + tab.Art;
                if (!tab.Enabled && _nativeView.Art.Contains(folder + "No" + tab.Art + ".tga"))
                    art = folder + "No" + tab.Art + ".tga";
                Action click = current && atTabRoot
                    ? () => PlayNativeUiFeedbackSfx(NativeSfxError)
                    : () => NativeNavigate(tab.Page);
                Button button = NativeButton(tab.Label, rect, click, art, tab.Enabled);
                if (!tab.Enabled)
                {
                    BindNativeDisabledSound(button);
                }
            }
#if PAL3
            NativeButton("返回游戏", new Rect(762, 549, 38, 48), NativeClick(CloseNativeMenu), folder + "Exit");
#elif PAL3A
            NativeButton("返回游戏", new Rect(736, 536, 64, 64), NativeClick(CloseNativeMenu), folder + "Exit");
#endif
            _nativeView.TabRequested = delta =>
            {
                var enabled = tabs.Where(tab => tab.Enabled).ToArray();
                int index = Array.FindIndex(enabled, tab => tab.Page == owningTab);
                NativeNavigate(enabled[(Math.Max(0, index) + enabled.Length + delta) % enabled.Length].Page);
            };
        }

        private void BindNativeDisabledSound(Button button, string sound = NativeSfxError)
        {
            // Original UIButton and UIPushButton report disabled clicks. Locked replay cards use UIButtonEXA and stay silent.
            ((NativeMenuButton)button).DisabledClick = () =>
            {
                if (_nativeView.IsParentInteractive() && button.transform.IsChildOf(_nativeView.Content))
                {
                    PlayNativeUiFeedbackSfx(sound);
                }
            };
        }

        private void NativeNavigate(NativeMenuPage page)
        {
            PlayNativeUiFeedbackSfx(NativeSfxOk);
            var team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId actor = team.FirstOrDefault(candidate => (int)candidate == _nativeActor);
            if (!team.Contains(actor) && team.Count > 0)
                actor = team[0];
            switch (page)
            {
                case NativeMenuPage.Status:
                    ShowNativeParty((int)actor);
                    break;
                case NativeMenuPage.Inventory:
                    ShowNativeInventory();
                    break;
                case NativeMenuPage.Equipment:
                    ShowNativeEquipment(actor);
                    break;
                case NativeMenuPage.Skills:
                    ShowNativeSkills(actor);
                    break;
                case NativeMenuPage.Formation:
                    ShowNativeFormation(actor);
                    break;
                case NativeMenuPage.System:
                    ShowNativeSystem();
                    break;
                default:
                    ShowNativeSpecial(page);
                    break;
            }
        }

        private void CloseNativeMenu()
        {
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Gameplay);
        }

        private void ShowNativeSpecial(NativeMenuPage page)
        {
            _nativeServicePage = page;
            ServiceLocator.Instance.Get<CraftingManager>().ShowNativeMenu(page, () => ShowNativeParty(_nativeActor));
        }
    }
}

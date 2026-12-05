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
    using Data;
    using Dev;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiDetailsSettingsSavePortraitsAndTradeFooter()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            bool enabled = settings.IsDebugInfoEnabled, detailed = settings.IsDebugInfoDetailed;
            int[] devices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                Assert.That(UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude)
                    .Any(rect => rect.name is "TaskInfo" or "TaskInfoBar"), Is.False);
                settings.IsDebugInfoEnabled = true;
                settings.IsDebugInfoDetailed = true;
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                yield return null;
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name.Contains("人物配音")), Is.False);
                Assert.That(settings.IsVoiceOverEnabled, Is.False);
                var info = Get<InformationManager>();
                var debug = (TextMeshProUGUI)Field(info, "_debugInfo");
                Button DebugButton() => View().Selectables.OfType<Button>().Single(button => button.name.StartsWith("调试信息：", StringComparison.Ordinal));
                yield return Activate(DebugButton(), "mouse");
                debug.ForceMeshUpdate();
                Assert.That(settings.IsDebugInfoDetailed, Is.False);
                Assert.That(debug.enabled, Is.True);
                Assert.That(debug.textInfo.lineCount, Is.EqualTo(1));
                Assert.That(debug.text, Does.Contain("fps").And.Not.Contain("CPU:").And.Not.Contain("\n").And.Not.Contain("Hz"));
                Assert.That(debug.text, Does.Contain(Application.platform.ToString()));
                Assert.That(debug.text, Does.Contain(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant()));
#if ENABLE_IL2CPP
                Assert.That(debug.text, Does.Contain("IL2CPP"));
#else
                Assert.That(debug.text, Does.Contain("Mono"));
#endif
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1680, 1428), new Vector2Int(1920, 1080) })
                {
                    Action restoreCompactSize = SetRenderSize(size);
                    try
                    {
                        yield return WaitForRenderSize(size);
                        debug.ForceMeshUpdate();
                        Assert.That(debug.alignment, Is.EqualTo(TextAlignmentOptions.Top));
                        Assert.That(debug.textInfo.lineCount, Is.EqualTo(1));
                        Assert.That(Mathf.Abs(debug.textBounds.center.x), Is.LessThan(1f));
                        yield return CaptureSettingsNativeFrame(size, $"DebugCompact-centered-{size.x}x{size.y}");
                    }
                    finally
                    {
                        restoreCompactSize();
                    }
                }
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                yield return Activate(DebugButton(), "mouse");
                Assert.That(debug.enabled, Is.False);
                Assert.That(debug.text, Is.Empty);
                // Restore through the same preference notifications after the GameView resize probes.
                settings.IsDebugInfoDetailed = true;
                settings.IsDebugInfoEnabled = true;
                yield return null;
                Assert.That(debug.enabled && settings.IsDebugInfoDetailed, Is.True);
                Assert.That(debug.text, Does.Contain("CPU:"));
                Assert.That(debug.alignment, Is.EqualTo(TextAlignmentOptions.TopLeft));
                menu.HideMenu();

                var saves = Get<SaveManager>();
                Assert.That(saves.SaveGameStateToSlot(1), Is.True);
                var store = (SaveSlotStore)Field(saves, "_slots");
                bool Valid(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
                GameSaveSnapshot snapshot = store.Read(1, Valid).Snapshot;
                snapshot.Screenshot = null;
                store.Write(1, snapshot, Valid);
                menu.ShowMenu();
                Call(menu, "ShowNativeSaveSlots", true);
                yield return null;
                Button slot = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_01");
                Assert.That(slot.GetComponentsInChildren<TextMeshProUGUI>().Any(text => text.text == "暂无截图"), Is.True);
                Assert.That(slot.GetComponentsInChildren<RawImage>(), Is.Empty);
                var first = slot.GetComponentsInChildren<Image>().First(image => image.name.StartsWith("PartyPortrait_", StringComparison.Ordinal));
#if PAL3
                Assert.That(first.rectTransform.anchoredPosition.x, Is.EqualTo(104));
#elif PAL3A
                Assert.That(first.rectTransform.anchoredPosition.x, Is.EqualTo(32));
#endif
                yield return CaptureSettingsNativeFrame(new Vector2Int(800, 600), "Ui06-save-missing-photo");
                var offers = Get<GameResourceProvider>().GetGameItemInfos().Values.Where(item => item.Id > 0).Take(30)
                    .Select(item => new MainMenu.NativeTradeOffer
                    {
                        ItemId = (int)item.Id,
                        Name = item.Name,
                        Type = item.Type,
                        UnitPrice = Math.Max(1, (int)item.Price),
                        Owned = 1,
                        MaxQuantity = 99
                    }).ToArray();
                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    ShopName = "商铺",
                    Purchase = true,
                    Money = 100000,
                    Offers = offers,
                    SelectedItemId = offers[0].ItemId,
                    Quantity = 1,
                    SelectItem = _ => { },
                    SetQuantity = _ => { },
                    CommitSingle = (_, _) => { },
                    Back = () => menu.HideMenu(),
                });
                yield return null;
                var scroll = View().Content.GetComponentsInChildren<ScrollRect>().Single(item => item.name == "Trade offers");
                RectTransform rect = (RectTransform)scroll.transform;
                Assert.That(-rect.anchoredPosition.y + rect.rect.height, Is.LessThan(390),
                    "Scrollable rows and arrows must end above the native list's decorative footer.");
                scroll.verticalNormalizedPosition = 0;
                yield return null;
                yield return CaptureSettingsNativeFrame(new Vector2Int(800, 600), "Ui06-trade-footer");
            }
            finally
            {
                settings.IsDebugInfoEnabled = enabled;
                settings.IsDebugInfoDetailed = detailed;
                menu.HideMenu();
                restoreSize();
                foreach (InputDevice device in InputSystem.devices.ToArray())
                    if (!device.native && !devices.Contains(device.deviceId))
                        InputSystem.RemoveDevice(device);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TitleMouseHoverRetiresKeyboardSelection()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            int[] devices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            try
            {
                menu.ShowMenu();
                Call(menu, "ShowNativeTitle");
                yield return null;
                Button first = ButtonFor("新的故事");
#if PAL3
                Button other = ButtonFor("把臂同游");
#elif PAL3A
                Button other = ButtonFor("游戏信息");
#endif
                var mouse = InputSystem.AddDevice<Mouse>();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
                // Change the actual active device too: a synthetic notification alone
                // leaves InputManager on this mouse and suppresses its next device-change event.
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.DownArrow));
                yield return null;
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                yield return null;
                View().Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                EventSystem.current.SetSelectedGameObject(first.gameObject);
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(first.gameObject));
                Vector2 HoverPoint(Button target)
                {
                    var targetRect = (RectTransform)target.transform;
                    foreach (float x in new[] { .2f, .4f, .6f, .8f })
                        foreach (float y in new[] { .2f, .4f, .6f, .8f })
                        {
                            Vector2 candidate = RectTransformUtility.WorldToScreenPoint(null, targetRect.TransformPoint(
                                targetRect.rect.min + Vector2.Scale(targetRect.rect.size, new Vector2(x, y))));
                            var hits = new System.Collections.Generic.List<RaycastResult>();
                            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = candidate }, hits);
                            if (hits.Count > 0 && hits[0].gameObject == target.gameObject)
                                return candidate;
                        }
                    throw new InvalidOperationException("No hoverable point for " + target.name);
                }
                InputSystem.QueueStateEvent(mouse, new MouseState { position = HoverPoint(first) });
                yield return null;
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(first.gameObject),
                    "Moving onto the same selected control must preserve its preview owner.");
                Vector2 point = HoverPoint(other);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
                Image image = first.GetComponent<Image>();
                Assert.That(image.overrideSprite, Is.SameAs(image.sprite), "Previous keyboard-selected artwork must return to normal.");
                View().Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(other.gameObject));
                View().HandleMouseHover(first.GetComponent<NativeMenuControl>(), new PointerEventData(EventSystem.current)
                {
                    pointerId = -1,
                    delta = Vector2.one,
                });
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(other.gameObject),
                    "A queued mouse move must preserve focus after a newer keyboard action.");
                Capture(View(), "Ui06-title-mouse-priority");
            }
            finally
            {
                menu.HideMenu();
                foreach (InputDevice device in InputSystem.devices.ToArray())
                    if (!device.native && !devices.Contains(device.deviceId))
                        InputSystem.RemoveDevice(device);
            }
        }
    }
}

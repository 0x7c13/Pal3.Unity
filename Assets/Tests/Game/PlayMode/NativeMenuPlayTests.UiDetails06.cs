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
        private static IEnumerator CaptureCompactDebugFrame(TextMeshProUGUI debug, Vector2Int size, string name)
        {
            if (!Application.isBatchMode)
            {
                yield return CaptureSettingsNativeFrame(size, name);
                yield break;
            }
            // The debug HUD has its own overlay canvas, separate from the menu canvas.
            Canvas canvas = debug.GetComponentInParent<Canvas>();
            RenderMode mode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            float distance = canvas.planeDistance;
            Camera camera = Camera.main;
            int mask = camera.cullingMask;
            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                camera.cullingMask |= 1 << canvas.gameObject.layer;
                Canvas.ForceUpdateCanvases();
                debug.ForceMeshUpdate();
                Capture(View(), name);
            }
            finally
            {
                canvas.renderMode = mode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = distance;
                camera.cullingMask = mask;
            }
        }

        private static Rect GetScreenRect(RectTransform rectTransform)
        {
            Canvas canvas = rectTransform.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            Vector3[] corners = new Vector3[4];
            rectTransform.GetWorldCorners(corners);
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect GetTextScreenRect(TextMeshProUGUI text)
        {
            Canvas canvas = text.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            Bounds bounds = text.textBounds;
            Vector3[] localCorners =
            {
                new(bounds.min.x, bounds.min.y, 0f),
                new(bounds.min.x, bounds.max.y, 0f),
                new(bounds.max.x, bounds.max.y, 0f),
                new(bounds.max.x, bounds.min.y, 0f),
            };
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                Vector3 world = text.rectTransform.TransformPoint(localCorners[i]);
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, world);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiDetailsSettingsSavePortraitsAndTradeFooter()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            bool enabled = settings.IsDebugInfoEnabled, detailed = settings.IsDebugInfoDetailed;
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
                yield return Activate(ButtonFor("游戏"), "mouse");
                if (View().Selectables.OfType<Button>().Any(button => button.name == "进阶信息：展开"))
                    yield return Activate(ButtonFor("进阶信息：展开"), "mouse");
                IEnumerator SelectDebug(string label)
                {
                    Button button = View().Selectables.OfType<Button>().Single(b => b.name.StartsWith("运行信息显示：", StringComparison.Ordinal));
                    yield return Activate(button, "mouse");
                    yield return Activate(ButtonFor(label), "mouse");
                }
                yield return SelectDebug("简洁");
                debug.ForceMeshUpdate();
                Assert.That(settings.IsDebugInfoDetailed, Is.False);
                Assert.That(debug.enabled, Is.True);
                Assert.That(debug.textInfo.lineCount, Is.EqualTo(1));
                Assert.That(debug.text, Does.Contain("fps").And.Not.Contain("CPU:").And.Not.Contain("\n").And.Not.Contain("Hz"));
                Assert.That(debug.text, Does.Contain("Q群：252315306").And.Contain("柒才@B站").And.Not.Contain("讨论"));
                Assert.That(debug.text, Does.Contain(Application.platform.ToString()));
                Assert.That(debug.text, Does.Contain(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant()));
#if ENABLE_IL2CPP
                Assert.That(debug.text, Does.Contain("IL2CPP"));
#else
                Assert.That(debug.text, Does.Contain("Mono"));
#endif
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1680, 1428), new Vector2Int(1920, 1080), new Vector2Int(2400, 1080) })
                {
                    Action restoreCompactSize = SetRenderSize(size);
                    try
                    {
                        yield return WaitForRenderSize(size);
                        Canvas.ForceUpdateCanvases();
                        debug.ForceMeshUpdate();
                        Assert.That(debug.alignment, Is.EqualTo(TextAlignmentOptions.Top));
                        Assert.That(debug.textInfo.lineCount, Is.EqualTo(1));
                        Assert.That(debug.isTextOverflowing, Is.False, "Compact contact information must fit the screen.");
                        Assert.That(debug.textBounds.size.x, Is.LessThanOrEqualTo(debug.rectTransform.rect.width + 1));
                        Assert.That(Mathf.Abs(debug.textBounds.center.x), Is.LessThan(1f));

                        Rect debugScreen = GetTextScreenRect(debug);
                        Assert.That(debugScreen.xMin, Is.GreaterThanOrEqualTo(0f));
                        Assert.That(debugScreen.xMax, Is.LessThanOrEqualTo(size.x));
                        foreach (string hudName in new[] { "timemoney", "Money", "Play time" })
                        {
                            RectTransform hudRect = View().Content.Find(hudName) as RectTransform;
                            Assert.That(hudRect, Is.Not.Null, $"Native menu {hudName} HUD must remain visible at {size.x}x{size.y}.");
                            Rect hudScreen = GetScreenRect(hudRect);
                            Assert.That(debugScreen.Overlaps(hudScreen), Is.False,
                                $"Compact debug overlay {debugScreen} must not overlap native {hudName} HUD {hudScreen} at {size.x}x{size.y}.");
                        }

                        yield return CaptureCompactDebugFrame(debug, size, $"F14-compact-debug-{size.x}x{size.y}");
                    }
                    finally
                    {
                        restoreCompactSize();
                    }
                    // Apply the pending restore before the next probe captures its previous size.
                    yield return null;
                    yield return null;
                }
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                yield return SelectDebug("关闭");
                Assert.That(debug.enabled, Is.False);
                Assert.That(debug.text, Is.Empty);
                // Restore through the same preference notifications after the GameView resize probes.
                settings.IsDebugInfoDetailed = true;
                settings.IsDebugInfoEnabled = true;
                yield return null;
                Assert.That(debug.enabled && settings.IsDebugInfoDetailed, Is.True);
                Assert.That(debug.text, Does.Contain("CPU:"));
                Assert.That(debug.alignment, Is.EqualTo(TextAlignmentOptions.TopLeft));
                Assert.That(debug.rectTransform.offsetMax.x, Is.EqualTo(0f).Within(0.5f));
                menu.HideMenu();
                settings.IsDebugInfoDetailed = false;
                yield return null;
                Canvas.ForceUpdateCanvases();
                debug.ForceMeshUpdate();
                Assert.That(debug.rectTransform.offsetMax.x, Is.EqualTo(0f).Within(0.5f),
                    "Closing the native menu must restore full-width compact debug bounds.");
                Assert.That(Mathf.Abs(GetTextScreenRect(debug).center.x - Screen.width * 0.5f), Is.LessThan(2f),
                    "Compact debug overlay must return to full-screen horizontal center when the menu closes.");
                settings.IsDebugInfoDetailed = true;

                var saves = Get<SaveManager>();
                Assert.That(saves.SaveGameStateToSlot(1), Is.True);
                var store = (SaveSlotStore)Field(saves, "_slots");
                bool Valid(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
                GameSaveSnapshot snapshot = store.Read(1, Valid).Snapshot;
                snapshot.Screenshot = null;
                store.Write(1, snapshot, Valid);
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 0);
                yield return null;
                yield return WaitForSaveRows();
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
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleButtonsFitTheSixPaintedSlots()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ShowNativeTitle");
                yield return null;
                Capture(View(), "Title-slots");

                // Centers of the six ornaments on the 800x600 ditu background.
                foreach (var (label, x, y) in new[]
                {
                    ("新的故事", 277, 98), ("旧的回忆", 517, 97),
                    ("前尘听梦", 150, 298), ("游戏信息", 644, 300),
                    ("仙剑图目", 277, 508), ("离开游戏", 519, 506),
                })
                {
                    var button = ButtonFor(label);
                    var rect = (RectTransform)button.transform;
                    var center = rect.anchoredPosition + rect.rect.center;
                    Assert.That(center.x, Is.EqualTo(x).Within(1), label);
                    Assert.That(-center.y, Is.EqualTo(y).Within(1), label);
                    Assert.That(rect.rect.size, Is.EqualTo(button.image.sprite.rect.size), label);
                    TitleHoverPoint(button);
                }
            }
            finally
            {
                menu.HideMenu();
            }
        }
#endif

        private static Vector2 TitleHoverPoint(Button target)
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

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator ReturningToTitleSubmitsTheButtonUnderTheStationaryMouse()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            try
            {
                menu.GetType().GetField("_isInInitView", Members).SetValue(menu, true);
                menu.ShowMenu();
                Call(menu, "ShowNativeTitle");
                yield return null;
                var mouse = CreateTestDevice<Mouse>();
                var pad = CreateTestDevice<Gamepad>();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
                Vector2 point = TitleHoverPoint(ButtonFor("旧的回忆"));
                foreach (ushort buttons in new ushort[] { 0, 1, 0 })
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = buttons });
                    yield return null;
                }
                yield return WaitForSaveRows();
                Assert.That(View().Title, Is.EqualTo("读取进度").Or.EqualTo("自动存档"));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 2 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                Button load = ButtonFor("旧的回忆");
                var image = (Image)load.targetGraphic;
                string invoked = null;
                foreach (Button b in View().Selectables.OfType<Button>())
                {
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => invoked = b.name);
                }
                Assert.That(image.overrideSprite, Is.Not.SameAs(image.sprite));
                Assert.That(image.overrideSprite, Is.SameAs(load.spriteState.highlightedSprite));
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(invoked, Is.EqualTo(load.name));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TitleMouseHoverRetiresKeyboardSelection()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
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
                var mouse = CreateTestDevice<Mouse>();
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
                InputSystem.QueueStateEvent(mouse, new MouseState { position = TitleHoverPoint(first) });
                yield return null;
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(first.gameObject),
                    "Moving onto the same selected control must preserve its preview owner.");
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.DownArrow));
                yield return null;
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                yield return null;
                Button next = EventSystem.current.currentSelectedGameObject.GetComponent<Button>();
                Assert.That(next, Is.Not.SameAs(first));
                Image parked = (Image)first.targetGraphic;
                Assert.That(parked.overrideSprite, Is.SameAs(parked.sprite));
                Assert.That(((Image)next.targetGraphic).overrideSprite, Is.SameAs(next.spriteState.selectedSprite));
                EventSystem.current.SetSelectedGameObject(first.gameObject);
                Vector2 point = TitleHoverPoint(other);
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
            }
        }
    }
}

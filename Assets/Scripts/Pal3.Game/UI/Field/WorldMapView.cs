// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using State;
    using GameSystems.WorldMap;
    using Input;
    using Settings;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed class WorldMapView : MenuPage
    {
        private sealed class Landmark : VisualElement
        {
            internal ITexture2D Pixels;

            public override bool ContainsPoint(Vector2 p) => Pixels != null && base.ContainsPoint(p) &&
                Pixels.GetPixel((int)p.x, (int)layout.height - 1 - (int)p.y).a >= 6 / 255f;
        }

        private readonly Dictionary<int, Landmark> _buttons = new();
        private readonly List<ITexture2D> _textures = new();
        private readonly Dictionary<string, ITexture2D[]> _frames = new();
        private readonly WorldMapFlight _flight = new();
        private ITextureResourceProvider _art;
        private Dictionary<int, int> _states;
        private HashSet<int> _newRegions;
        private Action<int> _select;
        private Action<int> _arrive;
        private Action _close;
        private Action _confirm;
        private VisualElement _viewport;
        private VisualElement _map;
        private VisualElement _dialog;
        private VisualElement _yes;
        private VisualElement _no;
        private VisualElement _go;
        private Image _spirit;
        private Label _caption;
        private Label _tag;
        private VisualElement _ring;
        private Rect _safe;
        private Vector2 _size;
        private Vector2 _offset;
        private float _zoom;
        private float _elapsed;
        private float _blinkElapsed;
        private int _initial;
        private int _focus;
        private bool _positive;
        private int _revealedFrame = -1;
        private MenuPrompts _hints;
        private bool _traditional;
        private string _message;

#if PAL3A
        private double _dialogElapsed;

        internal bool IsDialogInputLocked => HasDialog && (float)_dialogElapsed < .601f;
#elif PAL3
        internal bool IsDialogInputLocked => false;
#endif
        internal bool IsFlying => _flight.IsFlying;
        internal bool HasDialog => _dialog != null;
        protected override bool HorizontalNavigation => true;
        protected override bool UsesRightStick => true;

        internal static WorldMapView Create(InputManager input, GameResourceProvider resources,
            Dictionary<int, int> states, HashSet<int> newRegions, string city, Action<int> select, Action<int> arrive, Action close) =>
            Open<WorldMapView>(null, "Library", input, ServiceLocator.GetExisting<GameSettings>()?.InputPrompts ?? default,
                CanAcceptInput, v =>
                {
                    v._traditional = resources.Codepage == 950;
                    v._art = resources.CreateTextureResourceProvider(FileConstants.UIFolderVirtualPath + "BigMap\\", useCache: false, usage: TextureUsage.Sprite);
                    v._states = states;
                    v._newRegions = newRegions;
                    v._select = select;
                    v._arrive = arrive;
                    v._close = close;
                    v._focus = v._initial = WorldMapDefinition.FindCity(city);
                    v.Build();
                });

        private static bool CanAcceptInput()
        {
            GameStateManager state = ServiceLocator.GetExisting<GameStateManager>();
            return state == null || !state.IsDebugging && state.GetCurrentState() == GameState.UI;
        }

        private ITexture2D LoadArt(string name)
        {
            ITexture2D texture = _art.GetTexture(name) ?? throw new InvalidOperationException("Missing world map texture: " + name);
            texture.SetWrapMode(Engine.Core.Abstraction.WrapMode.Clamp);
            _textures.Add(texture);
            return texture;
        }

        private void Build()
        {
#if PAL3
            InitPage(false);
#elif PAL3A
            InitPage(true);
#endif
            GetComponent<UIDocument>().panelSettings.sortingOrder = 50;
            var landscape = Root.Q<Image>("landscape");
#if PAL3
            landscape.image = Load<Texture2D>("UI/Options/Tower");
#elif PAL3A
            landscape.image = Load<Texture2D>("UI/Options/Spring");
#endif
            landscape.style.opacity = .58f;
            landscape.scaleMode = ScaleMode.ScaleAndCrop;
            _map = Box(_page, new Rect(Vector2.zero, WorldMapDefinition.MapSize));
            _map.style.transformOrigin = new TransformOrigin(0, 0);
#if PAL3
            for (int i = 0; i < 24; i++)
                Picture(_map, new Rect(i % 6 * 256, i / 6 * 256, 256, 256), LoadArt($"Map\\BigMap{i}.tga"));
#elif PAL3A
            Picture(_map, new Rect(0, 0, 800, 600), LoadArt("Map\\dadituditu-x.tga"));
#endif
            foreach (var region in WorldMapDefinition.Regions)
            {
                if (region.Texture == null)
                    continue;
                var mark = Add(_map, new Landmark { name = WorldMapConstants.WorldMapRegions[region.Id] }, region.Bounds);
                mark.pickingMode = PickingMode.Position;
                mark.userData = region.Id;
                _buttons.Add(region.Id, mark);
            }
            foreach (string d in new[] { "LU", "RU", "LD", "RD" })
                _frames[d] = new[] { LoadArt($"Spirit_{d}0.tga"), LoadArt($"Spirit_{d}1.tga") };
            _spirit = Picture(_map, new Rect(0, 0, 64, 64), _frames["LU"][0]);
            _flight.Place(_initial);
            LayoutPage();
        }

        private static Image Picture(VisualElement parent, Rect r, ITexture2D t) =>
            Add(parent, new Image
            {
                image = t.NativeObject as Texture,
                scaleMode = ScaleMode.StretchToFill,
                uv = new Rect(0, 0, r.width / t.Width, r.height / t.Height)
            }, r);

        private VisualElement Button(VisualElement parent, Rect r, string label, string id)
        {
            var button = HitBox(parent, r, id);
            button.AddToClassList("tool");
            Text(button, label, new Rect(0, 0, r.width, r.height), 1, null, TextAnchor.MiddleCenter);
            return button;
        }

        private void LayoutPage()
        {
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _unit = Mathf.Max(14, Mathf.Min(_safe.width / 54, _safe.height / 36));
            float u = _unit, x = _safe.x + .06f * _safe.width, y = _safe.y + .12f * _safe.height, w = _safe.width * .88f, h = _safe.height * .76f;
            _map.RemoveFromHierarchy();
            _page.Clear();
            BackButton(new Rect(x, 0, w, h), 2.25f * u, y - 1.7f * u, "back");
            Text(_page, T("御剑飞行", "御劍飛行"), new Rect(x + 3 * u, y - 3 * u, 10 * u, 2.6f * u), 1.36f);
            if (_initial >= 0)
                Text(_page, "所在  " + RegionName(_initial), new Rect(x + w / 2, y - 3 * u, w / 2, 2.6f * u), 1, "muted", TextAnchor.MiddleRight);
            Box(_page, new Rect(x, y, w, 1), "line");
            Box(_page, new Rect(x, y + h, w, 1), "line");
            float height = h - 2.4f * u;
            float width = Mathf.Min(w, height * WorldMapDefinition.MapSize.x / 600);
            _zoom = Mathf.Max(width / WorldMapDefinition.MapSize.x, height / 600);
            _size = new Vector2(width, height) / _zoom;
            _viewport = HitBox(_page, new Rect(x + (w - width) / 2, y + 1.2f * u, width, height), "pan", style: null);
            _viewport.style.overflow = Overflow.Hidden;
            _viewport.Add(_map);
            _map.style.scale = new Scale(new Vector3(_zoom, _zoom, 1));
            _ring = Box(_viewport, default);
            _ring.generateVisualContent += c =>
            {
                var p = c.painter2D;
                p.strokeColor = new Color(1, .87f, .55f);
                p.lineWidth = Mathf.Max(2, u * .11f);
                p.BeginPath();
                p.Arc(Vector2.one * u, .9f * u, 0, 360);
                p.Stroke();
            };
            _tag = Text(_viewport, "", default, .91f, "gold", TextAnchor.MiddleCenter);
            _tag.style.backgroundColor = new Color(.04f, .07f, .12f, .88f);
            Box(_viewport, new Rect(0, 0, width, height)).generateVisualContent += DrawCorners;
            _left = Text(_page, _left?.text ?? "", new Rect(x, y + h, w * .55f, 3.7f * u), .87f, "muted");
            OnPrompts(_hints);
            _caption = Text(_page, "", new Rect(x + w * .55f, y + h, w * .45f - 7 * u, 3.7f * u), 1, "gold", TextAnchor.MiddleRight);
            _go = Button(_page, new Rect(x + w - 6 * u, y + h + .64f * u, 6 * u, 2.4f * u), "前往", "go");
            Refresh();
            if (HasDialog)
                DrawDialog();
        }

        private bool Enabled(int id) => _buttons.ContainsKey(id) && _states.GetValueOrDefault(id) > 0;

        internal void Refresh()
        {
            foreach (var (id, button) in _buttons)
            {
                bool visible = Enabled(id);
                if (visible && button.Pixels == null)
                {
                    var region = WorldMapDefinition.Regions[id];
                    button.Pixels = LoadArt("Element\\" + region.Texture);
                    Picture(button, new Rect(Vector2.zero, region.Bounds.size), button.Pixels);
                }
                button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!Enabled(_focus))
                _focus = _buttons.Keys.Where(Enabled).DefaultIfEmpty(-1).First();
            _go.style.display = _focus >= 0 && !IsFlying ? DisplayStyle.Flex : DisplayStyle.None;
            Feedback.Select(_go, true, "selected");
            _caption.text = _focus < 0 ? "" : RegionName(_focus);
            _tag.text = _caption.text;
            RestoreNavigationFocus();
        }

        internal void RestoreNavigationFocus()
        {
            if (_focus >= 0)
            {
                if (!_ring.visible)
                    _revealedFrame = Time.frameCount;
                Reveal(WorldMapDefinition.Regions[_focus].Point);
            }
            else
                Pan(Vector2.zero);
        }

        private void Reveal(Vector2 point)
        {
            var margin = Vector2.one * 76;
            Pan(point - Vector2.Max(_offset + margin, Vector2.Min(point, _offset + _size - margin)));
        }

        internal void Pan(Vector2 delta)
        {
            _offset = Vector2.Max(Vector2.zero, Vector2.Min(_offset + delta, WorldMapDefinition.MapSize - _size));
            _map.style.translate = new Translate(-_offset.x * _zoom, -_offset.y * _zoom);
            bool visible = _focus >= 0 && !IsFlying && new Rect(_offset, _size).Contains(WorldMapDefinition.Regions[_focus].Point);
            _ring.visible = _tag.visible = visible;
            if (!visible)
                return;
            Vector2 p = (WorldMapDefinition.Regions[_focus].Point - _offset) * _zoom;
            float u = _unit;
            PlaceMoving(_ring, p.x - u, p.y - u, 2 * u, 2 * u);
            float w = (_caption.text.Length + 1.5f) * u;
            PlaceMoving(_tag, Mathf.Clamp(p.x - w / 2, 0, _size.x * _zoom - w), p.y + 3 * u > _size.y * _zoom ? p.y - 2.9f * u : p.y + 1.12f * u, w, 1.65f * u);
        }

        internal void FocusRegion(int id, bool reveal)
        {
            if (!Enabled(id) || HasDialog || IsFlying)
                return;
            if (_focus != id)
                Feedback.Play(_buttons[id]);
            _focus = id;
            _tag.text = _caption.text = RegionName(id);
            if (reveal)
                RestoreNavigationFocus();
            else
                Pan(Vector2.zero);
        }

        internal void BeginFlight(int region)
        {
            DismissDialog();
            _flight.Begin(region);
            Refresh();
        }

        internal bool DismissDialog()
        {
            if (!HasDialog)
                return false;
            _dialog.RemoveFromHierarchy();
            _dialog = null;
            _confirm = null;
            ResetInput();
            return true;
        }

        internal bool CancelDialog()
        {
            if (!HasDialog)
                return false;
            if (IsDialogInputLocked)
                return true;
            UiSound.Play(UiCue.Back);
            return DismissDialog();
        }

        internal void ShowDialog(string message, Action confirm = null)
        {
            UiSound.Play(confirm != null ? UiCue.Open : UiCue.Deny);
            _message = message;
            _confirm = confirm;
#if PAL3A
            _dialogElapsed = -1;
#endif
            _positive = false;
            ResetInput();
            DrawDialog();
        }

        private void DrawDialog()
        {
            _dialog?.RemoveFromHierarchy();
            _dialog = HitBox(_page, new Rect(0, 0, Screen.width, Screen.height), "scrim", style: null);
            _dialog.style.backgroundColor = new Color(0, 0, 0, .58f);
            float u = _unit, w = Mathf.Min(24 * u, _safe.width * .86f);
            var panel = Box(_dialog, new Rect(_safe.center.x - w / 2, _safe.center.y - 5 * u, w, 10 * u));
            panel.style.backgroundColor = Root.ClassListContains("rose") ? new Color(.17f, .07f, .13f, .97f) : new Color(.06f, .1f, .16f, .97f);
            panel.generateVisualContent += DrawCorners;
            Text(panel, _message, new Rect(u, u, w - 2 * u, 4 * u), 1.15f, "gold", TextAnchor.MiddleCenter);
            _yes = _confirm == null ? null : Button(panel, new Rect(w / 2 - 9 * u, 6 * u, 8.5f * u, 2.55f * u), "前往", "yes");
            _no = Button(panel, new Rect(w / 2 + (_yes == null ? -4.25f : .5f) * u, 6 * u, 8.5f * u, 2.55f * u), _yes == null ? "知道了" : "取消", "no");
            Highlight();
        }

        private void Highlight()
        {
            Feedback.Select(_yes, _positive, "selected");
            Feedback.Select(_no, !_positive, "selected");
        }

        protected override bool AcceptsPointer(VisualElement t) => !IsFlying && !IsDialogInputLocked && t.userData != null &&
            (!HasDialog || t == _yes || t == _no);

        protected override bool InterruptsTouch(VisualElement target, Vector2 position) =>
            HasDialog && _yes != null && (target == _yes ? _no : _yes).worldBound.Contains(position);

        protected override bool CanDrag(VisualElement t) => t == _viewport || t is Landmark;

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position) =>
            Pan((PreviousDragPosition - position) / _zoom);

        private string T(string simplified, string traditional) => _traditional ? traditional : simplified;

        internal string RegionName(int id)
        {
            string name = WorldMapConstants.WorldMapRegions[id];
            if (!_traditional)
                return name;
            return name switch
            {
                "安宁村" => "安寧村",
                "宾化" => "賓化",
                "冰风谷" => "冰風谷",
                "船长江" => "船長江",
                "德阳" => "德陽",
                "古城镇" => "古城鎮",
                "鬼界外围" => "鬼界外圍",
                "黄泉路" => "黃泉路",
                "剑冢" => "劍塚",
                "九顶山" => "九頂山",
                "九龙坡" => "九龍坡",
                "蛮州" => "蠻州",
                "蓬莱" => "蓬萊",
                "蓬莱迷宫" => "蓬萊迷宮",
                "霹雳堂" => "霹靂堂",
                "熔岩地狱" => "熔岩地獄",
                "神界天门" => "神界天門",
                "神树" => "神樹",
                "锁妖塔" => "鎖妖塔",
                "雪岭镇" => "雪嶺鎮",
                "镇江" => "鎮江",
                "登云麓" => "登雲麓",
                "绿萝嶂" => "綠蘿嶂",
                "绿萝山" => "綠蘿山",
                "里蜀山" => "裡蜀山",
                "胜州" => "勝州",
                "纳林河源" => "納林河源",
                _ => name
            };
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _hints = prompts;
            if (prompts.JoystickHints)
            {
                _left.text = T("摇杆  选择地点", "搖桿  選擇地點") + "    1  前往";
                return;
            }
            if (WorldMapDefinition.MapSize == _size)
            {
                _left.text = prompts.Mode is MenuDevice.Touch or MenuDevice.Pointer ? T("点选地点", "點選地點") : T("方向键  选择地点", "方向鍵  選擇地點");
                return;
            }
            _left.text = prompts.Mode switch
            {
                MenuDevice.Touch => T("拖动地图   ·   点选地点", "拖動地圖   ·   點選地點"),
                MenuDevice.Gamepad => T("方向键  选择地点    右摇杆  移动地图", "方向鍵  選擇地點    右搖桿  移動地圖"),
                _ => T("方向键  选择地点    WASD / 拖动  移动地图", "方向鍵  選擇地點    WASD / 拖動  移動地圖")
            };
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (IsFlying || IsDialogInputLocked)
            {
                SuppressDefaultSound();
                return;
            }
            var id = target?.userData;
            if (HasDialog)
            {
                if (command == MenuCommand.Back)
                    CancelDialog();
                else if (command == MenuCommand.Confirm)
                {
                    if (target == null ? _positive : target == _yes)
                    {
                        UiSound.Play(UiCue.Confirm);
                        _confirm?.Invoke();
                    }
                    else
                        CancelDialog();
                }
                else
                {
                    if (command == MenuCommand.Point)
                        _positive = target == _yes;
                    else if (_yes != null && command is MenuCommand.Previous or MenuCommand.Next or MenuCommand.Left or MenuCommand.Right)
                        _positive = !_positive;
                    Highlight();
                }
                return;
            }
            if (command == MenuCommand.Point)
            {
                if (!PointerPressed && id is int region && region != _focus)
                    FocusRegion(region, false);
                return;
            }
            if (command == MenuCommand.Back || id is "back")
            {
                _close();
                return;
            }
            if (command == MenuCommand.Confirm)
            {
                if (target == null && _focus >= 0 && (!_ring.visible || _revealedFrame == Time.frameCount))
                {
                    RestoreNavigationFocus();
                    SuppressDefaultSound();
                    return;
                }
                if (id is int selected)
                    FocusRegion(selected, false);
                if (_focus >= 0 && id is not "pan")
                {
                    RestoreNavigationFocus();
                    _select(_focus);
                }
                else
                    SuppressDefaultSound();
                return;
            }
            if (_focus >= 0 && command is MenuCommand.Previous or MenuCommand.Next or MenuCommand.Left or MenuCommand.Right)
            {
                var d = command switch
                {
                    MenuCommand.Left => Vector2.left,
                    MenuCommand.Right => Vector2.right,
                    MenuCommand.Previous => Vector2.down,
                    _ => Vector2.up
                };
                FocusRegion(WorldMapDefinition.Neighbor(_focus, d, Enabled), true);
            }
        }

        protected override void OnFrame() => Tick(Time.unscaledDeltaTime);

        internal void Tick(float delta)
        {
            if (!isActiveAndEnabled)
                return;
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
                LayoutPage();
            _elapsed += delta;
#if PAL3A
            if (IsDialogInputLocked)
                _dialogElapsed = _dialogElapsed < 0 ? 0 : _dialogElapsed + delta;
#endif
            if (Interactive && !HasDialog && !IsFlying && !PointerPressed && _size != WorldMapDefinition.MapSize)
            {
                var pad = Gamepad.current;
                var pan = pad?.rightStick.ReadValue() ?? Vector2.zero;
                pan.y = -pan.y;
                if (pan != Vector2.zero)
                    ChangeDevice(pad);
                else if (Keyboard.current is { enabled: true } keys)
                {
                    pan = new Vector2(keys.dKey.ReadValue() - keys.aKey.ReadValue(), keys.sKey.ReadValue() - keys.wKey.ReadValue());
                    if (pan != Vector2.zero)
                        ChangeDevice(keys);
                }
                if (UsingMouse && Mouse.current is { enabled: true } mouse)
                {
                    var point = mouse.position.ReadValue();
                    point.y = Screen.height - point.y;
                    Rect bounds = _viewport.worldBound;
                    if (bounds.Contains(point))
                    {
                        float edge = 20 * _zoom;
                        pan.x += point.x < bounds.xMin + edge ? -1 : point.x > bounds.xMax - edge ? 1 : 0;
                        pan.y += point.y < bounds.yMin + edge ? -1 : point.y > bounds.yMax - edge ? 1 : 0;
                    }
                }
                if (pan.sqrMagnitude > 0)
                    Pan(pan * (delta * 240));
            }
            bool arrived = _flight.Step(delta);
            _spirit.image = _frames[_flight.Direction][(int)(_elapsed * WorldMapFlight.FramesPerSecond) % 2].NativeObject as Texture;
            _spirit.style.translate = new Translate(_flight.Position.x, _flight.Position.y);
            if (IsFlying)
                Reveal(_flight.Position + Vector2.one * 32);
            // UIBigMap::UpdateAlpha (PAL3A 0x44F21C) runs two rises and one fall, ten alpha units
            // per update. Keep the existing 60 Hz UI rate independent of rendering.
            if (_newRegions.Count > 0)
            {
                if (!HasDialog)
                    _blinkElapsed += delta;
                int step = Mathf.FloorToInt(_blinkElapsed * 60);
                float blink = step >= 78 ? 1 : Mathf.Clamp01((step is >= 26 and < 52 ? 255 - (step - 26) * 10 : step % 52 * 10) / 255f);
                foreach (int id in _newRegions)
                    if (_buttons.TryGetValue(id, out var button))
                        button.style.opacity = blink;
                if (step >= 78)
                    _newRegions.Clear();
            }
            if (arrived)
                _arrive(_flight.Destination);
        }

        internal void RestartRegionBlink() => _blinkElapsed = 0;

        protected override void ReleaseResources()
        {
            _flight.Cancel();
            _confirm = null;
            foreach (var t in _textures)
                t.Destroy();
            _textures.Clear();
        }
    }
}

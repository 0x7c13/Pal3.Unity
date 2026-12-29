// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using System.Collections;
    using System.Threading.Tasks;
    using Field;
    using Input;
    using Settings;
    using Rendering;
    using Scene;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed class PanoramaScreen : MenuPage
    {
        // Borrow the active scene textures. Every layer uses the player's position as its grid origin.
        internal readonly struct Layer
        {
            internal readonly Texture Texture;
            internal readonly Rect Grid;
            internal readonly Rect Visible;

            internal Layer(Texture texture, Rect grid, Rect visible)
            {
                Texture = texture;
                Grid = grid;
                Visible = visible;
            }
        }

        private Layer[] _layers;
        private Action _back;
        private string _title;
        private bool _traditional;
        private float _yaw;
        private Vector3 _position;
        private Rect _safe;
        private RenderTexture _aerial;
        private Rect _area;
        private Rect _visible;
        private VisualElement _chart;
        private VisualElement _terrain;
        private Label _loading;
        private VisualElement _marker;
        private VisualElement _glow;
        private VisualElement _pulse;
        private float _shownAt;
        private VisualElement _minus;
        private VisualElement _plus;
        private Label _toggle;
        private Label _hint;
        private Label _ratio;
        private MenuPrompts _prompts;
        private int _percent;
        private float _fit;
        private float _maxZoom;
        private float _zoom = 1;
        private Vector2 _center;
        private Vector2 _midpoint;
        private float _pinch;

        protected override bool AcceptsNavigation => false;
        protected override bool HorizontalNavigation => true;

        internal static PanoramaScreen Create(Transform parent, InputManager input, InputPromptStyle prompts,
            Func<bool> enabled, bool rose, bool traditional, string title, Func<Task<Layer[]>> buildLayers, Vector3 position, float yaw, Action back) =>
            Open<PanoramaScreen>(parent, "Library", input, prompts, enabled, screen =>
            {
                screen._title = title;
                screen._yaw = yaw;
                screen._traditional = traditional;
                screen._back = back;
                screen.InitPage(rose);
                screen._position = position;
                screen.Layout();
                screen.StartCoroutine(screen.LoadMap(buildLayers));
            });

        private const string PanoramaShader = "Shaders/Pal3Panorama";

        private IEnumerator LoadMap(Func<Task<Layer[]>> buildLayers)
        {
            // Present the page before touching terrain. Closing the page disables its host and stops this coroutine.
            yield return null;
            var shader = UnityEngine.Resources.LoadAsync<Shader>(PanoramaShader);
            var layers = buildLayers();
            yield return shader;
            while (!layers.IsCompleted || !Interactive)
                yield return null;
            if (layers.IsFaulted)
            {
                Debug.LogException(layers.Exception);
                _loading.text = _traditional ? "地圖載入失敗" : "地图加载失败";
                yield break;
            }

            _layers = layers.Result;
            Capture(shader.asset as Shader);
            _loading.RemoveFromHierarchy();
            _loading = null;
            _shownAt = Time.unscaledTime;
            ShowMap();
        }

        private void Capture(Shader shader)
        {
            if (shader == null || Pal3.WorldCamera == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;
            var grid = _layers[0].Grid;
            // Project the base NAV bounds, not the player's camera. Never retain an unmasked view.
            float resolution = Mathf.Min(1280, Mathf.Max(Screen.width, Screen.height)) / Mathf.Max(grid.width, grid.height);
            int width = Mathf.Max(1, Mathf.RoundToInt(grid.width * resolution));
            int height = Mathf.Max(1, Mathf.RoundToInt(grid.height * resolution));
            var camera = new GameObject("Map survey") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<UnityEngine.Camera>();
            camera.enabled = false;
            camera.cameraType = CameraType.Preview;
            camera.orthographic = true;
            camera.orthographicSize = grid.height * Tilemap.TileSize * .5f;
            camera.aspect = grid.width / grid.height;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = FieldHud.Ink;
            camera.cullingMask = Pal3.WorldCamera.cullingMask;
            camera.transform.SetPositionAndRotation(_position + new Vector3(-grid.center.x * Tilemap.TileSize, 150,
                grid.center.y * Tilemap.TileSize), Quaternion.Euler(90, 180, 0));
            var material = new Material(shader);
            var scene = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            try
            {
                using var renderer = new OffscreenCameraRenderer();
                renderer.Render(camera, scene, isolateVolumes: true);
                _aerial = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
                material.SetTexture("_Map", _layers[0].Texture);
                Graphics.Blit(scene, _aerial, material);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(scene);
                Destroy(material);
                Destroy(camera.gameObject);
            }
        }

        protected override void OnResume()
        {
            if (_aerial == null || _aerial.IsCreated())
                return;
            Destroy(_aerial);
            _aerial = null;
            Capture(Load<Shader>(PanoramaShader));
            Layout();
        }

        protected override void ReleaseResources()
        {
            if (_aerial != null)
                Destroy(_aerial);
        }

        private void Layout()
        {
            _page.Clear();
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            float u = _unit = Mathf.Min(_safe.width / 29, _safe.height / 32);
            var area = _area = new Rect(_safe.x + 1.6f * u, _safe.y + 4.1f * u, _safe.width - 3.2f * u, _safe.height - 7.2f * u);
            BackButton(area, 3.2f * u, area.y - 1.95f * u, "back");
            Text(_page, _traditional ? "全景地圖" : "全景地图",
                new Rect(area.x + 3.6f * u, area.y - 3.45f * u, 6 * u, 3 * u), 1.12f, "muted");
            Text(_page, _title, new Rect(area.x + 9 * u, area.y - 3.45f * u, area.width - 18 * u, 3 * u),
                1.48f, "gold", TextAnchor.MiddleCenter);
            Text(_page, "↑  北", new Rect(area.xMax - 5 * u, area.y - 3.45f * u, 4.5f * u, 3 * u),
                .98f, "gold", TextAnchor.MiddleRight);

            _percent = 0;
            _ratio = Text(_page, "", new Rect(area.xMax - 9 * u, area.y - 3.45f * u, 4.5f * u, 3 * u),
                .9f, "muted", TextAnchor.MiddleRight);
            var chart = _chart = HitBox(_page, area, "zoom", style: null);

            chart.style.overflow = Overflow.Hidden;
            chart.style.backgroundColor = FieldHud.Ink;
            Landscape(chart, new Rect(0, 0, area.width, area.height * .82f), 54);
            Box(chart, new Rect(Vector2.zero, area.size)).generateVisualContent += DrawChart;
            if (_layers == null)
            {
                LoadingCompass(chart, area.size);
                return;
            }
            ShowMap();
        }

        private void LoadingCompass(VisualElement chart, Vector2 size)
        {
            float side = Mathf.Min(size.x * .78f, size.y * .66f);
            Vector2 center = new(size.x * .5f, size.y * .41f);
            _loading = Text(chart, _traditional ? "正在載入地圖" : "正在加载地图",
                new Rect(0, 0, size.x, size.y * .855f), 1.22f, "gold", TextAnchor.LowerCenter);
            var face = Box(_loading, new Rect(center - Vector2.one * (side * .5f), Vector2.one * side));
            face.generateVisualContent += DrawCompass;
            Add(face, new Image { image = Load<Texture2D>("UI/Party/CatalogueHalo"), tintColor = FieldHud.Gold },
                new Rect(0, 0, side, side));
            string directions = _traditional ? "北東南西" : "北东南西";
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI / 2;
                Vector2 offset = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * (side * .322f);
                Text(face, directions[i].ToString(), new Rect(Vector2.one * (side * .44f) + offset, Vector2.one * (side * .12f)),
                    .88f, "gold", TextAnchor.MiddleCenter);
            }
        }

        private static void DrawCompass(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 center = c.visualElement.contentRect.center;
            float radius = center.x;
            Color accent = MenuArt.Accent(FieldHud.Palette);
            p.BeginPath();
            p.Arc(center, radius * .83f, 0, 360);
            p.fillColor = FieldHud.Ink;
            p.Fill();
            p.lineWidth = Mathf.Max(1, radius * .006f);
            p.strokeColor = new Color(accent.r, accent.g, accent.b, .55f);
            p.BeginPath();
            for (int i = 0; i < 64; i++)
            {
                float angle = i * Mathf.PI / 32;
                Vector2 axis = radius * new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
                p.MoveTo(center + axis * .77f);
                p.LineTo(center + axis * (i % 4 == 0 ? .72f : .75f));
            }
            p.Stroke();

            // Draw the shorter intercardinal points first, then the four split metal facets.
            for (int point = 0; point < 8; point++)
            {
                int i = point < 4 ? point * 2 + 1 : (point - 4) * 2;
                float angle = i * Mathf.PI / 4;
                Vector2 axis = radius * new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
                Vector2 tip = center + axis * (i % 2 == 0 ? .52f : .36f);
                Vector2 wing = new Vector2(-axis.y, axis.x) * .105f;
                Color ink = i == 0 ? FieldHud.Gold : accent;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    p.BeginPath();
                    p.MoveTo(center);
                    p.LineTo(tip);
                    p.LineTo(center + axis * .105f + wing * sign);
                    p.ClosePath();
                    p.fillColor = Color.Lerp(FieldHud.Ink, ink, (sign < 0 ? 1 : .5f) * (i % 2 == 0 ? 1 : .52f));
                    p.Fill();
                }
            }
            p.BeginPath();
            p.Arc(center, radius * .066f, 0, 360);
            p.fillColor = FieldHud.Ink;
            p.Fill();
            p.strokeColor = FieldHud.Gold;
            p.lineWidth = radius * .018f;
            p.Stroke();
        }

        private void ShowMap()
        {
            var chart = _chart;
            var area = _area;
            float u = _unit;
            chart.RegisterCallback<WheelEvent>(Wheel);
            Vector2 min = _layers[0].Visible.min;
            Vector2 max = _layers[0].Visible.max;
            foreach (var layer in _layers)
            {
                min = Vector2.Min(min, layer.Visible.min);
                max = Vector2.Max(max, layer.Visible.max);
            }
            _visible = new Rect(min, max - min);
            Vector2 extent = Vector2.Max(_visible.size, Vector2.one * 72);
            _fit = Mathf.Min((area.width - 2 * u) / extent.x, (area.height - 2 * u) / extent.y);
            // Limit magnification on small discoveries and avoid enlarging a snapshot indefinitely.
            _maxZoom = Mathf.Clamp((Mathf.Min(area.width, area.height) - 2 * u) / (36 * _fit), 2, 6);
            _terrain = Box(chart, new Rect(Vector2.zero, area.size));
            _terrain.style.transformOrigin = new TransformOrigin(0, 0);
            for (int i = 0; i < _layers.Length; i++)
            {
                var layer = _layers[i];
                var bounds = new Rect(layer.Grid.min * _fit, layer.Grid.size * _fit);
                var picture = i == 0 && _aerial != null ? _aerial : layer.Texture;
                var image = Add(_terrain, new Image { image = picture, scaleMode = ScaleMode.StretchToFill }, bounds);
                if (i > 0)
                    image.style.opacity = .62f;
            }
            _marker = Box(chart, new Rect(0, 0, 2 * u, 2 * u));
            _glow = Add(_marker, new Image { image = Load<Texture2D>("UI/Party/CatalogueGlow"), tintColor = FieldHud.Gold },
                new Rect(-1.4f * u, -1.4f * u, 4.8f * u, 4.8f * u));
            _pulse = Box(_marker, new Rect(0, 0, 2 * u, 2 * u));
            _pulse.generateVisualContent += c =>
            {
                var p = c.painter2D;
                p.BeginPath();
                p.lineWidth = Mathf.Max(1, u * .052f);
                p.strokeColor = FieldHud.Gold;
                p.Arc(new Vector2(u, u), .75f * u, 0, 360);
                p.Stroke();
            };
            var arrow = Box(_marker, new Rect(u - 24, u - 24, 48, 48));
            arrow.style.scale = new Scale(Vector2.one * (u / 40));
            arrow.style.rotate = FieldHud.MapRotation(_yaw);
            arrow.generateVisualContent += FieldHud.DrawArrow;

            _minus = Control(-5.6f, 2.9f, "minus", "−");
            var toggle = Control(0, 7.4f, "zoom", "");
            _toggle = toggle.Q<Label>();
            _plus = Control(5.6f, 2.9f, "plus", "＋");
            float side = area.width * .5f - 7.6f * u;
            _hint = Text(_page, "", new Rect(area.x, area.yMax, side, 3 * u), .82f, "muted");
            Text(_page, _traditional ? "金線  ·  路徑" : "金线  ·  路径",
                new Rect(area.xMax - side, area.yMax, side, 3 * u), .82f, "muted", TextAnchor.MiddleRight);
            OnPrompts(_prompts);
            SetView(_zoom, _center);
        }

        private VisualElement Control(float offset, float width, string action, string caption)
        {
            float u = _unit;
            var button = HitBox(_page, new Rect(_area.center.x + (offset - width / 2) * u, _area.yMax + .25f * u, width * u, 2.55f * u), action);
            button.AddToClassList("tool");
            Text(button, caption, new Rect(0, 0, width * u, 2.55f * u), action == "zoom" ? .94f : 1.3f, "gold", TextAnchor.MiddleCenter);
            return button;
        }

        private void SetView(float zoom, Vector2 center)
        {
            _zoom = Mathf.Clamp(zoom, 1, _maxZoom);
            // The center is in navigation tiles relative to the player. Lock each axis separately
            // when the entire explored span fits, leaving a small margin for the arrow at the edge.
            Vector2 half = (_area.size * .5f - Vector2.one * _unit) / (_fit * _zoom);
            Vector2 range = Vector2.Max(Vector2.zero, _visible.size * .5f - half);
            _center = Vector2.Max(_visible.center - range, Vector2.Min(_visible.center + range, center));
            Vector2 player = _area.size * .5f - _center * (_fit * _zoom);
            _terrain.style.scale = new Scale(Vector2.one * _zoom);
            _terrain.style.translate = new Translate(player.x, player.y);
            _marker.style.translate = new Translate(player.x - _unit, player.y - _unit);
            int percent = Mathf.RoundToInt(_zoom * 100);
            if (_percent != percent)
            {
                _percent = percent;
                _ratio.text = percent + "%";
            }
            _minus.SetEnabled(_zoom > 1);
            _plus.SetEnabled(_zoom < _maxZoom);
            _toggle.text = _zoom > 1 ? "查看全景" : "放大附近";
        }

        // Keep the tile under the cursor or midpoint stationary unless it meets a boundary.
        private void Zoom(float factor, Vector2 from, Vector2 to)
        {
            float zoom = Mathf.Clamp(_zoom * factor, 1, _maxZoom);
            SetView(zoom, _center + ((from - _area.center) / _zoom - (to - _area.center) / zoom) / _fit);
        }

        private static void DrawChart(MeshGenerationContext c)
        {
            var area = c.visualElement.contentRect;
            var p = c.painter2D;
            float step = Mathf.Min(area.width, area.height) / 12;
            p.strokeColor = new Color(1, 1, 1, .055f);
            p.lineWidth = 1;
            p.BeginPath();
            for (float x = area.center.x % step; x < area.width; x += step)
            {
                p.MoveTo(new Vector2(x, 0));
                p.LineTo(new Vector2(x, area.height));
            }
            for (float y = area.center.y % step; y < area.height; y += step)
            {
                p.MoveTo(new Vector2(0, y));
                p.LineTo(new Vector2(area.width, y));
            }
            p.Stroke();
            DrawCorners(c);
        }

        protected override bool AcceptsPointer(VisualElement target) =>
            target.userData is string action && (_layers != null || action == "back");

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command == MenuCommand.Back || command == MenuCommand.Confirm && target?.userData is "back")
            {
                _back();
                return;
            }
            if (command != MenuCommand.Confirm)
                return;
            if (_layers == null)
            {
                SuppressDefaultSound();
                return;
            }
            switch (target?.userData)
            {
                case "minus":
                    SetView(_zoom / 1.4f, _center);
                    break;
                case "plus":
                    SetView(_zoom * 1.4f, _center);
                    break;
                default:
                    SetView(_zoom > 1 ? 1 : Mathf.Min(_maxZoom, 3), Vector2.zero);
                    break;
            }
        }

        private void Wheel(WheelEvent e)
        {
            if (!PointerReady || PointerPressed || e.delta.y == 0)
                return;
            ChangeDevice(Mouse.current);
            Zoom(Mathf.Exp(Mathf.Clamp(-e.delta.y * .065f, -.45f, .45f)), e.mousePosition, e.mousePosition);
            e.StopPropagation();
        }

        protected override bool CanDrag(VisualElement target) => target == _chart;

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position)
        {
            Vector2 delta = position - PreviousDragPosition;
            if (_pinch == 0)
                SetView(_zoom, _center - delta / (_fit * _zoom));
        }

        protected override void EndDrag(Vector2? drop)
        {
            _pinch = 0;
        }

        private void Pinch()
        {
            if (!TryPinch(_area, out var first, out var second))
            {
                _pinch = 0;
                return;
            }
            var middle = (first + second) * .5f;
            float distance = Mathf.Max(Vector2.Distance(first, second), _unit);
            if (_pinch > 0)
                Zoom(distance / _pinch, _midpoint, middle);
            _pinch = distance;
            _midpoint = middle;
        }

        protected override void OnFrame()
        {
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
                Layout();
            if (_loading != null)
                return;
            float age = Time.unscaledTime - _shownAt;
            float phase = Mathf.Repeat(age / 1.45f, 1);
            _glow.style.opacity = .65f + .35f * Mathf.Cos(phase * 2 * Mathf.PI);
            _pulse.style.scale = new Scale(Vector2.one * (1 + 1.9f * phase));
            _pulse.style.opacity = (1 - phase) * (1 - phase);
            if (!Ready)
                return;
            if (PointerPressed)
            {
                if (Pressed(_chart))
                    Pinch();
                return;
            }

            var pad = Gamepad.current;
            Vector2 pan = pad?.leftStick.ReadValue() ?? Vector2.zero;
            float zoom = (pad?.rightTrigger.ReadValue() ?? 0) - (pad?.leftTrigger.ReadValue() ?? 0);
            if (pan.sqrMagnitude < .01f)
                pan = default;
            if (Mathf.Abs(zoom) < .04f)
                zoom = 0;
            if (pan != Vector2.zero || zoom != 0)
                ChangeDevice(pad);
            else if (JoystickAxis is { sqrMagnitude: >= .01f } stick)
                pan = stick;
            else if (Keyboard.current is { } keys)
            {
                pan.x = keys.rightArrowKey.ReadValue() - keys.leftArrowKey.ReadValue();
                pan.y = keys.upArrowKey.ReadValue() - keys.downArrowKey.ReadValue();
                zoom = keys.equalsKey.ReadValue() - keys.minusKey.ReadValue();
                if (pan != Vector2.zero || zoom != 0)
                    ChangeDevice(keys);
            }
            else
                return;
            if (pan == Vector2.zero && zoom == 0)
                return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            pan.y = -pan.y;
            SetView(_zoom * Mathf.Exp(zoom * 1.5f * dt), _center + Vector2.ClampMagnitude(pan, 1) * (_area.height * dt / (_fit * _zoom)));
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompts = prompts;
            if (_hint == null)
                return;
            _hint.text = prompts.Mode switch
            {
                MenuDevice.Touch => _traditional ? "雙指縮放" : "双指缩放",
                MenuDevice.Gamepad when prompts.JoystickHints => prompts.Confirm + (_traditional ? " 縮放" : " 缩放"),
                MenuDevice.Gamepad => prompts.Triggers + (_traditional ? " 縮放" : " 缩放"),
                MenuDevice.Keyboard => _traditional ? "− + 縮放" : "− + 缩放",
                _ => _traditional ? "滾輪縮放" : "滚轮缩放"
            };
            if (_area.width >= 44 * _unit)
            {
                _hint.text += prompts.Mode switch
                {
                    MenuDevice.Gamepad when prompts.JoystickHints => _traditional ? "  ·  搖桿平移" : "  ·  摇杆平移",
                    MenuDevice.Gamepad => _traditional ? "  ·  左搖桿平移" : "  ·  左摇杆平移",
                    MenuDevice.Keyboard => _traditional ? "  ·  方向鍵平移" : "  ·  方向键平移",
                    _ => _traditional ? "  ·  拖動平移" : "  ·  拖动平移"
                };
            }
        }
    }
}

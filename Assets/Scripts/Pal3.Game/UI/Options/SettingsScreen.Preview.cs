// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SettingsScreen
    {
        private VisualElement _preview;
        private System.Action<int> _updatePreview;
        private System.Action _animatePreview;
        private Slider _compare;
        private ScrollView _descriptionScroll;
        private Label _description;
        private VisualElement _noteIcon;
        private Label _note;

        private void Preview()
        {
            _preview?.RemoveFromHierarchy();
            _preview = Box(_page, _details);
            _animatePreview = null;
            _updatePreview = null;
            _compare = null;
            _descriptionScroll = null;
            float w = _details.width;
            float h = _details.height;
            float u = _unit;
            float width = _portrait ? .46f * w : w;
            float image = _portrait ? h * .94f : Mathf.Min(width * 9 / 16, h - (_compact ? 7.7f : 9.5f) * u);
            float pad = _portrait ? 0 : Mathf.Max(0, (h - image - 9.6f * u) / 2);
            var picture = new Rect(0, pad, width, image);
            bool textOnly = Current.Preview == SettingPreview.TextOnly || !Picture(picture);

            float x = _portrait && !textOnly ? .5f * w : 0;
            float y = _portrait || textOnly ? 0 : picture.yMax + (_compact ? .65f : 1.27f) * u;
            float title = _compact || _portrait ? 1.2f : 1.47f;
            float start = x + (Current.Title.Length * title + .8f) * u;
            if (w > start)
                Box(_preview, new Rect(start, y + .88f * u, w - start, 1), "line");
            Text(_preview, Current.Title, new Rect(x, y, w - x, 1.8f * u), title);
            y += (_compact || _portrait ? 1.95f : 2.42f) * u;
            float noteHeight = _portrait ? 1.95f : 2.24f;
            float noteY = h - noteHeight * u;
            if (!textOnly)
                noteY = Mathf.Min(noteY, y + (_portrait ? 4.3f : 4f) * u);
            float font = _portrait ? .89f : _compact ? .94f : 1.02f;
            if (textOnly || Current.Preview == SettingPreview.Pack)
            {
                // Keep wrapped pack details and version information above the status note.
                _descriptionScroll = Scroll(_preview, new Rect(x, y, w - x, noteY - y), 3 * u);
                _description = new GameLabel("") { enableRichText = false };
                _description.AddToClassList("muted");
                _description.style.fontSize = Mathf.Round(font * u);
                _description.style.flexShrink = 0;
                _descriptionScroll.Add(_description);
            }
            else
                _description = Text(_preview, "", new Rect(x, y, w - x, h - y), font, "muted", TextAnchor.UpperLeft);
            _description.style.whiteSpace = WhiteSpace.Normal;
            _noteIcon = Box(_preview, new Rect(x, noteY + .13f * u, .96f * u, .96f * u), "icon");
            _noteIcon.style.backgroundImage = Art("info");
            _note = Text(_preview, "", new Rect(x + 1.36f * u, noteY, w - x - 1.36f * u, noteHeight * u),
                _portrait || _compact ? .76f : .85f, "note", TextAnchor.UpperLeft);
            _note.style.whiteSpace = WhiteSpace.Normal;
            UpdateDetails();
        }

        private static Image Photo(VisualElement parent, Rect r, string art) =>
            Photo(parent, r, Art(art));

        private static Image Photo(VisualElement parent, Rect r, Texture2D texture) =>
            Add(parent, new Image { image = texture, scaleMode = ScaleMode.ScaleAndCrop }, r);

        private void UpdateDetails(bool updatePicture = true)
        {
            if (_descriptionScroll != null && _description.text != Current.Description)
                _descriptionScroll.scrollOffset = Vector2.zero;
            _description.text = Current.Description;
            _noteIcon.style.display = string.IsNullOrEmpty(Current.Note) ? DisplayStyle.None : DisplayStyle.Flex;
            _note.text = Current.Note ?? "";
            if (updatePicture)
                _updatePreview?.Invoke(Current.Value);
        }

        private string Edition => _rose ? "PAL3A/" : "PAL3/";

        private bool Picture(Rect picture)
        {
            if (Current.Preview is SettingPreview.Music or SettingPreview.Sound)
            {
                Emblem(_preview, new Rect(picture.x, picture.y, picture.width, picture.height * .81f), Art(Current.Icon));
                var waves = Box(_preview, picture);
                waves.generateVisualContent += DrawWaves;
                _updatePreview = _ => waves.MarkDirtyRepaint();
                return true;
            }

            Texture2D packOff = null;
            Texture2D packOn = null;
            if (Current.Preview == SettingPreview.Pack)
            {
                if (!Current.BuiltInPack)
                    return false;
                string path = "UI/Options/" + Edition + Current.PackId;
                packOff = Resources.Load<Texture2D>(path + "-off");
                packOn = Resources.Load<Texture2D>(path);
                if (packOff == null || packOn == null)
                    return false;
            }

            var frame = Box(_preview, picture, "frame");
            frame.style.overflow = Overflow.Hidden;
            var rect = new Rect(0, 0, picture.width - 2, picture.height - 2);
            Box(_preview, picture).generateVisualContent += DrawCorners;
            switch (Current.Preview)
            {
                case SettingPreview.Style:
                case SettingPreview.Fire:
                case SettingPreview.Ambient:
                case SettingPreview.Snow:
                case SettingPreview.Spell:
                    string name = Edition + Current.Preview;
                    Comparison(frame, rect, name + "-off", name);
                    break;
                case SettingPreview.Water:
                    string water = _rose ? "stream" : "pond";
                    Comparison(frame, rect, water + "-off", water);
                    if (!_portrait)
                        Caption(frame, rect, _rose ? T("双溪 · 浅滩", "雙溪 · 淺灘") : T("璧山 · 荷塘", "璧山 · 荷塘"));
                    break;
                case SettingPreview.Depth:
                    Comparison(frame, rect, Edition + "Depth0", null);
                    break;
                case SettingPreview.Sync:
                    string street = _rose ? "Courtyard" : "Street";
                    Comparison(frame, rect, street, street);
                    Caption(frame, rect, "撕裂示意");
                    break;
                case SettingPreview.Upscaling:
                    Comparison(frame, rect, Edition + "Low", Edition + "Style");
                    break;
                case SettingPreview.Quality:
                    Comparison(frame, rect, Edition + "Low", null);
                    break;
                case SettingPreview.Pack:
                    Comparison(frame, rect, packOff, packOn);
                    break;
                case SettingPreview.PackAction:
                    Photo(frame, rect, _rose ? "Boardwalk" : "Bridge");
                    break;
                case SettingPreview.Plugins:
                    Comparison(frame, rect, Edition + "Plugins-off", Edition + "Plugins");
                    break;
                default:
                    Illustration(frame, rect);
                    break;
            }
            return true;
        }

        private float PreviewUnit(Rect r) => Mathf.Min(_unit, r.width / 17, r.height / 8);

        private Label Badge(VisualElement frame, string text, Rect r, float u) =>
            Text(frame, text, r, .94f * u / _unit, "badge", TextAnchor.MiddleCenter);

        private Label Caption(VisualElement frame, Rect rect, string text)
        {
            float u = PreviewUnit(rect);
            float width = Mathf.Min(13, text.Length + 1.4f) * u;
            return Badge(frame, text, new Rect(rect.width - width - .5f * u, rect.height - 2.2f * u, width, 1.65f * u), u);
        }

        private void Comparison(VisualElement frame, Rect rect, string before, string after) =>
            Comparison(frame, rect, Art(before), after == null ? null : Art(after));

        private void Comparison(VisualElement frame, Rect rect, Texture2D before, Texture2D after)
        {
            float u = PreviewUnit(rect);
            float w = rect.width;
            float h = rect.height;
            bool resolution = Current.Preview is SettingPreview.Upscaling or SettingPreview.Quality;
            // Keep the capture overlay outside both halves of the depth comparison.
            float zoom = resolution ? .65f : Current.Preview is SettingPreview.Sync or SettingPreview.Depth ? .1f : 0;
            var area = new Rect(-w * zoom, -h * zoom, w * (1 + 2 * zoom), h * (1 + 2 * zoom));
            // Center the enlarged detail on the suspension bridge in the expansion.
            if (resolution && _rose)
                area.position = new Vector2(-w * 1.19f, -h * .35f);
            var right = Photo(frame, area, after);
            var clip = Box(frame, rect);
            clip.style.overflow = Overflow.Hidden;
            Photo(clip, area, before);
            if (Current.Preview == SettingPreview.Sync)
            {
                // Offset only part of the left frame to illustrate a torn scanout.
                float tear = h * (_rose ? .39f : .245f);
                var band = Box(clip, new Rect(0, tear, w, h - tear));
                band.style.overflow = Overflow.Hidden;
                area.position -= new Vector2(w * .08f, tear);
                Photo(band, area, before);
            }
            float badge = (resolution || Current.Preview is SettingPreview.Style or SettingPreview.Water ? 5 : 3.5f) * u;
            var leftLabel = Badge(frame, T("关闭", "關閉"), new Rect(.45f * u, .45f * u, badge, 1.65f * u), u);
            var rightLabel = Badge(frame, T("开启", "開啟"), new Rect(w - badge - .45f * u, .45f * u, badge, 1.65f * u), u);
            if (Current.Preview == SettingPreview.Upscaling)
            {
                leftLabel.text = "50%";
                rightLabel.text = "100%";
                Caption(frame, rect, "局部放大示意");
            }
            if (Current.Preview == SettingPreview.Quality)
            {
                leftLabel.text = T("性能", "效能");
                Caption(frame, rect, T("预设对比", "預設對比"));
            }
            _updatePreview = value =>
            {
                bool first = value == 0;
                bool second = !first;
                switch (Current.Preview)
                {
                    case SettingPreview.Style:
                        leftLabel.text = Current.Choices[0];
                        rightLabel.text = Current.Choices[1];
                        break;
                    case SettingPreview.Water:
                        // The comparison photographs show the two endpoints only.
                        rightLabel.text = T("实时反射", "即時反射");
                        second = value == (int)Settings.WaterQuality.RealtimeReflection;
                        break;
                    case SettingPreview.Depth:
                        int level = value == 1 ? 1 : 2;
                        right.image = Art(Edition + "Depth" + level);
                        rightLabel.text = Current.Choices[level];
                        break;
                    case SettingPreview.Quality:
                        bool balanced = value == (int)Settings.UpscalingQuality.Balanced;
                        right.image = Art(Edition + (balanced ? "Balanced" : "Quality"));
                        rightLabel.text = balanced ? "均衡" : T("质量", "品質");
                        first = value == (int)Settings.UpscalingQuality.Performance;
                        second = balanced || value == (int)Settings.UpscalingQuality.Quality;
                        break;
                    case SettingPreview.Upscaling:
                        first = second = false;
                        break;
                }
                leftLabel.EnableInClassList("gold", first);
                rightLabel.EnableInClassList("gold", second);
            };
            var split = Box(frame, new Rect(0, 0, Mathf.Max(1, .1f * u), h), "underline");
            Text(split, "‹ ›", new Rect(-1.07f * u, h / 2 - 1.12f * u, 2.24f * u, 2.24f * u), u / _unit, "handle", TextAnchor.MiddleCenter);
            _compare = Add(frame, new Slider(0, 1) { focusable = false }, rect, "slider");
            _compare.pickingMode = PickingMode.Position;
            _compare.RegisterValueChangedCallback(e =>
            {
                float pos = w * e.newValue;
                clip.style.width = pos;
                split.style.left = pos;
                rightLabel.style.visibility = pos < w - badge - u ? Visibility.Visible : Visibility.Hidden;
                leftLabel.style.visibility = pos > badge + u ? Visibility.Visible : Visibility.Hidden;
            });
            _compare.value = .41f;
        }

        private void Illustration(VisualElement frame, Rect rect)
        {
            float w = rect.width;
            float h = rect.height;
            float u = PreviewUnit(rect);
            string town = _rose ? "Courtyard" : "Street";
            string path = _rose ? "Forest" : "Path";
            string scene = _rose ? "Spring" : "Tower";
            string bridge = _rose ? "Boardwalk" : "Bridge";

            Label Strip(float y, float height) =>
                Badge(frame, "", new Rect(0, y * h, w, height * h), u);

            switch (Current.Preview)
            {
                case SettingPreview.Camera:
                case SettingPreview.FrameRate:
                    bool camera = Current.Preview == SettingPreview.Camera;
                    var pan = Photo(frame, new Rect(-.22f * w, -.22f * h, 1.44f * w, 1.44f * h), camera ? scene : bridge);
                    var speed = Strip(.77f, .23f);
                    float phase = 0;
                    float elapsed = 0;
                    _animatePreview = () =>
                    {
                        elapsed += Time.unscaledDeltaTime;
                        int fps = Current.SampleRate;
                        if (fps > 0 && elapsed < 1f / fps)
                            return;
                        float step = fps > 0 ? Mathf.Floor(elapsed * fps) / fps : elapsed;
                        elapsed -= step;
                        phase += step * (camera ? Current.Value / 100f : 1);
                        pan.style.translate = new Translate(w * .21f * Mathf.Sin(phase), 0);
                    };
                    _updatePreview = _ => speed.text = camera ? $"‹   {Current.Display}   ›" :
                        Current.SampleRate > 0 ? $"{Current.Display}    ·    {1000f / Current.SampleRate:0.##} ms / {T("帧", "幀")}" :
                        T("自动适配屏幕刷新率", "自動適配螢幕更新率");
                    break;
                case SettingPreview.Scale:
                    Photo(frame, rect, town).style.opacity = .32f;
                    var source = Photo(frame, rect, town);
                    var boundary = Box(frame, rect);
                    boundary.generateVisualContent += DrawCorners;
                    var size = Strip(.77f, .23f);
                    _updatePreview = value =>
                    {
                        float scale = Settings.UpscalingPolicy.CustomScale(value / 100f);
                        float x = w * (1 - scale) / 2;
                        float y = h * (1 - scale) / 2;
                        Place(source, x, y, w * scale, h * scale);
                        Place(boundary, x, y, w * scale, h * scale);
                        size.text = $"{Mathf.RoundToInt(Screen.width * scale)} × {Mathf.RoundToInt(Screen.height * scale)}    →    {Screen.width} × {Screen.height}";
                    };
                    break;
                case SettingPreview.Information:
                    Photo(frame, rect, town);
                    var info = Strip(.05f, .19f);
                    var detail = Badge(frame, T("CPU   ·   GPU   ·   内存", "CPU   ·   GPU   ·   記憶體"),
                        new Rect(.04f * w, .29f * h, .64f * w, .2f * h), u);
                    info.text = $"{(_rose ? "PAL3A" : "PAL3")}   ·   60 fps   ·   {Screen.width} × {Screen.height}";
                    Caption(frame, rect, "示例");
                    _updatePreview = value =>
                    {
                        info.style.display = value > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                        detail.style.display = value == 2 ? DisplayStyle.Flex : DisplayStyle.None;
                    };
                    break;
                case SettingPreview.Vibration:
                    Photo(frame, rect, Edition + "Spell").style.opacity = .55f;
                    float diameter = h * .44f;
                    var pad = Box(frame, new Rect((w - diameter) / 2, (h - diameter) / 2, diameter, diameter), "icon");
                    pad.style.backgroundImage = Art("pad");
                    var pulses = Text(frame, "））", new Rect(w / 2 + diameter / 2, 0, w * .3f, h), 1.6f * u / _unit, "gold");
                    var echoes = Text(frame, "（（", new Rect(w * .2f - diameter / 2, 0, w * .3f, h), 1.6f * u / _unit, "gold", TextAnchor.MiddleRight);
                    _updatePreview = value => pulses.style.display = echoes.style.display = value > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    break;
                case SettingPreview.Bindings:
                    _updatePreview = _ =>
                    {
                        frame.Clear();
                        ButtonDiagram.Build(frame, rect, _activeLayout, GuidePage.Field, _traditional, JoystickHasBack, preview: true);
                    };
                    break;
                case SettingPreview.Prompts:
                    Photo(frame, rect, path);
                    var hints = Strip(.73f, .27f);
                    _updatePreview = _ => hints.text = _prompts.Mode switch
                    {
                        MenuDevice.Touch => T("轻触选择    ·    滑动调整", "輕觸選擇    ·    滑動調整"),
                        MenuDevice.Pointer => T("单击选择    ·    拖动调整", "點擊選擇    ·    拖曳調整"),
                        _ => $"[ {_prompts.Confirm} ]  {T("确认", "確認")}      [ {_prompts.Back} ]  返回"
                    };
                    break;
                case SettingPreview.Language:
                    Photo(frame, rect, scene);
                    var language = Strip(.66f, .34f);
                    language.style.fontSize = 1.3f * u;
                    _updatePreview = value => language.text = _rose
                        ? value == 0 ? "蜀山 · 叠泉" : "蜀山 · 疊泉"
                        : value == 0 ? "蜀山 · 锁妖塔" : "蜀山 · 鎖妖塔";
                    break;
                case SettingPreview.Recovery:
                    Photo(frame, rect, path);
                    Strip(.75f, .25f).text = T("当前位置   →   附近可行走区域", "目前位置   →   附近可行走區域");
                    break;
                case SettingPreview.Saves:
                    Photo(frame, rect, path);
                    Strip(.72f, .28f).text = T("＋  导入存档      −  删除存档", "＋  匯入存檔      −  刪除存檔");
                    break;
                case SettingPreview.Data:
                    Photo(frame, rect, scene).style.opacity = .35f;
                    Strip(.18f, .28f).text = (_rose ? "PAL3A" : "PAL3") + "/basedata/basedata.cpk";
                    Strip(.54f, .28f).text = "scene   ·   music   ·   snd   ·   movie";
                    break;
            }
        }

        private void DrawWaves(MeshGenerationContext context)
        {
            var r = context.visualElement.contentRect;
            var p = context.painter2D;
            p.lineWidth = Mathf.Max(.6f, .038f * _unit);
            p.strokeColor = new Color32(255, 220, 165, 124);
            float frequency = Current.Preview == SettingPreview.Sound ? 33f : 13.4f;
            float amplitude = r.height * .1f * Current.Value / 100;
            int lines = amplitude > 0 ? 10 : 1;
            int segments = amplitude > 0 ? 56 : 1;
            for (int i = 0; i < lines; i++)
            {
                p.BeginPath();
                for (int j = 0; j <= segments; j++)
                {
                    float t = (float)j / segments;
                    float wave = Mathf.Sin(t * frequency + i * .16f) * Mathf.Cos(t * 8.32f + i * .07f) * Mathf.Sin(t * Mathf.PI);
                    var point = new Vector2((.08f + .84f * t) * r.width, .865f * r.height + amplitude * wave);
                    if (j == 0)
                        p.MoveTo(point);
                    else
                        p.LineTo(point);
                }
                p.Stroke();
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGameEditor
{
    using System;
    using MiniGames;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;

    internal sealed class MiniGameEditorWindow : EditorWindow
    {
#if PAL3A
        private const string Menu = "PAL3A/Mini Game Editor";
        private const string Preferences = "Pal3.MiniGameEditor.PAL3A";
#elif PAL3
        private const string Menu = "PAL3/Mini Game Editor";
        private const string Preferences = "Pal3.MiniGameEditor.PAL3";
#endif
        [SerializeField] private string _dataRoot = "";
        [SerializeField] private int _codepage = 936;
        [SerializeField] private MiniGameKind _kind;
        [SerializeField] private MiniGameOptions _options = new() { UseFixedSeed = true };
        [SerializeField] private int _money = 500000;
        [SerializeField] private int _health = 50;
        private MiniGameEditorSession _session;
        private readonly MiniGameEditorInput _input = new();
        private bool _paused;
        private float _speed = 1;
        private double _time;
        private Vector2 _scroll;
        private string _error;
        private bool _optionsExpanded = true;

        [MenuItem(Menu)]
        private static void Open() => GetWindow<MiniGameEditorWindow>("Mini Game Editor").Show();

        private void OnEnable()
        {
            wantsMouseMove = true;
            wantsMouseEnterLeaveWindow = true;
            minSize = new Vector2(1020, 680);
            string saved = EditorPrefs.GetString(Preferences, "");
            if (!string.IsNullOrEmpty(saved))
                EditorJsonUtility.FromJsonOverwrite(saved, this);
#if PAL3A
            _kind = MiniGameKind.GhostHunt;
#elif PAL3
            if (_kind == MiniGameKind.GhostHunt)
                _kind = MiniGameKind.Appraisal;
#endif
            EditorApplication.update += UpdateSession;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            InputSystem.onEvent += OnInput;
            InputSystem.onDeviceChange += _input.DeviceChanged;
            _time = EditorApplication.timeSinceStartup;
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdateSession;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            InputSystem.onEvent -= OnInput;
            InputSystem.onDeviceChange -= _input.DeviceChanged;
            EditorPrefs.SetString(Preferences, EditorJsonUtility.ToJson(this));
            Stop();
        }

        private void PlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
                Stop();
        }

        private void OnLostFocus()
        {
            _input.Reset();
            _session?.Screen?.ClearHeldInputs();
            _session?.Pointer(new Vector2(-1, -1), false, true);
            if (_session?.Running == true)
                _paused = true;
        }

        private void OnInput(InputEventPtr evt, InputDevice device)
        {
            if (focusedWindow == this && !_paused && _session?.Running == true)
                _input.Pad(evt, device);
        }

        private void Stop()
        {
            _input.Reset();
            _session?.Dispose();
            _session = null;
        }

        private void Start()
        {
            try
            {
                Stop();
                _session = new MiniGameEditorSession(_dataRoot, _codepage, _kind, _options, _money, _health);
                _paused = false;
                _error = null;
                _time = EditorApplication.timeSinceStartup;
                Focus();
            }
            catch (Exception error)
            {
                _error = error.ToString();
                Debug.LogException(error);
            }
        }

        private void UpdateSession()
        {
            double now = EditorApplication.timeSinceStartup;
            float delta = Mathf.Clamp((float)(now - _time), 0, .1f);
            _time = now;
            if (_session == null)
                return;
            try
            {
                if (!_paused)
                    _session.Advance(Mathf.Min(.25f, delta * _speed), _input.Consume());
            }
            catch (Exception error)
            {
                _paused = true;
                _error = error.ToString();
                Debug.LogException(error);
            }
            Repaint();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                    if (GUILayout.Button(_session == null ? "运行" : "重新开始", EditorStyles.toolbarButton, GUILayout.Width(85)))
                        Start();
                using (new EditorGUI.DisabledScope(_session == null))
                {
                    if (GUILayout.Button("停止", EditorStyles.toolbarButton, GUILayout.Width(50)))
                        Stop();
                    bool pause = GUILayout.Toggle(_paused, "暂停", EditorStyles.toolbarButton, GUILayout.Width(50));
                    if (pause != _paused)
                    {
                        _paused = pause;
                        _input.Reset();
                        _session?.Screen?.ClearHeldInputs();
                    }
                    if (GUILayout.Button("单步 1/60 秒", EditorStyles.toolbarButton, GUILayout.Width(110)))
                    {
                        _paused = true;
                        _session?.Advance(1f / 60, _input.Consume());
                    }
                }
                GUILayout.Label("速度", GUILayout.Width(35));
                _speed = EditorGUILayout.Slider(_speed, .1f, 3, GUILayout.Width(180));
                GUILayout.FlexibleSpace();
                GUILayout.Label(Application.isPlaying ? "请先退出 Play Mode" : "Edit Mode · 独立沙盒");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(300)))
                {
                    _scroll = EditorGUILayout.BeginScrollView(_scroll);
                    EditorGUILayout.LabelField("资源与会话", EditorStyles.boldLabel);
                    _dataRoot = EditorGUILayout.TextField("游戏数据目录", _dataRoot);
                    if (GUILayout.Button("选择包含 basedata 的目录"))
                    {
                        string selected = EditorUtility.OpenFolderPanel("游戏数据", _dataRoot, "");
                        if (!string.IsNullOrEmpty(selected))
                            _dataRoot = selected;
                    }
                    _codepage = EditorGUILayout.IntField("代码页", _codepage);
#if PAL3
                    string[] titles = { "古董鉴定", "抓苍蝇", "宿营", "滑雪", "行船" };
                    _kind = (MiniGameKind)EditorGUILayout.Popup("小游戏", (int)_kind, titles);
#elif PAL3A
                    EditorGUILayout.LabelField("小游戏", "永安当捉鬼");
#endif
                    _money = Math.Max(0, EditorGUILayout.IntField("初始沙盒金钱", _money));
                    _health = EditorGUILayout.IntSlider("初始角色精百分比", _health, 0, 100);
                    EditorGUILayout.HelpBox("参数在重新开始时生效。固定种子可重复同一轮；每次重开重置沙盒。", MessageType.Info);
                    _optionsExpanded = EditorGUILayout.Foldout(_optionsExpanded, "玩法参数", true);
                    if (_optionsExpanded)
                    {
                        var serialized = new SerializedObject(this);
                        serialized.Update();
                        SerializedProperty option = serialized.FindProperty("_options");
                        SerializedProperty end = option.GetEndProperty();
                        if (option.NextVisible(true))
                            do
                            {
                                if (SerializedProperty.EqualContents(option, end))
                                    break;
                                EditorGUILayout.PropertyField(option, true);
                            }
                            while (option.NextVisible(false));
                        serialized.ApplyModifiedProperties();
                    }
                    if (_session != null)
                    {
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField(_session.Result, EditorStyles.boldLabel);
                        EditorGUILayout.LabelField("沙盒金钱", _session.State.GetTotalMoney().ToString());
                        foreach (int actor in _session.State.Members)
                            EditorGUILayout.LabelField(_session.State.GetName(actor), string.Join(" / ", _session.State.GetCurrentAttributes(actor)));
                        foreach (var item in _session.State.Items)
                            EditorGUILayout.LabelField($"物品 {item.Key}", item.Value.ToString());
                        foreach (var favor in _session.State.Favor)
                            EditorGUILayout.LabelField($"好感 {favor.Key}", favor.Value.ToString());
                        foreach (string entry in _session.State.Journal)
                            EditorGUILayout.LabelField(entry, EditorStyles.wordWrappedLabel);
                    }
                    if (!string.IsNullOrEmpty(_error))
                        EditorGUILayout.HelpBox(_error, MessageType.Error);
                    EditorGUILayout.EndScrollView();
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    Rect area = GUILayoutUtility.GetRect(640, 10000, 480, 10000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                    float scale = Mathf.Min(area.width / 800, area.height / 600);
                    Rect viewport = new(area.center.x - 400 * scale, area.center.y - 300 * scale, 800 * scale, 600 * scale);
                    if (_session != null)
                    {
                        if (Event.current.type == EventType.Repaint)
                            _session.Render();
                        GUI.DrawTexture(viewport, _session.Texture, ScaleMode.StretchToFill);
                        Event evt = Event.current;
                        bool sidebarHasKeyboardFocus = GUIUtility.keyboardControl != 0 || EditorGUIUtility.editingTextField;
                        // Sidebar controls own their keys, including releases of
                        // movement keys that were held before changing focus.
                        if (sidebarHasKeyboardFocus)
                            _input.Reset();
                        if (evt.type == EventType.MouseDown && viewport.Contains(evt.mousePosition))
                        {
                            GUIUtility.keyboardControl = 0;
                            EditorGUIUtility.editingTextField = false;
                            sidebarHasKeyboardFocus = false;
                        }
                        if (evt.type == EventType.MouseLeaveWindow ||
                            evt.type == EventType.MouseMove && !viewport.Contains(evt.mousePosition))
                        {
                            _input.Pointer(null);
                            _session.PointerLeave();
                        }
                        if (!_paused && (viewport.Contains(evt.mousePosition) || evt.type == EventType.MouseUp ||
                            evt.type == EventType.MouseDrag && _session.HasPointerCapture))
                        {
                            // Gameplay aims in texture pixels. The UI panel still picks on its 800 x 600 stage.
                            Vector2 uv = new((evt.mousePosition.x - viewport.x) / viewport.width, (viewport.yMax - evt.mousePosition.y) / viewport.height);
                            Vector2 point = uv * new Vector2(800, 600);
                            if (evt.type is EventType.MouseMove or EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag)
                                _input.Pointer(uv * new Vector2(_session.Texture.width, _session.Texture.height),
                                    evt.type == EventType.MouseDown ? evt.button : -1);
                            if (evt.type == EventType.MouseMove)
                            {
                                _session.Pointer(point, false, false);
                                evt.Use();
                            }
                            else if (evt.type == EventType.ScrollWheel)
                            {
                                _session.Pointer(point, false, false, evt.delta);
                                evt.Use();
                            }
                            else if (evt.button == 0 && (evt.type is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag))
                            {
                                _session.Pointer(point, evt.type == EventType.MouseDown, evt.type == EventType.MouseUp);
                                evt.Use();
                            }
                            else if (evt.button == 1 && evt.type == EventType.MouseDown)
                                evt.Use();
                        }
                        if (!_paused && !sidebarHasKeyboardFocus && evt.keyCode != KeyCode.None &&
                            evt.type is EventType.KeyDown or EventType.KeyUp)
                        {
                            _input.Key(evt.keyCode, evt.type == EventType.KeyDown);
                            evt.Use();
                        }
                    }
                    else
                        GUI.Label(viewport, "选择资源目录与小游戏，然后点击运行。\n无需打开 Game.unity 或进入 Play Mode。", new GUIStyle(EditorStyles.centeredGreyMiniLabel) { alignment = TextAnchor.MiddleCenter });
#if PAL3A
                    EditorGUILayout.HelpBox("WASD / 方向键移动，空格确认，Esc 返回，Tab 开始，I 切换商店，Q/E 切换物品，F 购买，R 转向，Delete 拆除。手柄左摇杆移动，右摇杆瞄准，Start 切换商店。失焦自动暂停。", MessageType.None);
#elif PAL3
                    EditorGUILayout.HelpBox("点击画面操作触屏按钮；WASD / 方向键移动，空格确认，Esc 返回，Tab 切换，Q/E 或 1/2 选项，F 购买，R 转向。手柄：左摇杆移动，右摇杆瞄准，A/B/X/Y 与肩键。失焦自动暂停。", MessageType.None);
                    if (_kind == MiniGameKind.Sailing)
                        EditorGUILayout.HelpBox("行船复用正式航行物理与地图。宝箱、接战、停靠作为独立事件显示；接战后确认按模拟胜利继续，完整剧情和战斗在正式入口验收。", MessageType.Info);
#endif
                }
            }
        }
    }
}

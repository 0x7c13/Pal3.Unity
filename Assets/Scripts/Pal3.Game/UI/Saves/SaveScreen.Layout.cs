// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SaveScreen
    {
        private bool _portrait;
        private bool _compact;
        private Rect _body;
        private Rect _footer;
        private VisualElement _hint;
        private Label _manage;
        private Label _confirmKey;

        private string T(string simple, string traditional) => _model.Traditional ? traditional : simple;

        private VisualElement ActionBox(VisualElement parent, Rect rect, object action, bool choice = false)
        {
            var target = HitBox(parent, rect, action);
            if (choice)
                _choices.Add(target);
            return target;
        }

        private void Layout(bool resizing = false)
        {
            ResetInput();
            if (_model.Page is not (SavePage.Load or SavePage.Read or SavePage.Compare) || _model.Selected == null)
                ClearPreview();
            if (_model.Page is not (SavePage.Load or SavePage.Pick) || _model.Selected == null)
                _highlightedEntry = null;
            _refreshTabs = false;
            _page.Clear();
            _choices.Clear();
            if (!resizing)
                ClearPictures();
            _fill = null;
            _hint = null;
            _manage = _left = _right = _confirmKey = null;
            _list = null;
            _scroll = null;
            _currentImage = null;
            if (resizing && _currentView != null && (_width != Screen.width || _height != Screen.height) && CurrentView == null)
                RequestBackdropRefresh(immediate: false);
            _width = Screen.width;
            _height = Screen.height;
            _safe = GameViewport.Bounds;
            var safe = SafeArea(_safe, _width, _height);
            _header = null;
            _portrait = safe.width <= safe.height;
            _compact = safe.height <= 480 && !_portrait;
            float h = safe.height;
            float gap = h * (_compact ? .018f : _portrait ? .016f : .039f);
            Rect header;
            if (!BlockTabs)
            {
                var bounds = PartyBounds(safe);
                float bar = 74 * U;
                header = new Rect(bounds.x, bounds.y, bounds.width, bar);
                _header = Box(_page, header, "bar");
                _footer = new Rect(bounds.x, bounds.yMax - 82 * U, bounds.width, 82 * U);
                _body = Rect.MinMaxRect(bounds.x, header.yMax + gap, bounds.xMax, _footer.y - gap);
            }
            else
            {
                float w = Mathf.Min(safe.width * (_compact ? .94f : _portrait || safe.width < h * 1.5f ? .91f : .87f),
                    h * (safe.width > h * 2.2f ? 1.65f : 1.49f));
                _unit = _portrait ? Mathf.Min(w / 25, h / 44) : Mathf.Min(w / 56, h / (_compact ? 28 : 44));
                float x = safe.center.x - w / 2;
                float y = safe.y + h * (_compact ? .015f : _portrait ? .025f : .053f);
                float top = Mathf.Max(44, _unit * (_compact ? 3.3f : 4.35f));
                float foot = Mathf.Max(44, 3.35f * _unit);
                _footer = new Rect(x, safe.yMax - (y - safe.y) - foot, w, foot);
                _body = new Rect(x, y + top + gap, w, _footer.y - y - top - 2 * gap);
                header = new Rect(x, y, w, top);
            }
            DragThreshold = Mathf.Max(10, _unit * .8f);
            _notice.style.fontSize = _unit;
            _notice.style.position = Position.Absolute;
            float nw = Mathf.Min(_body.width, _unit * 24);
            bool overPreview = _model.Page == SavePage.Read || _portrait && _model.Page is SavePage.Load or SavePage.Pick;
            Place(_notice, safe.center.x - nw / 2, overPreview ? _body.y : _footer.y, nw, 3.3f * _unit);

            switch (_model.Page)
            {
                case SavePage.Load:
                    Header(header, T("读取进度", "讀取進度"), T("只读  ·  不会覆盖存档", "唯讀  ·  不會覆蓋存檔"), HasShortcut);
                    Library(false);
                    break;
                case SavePage.Save:
                    string note = _model.Empty == 0 ? "" :
                        _portrait ? T("默认新建", "預設新建") : T("默认新建  ·  保留旧档", "預設新建  ·  保留舊檔");
                    Header(header, T("保存进度", "保存進度"), note);
                    SaveOptions();
                    break;
                case SavePage.Pick:
                    Header(header, T("覆盖旧档", "覆蓋舊檔"), T("选择后先核对  ·  尚未写入", "選擇後先核對  ·  尚未寫入"));
                    Library(true);
                    break;
                case SavePage.Compare:
                    Header(header, T($"覆盖 {_model.Selected.Slot:00} 号存档？", $"覆蓋 {_model.Selected.Slot:00} 號存檔？"),
                        T("此操作会改写旧档", "此操作會改寫舊檔"));
                    Compare();
                    break;
                case SavePage.Read:
                    Header(header, T("确认读取？", "確認讀取？"), T("只读  ·  不会覆盖存档", "唯讀  ·  不會覆蓋存檔"));
                    ConfirmRead();
                    break;
                case SavePage.Manage:
                    Header(header, T("存档管理", "存檔管理"), _model.Current?.Location);
                    SystemOptions();
                    break;
                case SavePage.Import:
                    ConfirmLeave(header, T("导入存档", "匯入存檔"), T("单个存档会立即读取", "單個存檔會立即讀取"), T("选择文件", "選擇檔案"));
                    break;
                case SavePage.ReturnTitle:
                    ConfirmReturnTitle(safe);
                    break;
                case SavePage.Quit:
                    ConfirmLeave(header, T("退出游戏", "退出遊戲"), T("游戏将关闭", "遊戲將關閉"));
                    break;
                case SavePage.System:
                    if (BlockTabs)
                        Header(header, T("系统", "系統"), "");
                    else
                        DrawPartyTabs(_body.width);
                    SystemOptions();
                    break;
            }
            Focus(Mathf.Clamp(_focus, 0, Mathf.Max(0, _choices.Count - 1)), animate: !resizing);
        }

        private void Tabs(Rect r, int selected, float font, params string[] names)
        {
            float u = _unit;
            float key = 2.3f * u;
            float inset = key + .75f * u;
            float step = (r.width - inset * 2) / names.Length;
            _left = Text(_page, "", new Rect(r.x, r.center.y - .72f * u, key, 1.44f * u), .83f, "key", TextAnchor.MiddleCenter);
            _right = Text(_page, "", new Rect(r.xMax - key, r.center.y - .72f * u, key, 1.44f * u), .83f, "key", TextAnchor.MiddleCenter);
            for (int i = 0; i < names.Length; i++)
            {
                bool active = i == selected;
                var tab = TabButton(_page, new Rect(r.x + inset + i * step, r.y, step, r.height), i, active);
                Text(tab, names[i], new Rect(0, 0, step, r.height), font, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                if (active)
                {
                    float h = Mathf.Max(2, u * .13f);
                    Box(tab, new Rect(step * .12f, r.height - h, step * .76f, h), "underline");
                }
            }
        }

        private void Header(Rect r, string title, string note, bool manage = false)
        {
            float u = _unit;
            float size = Mathf.Max(44, u * 2.9f);
            float cy = r.center.y - (_compact ? 0 : .36f * u);
            BackButton(r, size, cy, SaveAction.Back);
            float start = r.x + size + u * .8f;
            bool risk = _model.Page == SavePage.Compare;
            float titleWidth = _portrait && risk ? r.xMax - start : r.width * (_portrait ? .38f : .44f);
            var heading = Text(_page, title, new Rect(start, cy - size / 2, titleWidth, size), _portrait || _compact ? 1.55f : 2);
            heading.style.letterSpacing = u * .2f;
            if (!_portrait || !risk)
            {
                if (_portrait && manage)
                    note = T("只读", "唯讀");
                float reserve = manage ? (_portrait ? 6 : 10) * u : 0;
                float left = start + titleWidth;
                Text(_page, note, new Rect(left, cy - size / 2, r.xMax - left - reserve, size),
                    _portrait ? .85f : 1, risk ? "warning" : _model.Page == SavePage.Save ? "gold" : "muted", TextAnchor.MiddleRight);
                if (manage)
                {
                    var button = ActionBox(_page, new Rect(r.xMax - reserve, cy - size / 2, reserve, size), SaveAction.Manage);
                    _manage = Text(button, "", new Rect(0, 0, reserve, size), 1, "gold", TextAnchor.MiddleRight);
                }
            }
            Box(_page, new Rect(r.x, r.yMax, r.width, Mathf.Max(1, u * .06f))).generateVisualContent += MenuArt.DrawAccent;
        }

        private (Rect Preview, Rect Options) Columns()
        {
            var b = _body;
            if (_portrait)
            {
                bool actionsFirst = _model.Page is SavePage.System or SavePage.Save or SavePage.Manage;
                return (new Rect(b.x, actionsFirst ? b.y + b.height * .54f : b.y, b.width, b.height * .46f),
                    new Rect(b.x, actionsFirst ? b.y : b.y + b.height * .49f, b.width, b.height * .51f));
            }
            float wide = b.width * .55f;
            float narrow = b.width * (_compact ? .415f : .395f);
            return (new Rect(b.xMax - wide, b.y, wide, b.height),
                new Rect(b.x, b.y, narrow, b.height));
        }

        private void SystemOptions()
        {
            var (preview, area) = Columns();
            if (_model.Current == null || _model.ManageOnly)
            {
                area.width = Mathf.Min(_body.width, 26 * _unit);
                area.center = _body.center;
            }
            else
                Hero(_page, preview, _model.Current);
            bool manage = _model.Page == SavePage.Manage;
            int count = manage ? (_model.Expansion && _model.Title ? 3 : 2) : _model.CanQuit ? 5 : 4;
            float step = Mathf.Min(_unit * (manage ? 7 : 6), area.height / count);
            var row = new Rect(area.x, area.center.y - count * step / 2, area.width, manage ? step * .93f : step);
            if (manage)
            {
                Option(row, SaveAction.Import, "＋", T("导入存档", "匯入存檔"), T("选择存档文件或文件夹", "選擇存檔檔案或資料夾"));
                row.y += step;
                if (_model.Expansion && _model.Title)
                {
                    Option(row, SaveAction.ImportCompletion, "↶", T("导入通关档", "匯入通關檔"),
                        T("用于新故事的继承", "用於新故事的繼承"));
                    row.y += step;
                }
                Option(row, SaveAction.Delete, "−", T("删除存档", "刪除存檔"), T("选择要删除的手动存档", "選擇要刪除的手動存檔"));
            }
            else
            {
                Option(row, SaveAction.Save, "＋", T("保存进度", "保存進度"),
                    _model.CanSave ? T("新建存档或覆盖旧档", "新建存檔或覆蓋舊檔") : T("当前无法保存", "目前無法保存"), _model.CanSave);
                row.y += step;
                Option(row, SaveAction.Load, "→", T("读取进度", "讀取進度"), T("从手动或自动存档继续", "從手動或自動存檔繼續"));
                row.y += step;
                Option(row, SaveAction.Settings, "", T("游戏设置", "遊戲設定"), "");
                row.y += step;
                Option(row, SaveAction.ReturnTitle, "↶", T("返回标题", "返回標題"), "");
                if (_model.CanQuit)
                {
                    row.y += step;
                    Option(row, SaveAction.Quit, "×", T("退出游戏", "退出遊戲"), "");
                }
            }
            Hints();
        }

        private void SaveOptions()
        {
            var (preview, area) = Columns();
            Hero(_page, preview, _model.Current);
            float step = Mathf.Min(area.height * .46f, 8.3f * _unit);
            var r = new Rect(area.x, area.center.y - step, area.width, .84f * step);
            string detail = !_model.Ready ? T("正在查找空位…", "正在查找空位…") :
                _model.Failed ? T("无法核对存档", "無法核對存檔") :
                _model.Empty == 0 ? T("没有可用空位", "沒有可用空位") :
                T($"使用空位 {_model.Empty:00}，保留所有旧档", $"使用空位 {_model.Empty:00}，保留所有舊檔");
            Option(r, SaveAction.Create, "＋", T("新建存档", "新建存檔"), detail, _model.Empty > 0);
            r.y += step;
            Option(r, SaveAction.Pick, "⇄", T("选择旧档覆盖", "選擇舊檔覆蓋"),
                T("仅可替换手动存档", "僅可替換手動存檔"), _model.CanReplace);
            Hints();
            Text(_page, T("自动存档不参与覆盖", "自動存檔不參與覆蓋"), _footer, .93f, "muted", TextAnchor.MiddleRight);
        }

        private void Option(Rect r, SaveAction action, string icon, string caption, string detail, bool enabled = true)
        {
            var box = ActionBox(_page, r, action, enabled);
            box.SetEnabled(enabled);
            AddWash(box, r.width, r.height);
            float u = _unit;
            float size = Mathf.Min(3.5f * u, r.height * .8f);
            float x = size + 1.3f * u;
            float width = r.width - x - 1.5f * u;
            if (_model.Page != SavePage.System || action == SaveAction.Save)
                Box(box, new Rect(0, 0, r.width, 1), "line");
            Box(box, new Rect(0, r.height - 1, r.width, 1), "line");
            var dial = new Rect(.48f * u, (r.height - size) / 2, size, size);
            Box(box, dial).generateVisualContent += MenuArt.DrawDial;
            if (action == SaveAction.Settings)
                Icon(box, "System", dial.center.x - size * .22f, dial.center.y, size * .44f, Gold);
            else
                Text(box, icon, dial, 1.55f, "caption", TextAnchor.MiddleCenter);
            bool two = detail.Length > 0 && r.height > u * 3;
            Text(box, caption, new Rect(x, two ? r.height * .07f : 0, width, two ? r.height * .51f : r.height),
                1.28f, "caption");
            if (two)
                Text(box, detail, new Rect(x, r.height * .52f, width, r.height * .39f), .92f, "muted");
            Text(box, "〉", new Rect(r.width - 1.4f * u, 0, u * 1.4f, r.height), 1, "gold");
        }

        private static void AddWash(VisualElement target, float width, float height)
        {
            var wash = Box(target, new Rect(0, 0, width, height), "wash");
            wash.generateVisualContent += MenuArt.DrawFocus;
        }

        private void Hints()
        {
            if (_portrait)
                return;
            _hint = Box(_page, new Rect(_footer.x, _footer.y, _footer.width * .6f, _footer.height));
            _hint.style.flexDirection = FlexDirection.Row;
            _hint.style.alignItems = Align.Center;
            AddHint("move-key", "", "key");
            AddHint("", T("选择", "選擇"), "hint");
            AddHint("confirm-key", "", "key");
            AddHint("", T("确认", "確認"), "hint");
            AddHint("back-key", "", "key");
            AddHint("", "返回", "hint");
            MenuPrompts.Layout(_hint, _unit * .94f);

            void AddHint(string name, string text, string style)
            {
                var label = new GameLabel(text) { name = name, pickingMode = PickingMode.Ignore };
                label.AddToClassList(style);
                label.AddToClassList("muted");
                _hint.Add(label);
            }
        }

        private void UpdateHints()
        {
            bool pad = _prompts.Mode == MenuDevice.Gamepad;
            bool keys = pad || _prompts.Mode == MenuDevice.Keyboard;
            if (_hint != null)
            {
                if (_until > 0)
                    _hint.style.visibility = Visibility.Hidden;
                else
                    _prompts.Apply(_hint, T("十字键", "十字鍵"));
            }
            for (int i = 0; i < _choices.Count; i++)
            {
                var button = _choices[i];
                if (button.Q<Label>("submit") is not { } key)
                    continue;
                bool visible = keys && _focus == i;
                key.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                key.text = _prompts.Confirm;
                button.Q<Label>(className: "caption").style.paddingRight =
                    visible && _model.Page != SavePage.ReturnTitle ? _unit * 3.7f : 0;
            }
            if (_manage != null)
                _manage.text = (_portrait ? "" : _prompts.Shortcut + "  ") + T("存档管理", "存檔管理");
            if (_left != null)
            {
                _left.style.display = _right.style.display = keys ? DisplayStyle.Flex : DisplayStyle.None;
                _left.text = pad && !string.IsNullOrEmpty(_prompts.LeftShoulder) ? _prompts.LeftShoulder : "←";
                _right.text = pad && !string.IsNullOrEmpty(_prompts.RightShoulder) ? _prompts.RightShoulder : "→";
            }
            if (_confirmKey != null)
            {
                _confirmKey.text = _prompts.Confirm;
                _confirmKey.style.display = keys ? DisplayStyle.Flex : DisplayStyle.None;
                _actionLabel.style.paddingRight = keys ? _unit * 3.7f : 0;
            }
        }
    }
}

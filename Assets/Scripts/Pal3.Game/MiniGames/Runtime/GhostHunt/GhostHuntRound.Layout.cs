// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System.Collections.Generic;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;
    using Style = GhostHuntPanel.Style;

    internal sealed partial class GhostHuntRound
    {
        private float _hudWidth;
        private GhostHuntPanel _reticle;
        private TextMeshProUGUI _modeLabel, _turnLabel, _leaveLabel;
        private readonly List<RectTransform> _markers = new();

        private void InitializeHud()
        {
            _touchControls = Application.isMobilePlatform;
            _leaveLabel = _leave.GetComponentInChildren<TextMeshProUGUI>(true);
            _modeLabel = _mode.GetComponentInChildren<TextMeshProUGUI>(true);
            _turnLabel = _turn.GetComponentInChildren<TextMeshProUGUI>(true);
            foreach (var button in _buttons)
            {
                var direction = button == _up ? Vector2.up : button == _down ? Vector2.down :
                    button == _left || button == _previous ? Vector2.left :
                    button == _right || button == _next ? Vector2.right : Vector2.zero;
                var style = direction != Vector2.zero ? Style.Arrow :
                    button == _use || button == _start ? Style.Primary : Style.Button;
                var image = button.GetComponent<Image>();
                image.sprite = null;
                image.color = Color.clear;
                // Inset the artwork without shrinking the touch target.
                var face = GhostHuntPanel.Add((RectTransform)button.transform, style, direction);
                face.rectTransform.anchorMin = Vector2.one * .08f;
                face.rectTransform.anchorMax = Vector2.one * .92f;
                button.targetGraphic = face;
                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                label.color = style == Style.Primary ? new Color32(255, 243, 206, 255) : new Color32(235, 245, 255, 255);
                if (style == Style.Arrow)
                    label.enabled = false;
            }

            var reticle = MiniGameScreen.Rect("Placement", _screen.Board, new Vector2(34, 34), Vector2.zero);
            _reticle = GhostHuntPanel.Add(reticle, Style.Cursor);
            Backdrop(_screen.Status);
            Backdrop(_selection);
            Backdrop(_hint);
            _selection.color = new Color32(255, 228, 167, 255);
            _hint.color = new Color32(202, 231, 248, 255);
            _facing.rectTransform.sizeDelta = new Vector2(124, 28);
            _facing.fontSize = 18;
        }

        private static void Backdrop(TextMeshProUGUI label)
        {
            var rect = label.rectTransform;
            var panel = MiniGameScreen.Rect("Caption", rect.parent, rect.sizeDelta, rect.anchoredPosition);
            panel.SetSiblingIndex(rect.GetSiblingIndex());
            rect.SetParent(panel, false);
            rect.anchoredPosition = Vector2.zero;
            GhostHuntPanel.Add(panel, Style.Caption);
            label.enableAutoSizing = true;
            label.fontSizeMin = 14;
            label.margin = new Vector4(10, 2, 10, 2);
        }

        private void UpdateViewport()
        {
            // Root follows the safe area. Undo its scale and asymmetric inset for
            // the scene and its pointer surface only. Keep all controls on Root.
            var root = _screen.Root;
            float scale = root.localScale.x;
            if (scale <= 0)
                return;
            Vector2 size = _screen.IsManual ? root.sizeDelta :
                ((RectTransform)_screen.Canvas.transform).rect.size / scale;
            if (size.x <= 0 || size.y <= 0)
                return;
            if (_screen.Board.sizeDelta != size)
            {
                _screen.Board.sizeDelta = size;
                _stage.ResizeView(size);
            }
            _screen.Board.anchoredPosition = -root.anchoredPosition / scale;
            if (!_touchControls || Application.isMobilePlatform || _hudWidth == 0)
                LayoutSafeArea(_screen.IsManual ? size : Screen.safeArea.size);
        }

        internal void ApplyTouchLayout(Vector2 safeSize)
        {
            bool changed = !_touchControls;
            _touchControls = true;
            if (changed)
                _hudWidth = 0;
            LayoutSafeArea(safeSize);
            if (!changed)
                return;
            if (_finished || _confirmEditingExit)
                ShowResult();
            else if (_editing)
            {
                _startLabel.text = "开始";
                RefreshEditingControls();
            }
            else
                _hint.text = PlayingHint;
        }

        private void LayoutSafeArea(Vector2 safeSize)
        {
            float width = safeSize.y > 0 ? Mathf.Max(800f, 600f * safeSize.x / safeSize.y) : 800f;
            if (Mathf.Approximately(width, _hudWidth))
                return;
            _hudWidth = width;
            ArrangeControls();
        }

        private void ArrangeControls()
        {
            float half = _hudWidth * .5f;
            float key = _touchControls ? 72 : 54;
            float action = _touchControls ? 154 : 142;
            float edge = half - action * .5f - 16;
            bool modal = _finished || _confirmEditingExit;
            bool choice = HasChoice;
            _selection.transform.parent.gameObject.SetActive(!modal);
            if (modal)
            {
                PlaceCaption(_screen.Status, 100, 500, 50, 26);
                PlaceCaption(_hint, 44, 500, 54, 20);
                Place(_use, choice ? -113 : 0, -40, 208, key);
                Place(_start, 113, -40, 208, key);
                Place(_forfeit, 0, -40, 250, key);
                return;
            }
            PlaceCaption(_screen.Status, 249, Mathf.Min(760, _hudWidth - 36), 42, 21);
            PlaceCaption(_hint, 199, Mathf.Min(440, _hudWidth - 372), 44, 18);
            float description = Mathf.Min(370, _hudWidth - 240);
            float selector = description * .5f + key * .5f + 8;
            PlaceCaption(_selection, -252, description, key * .78f, 20);
            Place(_previous, -selector, -252, key, key);
            Place(_next, selector, -252, key, key);
            Place(_leave, -edge, 180, action, key);
            Place(_mode, -edge, 180 - key - 2, action, key);
            Place(_start, edge, 180, action, key);
            Place(_delete, edge, 180 - key - 2, action, key);
            Place(_turn, edge, -146 + key + 3, action, key);
            Place(_use, edge, -146, action, key);

            float pad = -half + 1.5f * key + 20;
            float row = -94;
            Place(_left, pad - key - 4, row, key, key);
            Place(_right, pad + key + 4, row, key, key);
            Place(_up, pad, row + key + 4, key, key);
            Place(_down, pad, row - key - 4, key, key);
        }

        private void Place(Button button, float x, float y, float width, float height)
        {
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
            label.rectTransform.anchoredPosition = Vector2.zero;
            label.rectTransform.sizeDelta = rect.sizeDelta * .84f - new Vector2(12, 6);
            label.fontSize = _touchControls ? 20 : 17;
        }

        private static void PlaceCaption(TextMeshProUGUI label, float y, float width, float height, float font)
        {
            var panel = (RectTransform)label.transform.parent;
            panel.anchoredPosition = new Vector2(0, y);
            label.rectTransform.sizeDelta = panel.sizeDelta = new Vector2(width, height);
            label.fontSizeMax = font;
        }

        private void UpdatePlacementMarkers()
        {
            bool show = _editing && !_propsMode && !_confirmEditingExit && !_finished;
            _leaveLabel.text = show && _placingTrap != null ? Caption("取消布置", "取消布置 · B") : Caption("离开", "离开 · B");
            _delete.gameObject.SetActive(show && _placingTrap == null);
            _reticle.gameObject.SetActive(show);
            _facing.gameObject.SetActive(show);
            if (show)
            {
                bool allowed = PlacementAllowed(_position);
                _facing.text = allowed ? _placingTrap == null ? "位置可用" : "可确认" : "不可布置";
                _facing.color = allowed ? new Color32(131, 255, 217, 255) : new Color32(255, 166, 136, 255);
                _stage.Project(_position, out Vector2 center);
                _stage.Project(_position + _aim, out Vector2 ahead);
                Vector2 direction = ((ahead - center) * _screen.Board.sizeDelta).normalized;
                _reticle.color = _facing.color;
                var cursor = (RectTransform)_reticle.transform.parent;
                cursor.anchoredPosition = center * _screen.Board.sizeDelta;
                cursor.up = direction;
                _facing.rectTransform.anchoredPosition = cursor.anchoredPosition + Vector2.up * 39;
            }

            int count = 0;
            if (show)
            {
                foreach (Trap trap in _traps)
                {
                    if (!_stage.Project(trap.Position, out Vector2 point))
                        continue;
                    if (count == _markers.Count)
                    {
                        var marker = MiniGameScreen.Rect("Placed trap", _screen.Board, new Vector2(18, 18), Vector2.zero);
                        GhostHuntPanel.Add(marker, Style.Marker);
                        _markers.Add(marker);
                    }
                    var rect = _markers[count++];
                    rect.gameObject.SetActive(true);
                    rect.anchoredPosition = point * _screen.Board.sizeDelta + Vector2.up * 12;
                }
            }
            for (int i = count; i < _markers.Count; i++)
                _markers[i].gameObject.SetActive(false);
        }
    }
}
#endif

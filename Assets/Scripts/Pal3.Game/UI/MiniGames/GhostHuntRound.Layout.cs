// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class GhostHuntRound
    {
        private float _hudWidth;
        private Rect _directionArea, _selectorArea;
        private VisualElement _bossMarker, _bossArrow;
        private bool _bossLabelBelow;
        private Label _reticle;
        private Label _modeLabel, _turnLabel, _leaveLabel;
        private readonly List<VisualElement> _markers = new();

        private void InitializeHud()
        {
            _touchControls = Application.isMobilePlatform;
            _leaveLabel = _leave.Q<Label>();
            _modeLabel = _mode.Q<Label>();
            _turnLabel = _turn.Q<Label>();
            _bossMarker = MiniGameHud.Caption(_screen.Root, "红葵", default);
            _bossMarker.AddToClassList("plaque");
            _bossArrow = MiniGameHud.Caption(_bossMarker, "›", default, 28);
            _bossArrow.AddToClassList("gold");
            _bossMarker.visible = false;
            _reticle = MiniGameHud.Caption(_screen.Board, "△", default, 32);
            _selection.AddToClassList("plaque");
            _selection.AddToClassList("gold");
            _hint.AddToClassList("plaque");
            _hint.style.whiteSpace = WhiteSpace.Normal;
            _use.AddToClassList("selected");
        }

        private void UpdateViewport()
        {
            Vector2 size = (Vector2)_screen.ViewportPixels / _screen.Hud.Scale;
            if (_screen.BoardSize != size)
            {
                _screen.SizeBoard(size);
                _stage.ResizeView(size);
            }
            if (!_touchControls || Application.isMobilePlatform || _hudWidth == 0)
                LayoutSafeArea(size);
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
                RefreshEditingControls();
            else
                SetAiming(_aimOnly);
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
            float key = _touchControls ? 62 : 54;
            float action = _touchControls ? 154 : 142;
            float edge = half - action * .5f - 16;
            bool modal = _finished || _confirmEditingExit;
            _selection.visible = !modal;
            if (modal)
                return;
            PlaceCaption(_hint, 207, Mathf.Min(640, _hudWidth - 72), 54, 17);
            PlaceCaption(_selection, -183, 390, 42, 17);
            float gap = 9;
            float stride = Mathf.Min(134, (_hudWidth - 34) / 7);
            float y = -251;
            Place(_previous, -3 * stride, y, stride - gap, key);
            Place(_mode, -2 * stride, y, stride - gap, key);
            Place(_next, -stride, y, stride - gap, key);
            Place(_use, 0, y, stride - gap, key);
            Place(_delete, stride, y, stride - gap, key);
            Place(_start, 2 * stride, y, stride - gap, key);
            Place(_leave, 3 * stride, y, stride - gap, key);
            Place(_turn, edge, -148, action, key);
            _selectorArea = new Rect(-stride * 3.5f, -300, stride * 7, 48 + key * .5f);
            float pad = -half + 1.5f * key + 20;
            float row = -70;
            float reach = 1.5f * key + 4;
            _directionArea = new Rect(pad - reach, row - reach, reach * 2, reach * 2);
            Place(_left, pad - key - 4, row, key, key);
            Place(_right, pad + key + 4, row, key, key);
            Place(_up, pad, row + key + 4, key, key);
            Place(_down, pad, row - key - 4, key, key);
        }

        private void Place(VisualElement button, float x, float y, float width, float height)
        {
            MiniGameScreen.Center(button, new Vector2(x, y), new Vector2(width, height));
            var label = button.Q<Label>();
            label.style.width = label.style.height = Length.Percent(100);
            label.style.fontSize = _touchControls ? 18 : 16;
            label.style.whiteSpace = WhiteSpace.Normal;
        }

        private static void PlaceCaption(Label label, float y, float width, float height, float font)
        {
            MiniGameScreen.Center(label, new Vector2(0, y), new Vector2(width, height));
            label.style.fontSize = font;
        }

        private void UpdateBossMarker()
        {
            // The spawn bank is boss-first. Track the rendered pose, including jumps.
            bool visible = !_editing && !_finished && _bossHp > 0 && _ghosts.Count > 0 &&
                _ghosts[0].Type == 0 && _ghosts[0].Recovery.ActorEnabled;
            if (_bossMarker.visible != visible)
                _bossMarker.visible = visible;
            if (!visible)
            {
                _bossLabelBelow = false;
                return;
            }

            Vector3 world = _ghosts[0].Actor.Root.transform.position;
            Vector2 target;
            if (_stage.ProjectInsideDepth(world, out var viewport))
                target = viewport * _screen.BoardSize;
            else
            {
                // A target behind the camera would project onto the opposite edge.
                Vector3 offset = world - (_fixedCamera ?? _position);
                target = new Vector2(offset.x, offset.z).normalized * _hudWidth;
            }

            // Keep the tag clear of the top captions, selector and side controls.
            // Near the top, put the label below the actor so clamping cannot
            // cover her. A distant target still gets a pointer at the edge.
            // The original dizzy animation occupies the space above her head.
            const float gap = 64f;
            const float top = 142f;
            float above = _bossEmote.IsShowing ? 112f : gap;
            // Keep a small hysteresis band so a bobbing actor cannot flip
            // the label and arrow on successive frames at the top caption.
            float margin = _bossLabelBelow ? 12f : 0f;
            float left = _directionArea.xMax + 44;
            float right = _hudWidth * .5f - 212;
            float x = Mathf.Clamp(target.x, left, right);
            Vector2 upper = new(x, target.y + above);
            Vector2 lower = new(x, target.y - gap);
            Vector2 player = Vector2.zero;
            if (_stage.ProjectInsideDepth(_player.Root.transform.position, out var playerView))
                player += playerView * _screen.BoardSize;
            // Keep the nameplate off the player's body and the selected throw point.
            player.y += 14f;
            bool showCursor = _propCursor.visible;
            Vector2 cursor = _virtualPropNdc * .5f * _screen.BoardSize;
            float cursorHalf = showCursor ? 12 : 0f;
            float arrowHalf = showCursor ? 12 : 0f;
            _bossLabelBelow = upper.y > top - margin ||
                lower.y >= -176 && Obscures(upper, margin) && !Obscures(lower, 0f);
            Vector2 label = _bossLabelBelow ? lower : upper;
            label.y = Mathf.Clamp(label.y, -176, top);

            // Try nearby positions first. At a screen edge both may be
            // blocked, but the two edges and midpoint are far enough apart
            // that the player and cursor can cover at most two of the three.
            if (Obscures(label, 0f))
            {
                const float shift = 104f;
                label.x = FreeX(Mathf.Min(x + shift, right)) ?? FreeX(Mathf.Max(x - shift, left)) ??
                    FreeX((left + right) * .5f) ?? FreeX(left) ?? right;
            }
            MiniGameScreen.Center(_bossMarker, label, new Vector2(68, 32));
            var (direction, pointerOffset) = ArrowAt(label);
            MiniGameScreen.Center(_bossArrow, pointerOffset, Vector2.one * 24);
            _bossArrow.style.rotate = new Rotate(Angle.Degrees(-Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg));

            float? FreeX(float candidate) => Obscures(new Vector2(candidate, label.y), 0f) ? null : candidate;

            (Vector2 Direction, Vector2 Offset) ArrowAt(Vector2 point)
            {
                Vector2 heading = (target - point).normalized;
                if (heading == Vector2.zero)
                    heading = Vector2.down;
                return (heading, heading * (24 + 16 * Mathf.Abs(heading.x)));
            }

            bool Obscures(Vector2 point, float extra)
            {
                if (Mathf.Abs(point.x - player.x) < 52 + extra && Mathf.Abs(point.y - player.y) < 34 + extra)
                    return true;
                if (!showCursor)
                    return false;
                if (Mathf.Abs(point.x - cursor.x) < 44 + extra && Mathf.Abs(point.y - cursor.y) < 28 + extra)
                    return true;

                // A clamped label can point diagonally. Test the rotated square's
                // bounds at this candidate without expanding the rest of the label.
                var (heading, arrowOffset) = ArrowAt(point);
                float clearance = cursorHalf + arrowHalf * (Mathf.Abs(heading.x) + Mathf.Abs(heading.y)) + extra;
                Vector2 delta = cursor - point - arrowOffset;
                return Mathf.Abs(delta.x) < clearance && Mathf.Abs(delta.y) < clearance;
            }
        }

        private void UpdatePlacementMarkers()
        {
            bool show = _editing && !_propsMode && !_confirmEditingExit && !_finished;
            _delete.visible = show && _placingTrap == null;
            _reticle.visible = show;
            _facing.visible = show;
            if (show)
            {
                bool allowed = PlacementAllowed(_position);
                _facing.text = allowed ? _placingTrap == null ? "位置可用" : "可确认" : "不可布置";
                _facing.style.color = (Color)(allowed ? new Color32(131, 255, 217, 255) : new Color32(255, 166, 136, 255));
                _stage.Project(_position, out Vector2 center);
                _stage.Project(_position + _aim, out Vector2 ahead);
                Vector2 direction = ((ahead - center) * _screen.BoardSize).normalized;
                _reticle.style.color = _facing.style.color;
                Vector2 position = center * _screen.BoardSize;
                MiniGameScreen.Center(_reticle, position, Vector2.one * 44);
                _reticle.style.rotate = new Rotate(Angle.Degrees(Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg));
                MiniGameScreen.Center(_facing, position + Vector2.up * 39, new Vector2(124, 28));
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
                        var marker = MiniGameHud.Caption(_screen.Board, "◇", default);
                        marker.AddToClassList("gold");
                        _markers.Add(marker);
                    }
                    var rect = _markers[count++];
                    rect.visible = true;
                    MiniGameScreen.Center(rect, point * _screen.BoardSize + Vector2.up * 12, Vector2.one * 20);
                }
            }
            for (int i = count; i < _markers.Count; i++)
                _markers[i].visible = false;
        }
    }
}
#endif

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using Engine.Extensions;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        private readonly GhostHuntNavProjection _navProjection;
        private readonly TextMeshProUGUI _propCursor;
        private Vector2 _virtualPropNdc;
        private Vector2? _lastPropPointer;
        private bool _virtualPropPointer = true;
        private bool _useVirtualPropTarget;

        // Mouse uses its live position at Use, like the original RButton path.
        // Controller/touch aiming is an explicit virtual cursor in the view,
        // initialized at its center; it never invents a forward world distance.
        private Vector2? CurrentPropPointer => _screen.IsInputBlocked
            ? null
            : _screen.Input.DeviceSample
                ? (_screen.Input.Secondary ? Mouse.current?.position.ReadValue() : Pointer.current?.position.ReadValue())
                : _screen.Input.PointerPosition;

        private void PreparePropInput(float delta)
        {
            UpdateViewport();

            // Only Screen.Advance calls this hook, after assigning this frame's
            // complete device snapshot. UI button callbacks use their explicit
            // virtual target and never reprocess last frame's Aim/Secondary.
            MiniGameInput input = _screen.Input;
            Vector2? pointer = input.PointerPosition;
            if (pointer.HasValue)
            {
                if (input.PointerFromTouch)
                    _virtualPropPointer = true;
                else if (!_aimOnly && pointer != _lastPropPointer)
                {
                    Vector2 ndc = PointerPropNdc(pointer.Value);
                    if (IsOverControl(pointer.Value))
                        _virtualPropPointer = true;
                    else if (InsidePropView(ndc))
                    {
                        _virtualPropPointer = false;
                        _virtualPropNdc = ndc; // UI Use retains the last in-view target.
                    }
                }
                _lastPropPointer = pointer;
            }
            if (!_editing && input.Aim.sqrMagnitude > .1f)
            {
                _virtualPropPointer = true;
                _virtualPropNdc += input.Aim * (1.5f * delta);
                _virtualPropNdc = Vector2.Max(-Vector2.one, Vector2.Min(Vector2.one, _virtualPropNdc));
            }
            // Secondary is the physical mouse's right-button edge. Its live
            // position takes ownership even after stick aiming, without first
            // requiring that mouse to move (or Pointer.current to be a mouse).
            if (input.Secondary && pointer.HasValue)
            {
                _virtualPropPointer = false;
                Vector2 ndc = PointerPropNdc(pointer.Value);
                if (InsidePropView(ndc))
                    _virtualPropNdc = ndc;
            }
        }

        private static bool InsidePropView(Vector2 ndc) => ndc.x >= -1f && ndc.x <= 1f && ndc.y >= -1f && ndc.y <= 1f;

        private UnityEngine.Camera PointerCamera => _screen.IsManual ? _screen.Canvas.worldCamera : null;

        private Vector2 PointerPropNdc(Vector2 pointer)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_screen.Board, pointer, PointerCamera, out Vector2 boardPoint);
            return _stage.ProjectionNdc(boardPoint);
        }

        private bool IsOverControl(Vector2 pointer)
        {
            // Keep the last field target when a mouse moves onto a button.
            var camera = PointerCamera;
            foreach (var button in _buttons)
                if (button.isActiveAndEnabled &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)button.transform, pointer, camera))
                    return true;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(_screen.Root, pointer, camera, out var point) &&
                IsControlArea(point);
        }

        // Non-interactive captions and the gaps between buttons let clicks
        // through to the board. Use the same safe-area coordinates for hover and press.
        private bool IsControlArea(Vector2 point)
        {
            return _up.isActiveAndEnabled && _directionArea.Contains(point) || _selectorArea.Contains(point) ||
                OnCaption(_screen.Status) || OnCaption(_hint) ||
                Between(_turn, _use) || Between(_leave, _mode) || Between(_start, _delete);

            bool OnCaption(TextMeshProUGUI caption)
            {
                var panel = (RectTransform)caption.transform.parent;
                return caption.isActiveAndEnabled && panel.rect.Contains(point - panel.anchoredPosition);
            }

            bool Between(Button upper, Button lower)
            {
                if (!upper.isActiveAndEnabled || !lower.isActiveAndEnabled)
                    return false;
                var top = (RectTransform)upper.transform;
                var bottom = (RectTransform)lower.transform;
                return point.y <= top.anchoredPosition.y && point.y >= bottom.anchoredPosition.y &&
                    Mathf.Abs(point.x - top.anchoredPosition.x) <= top.rect.width * .5f;
            }
        }

        private void PrimaryFromButton()
        {
            // Mouse/touch clicks use the selected cursor, never the button position.
            _useVirtualPropTarget = true;
            if (!_editing)
                _virtualPropPointer = true;
            try
            {
                Primary();
            }
            finally
            {
                _useVirtualPropTarget = false;
            }
        }

        private void SelectVirtualPropCursor(Vector2 boardPoint)
        {
            _virtualPropNdc = _stage.ProjectionNdc(boardPoint);
            _virtualPropPointer = true;
        }

        private Vector2 CurrentPropNdc()
        {
            if (_useVirtualPropTarget)
                return _virtualPropNdc;
            // Native physical use runs within Advance's current input snapshot.
            // Read its live position here without replaying Aim or old edges.
            Vector2? pointer = CurrentPropPointer;
            if (!_virtualPropPointer && pointer.HasValue)
                return PointerPropNdc(pointer.Value);
            return _virtualPropNdc;
        }

        private GameBoxVector3 ProjectNativePropTarget(Vector2 ndc)
        {
            _stage.ProjectionRay(ndc, out Vector3 eye, out Vector3 origin, out Vector3 direction);
            // Direction is dimensionless: reflect X, without scaling by20.
            var nativeDirection = new GameBoxVector3(-direction.x, direction.y, direction.z);
            return _navProjection.ProjectTarget(eye.ToGameBoxPosition(), origin.ToGameBoxPosition(),
                nativeDirection, ndc.x, ndc.y,
                (x, y) => _stage.PointScrToWorld(new Vector2(x, y)).ToGameBoxPosition());
        }

        private void RenderPropCursor()
        {
            bool visible = !_editing && !_finished && _virtualPropPointer && IsThrowable;
            _propCursor.gameObject.SetActive(visible);
            _propCursor.rectTransform.anchoredPosition = Vector2.Scale(_virtualPropNdc * .5f, _screen.Board.rect.size);
        }
    }
}
#endif

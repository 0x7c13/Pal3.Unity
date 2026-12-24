// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private bool WorldSelectionOpen => _presenter.Page is BattleHudPage.Targets or BattleHudPage.Protection ||
            _presenter.Page == BattleHudPage.Ai && _presenter.AllowToolAiEditing;

        private readonly List<string> _pickCandidates = new();
        private bool _trackingTargetMouse;

        // Hover, press and release must agree about occlusion and empty ground.
        // Attacks and group actions keep the current focus over non-targets.
        // For other actions a visible but invalid recipient blocks selection.
        private string PickWorldActor(Vector2 point, IReadOnlyList<BattleActorSnapshot> targets, bool isTouch)
        {
            if (!_viewport.Viewport.Contains(point))
                return null;

            bool viewportClick = !isTouch && MouseCanConfirmInViewport;
            var candidates = viewportClick ? targets : _actorBuffer.Capture(_battle);
            _pickCandidates.Clear();
            for (int i = 0; i < candidates.Count; i++)
                _pickCandidates.Add(candidates[i].Id);

            string hit = _preview.PickActor(point, _viewport.Viewport, _pickCandidates);
            if (hit != null)
                return viewportClick ? hit : FindActor(targets, hit)?.Id;

            if (isTouch)
            {
                float nearest = 28f * 28f;
                for (int i = 0; i < targets.Count; i++)
                {
                    string id = targets[i].Id;
                    if (!_preview.TryActorSelectionPoint(id, _viewport.Viewport, out Vector2 center))
                        continue;
                    float distance = (center - point).sqrMagnitude;
                    if (distance < nearest || hit == null && distance == nearest)
                    {
                        nearest = distance;
                        hit = id;
                    }
                }
                if (hit != null)
                    return hit;
                // Reserve the opposite half for the touch-only Back gesture.
                if (!_viewport.SafeRect.Contains(point) ||
                    !(point.x < _viewport.SafeRect.center.x ? TouchCanConfirmFocusedOpponent : TouchCanConfirmAllies))
                    return null;
            }
            else if (!viewportClick)
                return null;

            return FindActor(targets, _presenter.Target)?.Id;
        }

        // The camera, pose and legal recipients can change under a stationary
        // mouse. Check them after synchronization, before painting the markers.
        private void UpdateMouseHover(Vector2 point, bool moved, BattleHudViewport viewport, IReadOnlyList<BattleActorSnapshot> targets)
        {
            if (!_inputEnabled || _battle == null || _preview == null)
                return;
            _viewport = viewport;
            if (_presenter.Page == BattleHudPage.Targets && _trackingTargetMouse &&
                !_navigationInput && !_touchPointer && !_presenter.CapturedPointerId.HasValue && !_retiredPointers.Contains(0))
            {
                string hit = PickWorldActor(point, targets, isTouch: false);
                _lastPointer = point;
                if (hit != _pointerTarget || hit != null && hit != _presenter.Target)
                {
                    _pointerTarget = hit;
                    if (hit != null)
                        _presenter.HoverTarget(hit);
                    _repaint?.Invoke();
                }
            }
            else if (moved)
                SendMouseHover(point);
            else if (!_touchPointer && !viewport.Viewport.Contains(point))
                // An overlay control masks the world without taking navigation focus.
                _pointerTarget = null;
        }

        private bool MouseCanConfirmInViewport => SelectingAll || _presenter.Page == BattleHudPage.Targets &&
            _presenter.Command.Action == BattleAction.Attack && _presenter.Target != null;

        private bool SelectingAll => _presenter.Page == BattleHudPage.Targets && _presenter.Target != null &&
            _presenter.Range is BattleTargetRange.OwnAll or BattleTargetRange.OpponentAll;

        private bool TouchCanConfirmAllies => SelectingAll && _presenter.Range == BattleTargetRange.OwnAll;

        private bool TouchCanConfirmFocusedOpponent => _presenter.Page == BattleHudPage.Targets &&
            _presenter.Target != null && _presenter.Range is
                BattleTargetRange.OpponentSingle or BattleTargetRange.OpponentRow or
                BattleTargetRange.OpponentColumn or BattleTargetRange.OpponentAll;

        private IReadOnlyList<BattleActorSnapshot> WorldSelectionActors() => _presenter.Page switch
        {
            BattleHudPage.Targets => _presenter.Targets,
            BattleHudPage.Protection => _battle.Actors.Where(actor => actor.Side == BattleSide.Ally &&
                _battle.CanSetProtection(_presenter.Controller, actor.Id) == null).ToArray(),
            BattleHudPage.Ai when _presenter.AllowToolAiEditing => _battle.Actors,
            _ => Array.Empty<BattleActorSnapshot>()
        };

        private string WorldActorControl(string actor) => actor == null ? null : _presenter.Page switch
        {
            BattleHudPage.Targets => "target:" + actor,
            BattleHudPage.Protection => "protect:" + actor,
            BattleHudPage.Ai => "ai-actor:" + actor,
            _ => null
        };

        private readonly List<(string Id, float X, float Y)> _focusPositions = new();

        private void PublishFocusLayout(IReadOnlyList<BattleActorSnapshot> targets = null)
        {
            if (_preview == null || _viewport.Scale <= 0)
                return;

            // Keep hit controls first so a projected actor can override the same ID.
            // Avoid initializing a chain of generic LINQ iterators on the first IL2CPP frame.
            _focusPositions.Clear();
            foreach (var control in _hitControls)
            {
                Vector2 center = control.Rect.center;
                _focusPositions.Add((control.Id, center.x, center.y));
            }
            if (WorldSelectionOpen && _presenter.Page != BattleHudPage.Protection)
            {
                var actors = _presenter.Page == BattleHudPage.Targets && targets != null ? targets : WorldSelectionActors();
                for (int i = 0; i < actors.Count; i++)
                {
                    string id = actors[i].Id;
                    if (!_preview.TryActorSelectionPoint(id, _viewport.Viewport, out Vector2 screen))
                        continue;
                    Vector2 point = _viewport.ToCanvas(screen);
                    _focusPositions.Add((WorldActorControl(id), point.x, point.y));
                }
            }
            _presenter.SetFocusLayout(_focusPositions);
        }
    }
}

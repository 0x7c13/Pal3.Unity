// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private bool WorldSelectionOpen => _presenter.Page is BattleHudPage.Targets or BattleHudPage.Protection ||
            _presenter.Page == BattleHudPage.Ai && _presenter.AllowToolAiEditing;

        private readonly List<string> _pickCandidates = new();
        private bool _trackingTargetMouse;

        // The whole card masks the scene and the touch shortcuts for empty ground.
        // The new HUD accepts the entire card for touch and mouse. Classic uses only the portrait.
        private int StateCardAt(Vector2 point, out bool portrait)
        {
            portrait = false;
            int count = _battle.HudAllyCount;
            for (int i = 0; i < count; i++)
            {
                if (ToolkitActive)
                {
                    if (_partyTargets[i].Contains(point))
                    {
                        portrait = true;
                        return i;
                    }
                    continue;
                }
                Rect card = _viewport.StateCard(i, count);
                float scale = card.height / BattleHudLayout.StateCardHeight;
                // The GP bar and status icons extend past the panel artwork.
                card.width = BattleHudLayout.StateCardContentWidth * scale;
                card.height += 2 * scale;
                if (!card.Contains(point))
                    continue;
                portrait = _layout.StatePortrait(card.position, !_layout.IsPal3A && i == 0, scale).Contains(point);
                return i;
            }
            return -1;
        }

        // Hover, press and release must agree about occlusion and empty ground.
        // Attacks and group actions keep the current focus over non-targets.
        // For other actions a visible but invalid recipient blocks selection.
        private string PickWorldActor(Vector2 point, IReadOnlyList<BattleActorSnapshot> targets, bool isTouch)
        {
            if (!_viewport.Viewport.Contains(point))
                return null;

            if (_presenter.Page == BattleHudPage.Targets)
            {
                Vector2 canvas = _viewport.ToCanvas(point);
                if (ToolkitActive && ShowTargetBack && TargetBackBounds.Contains(canvas))
                    return null;
                int card = StateCardAt(canvas, out bool portrait);
                if (card >= 0)
                {
                    // Cards always display the party. Own/Opponent ranges are
                    // relative to the caster, who can be a manually controlled enemy.
                    if (!portrait || targets.Count == 0 || targets[0].Side != BattleSide.Ally)
                        return null;
                    // Any portrait confirms the party as a group, even a fallen member.
                    string ally = SelectingAll ? _presenter.Target : _battle.HudAllyId(card);
                    return FindActor(targets, ally)?.Id;
                }
            }

            bool viewportClick = !isTouch && MouseCanConfirmInViewport;
            // Protection and AI already supply every actor. For targeted actions
            // include non-recipients whenever they can occlude a legal target.
            var candidates = !viewportClick && _presenter.Page == BattleHudPage.Targets ? _actorBuffer.Capture(_battle) : targets;
            _pickCandidates.Clear();
            for (int i = 0; i < candidates.Count; i++)
                _pickCandidates.Add(candidates[i].Id);

            string hit = _preview.PickActor(point, _viewport.Viewport, _pickCandidates);
            if (hit != null)
            {
                if (viewportClick)
                    return hit;
                var actor = FindActor(targets, hit);
                if (actor == null && isTouch && TouchCanConfirmAllies &&
                    FindActor(candidates, hit)?.Side == BattleSide.Enemy)
                    return FindActor(targets, _presenter.Target)?.Id;
                return actor != null && CanPickWorldActor(actor) ? hit : null;
            }

            if (isTouch)
            {
                float nearest = 28f * 28f;
                for (int i = 0; i < targets.Count; i++)
                {
                    string id = targets[i].Id;
                    if (!CanPickWorldActor(targets[i]) || !_preview.TryActorSelectionPoint(id, _viewport.Viewport, out Vector2 center))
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
            }

            return viewportClick || CanConfirmOnEmptyGround(point, isTouch, targets)
                ? FindActor(targets, _presenter.Target)?.Id
                : null;
        }

        private bool CanPickWorldActor(BattleActorSnapshot actor) => _presenter.Page != BattleHudPage.Protection ||
            actor.Side == BattleSide.Ally && _battle.CanSetProtection(_presenter.Controller, actor.Id) == null;

        private bool CanConfirmOnEmptyGround(Vector2 point, bool isTouch, IReadOnlyList<BattleActorSnapshot> targets)
        {
            if (_presenter.Page != BattleHudPage.Targets || targets.Count == 0 || !_viewport.SafeRect.Contains(point))
                return false;
            if (isTouch && TouchCanConfirmAllies)
                return true;
            // Manual enemy turns reverse the caster, not the sides of the field.
            bool left = point.x < _viewport.SafeRect.center.x;
            if (left != (targets[0].Side == BattleSide.Enemy))
                return false;
            return isTouch ? TouchCanConfirmFocusedOpponent : SelectingSingleEnemySpell;
        }

        // The camera, pose and legal recipients can change under a stationary
        // mouse. Check them after synchronization, before painting the markers.
        private void UpdateMouseHover(Vector2 point, bool moved, BattleHudViewport viewport, IReadOnlyList<BattleActorSnapshot> targets)
        {
            if (!_inputEnabled || _battle == null || _preview == null)
                return;
            _viewport = viewport;
            // Closing the wheel or spell list can reveal an enemy under a stationary mouse.
            if (_presenter.Page == BattleHudPage.Targets && !_navigationInput && !_touchPointer &&
                !_presenter.CapturedPointerId.HasValue && !_retiredPointers.Contains(0) &&
                (_trackingTargetMouse || !moved && _lastPointer.HasValue && viewport.Viewport.Contains(point) &&
                    (MouseCanConfirmInViewport || SelectingSingleEnemySpell)))
            {
                string hit = PickWorldActor(point, targets, isTouch: false);
                _lastPointer = point;
                if (!_trackingTargetMouse || hit != _pointerTarget || hit != null && hit != _presenter.Target)
                {
                    _trackingTargetMouse = true;
                    _pointerTarget = hit;
                    if (hit != null)
                        _presenter.HoverTarget(hit);
                    _repaint?.Invoke();
                }
            }
            else if (moved)
                SendMouseHover(point);
            else if (!_touchPointer && !viewport.Viewport.Contains(point))
            {
                // The first hover after choosing an action can already be on an overlay.
                // Invalidate the default mouse preview without taking navigation focus.
                bool clearPreview = _pointerTarget != null || PreviewMouseFocus;
                _lastPointer = point;
                _pointerTarget = null;
                if (clearPreview)
                    _repaint?.Invoke();
            }
        }

        private bool SelectingSingleEnemySpell => _presenter.TargetingMagic && _presenter.Target != null &&
            _presenter.Range == BattleTargetRange.OpponentSingle;

        private bool CanPreviewEnemyOnTouch => SelectingSingleEnemySpell ||
            _presenter.Page == BattleHudPage.Targets && _presenter.Command.Action == BattleAction.Attack;

        private bool MouseCanConfirmInViewport => SelectingAll || _presenter.Page == BattleHudPage.Targets &&
            _presenter.Command.Action == BattleAction.Attack && _presenter.Target != null;

        private bool SelectingAll => _presenter.Page == BattleHudPage.Targets && _presenter.Target != null &&
            _presenter.Range is BattleTargetRange.OwnAll or BattleTargetRange.OpponentAll;

        // Poison Dragon Gall kills an unpoisoned recipient. Require a direct tap on the intended ally.
        private bool TouchCanConfirmAllies => _presenter.Page == BattleHudPage.Targets && _presenter.Target != null &&
            _presenter.Range is BattleTargetRange.OwnSingle or BattleTargetRange.OwnAll &&
            (_presenter.Command.Action != BattleAction.Item ||
                _battle.Definitions.Items[_presenter.Command.AbilityId].Handler != BattleSpecialHandler.PoisonDragonGall);

        private bool TouchCanConfirmFocusedOpponent => _presenter.Page == BattleHudPage.Targets &&
            _presenter.Target != null && _presenter.Range is
                BattleTargetRange.OpponentSingle or BattleTargetRange.OpponentRow or
                BattleTargetRange.OpponentColumn or BattleTargetRange.OpponentAll;

        private IReadOnlyList<BattleActorSnapshot> WorldSelectionActors() => _presenter.Page switch
        {
            BattleHudPage.Targets => _actorBuffer.CaptureTargets(_battle, _presenter.Command),
            BattleHudPage.Protection => _actorBuffer.Capture(_battle),
            BattleHudPage.Ai when _presenter.AllowToolAiEditing => _actorBuffer.Capture(_battle),
            _ => Array.Empty<BattleActorSnapshot>()
        };

        private string WorldActorControl(string actor) => actor == null ? null : _presenter.Page switch
        {
            BattleHudPage.Targets => ActorControl("target:", actor),
            BattleHudPage.Protection => ActorControl("protect:", actor),
            BattleHudPage.Ai => ActorControl("ai-actor:", actor),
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

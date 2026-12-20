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

        private bool MouseCanConfirmInViewport => SelectingAll || _presenter.Page == BattleHudPage.Targets &&
            _presenter.Command.Action == BattleAction.Attack && _presenter.Target != null;

        private bool SelectingAll => _presenter.Page == BattleHudPage.Targets && _presenter.Target != null &&
            _presenter.Range is BattleTargetRange.OwnAll or BattleTargetRange.OpponentAll;

        private bool TouchCanConfirmAllies => SelectingAll && _presenter.Range == BattleTargetRange.OwnAll;

        private bool TouchCanConfirmFocusedOpponent => _presenter.Page == BattleHudPage.Targets &&
            _presenter.Target != null && _presenter.Range is
                BattleTargetRange.OpponentSingle or BattleTargetRange.OpponentRow or
                BattleTargetRange.OpponentColumn or BattleTargetRange.OpponentAll;

        private (string Control, string Actor)[] WorldSelectionActors() => _presenter.Page switch
        {
            BattleHudPage.Targets => _presenter.Targets.Select(actor => ("target:" + actor.Id, actor.Id)).ToArray(),
            BattleHudPage.Protection => _battle.Actors.Where(actor => actor.Side == BattleSide.Ally && _battle.CanSetProtection(_presenter.Controller, actor.Id) == null)
                .Select(actor => ("protect:" + actor.Id, actor.Id)).ToArray(),
            BattleHudPage.Ai when _presenter.AllowToolAiEditing => _battle.Actors.Select(actor => ("ai-actor:" + actor.Id, actor.Id)).ToArray(),
            _ => Array.Empty<(string, string)>()
        };

        private readonly List<(string Id, float X, float Y)> _focusPositions = new();

        private void PublishFocusLayout()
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
                foreach (var entry in WorldSelectionActors())
                {
                    if (!_preview.TryActorSelectionPoint(entry.Actor, _viewport.Viewport, out Vector2 screen))
                        continue;
                    Vector2 point = _viewport.ToCanvas(screen);
                    _focusPositions.Add((entry.Control, point.x, point.y));
                }
            }
            _presenter.SetFocusLayout(_focusPositions);
        }
    }
}

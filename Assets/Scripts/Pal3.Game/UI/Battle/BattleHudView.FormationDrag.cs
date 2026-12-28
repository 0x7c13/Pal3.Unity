// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private BattleSession _formationDragBattle;
        private string _formationDragActor;
        private bool _formationDragged;
        private Vector2 _formationGrabOffset, _formationDragPosition, _formationDragSize;

        private bool FormationDragActive => _formationDragBattle == _battle &&
            _presenter.Page == BattleHudPage.Formation && _presenter.CapturedPointerId.HasValue &&
            _formationDragActor != null && _presenter.FormationActor == _formationDragActor &&
            _presenter.PressedControlId == ActorControl("actor:", _formationDragActor);

        private string FormationDropControl()
        {
            if (!FormationDragActive)
                return null;
            Rect dragged = new(_formationDragPosition, _formationDragSize);
            float largest = 0;
            string selected = null;
            // DrawFormation registers slots in native order. Equal overlaps keep
            // the first slot, even when that move will later be rejected.
            foreach (var target in _hitControls)
            {
                if (!target.Id.StartsWith("slot:", StringComparison.Ordinal))
                    continue;
                float width = Math.Max(0, Math.Min(dragged.xMax, target.Rect.xMax) - Math.Max(dragged.xMin, target.Rect.xMin));
                float height = Math.Max(0, Math.Min(dragged.yMax, target.Rect.yMax) - Math.Max(dragged.yMin, target.Rect.yMin));
                float area = width * height;
                if (area > largest)
                {
                    largest = area;
                    selected = target.Id;
                }
            }
            return selected;
        }
    }
}

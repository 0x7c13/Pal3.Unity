// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private BattleSession _formationDragBattle;
        private string _formationDragActor;
        private Vector2 _formationGrabOffset, _formationDragPosition, _formationDragSize;

        private bool FormationDragActive => _formationDragBattle == _battle &&
            _presenter.Page == BattleHudPage.Formation && _presenter.CapturedPointerId.HasValue &&
            _formationDragActor != null && _presenter.FormationActor == _formationDragActor &&
            _presenter.PressedControlId == "actor:" + _formationDragActor;

        private string FormationDropControl()
        {
            if (!FormationDragActive)
                return null;
            Rect dragged = new(_formationDragPosition, _formationDragSize);
            float largest = 0;
            string selected = null;
            // Native CCBLineupWindow tests the restored 1x face rectangle in
            // slot order, before deciding whether the chosen move is legal.
            foreach (BattleSlot slot in Enum.GetValues(typeof(BattleSlot)))
            {
                string id = "slot:" + (int)slot;
                foreach (var target in _hitControls.Where(control => control.Id == id))
                {
                    float width = Math.Max(0, Math.Min(dragged.xMax, target.Rect.xMax) - Math.Max(dragged.xMin, target.Rect.xMin));
                    float height = Math.Max(0, Math.Min(dragged.yMax, target.Rect.yMax) - Math.Max(dragged.yMin, target.Rect.yMin));
                    float area = width * height;
                    if (area > largest)
                    {
                        largest = area;
                        selected = id;
                    }
                }
            }
            return selected;
        }
    }
}

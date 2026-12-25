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
    using Core.DataReader.Cvd;
    using Game.Rendering.Native;
    using Game.Rendering.Renderer;
    using ResourceBrowser;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private ResourceModelPreview _pointerOwner;
        private readonly Dictionary<string, SelectionPointer> _pointers = new(StringComparer.Ordinal);
        private readonly HashSet<string> _preparedPointerActors = new(StringComparer.Ordinal);
        private readonly List<string> _pointerActorIds = new();
        private CvdFile _pointerModel;
        private bool _highlightingActors;
        private BattleSession _preparedPointerBattle;
        private BattlePreview _preparedPointerPreview;
        private long _preparedPointerTick = -1;
        private double? _preparedPointerSeconds;

        private bool PreviewWorldSelection => WorldSelectionOpen && (_navigationInput ||
            (_touchPointer
                ? TouchCanConfirmFocusedOpponent || TouchCanConfirmAllies || _touchTargetArmed != null || _touchWorldPreview != null
                : _pointerTarget != null || PreviewMouseFocus));

        // Use the default only until the first world hit test, even if it found no target.
        private bool PreviewMouseFocus => !_trackingTargetMouse && (MouseCanConfirmInViewport || SelectingSingleEnemySpell) &&
            _lastPointer is Vector2 mouse && _viewport.Viewport.Contains(mouse) && StateCardAt(_viewport.ToCanvas(mouse), out _) < 0;

        // Only valid until the next synchronous HUD query. The public helper
        // below returns an independent snapshot for callers that retain IDs.
        internal IReadOnlyList<string> VisiblePointerActors(BattleSession combat, IReadOnlyList<BattleActorSnapshot> targets = null)
        {
            _pointerActorIds.Clear();
            if (!WorldSelectionOpen || PreviewWorldSelection)
                CollectPointerActors(combat, _presenter, targets, _pointerActorIds);
            return _pointerActorIds;
        }

        public static IReadOnlyList<string> PointerActors(BattleSession combat, BattleHudPresenter presenter)
        {
            var result = new List<string>();
            CollectPointerActors(combat, presenter, null, result);
            return result;
        }

        private static void CollectPointerActors(BattleSession combat, BattleHudPresenter presenter,
            IReadOnlyList<BattleActorSnapshot> targets, List<string> result)
        {
            if (combat == null || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running || presenter.Controller == null)
                return;
            if (presenter.Page == BattleHudPage.Targets)
            {
                var affected = targets == null ? presenter.Affected : combat.GetPotentialAffectedTargets(presenter.Command, targets);
                for (int i = 0; i < affected.Count; i++)
                    result.Add(affected[i].Id);
                return;
            }
            bool usesFocus = presenter.Page == BattleHudPage.Protection ||
                presenter.Page == BattleHudPage.Ai && presenter.AllowToolAiEditing;
            string focus = usesFocus ? presenter.FocusedId : null;
            string selectedActor = presenter.Page == BattleHudPage.Ai
                ? (presenter.AllowToolAiEditing
                    ? (focus?.StartsWith("ai-actor:", StringComparison.Ordinal) == true ? focus[9..] : presenter.AiActor)
                    : presenter.Controller)
                : presenter.Page == BattleHudPage.Protection
                    ? (focus?.StartsWith("protect:", StringComparison.Ordinal) == true ? focus[8..] : presenter.ProtectionSelection)
                    : presenter.Controller;
            if (presenter.Page != BattleHudPage.Formation && combat.TryGetHudActor(selectedActor, out var selected))
                result.Add(selected.Id);
        }

        private void ClearPreparedPointerClock()
        {
            _preparedPointerActors.Clear();
            _preparedPointerBattle = null;
            _preparedPointerPreview = null;
            _preparedPointerTick = -1;
            _preparedPointerSeconds = null;
        }

        internal bool TryGetPreparedPointerSeconds(BattleSession combat, BattlePreview preview, out double seconds)
        {
            if (combat != null &&
                preview != null &&
                _preparedPointerBattle == combat &&
                _preparedPointerPreview == preview &&
                _preparedPointerTick == combat.SimulationTick &&
                _preparedPointerSeconds is double prepared)
            {
                seconds = prepared;
                return true;
            }

            seconds = default;
            return false;
        }

        internal bool TryGetPreparedPointerWorldPosition(string id, out Vector3 position)
        {
            if (!string.IsNullOrEmpty(id) &&
                TryGetPreparedPointerSeconds(_preparedPointerBattle, _preparedPointerPreview, out _) &&
                _preparedPointerActors.Contains(id) &&
                _pointers.TryGetValue(id, out var pointer) &&
                pointer.Object != null)
            {
                position = pointer.Object.transform.position;
                return true;
            }

            position = default;
            return false;
        }

        private void ReleasePointers()
        {
            ClearPreparedPointerClock();
            if (_pointerOwner?.Root != null)
                foreach (var pointer in _pointers.Values)
                    if (pointer.Object != null)
                        _pointerOwner.ReleaseCompositeObject(pointer.Object);
            _pointers.Clear();
            _pointerActorIds.Clear();
            _highlightingActors = false;
            _pointerOwner = null;
            _pointerModel = null;
        }

        private sealed class SelectionPointer
        {
            internal readonly GameObject Object;
            internal readonly CvdModelRenderer Model;
            private readonly Renderer[] _parts;
            private bool? _visible;

            internal SelectionPointer(GameObject target, CvdModelRenderer model)
            {
                Object = target;
                Model = model;
                _parts = target.GetComponentsInChildren<Renderer>(true);
            }

            internal bool SetVisible(bool visible)
            {
                if (_visible == visible)
                    return false;
                // Disabling the object disposes the CVD. Its mesh hierarchy is
                // stable, so only toggle the renderers when selection changes.
                foreach (Renderer part in _parts)
                    part.enabled = visible;
                _visible = visible;
                return true;
            }
        }

        public void PreparePointers(BattleSession combat, BattleData data, BattlePreview preview, double? presentationSeconds = null,
            (Vector2 Point, bool Moved, BattleHudViewport Viewport)? mouse = null)
        {
            var targets = Synchronize(combat);
            if (mouse is { } hover && _battle == combat && _preview == preview)
                UpdateMouseHover(hover.Point, hover.Moved, hover.Viewport, targets);
            if (_pointerOwner != preview.View)
            {
                ReleasePointers();
                _pointerOwner = preview.View;
            }
            else
                ClearPreparedPointerClock();
            if (_pointerOwner.Root == null)
            {
                _pointers.Clear();
                return;
            }
            double seconds = presentationSeconds ?? BattleGui.TimeSeconds;
            IReadOnlyList<string> selected = VisiblePointerActors(combat, targets);
            // Entering an AI or self-target page can highlight the body while
            // keeping the pointer over exactly the same actor.
            bool highlight = selected.Count != 0 && PreviewWorldSelection;
            bool changed = highlight != _highlightingActors;
            _highlightingActors = highlight;
            preview.SetSelection(highlight ? selected : Array.Empty<string>(), seconds);
            for (int i = 0; i < selected.Count; i++)
            {
                string id = selected[i];
                if (!preview.TryHudPointerPose(combat, id, out Vector3 position, out float scale, seconds))
                    continue;
                if (!_pointers.TryGetValue(id, out var pointer))
                {
                    const string path = "basedata.cpk\\ui\\combat\\pointer\\pointer.cvd";
                    _pointerModel ??= data.Read(path, new CvdFileReader());
                    GameObject target = _pointerOwner.CreateObject("Battle selection pointer " + id);
                    try
                    {
                        pointer = new SelectionPointer(target, _pointerOwner.SetHierarchicalModel(target, path, _pointerModel));
                        _pointers.Add(id, pointer);
                    }
                    catch
                    {
                        _pointerOwner.ReleaseCompositeObject(target);
                        throw;
                    }
                    if (!_pointerOwner.UsesToonRendering && combat.TryGetHudActor(id, out var actor))
                        GameBoxBattleRenderPhase.Apply(target, GameBoxBattleRenderOrder.Actor(combat.Variant == "PAL3A",
                        actor.Side == BattleSide.Ally, actor.ActorId));
                }
                pointer.Object.transform.SetPositionAndRotation(position, Quaternion.identity);
                pointer.Object.transform.localScale = new Vector3(1, scale, 1);
                float duration = _pointerModel.AnimationDuration;
                pointer.Model.SetCurrentTime(duration > 0 ? (float)(seconds % duration) : 0);
                _preparedPointerActors.Add(id);
            }

            foreach (var (id, pointer) in _pointers)
                if (pointer.Object != null)
                    changed |= pointer.SetVisible(_preparedPointerActors.Contains(id));
            if (changed && _pointerOwner.LimitToDisplayRefreshRate)
                _pointerOwner.InvalidatePresentedFrame();

            _preparedPointerBattle = combat;
            _preparedPointerPreview = preview;
            _preparedPointerTick = combat.SimulationTick;
            _preparedPointerSeconds = seconds;
        }
    }
}

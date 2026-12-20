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
    using Core.DataReader.Cvd;
    using Game.Rendering.Native;
    using Game.Rendering.Renderer;
    using ResourceBrowser;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private ResourceModelPreview _pointerOwner;
        private readonly Dictionary<string, (GameObject Object, CvdModelRenderer Renderer)> _pointers = new(StringComparer.Ordinal);
        private readonly HashSet<string> _preparedPointerActors = new(StringComparer.Ordinal);
        private CvdFile _pointerModel;
        private BattleSession _preparedPointerBattle;
        private BattlePreview _preparedPointerPreview;
        private long _preparedPointerTick = -1;
        private double? _preparedPointerSeconds;

        private bool PreviewWorldSelection => WorldSelectionOpen && (_navigationInput ||
            (_touchPointer
                ? TouchCanConfirmFocusedOpponent || TouchCanConfirmAllies || _touchTargetArmed != null || _touchWorldPreview != null
                : _pointerTarget != null || MouseCanConfirmInViewport && _lastPointer is Vector2 mouse && _viewport.Viewport.Contains(mouse)));

        internal IReadOnlyList<string> VisiblePointerActors(BattleSession combat) =>
            WorldSelectionOpen && !PreviewWorldSelection ? Array.Empty<string>() : PointerActors(combat, _presenter);

        public static IReadOnlyList<string> PointerActors(BattleSession combat, BattleHudPresenter presenter)
        {
            if (combat == null || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running || presenter.Controller == null)
                return Array.Empty<string>();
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
            if (presenter.Page == BattleHudPage.Targets)
                return presenter.Affected.Select(actor => actor.Id).ToArray();
            return presenter.Page != BattleHudPage.Formation && combat.TryGetHudActor(selectedActor, out var selected)
                ? new[] { selected.Id } : Array.Empty<string>();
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
            _pointerOwner = null;
            _pointerModel = null;
        }

        private static void SetPointerVisible(GameObject target, bool visible)
        {
            // CvdModelRenderer disposes on MonoBehaviour.OnDisable. Visibility
            // must keep the model alive for selection changes and paused redraws.
            foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = visible;
        }

        public void PreparePointers(BattleSession combat, BattleData data, BattlePreview preview, double? presentationSeconds = null)
        {
            Synchronize(combat);
            ClearPreparedPointerClock();
            if (_pointerOwner != preview.View)
            {
                if (_pointerOwner?.Root != null)
                    foreach (var old in _pointers.Values)
                        if (old.Object != null)
                            _pointerOwner.ReleaseCompositeObject(old.Object);
                _pointers.Clear();
                _pointerOwner = preview.View;
                _pointerModel = null;
            }
            if (_pointerOwner.Root == null)
            {
                _pointers.Clear();
                return;
            }
            double seconds = presentationSeconds ?? BattleGui.TimeSeconds;
            _preparedPointerBattle = combat;
            _preparedPointerPreview = preview;
            _preparedPointerTick = combat.SimulationTick;
            _preparedPointerSeconds = seconds;
            IReadOnlyList<string> selected = VisiblePointerActors(combat);
            preview.SetSelection(PreviewWorldSelection ? selected : Array.Empty<string>(), seconds);
            foreach (var pointer in _pointers.Values)
                if (pointer.Object != null)
                    SetPointerVisible(pointer.Object, false);
            foreach (string id in selected)
            {
                if (!preview.TryHudPointerPose(combat, id, out Vector3 position, out float scale, seconds))
                    continue;
                if (!_pointers.TryGetValue(id, out var pointer))
                {
                    const string path = "basedata.cpk\\ui\\combat\\pointer\\pointer.cvd";
                    _pointerModel ??= data.Read(path, new CvdFileReader());
                    GameObject target = _pointerOwner.CreateObject("Battle selection pointer " + id);
                    try
                    {
                        pointer = (target, _pointerOwner.SetHierarchicalModel(target, path, _pointerModel));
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
                SetPointerVisible(pointer.Object, true);
                pointer.Object.transform.SetPositionAndRotation(position, Quaternion.identity);
                pointer.Object.transform.localScale = new Vector3(1, scale, 1);
                float duration = _pointerModel.AnimationDuration;
                pointer.Renderer.SetCurrentTime(duration > 0 ? (float)(seconds % duration) : 0);
                _preparedPointerActors.Add(id);
            }
        }
    }
}

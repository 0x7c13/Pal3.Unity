// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cvd;
    using Core.DataReader.Pol;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using SceneObjects;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;

    public sealed partial class GameScene
    {
        private PaperweightSelection _paperweightSelection;
        private int _paperweightGeneration;

        internal PaperweightSelection NativePaperweightSelection => _paperweightSelection;

        internal void CancelNativePaperweightSelection() => _paperweightSelection?.Dispose();

        internal PaperweightSelection BeginNativePaperweightSelection(PaperweightDeskObject desk, InteractionContext context)
        {
            if (!ReferenceEquals(context.CurrentScene, this) ||
                !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), this) || !ContainsNativeAllocation(desk) ||
                (context.StartedByPlayer && !desk.IsActivated) || desk.ObjectInfo.Times == 0 || context.PlayerActorGameEntity.IsNullOrDisposed() ||
                GetSceneObject(desk.ObjectInfo.LinkedObjectId) is not { } linked || linked.ObjectInfo.InitActive != 0 ||
                linked.ObjectInfo.NotUsed == 0 || linked.ObjectInfo.NotUsed > int.MaxValue ||
                !ReferenceEquals(GetActorGameEntity(ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()),
                    context.PlayerActorGameEntity))
                return null;
            // A single live selection is a modern lifetime policy, not native
            // multi-pending parity. Resolve/validate the new owner before retiring the old.
            float width = desk.GetNativePaperweightRawWidth(this);
            CancelNativePaperweightSelection();
            var selection = new PaperweightSelection(this, desk, linked, context, ++_paperweightGeneration, width);
            _paperweightSelection = selection;
            return selection;
        }

        internal NativeMinimapObjectMap.NativeObb? GetNativePaperweightModelBounds(SceneObject item)
        {
            return item.ModelType switch
            {
                SceneObjectModelType.PolModel => NativeMinimapObjectMap.FromPol(
                    _resourceProvider.GetGameResourceFile<PolFile>(item.ModelFileVirtualPath)),
                SceneObjectModelType.CvdModel => NativeMinimapObjectMap.FromCvd(
                    _resourceProvider.GetGameResourceFile<CvdFile>(item.ModelFileVirtualPath),
                    _resourceProvider.ReadNativeChestModelBytes(item.ModelFileVirtualPath)),
                _ => null,
            };
        }

        internal void SetNativePaperweightActivation(PaperweightObject paperweight)
        {
            if (!ContainsNativeAllocation(paperweight))
                return;
            var updatedInfo = paperweight.ObjectInfo;
            updatedInfo.InitActive = 1;
            paperweight.ObjectInfo = updatedInfo;
            ActivateSceneObjectAllocation(paperweight, restoreRuntimePose: true);
            // Native Info.active is not opcode85: preserve ScriptActivated.
            // Only the first ID owner may write the older keyed World override.
            if (ReferenceEquals(GetSceneObject(paperweight.ObjectInfo.Id), paperweight))
                _sceneStateManager.Execute(new SceneSaveGlobalObjectActivationStateCommand(
                    ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, paperweight.ObjectInfo.Id, true));
        }

        internal void ConsumeNativePaperweightTimes(PaperweightDeskObject desk)
        {
            if (desk.ObjectInfo.Times is 0 or byte.MaxValue)
                return;
            var updatedInfo = desk.ObjectInfo;
            updatedInfo.Times--;
            desk.ObjectInfo = updatedInfo;
            if (ReferenceEquals(GetSceneObject(desk.ObjectInfo.Id), desk))
                _sceneStateManager.Execute(new SceneSaveGlobalObjectTimesCountCommand(
                    ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, desk.ObjectInfo.Id, desk.ObjectInfo.Times));
        }

        internal enum PaperweightSelectionPhase
        {
            Approach, Hint, Waiting, Submitted, Checking, Closed
        }

        internal sealed class PaperweightSelection : IDisposable
        {
            private readonly GameScene _scene;
            private readonly SceneObject _linked;
            private readonly InteractionContext _context;
            private readonly Guid _control = Guid.NewGuid();
            private readonly int _scriptSceneGeneration;
            private readonly int _deskGeneration;
            private readonly float _widthGB;
            private readonly int _expectedItemId;
            private readonly uint _wrongScriptId;
            private bool _locked;
            private bool _disposed;
            private int _capturedItemId;
            private WaitUntilCanceled _checkWaiter;
            private PalScriptRunner _hintRunner;
            private WaitUntilScriptFinished _hintWaiter;

            internal PaperweightDeskObject Desk
            {
                get;
            }

            internal int Generation
            {
                get;
            }

            internal int CapturedItemId => _capturedItemId;
            internal int ExpectedItemId => _expectedItemId;

            internal PaperweightSelectionPhase Phase
            {
                get; private set;
            }

            internal bool HasWork => !_disposed && Phase != PaperweightSelectionPhase.Closed;

            internal bool IsCurrent => HasWork && ReferenceEquals(_scene._paperweightSelection, this) &&
                ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), _scene) &&
                _scene.ContainsNativeAllocation(Desk) && _scene.ContainsNativeAllocation(_linked) &&
                _deskGeneration == Desk.NativePaperweightGeneration &&
                ReferenceEquals(_scene.GetSceneObject(Desk.ObjectInfo.LinkedObjectId), _linked) &&
                _scriptSceneGeneration == ServiceLocator.Instance.Get<ScriptManager>().NativeInteractions.SceneGeneration &&
                !_context.PlayerActorGameEntity.IsNullOrDisposed() &&
                ReferenceEquals(_scene.GetActorGameEntity(ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()),
                    _context.PlayerActorGameEntity);

            internal PaperweightSelection(GameScene scene, PaperweightDeskObject desk, SceneObject linked,
                InteractionContext context, int generation, float widthGB)
            {
                _scene = scene;
                Desk = desk;
                _linked = linked;
                _context = context;
                Generation = generation;
                _deskGeneration = desk.NativePaperweightGeneration;
                _widthGB = widthGB;
                _expectedItemId = (int)linked.ObjectInfo.NotUsed;
                _wrongScriptId = linked.ObjectInfo.ScriptId;
                _scriptSceneGeneration = ServiceLocator.Instance.Get<ScriptManager>().NativeInteractions.SceneGeneration;
            }

            internal bool CanSelect(int itemId) => IsCurrent && Phase == PaperweightSelectionPhase.Waiting &&
                itemId == ExpectedItemId && Desk.ObjectInfo.Times != 0 && _linked.ObjectInfo.InitActive == 0 &&
                ServiceLocator.Instance.Get<InventoryManager>().GetQuantity(itemId) > 0;

            internal bool TrySubmit(int itemId)
            {
                if (!CanSelect(itemId))
                    return false;
                // Capture before the callback's range check, as native poll
                // consumes a positive result even on the boundary callback.
                _capturedItemId = itemId;
                Phase = PaperweightSelectionPhase.Submitted;
                return true;
            }

            internal bool IsOutOfRange()
            {
                Vector3 offset = _context.PlayerActorGameEntity.Transform.Position - Desk.ScriptMovementPosition;
                float horizontalGB = new Vector2(offset.x, offset.z).magnitude * 20f;
                return horizontalGB - .5f * _widthGB - 24f >= 60f;
            }

            internal void LockControl()
            {
                if (_locked)
                    return;
                _locked = true;
                var state = ServiceLocator.Instance.Get<GameStateManager>();
                state.AddGamePlayStateLocker(_control);
                ServiceLocator.Instance.Get<PlayerActorManager>().AddControlLocker(_control);
                state.TryGoToState(GameState.Cutscene);
            }

            private void UnlockControl(bool resume)
            {
                if (!_locked)
                    return;
                _locked = false;
                ServiceLocator.Instance.Get<PlayerActorManager>().RemoveControlLocker(_control);
                var state = ServiceLocator.Instance.Get<GameStateManager>();
                state.RemoveGamePlayStateLocker(_control);
                if (resume && ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), _scene) &&
                    _scriptSceneGeneration == ServiceLocator.Instance.Get<ScriptManager>().NativeInteractions.SceneGeneration &&
                    state.GetCurrentState() == GameState.Cutscene)
                    state.TryGoToState(GameState.Gameplay);
            }

            internal void BeginHint() => Phase = PaperweightSelectionPhase.Hint;

            internal void TrackHint(PalScriptRunner runner, WaitUntilScriptFinished waiter)
            {
                _hintRunner = runner;
                _hintWaiter = waiter;
            }

            internal void ReleaseHint(bool cancel)
            {
                var runner = _hintRunner;
                var waiter = _hintWaiter;
                _hintRunner = null;
                _hintWaiter = null;
                if (cancel && runner != null)
                    ServiceLocator.Instance.Get<ScriptManager>().CancelServiceScripts(null, runner);
                waiter?.Dispose();
            }

            internal void Register()
            {
                if (!IsCurrent || Desk.ObjectInfo.Times == 0 || _linked.ObjectInfo.InitActive != 0)
                {
                    Dispose();
                    return;
                }
                Phase = PaperweightSelectionPhase.Waiting;
                UnlockControl(resume: true);
                _scene.StartNativeObjectAction(Poll());
            }

            internal static bool TryGetDefensiveWrongDelta(int quantity, out long delta)
            {
                delta = quantity < 99 ? 1 : 0;
                // Retain the proven ordinary0..99 domain without truncating
                // newer unlimited-stack saves or interpreting signed overflow.
                return quantity is >= 0 and <= 99;
            }

            private IEnumerator Poll()
            {
                try
                {
                    while (IsCurrent && Phase == PaperweightSelectionPhase.Waiting)
                    {
                        // No positive result yet: cancellation wins only here.
                        if (_linked.ObjectInfo.InitActive != 0 || Desk.ObjectInfo.Times == 0 || IsOutOfRange())
                            yield break;
                        yield return null;
                    }
                    if (!IsCurrent || Phase != PaperweightSelectionPhase.Submitted ||
                        Desk.ObjectInfo.Times == 0 || _linked.ObjectInfo.InitActive != 0)
                        yield break;
                    while (IsCurrent && GameTimeProvider.Instance.IsPaused)
                        yield return null;
                    if (!IsCurrent)
                        yield break;
                    LockControl();
                    int selected = _capturedItemId;
                    if (selected <= 0)
                        yield break;
                    if (selected != ExpectedItemId)
                    {
                        // Native437F21 is retained as a private defensive
                        // callback contract. Normal special-page admission
                        // cannot publish this value and does not pre-debit.
                        var stock = ServiceLocator.Instance.Get<InventoryManager>();
                        int count = stock.GetQuantity(selected);
                        if (!TryGetDefensiveWrongDelta(count, out long delta) || !stock.TryApplyInventoryChanges(
                            new Dictionary<int, long> { [selected] = delta }))
                            yield break;
                        uint wrongScript = _wrongScriptId;
                        if (wrongScript is > 0 and < ushort.MaxValue)
                        {
                            var scripts = ServiceLocator.Instance.Get<ScriptManager>();
                            if (!scripts.TryAddScript(wrongScript, false, out PalScriptRunner runner))
                            {
                                Pal3.Instance.Execute(new ScriptFailedToRunNotification(wrongScript));
                                yield break;
                            }
                            scripts.NativeInteractions.Register(Desk, runner,
                                owner => owner is not PaperweightDeskObject desk || !desk.HasNativePaperweightWork);
                            using var waiter = new WaitUntilScriptFinished(runner);
                            TrackHint(runner, waiter);
                            try
                            {
                                while (IsCurrent && waiter.keepWaiting)
                                    yield return null;
                            }
                            finally
                            {
                                ReleaseHint(cancel: waiter.keepWaiting);
                            }
                        }
                        yield break;
                    }
                    var action = _context.PlayerActorGameEntity.GetComponent<ActorActionController>();
                    if (action == null)
                        throw new InvalidOperationException("Paperweight completion requires the current player's action owner.");
                    var inventory = ServiceLocator.Instance.Get<InventoryManager>();
                    if (!inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [ExpectedItemId] = -1 }))
                        yield break;
                    _scene.ConsumeNativePaperweightTimes(Desk);
                    Phase = PaperweightSelectionPhase.Checking;
                    _checkWaiter = new WaitUntilCanceled();
                    action.PerformAction(ActorActionType.Check, overwrite: true, loopCount: 1, waiter: _checkWaiter);
                    while (IsCurrent && _checkWaiter.ShouldWait())
                        yield return null;
                    if (!IsCurrent)
                        yield break;
                    Desk.PlaySfxIfAny();
                    yield return Desk.ActivateOrInteractWithObjectIfAnyAsync(_context, _linked.ObjectInfo.Id);
                }
                finally
                {
                    bool resume = !_disposed;
                    _checkWaiter?.CancelWait();
                    UnlockControl(resume);
                    Dispose();
                }
            }

            public void Dispose() => Cancel(resume: false);

            internal void Cancel(bool resume)
            {
                if (_disposed)
                    return;
                _disposed = true;
                Phase = PaperweightSelectionPhase.Closed;
                ReleaseHint(cancel: true);
                _checkWaiter?.CancelWait();
                UnlockControl(resume);
                if (ReferenceEquals(_scene._paperweightSelection, this))
                    _scene._paperweightSelection = null;
            }
        }
    }
}
#endif

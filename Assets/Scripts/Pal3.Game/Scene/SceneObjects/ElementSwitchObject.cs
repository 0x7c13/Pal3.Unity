// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Rendering.Renderer;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.ElementSwitch)]
    public sealed class ElementSwitchObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;

        private SceneObjectMeshCollider _meshCollider;
        private IGameEntity _pendingOwner;

        public ElementSwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            bool completed = CompletedAnimation();
            if (completed && ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                cvdModelRenderer.SetCurrentTime(cvdModelRenderer.GetDefaultAnimationDuration());
            }

            // An odd number of attempts can mean a failed roll. Restore passage
            // from the completed animation, just as the live interaction does.
            if (ObjectInfo.IsNonBlocking == 0 && !(completed && ObjectInfo.Parameters[0] == 1))
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && _pendingOwner == null &&
                   distance < MAX_INTERACTION_DISTANCE &&
                   ObjectInfo.Times > 0;
        }

        internal bool CanReachFrom(UnityEngine.Vector3 player)
        {
            // M05/1 has walkable corridors on both sides of the same thin
            // wall. The lever and its elemental light face local +Z.
            if (!SceneInfo.Is("m05", "1") || !string.Equals(ObjectInfo.Name, "_b.cvd", System.StringComparison.OrdinalIgnoreCase))
                return true;
            var transform = GetGameEntity().Transform;
            return UnityEngine.Vector3.Dot(player - transform.Position, transform.Forward) > 0f;
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Native touch type 1 only: direct scripts and linked-object interactions are rejected.
            if (!ctx.StartedByPlayer || ctx.InitObjectId != ObjectInfo.Id || ObjectInfo.Times == 0)
                yield break;
            if (!IsActivated || _pendingOwner != null || !IsCurrentRoom(ctx) ||
                ObjectInfo.LinkedObjectId == INVALID_SCENE_OBJECT_ID ||
                ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) is not { } linked)
                yield break;

            var entity = GetGameEntity();
            _pendingOwner = entity;
            bool Current() => IsCurrentRoom(ctx) && IsActivated && ReferenceEquals(entity, GetGameEntity()) &&
                ReferenceEquals(ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId), linked);
            bool animated = false;
            System.IDisposable focus = null;
            bool committed = false;
            try
            {
                (int Actor, int Percent)? reward = null;
                yield return ElementMechanismRules.AttemptAsync(this, ctx, RecordAttempt, value => reward = value, Current);
                if (reward == null || !Current())
                    yield break;

                PlaySfxIfAny();
                if (ModelType == SceneObjectModelType.CvdModel)
                {
                    animated = true;
                    yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                    if (!Current())
                        yield break;
                }

                if (ElementMechanismRules.ShowsLinkedObject(this, linked))
                {
                    focus = BeginObjectFocus(linked.ObjectInfo.GameBoxPosition);
                    yield return CoroutineYieldInstruction.WaitForGameSeconds(linked is ClimbableObject ? 1.5f : 2f);
                    if (!Current())
                        yield break;
                }

                // The attempt and parity were recorded on approach. Spend the
                // one use and award XP only when its destination can be published
                // in the same frame. Otherwise M01/2 can lose its ladder forever.
                if (ObjectInfo.CanOnlyBeTriggeredOnce != 0)
                    ElementMechanismRules.CommitSpecialUse(this, reward.Value);
                committed = true;
                if (ModelType == SceneObjectModelType.CvdModel)
                {
                    SaveCompletedAnimation();
                    if (ObjectInfo.Parameters[0] == 1 && _meshCollider != null)
                    {
                        _meshCollider.Destroy();
                        _meshCollider = null;
                    }
                }
                ElementMechanismRules.HideSpentEffect(ctx.CurrentScene, this);

                // Scripts can hide their own switch. Only cancel the remaining
                // presentation when the room itself is gone.
                var presentation = CommitLink(ctx, linked);
                yield return GamePlay.PlayerGamePlayManager.RunInteractionAsync(
                    FinishLinkAsync(presentation, linked is ClimbableObject ? focus : null), () => !IsCurrentRoom(ctx));
            }
            finally
            {
                if (ReferenceEquals(_pendingOwner, entity))
                {
                    _pendingOwner = null;
                    if (!committed && animated && Current())
                        GetCvdModelRenderer().SetCurrentTime(0);
                }
                focus?.Dispose();
            }
        }

        private IEnumerator CommitLink(InteractionContext ctx, SceneObject linked)
        {
            if (!string.IsNullOrEmpty(linked.ObjectInfo.SfxName))
                Pal3.Instance.Execute(new PlaySfxCommand(linked.ObjectInfo.SfxName, 1));

            if (linked is DoorObject door)
            {
                door.EnqueueNativeDoorInteraction(ctx);
                return null;
            }

            if (!linked.IsActivated && linked is ClimbableObject or LiftingPlatformObject or AutoTriggerObject)
            {
                // Native LinkObject changes active without setting the script
                // flag. In M05/1 the last of five lights also reveals ladder 2.
                var scene = ctx.CurrentScene;
                scene.SetNativeMechanismActivation(linked, true);
                ushort nextId = linked.ObjectInfo.LinkedObjectId;
                if (nextId != INVALID_SCENE_OBJECT_ID && scene.GetSceneObject(nextId) is ClimbableObject ladder &&
                    !ladder.IsActivated && scene.GetSceneObjects().Where(item => item.ObjectInfo.LinkedObjectId == nextId)
                        .All(item => item.IsActivated))
                {
                    scene.SetNativeMechanismActivation(ladder, true);
                    return ShowLadderAsync(ctx, ladder);
                }
                return null;
            }

            return ActivateOrInteractWithObjectIfAnyAsync(ctx, linked.ObjectInfo.Id);
        }

        private IEnumerator ShowLadderAsync(InteractionContext ctx, SceneObject ladder)
        {
            yield return CoroutineYieldInstruction.WaitForGameSeconds(1);
            if (!IsCurrentRoom(ctx))
                yield break;
            using var focus = BeginObjectFocus(ladder.ObjectInfo.GameBoxPosition);
            yield return CoroutineYieldInstruction.WaitForGameSeconds(2f);
        }

        private IEnumerator FinishLinkAsync(IEnumerator presentation, System.IDisposable ladderFocus)
        {
            if (presentation != null)
                yield return presentation;
            if (ladderFocus != null)
            {
                // M01/2 starts the ladder dialogue during the second 1.5s
                // hold (0x4259B5, 0x4259F9). Reading it must not pin the view.
                using var dialogue = ObjectInfo.ScriptId == ScriptConstants.InvalidScriptId
                    ? null : Engine.Services.ServiceLocator.Instance.Get<Script.ScriptManager>().StartInteractionScript(ObjectInfo.ScriptId);
                yield return CoroutineYieldInstruction.WaitForGameSeconds(1.5f);
                ladderFocus.Dispose();
                if (dialogue != null)
                    yield return dialogue;
                yield break;
            }
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
            yield return CoroutineYieldInstruction.WaitForGameSeconds(1);
        }

        private void RecordAttempt()
        {
            // Type 2 toggles during approach, even on failure. The use limit
            // and final animation are committed only after success.
            RecordInteraction();
            FlipAndSaveSwitchState();
        }

        private bool CompletedAnimation()
        {
            var states = Engine.Services.ServiceLocator.Instance.Get<State.SceneStateManager>();
            if (!states.TryGetSceneObjectStateOverride(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, out var state))
                return false;

            // Old slots may only have the spent use. Type 2 flips on failed
            // attempts too, so a completed one-shot can have even parity.
            return state.InteractionAnimationCompleted ??
                (ObjectInfo.Times == 0 && (ObjectInfo.CanOnlyBeTriggeredOnce != 0 || ObjectInfo.SwitchState == 1));
        }

        public override void Deactivate()
        {
            _pendingOwner = null;
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            base.Deactivate();
        }
    }
}

#endif

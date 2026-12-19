// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command;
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

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.VirtualInvestigationTrigger)]
    [ScnSceneObject(SceneObjectType.InvestigationTrigger)]
    public sealed class InvestigationTriggerObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 4f;

        public InvestigationTriggerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);
            if (ObjectInfo.IsNonBlocking == 0)
            {
                sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>(); // Add collider to block player
            }
            return sceneObjectGameEntity;
        }

        public override UnityEngine.Bounds GetRendererBounds()
        {
#if PAL3
            // Xuejian's bed has no mesh. Its origin is across the room from
            // the world-space investigation box used by Q05 script 1405.
            if (!SceneInfo.Is("q05", "n09") || ObjectInfo.Id != 3)
                return base.GetRendererBounds();
#elif PAL3A
            // The M18 stone inscription is over fourteen units from the
            // nearest floor at its origin. Match its pointer investigation box.
            if (!SceneInfo.Is("m18", "2") || ObjectInfo.Id != 10)
                return base.GetRendererBounds();
#endif

            var bounds = new UnityEngine.Bounds(ObjectInfo.GameBoxBoundsMin.ToUnityPosition(), UnityEngine.Vector3.zero);
            bounds.Encapsulate(ObjectInfo.GameBoxBoundsMax.ToUnityPosition());
            return bounds;
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && ObjectInfo.Times != 0 && distance < MAX_INTERACTION_DISTANCE;
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Both investigation types require direct inspection (touch 1).
            // Type 16 only checks Times. Consuming it breaks repeat inspections
            // after script 85 shows Q01/Q01 #30 again in PAL3A.
            if (!IsActivated || !ctx.StartedByPlayer || ctx.InitObjectId != ObjectInfo.Id || ObjectInfo.Times == 0)
                yield break;

            bool virtualBox = ObjectInfo.Type == SceneObjectType.VirtualInvestigationTrigger;
            if (virtualBox && !IsInteractableBasedOnTimesCount())
                yield break;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));

#if PAL3A
            if (virtualBox && ObjectInfo.GetParameterValue(0) > 0f)
            {
                // Type 20 flips Info.switch on arrival. Imported counters and
                // switch values are independent, even in the same puzzle.
                RecordInteraction();
                FlipAndSaveSwitchState();
            }

            // Keep the existing check animation independent of save semantics.
            if (ObjectInfo.Parameters[0] == 1)
            {
                var entity = GetGameEntity();
                Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.Check], 1));
                yield return CoroutineYieldInstruction.WaitForGameSeconds(1);
                if (!ReferenceEquals(entity, GetGameEntity()))
                    yield break;
            }
#endif

            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
        }
    }
}

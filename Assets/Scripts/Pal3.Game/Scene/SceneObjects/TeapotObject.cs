// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Extensions;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;

    using Color = Core.Primitives.Color;
    using Quaternion = UnityEngine.Quaternion;

    [ScnSceneObject(SceneObjectType.Teapot)]
    public sealed class TeapotObject : SceneObject
    {
        public TeapotObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        private Quaternion TiltRotation => new GameBoxVector3(0f, 0f, ObjectInfo.GetParameterValue(2)).ToUnityQuaternion();

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (ObjectInfo.SwitchState == 1 && SavedInteraction()?.GameBoxZRotation == null)
            {
                sceneObjectGameEntity.Transform.Rotation *= TiltRotation;
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(TiltAsync(null));

        internal IEnumerator TiltFromPlateAsync(Func<bool> commitStep) => RunExclusiveInteraction(TiltAsync(commitStep));

        private IEnumerator TiltAsync(Func<bool> commitStep)
        {
            if (ObjectInfo.SwitchState == 1 || ObjectInfo.Times == 0)
                yield break;

            using var motion = new PendingMotion(this);
            PlaySfxIfAny();
            var entity = GetGameEntity();
            ITransform objectTransform = entity.Transform;
            float tilt = ObjectInfo.GetParameterValue(2);
            Quaternion targetRotation = objectTransform.Rotation * TiltRotation;
            yield return objectTransform.RotateAsync(targetRotation, 1f, AnimationCurveType.Sine);
            // Never consume one half of the M07 pair. Neither commit
            // yields before the other or before dispatching the route script.
            if (!motion.IsCurrent || ObjectInfo.Times == 0 || commitStep?.Invoke() == false)
                yield break;
            motion.Commit();
            IsInteractableBasedOnTimesCount();
            RecordInteraction();
            var info = ObjectInfo;
            info.GameBoxZRotation += tilt;
            ObjectInfo = info;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectRotationCommand(
                SceneInfo.CityName, SceneInfo.SceneName, info.Id,
                info.GameBoxXRotation, info.GameBoxYRotation, info.GameBoxZRotation));

            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
        }
    }
}

#endif

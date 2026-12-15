// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.RetractableBlocker)]
    public sealed class RetractableBlockerObject : SceneObject
    {
        private SceneObjectMeshCollider _meshCollider;

        public RetractableBlockerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Older slots only have a position. Infer the first use only at
            // the retracted endpoint, never from an arbitrary script offset.
            if (SavedInteraction() is { InteractionCount: 0, GameBoxPosition: { } position } saved)
            {
                var file = resourceProvider.GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(SceneInfo.CityName, SceneInfo.SceneName));
                foreach (var authored in file.ObjectInfos)
                {
                    if (authored.Id != ObjectInfo.Id || authored.Type != SceneObjectType.RetractableBlocker)
                        continue;
                    float travel = authored.GetParameterValue(2).ToUnityDistance();
                    Vector3 endpoint = authored.GameBoxPosition.ToUnityPosition() - sceneObjectGameEntity.Transform.Forward * travel;
                    if (travel != 0 && Vector3.Distance(position.ToUnityPosition(), endpoint) < 0.05f)
                        saved.InteractionCount = 1;
                    break;
                }
            }

            RefreshPassability();

            return sceneObjectGameEntity;
        }

        // PAL3A type 51 initializes cango from P5, then toggles on
        // completed trips when P4 is positive. M10/2's SCN flag alone
        // would let the player through even before the first trip.
        private void RefreshPassability()
        {
            var info = ObjectInfo;
            bool open = info.GetParameterValue(5) > 0f;
            if (info.GetParameterValue(4) > 0f && (CompletedTrips & 1) != 0)
                open = !open;
            info.IsNonBlocking = open ? (byte)1 : (byte)0;
            ObjectInfo = info;

            if (open && _meshCollider != null)
            {
                _meshCollider.DisableNativeCollision();
                _meshCollider.Destroy();
                _meshCollider = null;
            }
            else if (!open && _meshCollider == null)
            {
                _meshCollider = GetGameEntity().AddComponent<SceneObjectMeshCollider>();
            }
        }

        private int CompletedTrips
        {
            get
            {
                // Native records count a pending trip before it settles.
                var saved = SavedInteraction();
                return (saved?.InteractionCount ?? 0) - (saved?.InteractionState == 1 ? 1 : 0);
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        private Vector3 NextPosition()
        {
            var transform = GetGameEntity().Transform;
            float distance = ObjectInfo.GetParameterValue(2).ToUnityDistance();
            return transform.Position + transform.Forward * ((CompletedTrips & 1) != 0 ? distance : -distance);
        }

        // M10/2's one-shot switches spend their use and award XP before
        // the camera pans here. Save the destination in that same step.
        // Cancellation or hide/show must settle at the committed endpoint.
        internal PendingMotion CommitLinkedTrip()
        {
            var endpoint = NextPosition();
            var motion = new PendingMotion(this, endpoint);
            CommitTrip(endpoint);
            return motion;
        }

        internal IEnumerator ShowLinkedTripAsync(PendingMotion motion)
        {
            if (!motion.IsCurrent)
                yield break;
            PlaySfxIfAny();
            yield return GetGameEntity().Transform.MoveAsync(ObjectInfo.GameBoxPosition.ToUnityPosition(), 1.5f);
            motion.Commit();
        }

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(MoveBlockerAsync());

        private IEnumerator MoveBlockerAsync()
        {
            if (HasPendingMotion)
                yield break;
            PlaySfxIfAny();
            using var motion = new PendingMotion(this);
            yield return GetGameEntity().Transform.MoveAsync(NextPosition(), 1.5f);
            if (!motion.IsCurrent)
                yield break;
            motion.Commit();
            CommitTrip(GetGameEntity().Transform.Position);
        }

        private void CommitTrip(Vector3 position)
        {
            SavePosition(position, updateAnchor: true);
            if (SavedInteraction() is { InteractionState: 1 } pending)
                pending.InteractionState = 0;
            else
                RecordInteraction();
            RefreshPassability();
        }

        public override void Deactivate()
        {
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

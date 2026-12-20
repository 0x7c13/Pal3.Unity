// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Renderer;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.General)]
    public sealed class GeneralSceneObject : SceneObject
    {
        private SceneObjectMeshCollider _meshCollider;

        public GeneralSceneObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        // These gates and moving walls already have physical collision, including
        // authored offsets. Do not superimpose a second NAV wall on them.
        private bool UsesMeshCollider =>
#if PAL3
            SceneInfo.Is("m10", "5") && ObjectInfo.Id == 18 ||
            SceneInfo.Is("m15", "2") && ObjectInfo.Id == 15 ||
            ObjectInfo.Parameters[0] == 0 && (SceneInfo.IsCity("m24") ||
                SceneInfo.IsCity("m22") && !IsPassableIndicator);
#elif PAL3A
            SceneInfo.Is("m03", "1") && ObjectInfo.Id == 46 ||
            SceneInfo.Is("m12", "1") && ObjectInfo.Id == 15 ||
            SceneInfo.Is("m18", "4") && ObjectInfo.Id == 11;
#endif

#if PAL3
        private bool IsPassableIndicator => SceneInfo.Is("m22", "3") && ObjectInfo.Id == 45;

        internal bool IsDivineTreeFlower => SceneInfo.Is("m16", "2") && ObjectInfo.Id is 6 or 27 && ObjectInfo.Parameters[0] == 0;
#endif

        internal UnityEngine.Vector2Int? NavigationOpening
        {
            get
            {
#if PAL3
                // Guest #11 blocks the short exit from (9,24). Leave the
                // outer corner of the bench clear for ground taps and walking.
                if (ObjectInfo.Id == 3 && SceneInfo.Is("q01", "xn01a"))
                    return new UnityEngine.Vector2Int(9, 23);
                // The seated guest (#14) closes the other end of the aisle.
                // Old saves at (19,2) or (20,2) need the tip of this bench clear.
                if (ObjectInfo.Id == 8 && SceneInfo.Is("q11", "n04"))
                    return new UnityEngine.Vector2Int(18, 2);
                // The two guests and the wall enclose (18,22) behind this bench.
                if (ObjectInfo.Id == 5 && SceneInfo.Is("q16", "n06"))
                    return new UnityEngine.Vector2Int(18, 21);
#endif
                return null;
            }
        }

        internal bool UsesNavigationBarrier
        {
            get
            {
                if (ObjectInfo.Parameters[0] != 0 || ModelType != SceneObjectModelType.PolModel || UsesMeshCollider)
                    return false;
#if PAL3
                // The two flower models use their existing padded, one-way rule.
                if (IsDivineTreeFlower || IsPassableIndicator)
                    return false;
#elif PAL3A
                // Both tiles of this stool are needed to leave (26,43) past guest 13.
                if (SceneInfo.Is("q06", "n12") && ObjectInfo.Id == 9)
                    return false;

                // The Shengzhou decks include rails above the road. In the tree
                // hollow the tilted beams themselves form the walking surface.
                if (SceneInfo.Is("q04", "wn") && ObjectInfo.Id is 18 or 19 or 25 ||
                    SceneInfo.Is("q04", "wb") && ObjectInfo.Id == 7 ||
                    (SceneInfo.Is("q04", "n") || SceneInfo.Is("q04", "ny")) && ObjectInfo.Id == 10 ||
                    SceneInfo.Is("m19", "1") && ObjectInfo.Id is 1 or 2 ||
                    SceneInfo.Is("m16", "2") && ObjectInfo.Id is 43 or 44 or 45)
                    return false;
#endif
                return true;
            }
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Don't cast shadow on the map entrance/exit indicator.
            // Those indicators are general objects which have Info.Parameters[0] set to 1
            if (ObjectInfo.Parameters[0] == 1)
            {
                foreach (StaticMeshRenderer meshRenderer in
                         sceneObjectGameEntity.GetComponentsInChildren<StaticMeshRenderer>())
                {
                    meshRenderer.DisableShadows();
                }
            }

            if (UsesMeshCollider)
            {
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
#if PAL3A
                if (SceneInfo.Is("m12", "1"))
                    _meshCollider.Init(new Vector3(2.5f, 0f, 0f));
                else if (SceneInfo.Is("m18", "4"))
                    _meshCollider.Init(new Vector3(1f, 0f, 1f));
#endif
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            yield break;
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
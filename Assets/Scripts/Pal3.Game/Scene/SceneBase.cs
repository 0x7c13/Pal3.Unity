// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using Actor;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Lgt;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using GameSystems.Team;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Logging;
    using SceneObjects;
    using State;

    /// <summary>
    /// Scene base class used to init and hold scene data models.
    /// </summary>
    public abstract class SceneBase : GameEntityScript
    {
        private const float ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_DEFAULT = 2.2f;
        private const float ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_LAYER_DEFAULT = 2f;
        private const float ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_PLATFORM_DEFAULT = 2f;

        protected float ActorMovementMaxYDifferential;
        protected float ActorMovementMaxYDifferentialCrossLayer;
        protected float ActorMovementMaxYDifferentialCrossPlatform;

        protected Tilemap Tilemap;
        protected ScnFile ScnFile;
        protected NavFile NavFile;
        //protected LgtFile LgtFile;

        protected (PolFile PolFile, ITextureResourceProvider TextureProvider) ScenePolyMesh;
        protected (CvdFile CvdFile, ITextureResourceProvider TextureProvider)? SceneCvdMesh;

        protected readonly Dictionary<int, SceneObject> SceneObjects = new ();
        protected readonly Dictionary<int, GameActor> Actors = new ();

        private HashSet<int> _sceneObjectIdsToNotLoadFromSaveState;

        private GameResourceProvider _resourceProvider;
        private ISceneObjectFactory _sceneObjectFactory;
        private SceneStateManager _sceneStateManager;

        protected void Init(GameResourceProvider resourceProvider,
            ScnFile scnFile,
            ISceneObjectFactory sceneObjectFactory,
            SceneStateManager sceneStateManager,
            HashSet<int> sceneObjectIdsToNotLoadFromSaveState)
        {
            _resourceProvider = resourceProvider;
            _sceneObjectFactory = sceneObjectFactory;
            _sceneStateManager = sceneStateManager;
            _sceneObjectIdsToNotLoadFromSaveState = new HashSet<int>(sceneObjectIdsToNotLoadFromSaveState);

            ScnFile = scnFile;

            InitActorMovementMaxYDifferentialValues();
            InitMeshData();
            InitNavData();
            InitSceneObjectData();
            InitActorData();
        }

        private void InitActorMovementMaxYDifferentialValues()
        {
            ActorMovementMaxYDifferential = ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_DEFAULT;
            ActorMovementMaxYDifferentialCrossLayer = ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_LAYER_DEFAULT;
            ActorMovementMaxYDifferentialCrossPlatform = ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_PLATFORM_DEFAULT;

            #if PAL3 // Make sure actor cannot walk out of the trap holes in m10_2
            if (ScnFile.SceneInfo.Is("m10", "2"))
            {
                ActorMovementMaxYDifferentialCrossLayer = 0.2f;
            }
            #endif
        }

        protected bool IsNightScene()
        {
            #if PAL3
            if (ScnFile.SceneInfo.LightMap == 1)
            #elif PAL3A
            if (ScnFile.SceneInfo.LightMap == 1 ||
                ScnFile.SceneInfo.SceneName.EndsWith("y", StringComparison.OrdinalIgnoreCase) ||
                ScnFile.SceneInfo.IsCity("q11")) // 蜀山深夜场景
            #endif
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        private void InitMeshData()
        {
            char separator = CpkConstants.DirectorySeparatorChar;

            string meshFileRelativePath = $"{ScnFile.SceneInfo.CityName}{CpkConstants.FileExtension}{separator}" +
                                   $"{ScnFile.SceneInfo.Model}{separator}";

            // Switch to night version of the mesh model when LightMap flag is set to 1
            if (ScnFile.SceneInfo.LightMap == 1)
            {
                meshFileRelativePath += $"1{separator}";
            }

            string sceneMetadataFilePrefix = meshFileRelativePath + ScnFile.SceneInfo.Model;

            ITextureResourceProvider sceneTextureProvider = _resourceProvider.CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(sceneMetadataFilePrefix, separator));

            PolFile polFile = _resourceProvider.GetGameResourceFile<PolFile>(sceneMetadataFilePrefix + ".pol");
            ScenePolyMesh = (polFile, sceneTextureProvider);

            // Only few of the scenes use CVD models, so we need to check first
            if (_resourceProvider.FileExists(sceneMetadataFilePrefix + ".cvd"))
            {
                CvdFile cvdFile = _resourceProvider.GetGameResourceFile<CvdFile>(sceneMetadataFilePrefix + ".cvd");
                SceneCvdMesh = (cvdFile, sceneTextureProvider);
            }

            // The light file in the original game data does not have good enough
            // information to be used for lighting, so we are not using it for now.
            // if (_resourceProvider.FileExists(sceneMetadataFilePrefix + ".lgt"))
            // {
            //     LgtFile = _resourceProvider.GetGameResourceFile<LgtFile>(sceneMetadataFilePrefix + ".lgt");
            // }
        }

        private void InitNavData()
        {
            NavFile = _resourceProvider.GetGameResourceFile<NavFile>(
                FileConstants.GetNavFileVirtualPath(ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.Model));
            Tilemap = new Tilemap(NavFile);
        }

        protected bool IgnoresSavedObjectState(int id) => _sceneObjectIdsToNotLoadFromSaveState.Contains(id);

        private void InitSceneObjectData()
        {
            foreach (ScnObjectInfo originalObjectInfo in ScnFile.ObjectInfos)
            {
                ScnObjectInfo objectInfo = originalObjectInfo;

                // Load scene object state from state manager if it exists.
                SceneObjectStateOverride state = null;
                if (!IgnoresSavedObjectState(objectInfo.Id) &&
                    _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName, objectInfo.Id, out state))
                {
                    objectInfo = state.ApplyOverrides(objectInfo);
                }

                if (_sceneObjectFactory.Create(objectInfo, ScnFile.SceneInfo) is { } sceneObject)
                {
                    RestoreMechanismState(sceneObject, originalObjectInfo, state);
                    SceneObjects[objectInfo.Id] = sceneObject;
                }
                else
                {
                    EngineLogger.LogError($"Scene object type: {objectInfo.Type} is not " +
                                          $"supported or implemented.");
                }
            }
        }

        protected static void RestoreMechanismState(SceneObject sceneObject, ScnObjectInfo authored,
            SceneObjectStateOverride state)
        {
#if PAL3
            if (sceneObject is StaticOrAnimatedObject animated)
                animated.StoryAnimationStarted = state?.StoryAnimationStarted == true;
#elif PAL3A
            if (sceneObject is ThreePhaseBridgeObject bridge)
                bridge.RestoreMotionState(authored.GameBoxPosition, state);
            if (sceneObject is ThreePhaseSwitchObject threePhaseSwitch)
                threePhaseSwitch.RestorePhase(state);
#endif
        }

        protected PlayerProgressManager PlayerProgress
        {
            get; set;
        }

        private void InitActorData()
        {
            foreach (ScnNpcInfo entry in ScnFile.NpcInfos)
            {
                ScnNpcInfo npcInfo = entry;
                if (npcInfo.Type == ActorType.CombatNpc && npcInfo.MonsterCanRespawn == 0 &&
                    _sceneStateManager.TryGetMonsterActivation(ScnFile.SceneInfo, npcInfo.Id, out bool active))
                    npcInfo.InitActive = active ? 1 : 0;
                Actors[npcInfo.Id] = new GameActor(_resourceProvider, npcInfo,
                    npcInfo.Type == ActorType.MainActor ? PlayerProgress : null);
            }

            foreach (ScnNpcInfo playerInfo in NpcInfoFactory.CreateAllPlayerActorNpcInfos())
            {
                if (!Actors.ContainsKey(playerInfo.Id))
                {
                    Actors[playerInfo.Id] = new GameActor(_resourceProvider, playerInfo, PlayerProgress);
                }
            }

            #if PAL3A
            foreach (ScnNpcInfo fengYaSongInfo in NpcInfoFactory.CreateAllFengYaSongNpcInfos())
            {
                if (!Actors.ContainsKey(fengYaSongInfo.Id))
                {
                    Actors[fengYaSongInfo.Id] = new GameActor(_resourceProvider, fengYaSongInfo);
                }
            }
            #endif
        }
    }
}
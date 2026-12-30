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
        internal const float DefaultWalkingStep = 2.2f;
        private const float ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_LAYER_DEFAULT = 2f;
        private const float ACTOR_MOVEMENT_MAX_Y_DIFFERENTIAL_CROSS_PLATFORM_DEFAULT = 2f;

        internal float MaxWalkingStep => DefaultWalkingStep;

        protected float ActorMovementMaxYDifferentialCrossLayer;
        protected float ActorMovementMaxYDifferentialCrossPlatform;

        internal ScenePatch Patch
        {
            get; private set;
        }

        protected Tilemap Tilemap;
        protected ScnFile ScnFile;
        protected NavFile NavFile;
        //protected LgtFile LgtFile;

        protected PolFile ScenePlacementSource;
        protected (PolFile PolFile, ITextureResourceProvider TextureProvider) ScenePolyMesh;
        protected (CvdFile CvdFile, ITextureResourceProvider TextureProvider)? SceneCvdMesh;

        // Native Scene.dc is an allocation sequence, not an ID-keyed set.
        // Keep the dictionary as the existing first-owner command index.
        internal event Action<int, SceneObject> NativeAllocationReplaced;

        protected readonly List<SceneObject> SceneObjectAllocations = new();
        protected readonly Dictionary<int, SceneObject> SceneObjects = new();
        protected readonly Dictionary<int, GameActor> Actors = new();

        internal SceneObject GetNativeAllocation(int ordinal) => SceneObjectAllocations[ordinal];

        internal ScnNpcInfo[] GetAuthoredNpcs() => ScnFile.NpcInfos;

        internal ScnObjectInfo[] GetAuthoredNativeObjects() => ScnFile.ObjectInfos;

        private HashSet<int> _sceneObjectIdsToNotLoadFromSaveState;

#if PAL3A
        // A checkpoint restores its current live child without publishing it.
        // Normal room entries consume the independently published archive.
        internal bool RestoreCheckpointObjects
        {
            get; set;
        }
#endif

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
            Patch = ScenePatch.For(scnFile.SceneInfo);

            InitActorMovementMaxYDifferentialValues();
            InitMeshData();
            InitNavData();
            InitSceneObjectData();
            InitActorData();
        }

        private void InitActorMovementMaxYDifferentialValues()
        {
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

        internal static string GetModelPrefix(ScnSceneInfo scene)
        {
            char separator = CpkConstants.DirectorySeparatorChar;
            string lightMap = scene.LightMap == 1 ? $"1{separator}" : string.Empty;
            return $"{scene.CityName}{CpkConstants.FileExtension}{separator}{scene.Model}{separator}{lightMap}{scene.Model}";
        }

        private void InitMeshData()
        {
            string sceneMetadataFilePrefix = GetModelPrefix(ScnFile.SceneInfo);
            ITextureResourceProvider sceneTextureProvider = _resourceProvider.CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(sceneMetadataFilePrefix, CpkConstants.DirectorySeparatorChar));

            PolFile polFile = _resourceProvider.GetGameResourceFile<PolFile>(sceneMetadataFilePrefix + ".pol");
#if PAL3
            if (ScnFile.SceneInfo.Is("m25", "2"))
                polFile = AlignM25CorridorRoof(polFile);
#endif
            // Baked vegetation keys use the original POL digest, even when the
            // scene and the tree renderer share a corrected copy of its timber.
            ScenePlacementSource = polFile;
#if PAL3
            if (ScnFile.SceneInfo.IsCity("m10"))
            {
                polFile = M10Timber.Ground(ScnFile.SceneInfo.Model, polFile);
            }
#endif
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

#if PAL3
        private static PolFile AlignM25CorridorRoof(PolFile source)
        {
            // These two translucent panels share a cross section but overlap by 67 GameBox units.
            // Move the short panel's end to the crossbeam, keeping a full motif on both sides.
            int panelIndex = Array.FindIndex(source.NodeDescriptions, node => node.Name == "Box1541");
            int neighborIndex = Array.FindIndex(source.NodeDescriptions, node => node.Name == "Box1579");
            if ((uint)panelIndex >= source.Meshes.Length || (uint)neighborIndex >= source.Meshes.Length)
                return source;

            static bool HasRoofPattern(PolMesh mesh) => Array.Exists(mesh.Textures, texture =>
                Array.Exists(texture.Material.TextureFileNames, name =>
                    string.Equals(name, "m25-2-05.tga", StringComparison.OrdinalIgnoreCase)));

            PolMesh panel = source.Meshes[panelIndex];
            PolMesh neighbor = source.Meshes[neighborIndex];
            float start = panel.GameBoxBoundsMin.Z;
            float end = panel.GameBoxBoundsMax.Z;
            float seam = neighbor.GameBoxBoundsMax.Z;
            if (MathF.Abs(start - 299.48f) > .01f || MathF.Abs(end - 543.49f) > .01f ||
                MathF.Abs(seam - 366.75f) > .01f || !HasRoofPattern(panel) || !HasRoofPattern(neighbor))
                return source;

            // Keep the provider's cached POL and all the original UV seams intact.
            var positions = (Core.Primitives.GameBoxVector3[])panel.VertexInfo.GameBoxPositions.Clone();
            bool moved = false;
            for (int i = 0; i < positions.Length; i++)
            {
                if (MathF.Abs(positions[i].Z - start) < .01f)
                {
                    positions[i].Z = seam;
                    moved = true;
                }
                else if (MathF.Abs(positions[i].Z - end) > .01f)
                    return source;
            }

            if (!moved)
                return source;
            panel.VertexInfo.GameBoxPositions = positions;
            panel.GameBoxBoundsMin.Z = seam;
            var meshes = (PolMesh[])source.Meshes.Clone();
            meshes[panelIndex] = panel;
            return new PolFile(source.Version, source.NodeDescriptions, meshes, source.TagNodes);
        }
#endif

        private void InitNavData()
        {
            NavFile = _resourceProvider.GetGameResourceFile<NavFile>(
                FileConstants.GetNavFileVirtualPath(ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.Model));
            Tilemap = new Tilemap(NavFile);
#if PAL3
            if (ScnFile.SceneInfo.Is("m01", "1"))
                Tilemap.RestoreBishanLotusBank();
            else if (ScnFile.SceneInfo.Is("m17", "3"))
                Tilemap.RestoreTowerChestWallMargin();
#elif PAL3A
            if (ScnFile.SceneInfo.Is("m03", "1"))
                Tilemap.CloseLvluozhangExitBoundary();
#endif
        }

        protected bool IgnoresSavedObjectState(int id) => _sceneObjectIdsToNotLoadFromSaveState.Contains(id);

        private void InitSceneObjectData()
        {
#if PAL3A
            var stagedCarried = new HashSet<int>();
            var stagedPlatformIds = new HashSet<int>();
            foreach (ScnObjectInfo platform in ScnFile.ObjectInfos)
            {
                if (!stagedPlatformIds.Add(platform.Id))
                    continue;
                if ((int)platform.Type == 22 && platform.Parameters[2] != 0 &&
                    !IgnoresSavedObjectState(platform.Id) &&
                    _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName, platform.Id, out var platformState) &&
                    NativeScriptObjectRestore.Create(platform, platformState, _sceneStateManager.UseNativeType17) != null)
                    stagedCarried.Add(platform.Parameters[2]);
            }
#endif
            var restoredIds = new HashSet<int>();
            for (int allocationOrdinal = 0; allocationOrdinal < ScnFile.ObjectInfos.Length; allocationOrdinal++)
            {
                ScnObjectInfo originalObjectInfo = ScnFile.ObjectInfos[allocationOrdinal];
                ScnObjectInfo objectInfo = originalObjectInfo;

                // Legacy remake overrides have a single ID key. Apply one only
                // to the first allocation, exactly like an ID-addressed command.
                // Raw ordered archive records have a separate record consumer.
                bool firstWithId = restoredIds.Add(originalObjectInfo.Id);
                // Load scene object state from state manager if it exists.
                SceneObjectStateOverride state = null;
                NativeScriptObjectRestore scriptRestore = null;
                bool hasState = firstWithId && !IgnoresSavedObjectState(objectInfo.Id) &&
                    _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName, objectInfo.Id, out state);
#if PAL3A
                if (firstWithId && !IgnoresSavedObjectState(objectInfo.Id) &&
                    (int)originalObjectInfo.Type == 53 && !RestoreCheckpointObjects)
                {
                    state = ReadWaterRestoreState(originalObjectInfo.Id, state);
                    hasState = state != null;
                }
#endif
                if (hasState)
                {
                    scriptRestore = NativeScriptObjectRestore.Create(originalObjectInfo, state, _sceneStateManager.UseNativeType17);
#if PAL3A
                    if (scriptRestore == null && stagedCarried.Contains(objectInfo.Id))
                        scriptRestore = NativeScriptObjectRestore.CreateCarried(originalObjectInfo, state);
#endif
                    objectInfo = scriptRestore?.CreateInfo ?? state.ApplyOverrides(objectInfo);
                }

                SceneObject sceneObject = CreateSceneObjectAllocation(objectInfo);
                sceneObject.ScriptMovementRestore = scriptRestore;
                if (sceneObject is StaticOrAnimatedObject animated)
                    animated.PrepareNativeType17(_resourceProvider, _sceneStateManager.UseNativeType17);
#if PAL3A
                if (sceneObject is NativeThreePhaseObject threePhase)
                    threePhase.BindNativeThreePhase(_sceneStateManager.NativeThreePhase, allocationOrdinal);
                sceneObject.NativeStagedCarriedRestore = firstWithId && stagedCarried.Contains(objectInfo.Id) &&
                    !IgnoresSavedObjectState(objectInfo.Id) && (int)originalObjectInfo.Type == 27 &&
                    originalObjectInfo.GetParameterValue(0) != 1f;
#endif
                RestoreMechanismState(sceneObject, originalObjectInfo, scriptRestore != null ? null : state);
                RegisterSceneObjectAllocation(sceneObject);
            }
        }

#if PAL3A
        protected SceneObjectStateOverride ReadWaterRestoreState(byte id, SceneObjectStateOverride checkpoint)
        {
            if (_sceneStateManager.UseLegacyWaterCheckpoint)
                return checkpoint;
            if ((_sceneStateManager.Compatibility & LegacySaveCompatibility.SceneQueryCheckpoint) != 0)
            {
                NativeArchiveQueryResult archived = _sceneStateManager.NativeArchiveQueries.Lookup(
                    ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, id);
                // Old v2 checkpoints can have a known process counter but no
                // qualified raw water archive. Keep that checkpoint source;
                // neither branch upgrades unknown history to an absent row.
                if (archived.Status == NativeArchiveQueryStatus.Unknown ||
                    archived.Status == NativeArchiveQueryStatus.Found && archived.Record.Type == 53 &&
                    archived.Record.RuntimeRecord == null)
                    return checkpoint;
            }
            return NativeWaterArchiveValues.Read(_sceneStateManager.NativeArchiveQueries, ScnFile.SceneInfo, id);
        }
#endif

        protected SceneObject CreateSceneObjectAllocation(ScnObjectInfo info) =>
            _sceneObjectFactory.Create(info, ScnFile.SceneInfo) ?? new NativeGenericSceneObject(info, ScnFile.SceneInfo);

        protected void RegisterSceneObjectAllocation(SceneObject sceneObject)
        {
            if (sceneObject == null)
                throw new ArgumentNullException(nameof(sceneObject));
            SceneObjectAllocations.Add(sceneObject);
            SceneObjects.TryAdd(sceneObject.ObjectInfo.Id, sceneObject);
        }

        protected SceneObject FindNativeQueryLive(ushort id)
        {
            foreach (SceneObject sceneObject in SceneObjectAllocations)
                if (sceneObject.ObjectInfo.Id == id)
                    return sceneObject;
            return null;
        }

        protected bool ReplaceSceneObjectAllocation(SceneObject previous, SceneObject replacement)
        {
            if (replacement == null)
                throw new ArgumentNullException(nameof(replacement));
            int index = SceneObjectAllocations.FindIndex(item => ReferenceEquals(item, previous));
            if (index < 0)
                return false;
            SceneObjectAllocations[index] = replacement;
            // Rebuild only the small ID index, never allocations or owner grids.
            // Replacement Info may change ID; the first live allocation wins.
            SceneObjects.Clear();
            foreach (SceneObject item in SceneObjectAllocations)
                SceneObjects.TryAdd(item.ObjectInfo.Id, item);
            NativeAllocationReplaced?.Invoke(index, replacement);
            return true;
        }

        protected static void RestoreMechanismState(SceneObject sceneObject, ScnObjectInfo authored,
            SceneObjectStateOverride state)
        {
            sceneObject.RewardCollected = state?.RewardCollected == true;
#if PAL3
            if (sceneObject is StaticOrAnimatedObject { UsesNativeType17: false } animated)
                animated.StoryAnimationStarted = state?.StoryAnimationStarted == true;
            if (sceneObject is RareChestObject chest)
                chest.RestorePal3Chest(state);
            if (sceneObject is ElevatorDoorObject door && state?.GameBoxPosition != null)
                door.Patch.RestoreDoorHeight(door, authored);
            if (sceneObject is GravitySwitchObject plate && state?.GameBoxPosition != null)
                plate.RestoreLegacyDepression(authored, state);
            if (sceneObject is PushableObject box && state != null)
                box.RestoreLegacyEndpoint(authored, state);
#elif PAL3A
            if ((int)sceneObject.ObjectInfo.Type is 26 or 41)
                sceneObject.ConfigureNativeChest(state);
            if (sceneObject is PaperweightObject paperweight)
                paperweight.RestoreNativePaperweightState(state);
            if (sceneObject is DoorObject door && state != null)
                door.RestoreNativeDoorState(state);
            if (sceneObject is LiftingPlatformObject)
            {
                // Old remake snapshots only recorded the modern switch value.
                // This fallback is compatibility, not a native state inference.
                sceneObject.ScriptMovementSpecialState = state?.ScriptMovementSpecialState ??
                    (state?.ScriptMoved == null && state?.SwitchState == 1 ? (byte)2 : (byte)0);
            }
            if (sceneObject is NativeThreePhaseObject nativeThreePhase && state != null)
                nativeThreePhase.RestoreNativeThreePhaseRecord(state);
            if (sceneObject is ThreePhaseBridgeObject bridge)
                bridge.RestoreMotionState(authored.GameBoxPosition, state);
            if (sceneObject is ThreePhaseSwitchObject threePhaseSwitch)
                threePhaseSwitch.RestorePhase(state);
            if (sceneObject is RoadElevatorOrBlockerObject road && state != null)
                road.RestoreNativeRoadState(state);
#endif
            if (sceneObject is PedalSwitchObject pedal && state is { TimesCount: 0, GameBoxPosition: null })
                pedal.RestoreLegacyDepression(authored);
            if (sceneObject is MovableCarrierObject carrier)
                carrier.NativeCarrierAtEnd = state?.NativeCarrierAtEnd;
            if (sceneObject is LiftingPlatformObject platform && state?.LiftingPlatformNonBlocking is { } nonBlocking)
                platform.RuntimeNonBlocking = nonBlocking;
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
#if PAL3A
                // M19 script 2002 swaps Xing Xuan for NPC 23 during Si Tang's
                // death. Keep the NPC's own script identity and animation.
                if (npcInfo.Id == 23 && ScnFile.SceneInfo.Is("m19", "4") &&
                    npcInfo.Name == ActorConstants.MainActorNameMap[PlayerActorId.XingXuan])
                {
                    Actors[npcInfo.Id] = new GameActor(_resourceProvider, npcInfo, PlayerProgress, PlayerActorId.XingXuan);
                    continue;
                }
#endif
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

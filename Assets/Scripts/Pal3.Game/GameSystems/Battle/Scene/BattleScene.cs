// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle.Scene
{
    using System.Collections.Generic;
    using System.Linq;
    using Actor;
    using Actor.Controllers;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.DataReader.Pol;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Settings;
    using Rendering.Toon;
    using Rendering.Material;
    using Rendering.Renderer;

    using Vector3 = UnityEngine.Vector3;
    using Quaternion = UnityEngine.Quaternion;

    public sealed class BattleScene : GameEntityScript
    {
        private const string COMBAT_CONFIG_FILE_NAME = "combat.ini";

        private GameResourceProvider _resourceProvider;
        private GameSettings _lightingSettings;
        private UnityEngine.Light _keyLight;
        private IMaterialManager _materialManager;

        private string _battleSceneName;
        private bool _usesToonRendering;

        private IGameEntity _parent;
        private IGameEntity _mesh;

        private CombatConfigFile _battleConfigFile;

        private static readonly Quaternion EnemyFormationRotation = Quaternion.Euler(0, 145, 0);
        private static readonly Quaternion PlayerFormationRotation = Quaternion.Euler(0, -45, 0);

        private readonly Dictionary<ElementPosition, BattleActorController> _battleActorControllers = new();

        public void Init(GameResourceProvider resourceProvider)
        {
            _resourceProvider = resourceProvider;
            _materialManager = resourceProvider.GetMaterialManager();

            _battleConfigFile = _resourceProvider.GetGameResourceFile<CombatConfigFile>(
                FileConstants.DataScriptFolderVirtualPath + COMBAT_CONFIG_FILE_NAME);
        }

        public void Load(IGameEntity parent,
            string combatSceneName,
            bool usesToonRendering)
        {
            _parent = parent;
            _battleSceneName = combatSceneName;
            _usesToonRendering = usesToonRendering;
            if (usesToonRendering)
            {
                _lightingSettings = ServiceLocator.Instance.Get<GameSettings>();
                _keyLight = ToonLighting.CreateKey(transform, Quaternion.Euler(58f, -30f, 0f),
                    new UnityEngine.Color(1f, 0.95f, 0.9f), 1f);
                ToonLighting.ConfigureKeyShadows(_keyLight, _lightingSettings);
                _lightingSettings.OnGameSettingsChanged += OnLightingSettingsChanged;
            }

            string meshFileRelativeFolderPath = FileConstants.CombatSceneFolderVirtualPath + combatSceneName;

            ITextureResourceProvider sceneTextureProvider = _resourceProvider.CreateTextureResourceProvider(
                meshFileRelativeFolderPath);

            PolFile polFile = _resourceProvider.GetGameResourceFile<PolFile>(meshFileRelativeFolderPath +
                CpkConstants.DirectorySeparatorChar + combatSceneName.ToLower() + ".pol");

            RenderMesh(polFile, sceneTextureProvider);
        }

        private void OnLightingSettingsChanged(string propertyName)
        {
            if (_keyLight != null)
                ToonLighting.ConfigureKeyShadows(_keyLight, _lightingSettings);
        }

        protected override void OnDisableGameEntity()
        {
            if (_lightingSettings != null)
                _lightingSettings.OnGameSettingsChanged -= OnLightingSettingsChanged;
        }

        private void RenderMesh(PolFile polFile, ITextureResourceProvider textureProvider)
        {
            // Render mesh
            _mesh = GameEntityFactory.Create($"Mesh_{_battleSceneName}",
                _parent, worldPositionStays: false);
            _mesh.IsStatic = true; // Combat Scene mesh is static

            PolyModelRenderer polyMeshRenderer = _mesh.AddComponent<PolyModelRenderer>();
            polyMeshRenderer.Render(polFile,
                textureProvider,
                _materialManager,
                isStaticObject: true); // Combat Scene mesh is static
        }

        public Vector3 GetWorldPosition(ElementPosition position)
        {
            int positionIndex = (int)position;

            if (position >= ElementPosition.EnemyWater)
            {
                positionIndex--;
            }

            return position switch
            {
                ElementPosition.AllyCenter => _battleConfigFile.AllyFormationConfig.CenterGameBoxPosition.ToUnityPosition(),
                ElementPosition.EnemyCenter => _battleConfigFile.EnemyFormationConfig.CenterGameBoxPosition.ToUnityPosition(),
                _ => _battleConfigFile.ActorGameBoxPositions[positionIndex].ToUnityPosition()
            };
        }

        public BattleActorController GetBattleActorController(ElementPosition elementPosition)
        {
            return _battleActorControllers.GetValueOrDefault(elementPosition);
        }

        internal BattleActorController GetRandomOpponent(ElementPosition attacker)
        {
            bool enemyAttacks = attacker >= ElementPosition.EnemyWater;
            var opponents = _battleActorControllers
                .Where(pair => (pair.Key >= ElementPosition.EnemyWater) != enemyAttacks && pair.Value != null)
                .Select(pair => pair.Value)
                .ToArray();
            return opponents.Length == 0 ? null : opponents[RandomGenerator.Range(0, opponents.Length)];
        }

        public void LoadActors(Dictionary<ElementPosition, CombatActorInfo> combatActors,
            MeetType meetType, IReadOnlyDictionary<ElementPosition, (string Model, string Texture)> weapons = null)
        {
            _battleActorControllers.Clear();

            foreach ((ElementPosition elementPosition, CombatActorInfo actorInfo) in combatActors)
            {
                CombatActorInfo combatActorInfo = actorInfo;

                if (combatActorInfo.Type == CombatActorType.MainActor &&
                    (string.IsNullOrEmpty(combatActorInfo.ModelId) || combatActorInfo.ModelId == "Null"))
                {
                    // Player actor's model id is not set in the file but it is equal
                    // to its id in string format
                    combatActorInfo.ModelId = combatActorInfo.Id.ToString();
                }

                (string, string)? weapon = weapons != null && weapons.TryGetValue(elementPosition, out var presentation)
                    ? presentation : null;
                BattleActor combatActor = new(_resourceProvider, combatActorInfo, weapon);
                IGameEntity combatActorGameEntity = BattleActorFactory.CreateBattleActorGameEntity(
                    _resourceProvider,
                    combatActor,
                    elementPosition,
                    isDropShadowEnabled: !_usesToonRendering);
                combatActorGameEntity.SetParent(_parent, worldPositionStays: false);

                Quaternion rotation;

                if (elementPosition <= ElementPosition.AllyCenter)
                {
                    rotation = meetType is MeetType.PlayerChasingEnemy or MeetType.RunningIntoEachOther
                        ? PlayerFormationRotation
                        : EnemyFormationRotation;
                }
                else
                {
                    rotation = meetType is MeetType.EnemyChasingPlayer or MeetType.RunningIntoEachOther
                        ? EnemyFormationRotation
                        : PlayerFormationRotation;
                }

                combatActorGameEntity.Transform.SetPositionAndRotation(GetWorldPosition(elementPosition), rotation);

                _battleActorControllers[elementPosition] = combatActorGameEntity.GetComponent<BattleActorController>();
            }
        }
    }
}

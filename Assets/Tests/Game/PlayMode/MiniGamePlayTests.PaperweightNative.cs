// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Reflection;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Core.FileSystem;
    using Data;
    using UI;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using Settings;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    using BattleModel = global::Pal3.Battle;

    public sealed partial class MiniGamePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PaperweightNativeDeskPointerSelectorDispatchesTheActualApproachAndSelection()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new LegacyCheckpointWorldScope();
            using var permission = new MazeSavingScope(true);
            using var files = new SceneStorageSlotScope();
            using var source = new PaperweightSource();
            using var probe = new PaperweightProbe();
            yield return PaperweightFixture("8", new Vector2Int(17, 7));
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var desk = (PaperweightDeskObject)scene.GetSceneObject(20);
            // Isolate the selected desk from overlapping investigative OBBs.
            // A hit on20 alone does not prove it wins the native nearest-center
            // selector when other authored objects lie on the same camera ray.
            foreach (SceneObject peer in scene.GetSceneObjects().Where(item => item.IsActivated && !ReferenceEquals(item, desk) &&
                         (SavingPointInteractionRules.HasNativeInvestigationFlag(item.ObjectInfo) || (int)item.ObjectInfo.Type == 47)).ToArray())
                scene.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 0));
            PaperweightAssertNativeDeskApproach(scene, desk, PaperweightPlayer(scene));
            NativeMinimapObjectMap.NativeObb box = (NativeMinimapObjectMap.NativeObb)Field(desk, "_bounds");
            Quaternion rotation = new Core.Primitives.GameBoxVector3(desk.ObjectInfo.GameBoxXRotation,
                desk.ObjectInfo.GameBoxYRotation, desk.ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
            Vector3 center = desk.ScriptMovementPosition + rotation *
                new Core.Primitives.GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var transform = camera.GetCameraTransform();
            Vector3 position = transform.Position;
            Quaternion orientation = transform.Rotation;
            var gameplay = Get<PlayerGamePlayManager>();
            object previousTap = Field(gameplay, "_lastInputTapPosition");
            try
            {
                transform.Position = center + new Vector3(6, 7, -9);
                transform.LookAt(center);
                var unityCamera = (UnityEngine.Camera)Field(camera, "_camera");
                Vector2 tap = unityCamera.WorldToScreenPoint(center);
                Ray ray = camera.GetScreenPointRay(tap);
                var map = Get<MinimapManager>().GetInteractionObjectMap(scene);
                map.Refresh();
                Assert.That(map.TryGetInvestigationRayHit(desk.ObjectInfo.Id, ray, out _), Is.True);
                int[] candidates = scene.GetAuthoredNativeObjects()
                    .Where(info => SavingPointInteractionRules.HasNativeInvestigationFlag(info) || (int)info.Type == 47)
                    .Where(info => map.TryGetInvestigationRayHit(info.Id, ray, out _)).Select(info => (int)info.Id).ToArray();
                Assert.That(candidates, Is.EqualTo(new[] { desk.ObjectInfo.Id }), "Qualify the actual selected object before testing dispatch.");
                SceneObject selected = scene.GetSceneObject(candidates.Single());
                Assert.That(selected, Is.SameAs(desk));
                Assert.That(selected, Is.TypeOf<PaperweightDeskObject>());
                Assert.That((int)selected.ObjectInfo.Type, Is.EqualTo(47));
                Assert.That(Call(gameplay, "SelectNativeInteractionActor", (Ray?)ray), Is.Null);
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)tap);
                Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.True,
                    "The selected type47 must dispatch, instead of falling through to ground movement.");
                float deadline = Time.realtimeSinceStartup + 45f;
                while (scene.NativePaperweightSelection?.Phase != GameScene.PaperweightSelectionPhase.Waiting)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline),
                        "The real pointer route must approach, run1301 and register this desk.");
                    var dialogue = Get<DialogueManager>();
                    if (DialogueOpacity(dialogue) > .9f)
                        yield return NaturalOpeningKey(Key.Space);
                    else
                        yield return null;
                }
                Assert.That(scene.NativePaperweightSelection.Desk, Is.SameAs(desk));
                Assert.That(probe.Hints, Is.EqualTo(1));
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
            }
            finally
            {
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, previousTap);
                transform.Position = position;
                transform.Rotation = orientation;
            }
            AssertQaAudioMuted();
        }

        private static bool PaperweightReady() => Get<SceneManager>().GetCurrentScene() != null &&
            Get<GameStateManager>().GetCurrentState() == GameState.Gameplay &&
            Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
            Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled();

        private static Engine.Core.Abstraction.IGameEntity PaperweightPlayer(GameScene scene) =>
            scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());

        private static IEnumerator PaperweightFixture(string room, Vector2Int initial, bool prepareRouteParty = false)
        {
            Get<MainMenu>().HideMenu();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Get<SaveManager>().IsAutoSaveEnabled = false;
            // Controlled legitimate late-chapter value, not an attempt to
            // navigate the entire earlier story or rewrite an entry script.
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 190402);
            for (int actor = 0; actor < 4; actor++)
                Get<TeamManager>().AddActor((PlayerActorId)actor);
            if (prepareRouteParty)
            {
                Assert.That(Get<GameSettings>().IsTurnBasedCombatEnabled, Is.True);
                var actors = Get<PlayerProgressManager>();
                var items = Get<GameResourceProvider>().GetGameItemInfos();
                var stockBeforeLoad = Get<InventoryManager>();
                var chapterLoadout = new Dictionary<int, (int Weapon, int Hat, int Cloth, int Shoes)>
                {
                    // Declared controlled Lv60 initial fixture (gear assigned before SceneLoadCommand; 6204x16+6230x8 seeded once after M19 load before route, no post-load reseed).
                    // Verified pre-M19 (0x8000 <= 190402) PAL3A DealScript shop tiers/callers (does not claim natural gold/acquisition or strict minimal necessity):
                    // - q02/q04/q10 >= 150100 (q02:5011/5021, q04:5011/5021, q10:5011/5021): 82107, 80112, 80113, 84120, 84018, 83117, 83014;
                    // - late q09 >= 120100 / >= 180300 (q09:5011/5021) or Q04/nn01 (q04:5022): 84020, 83015, 84121, 83118, 82306, 82206, 82406;
                    // - earlier q05/q06 or earlier-phase shops (q05:5011, q06:5011, q02/q04/q09 earlier tiers): hats 80011, 80013.
                    // Replaces empty/Ch.1 armor (DEF 263-273 on actors 0-2) after closed runtime-v6 Battle #2 (1x7412+4x7410) had a Turn-1 two-actor collapse (party:0/2) and full GameOver at tick 1532 under basic-Attack-only input.
                    [0] = (82107, 80011, 84020, 83015), // 大夏龙雀, 太极天冠, 青龙宝甲, 魅影神靴
                    [1] = (82206, 80112, 84120, 83117), // 百炼锤, 天蚕发带, 凤纹披风, 鲨皮靴
                    [2] = (82306, 80113, 84121, 83118), // 紫竹巴乌, 夜光七彩兜, 圣灵披风, 冰蚕鞋
                    [3] = (82406, 80013, 84018, 83014), // 破邪爪, 玄天帽, 癸鬼袍, 王乔仙履
                };
                foreach (PlayerActorId actor in Get<TeamManager>().GetActorsInTeam())
                {
                    int id = (int)actor;
                    var gear = chapterLoadout[id];
                    Pal3.Instance.Execute(new PlayerSetProgressCommand(id, 60, gear.Weapon));
                    Assert.That(actors.GetLevel(id), Is.EqualTo(60));
                    Assert.That(actors.GetEquipment(id, EquipmentSlot.Weapon), Is.EqualTo(gear.Weapon));
                    foreach (var piece in new[] { (EquipmentSlot.Hat, gear.Hat), (EquipmentSlot.Clothing, gear.Cloth), (EquipmentSlot.Shoes, gear.Shoes) })
                    {
                        Assert.That(stockBeforeLoad.TryAdd(piece.Item2, 1), Is.True);
                        Assert.That(actors.TryEquip(id, piece.Item1, piece.Item2), Is.True);
                        Assert.That(actors.GetEquipment(id, piece.Item1), Is.EqualTo(piece.Item2));
                    }
                }
                Assert.That(items[6204].Type, Is.EqualTo(ItemType.Healing));
                Assert.That(items[6230].Type, Is.EqualTo(ItemType.Healing));
                Assert.That(actors.TryGetFieldItem(6204, out _), Is.True);
                Assert.That(actors.TryGetFieldItem(6230, out _), Is.True);
                Debug.Log("PAPERWEIGHT_ROUTE_PARTY controlled initial fixture: Lv60 full 4-slot gear (weapon/hat/clothing/shoes) assigned before SceneLoadCommand(m19); recovery stock 6204x16+6230x8 seeded once after M19 scene load before route starts, no post-load reseed.");
            }
            Pal3.Instance.Execute(new SceneLoadCommand("m19", room));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "original M19 entry ends without ClearScripts");
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m19", room), Is.True);
            Assert.That((int)scene.GetSceneInfo().SceneType, Is.EqualTo(2));
            PaperweightWaypoint(scene, initial);
            var stock = Get<InventoryManager>();
            Assert.That(stock.TryApplyInventoryChanges(new Dictionary<int, long>
            {
                [6657] = 2L - stock.GetQuantity(6657),
                [6659] = 1L - stock.GetQuantity(6659),
                [6658] = 1L - stock.GetQuantity(6658),
            }), Is.True);
            if (prepareRouteParty)
            {
                Assert.That(stock.TryApplyInventoryChanges(new Dictionary<int, long>
                {
                    [6204] = 16L - stock.GetQuantity(6204),
                    [6230] = 8L - stock.GetQuantity(6230),
                }), Is.True);
            }
            yield return null;
            Assert.That(PaperweightReady(), Is.True);
            Assert.That(Get<SaveManager>().SystemMenuAllowsSave, Is.False);
            Assert.That(Get<SaveManager>().CanSave(), Is.True);
            AssertQaAudioMuted();
        }

        private static void PaperweightWaypoint(GameScene scene, Vector2Int tile)
        {
            Assert.That(scene.GetTilemap().TryGetTile(tile, 0, out var raw) && raw.IsWalkable() &&
                raw.DistanceToNearestObstacle > 1, Is.True, "A controlled endpoint must be on real layer0 NAV.");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Physics.SyncTransforms();
        }

        [Test]
        public void PaperweightWalkTurnStickRuleClearsDeadzoneStaysWalkAndNormalizesDirection()
        {
            Assert.That(PaperweightComputeWalkTurnStick(Vector2.zero, 0.15f, 0.975f), Is.EqualTo(Vector2.zero));
            foreach ((float deadzoneMin, float deadzoneMax) in new[] { (0.15f, 0.975f), (0.125f, 0.925f) })
            {
                foreach (Vector2 direction in new[]
                {
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(-1f, 1f),
                    new Vector2(-0.68f, 0.73f),
                    new Vector2(0.25f, -0.95f),
                })
                {
                    Vector2 stick = PaperweightComputeWalkTurnStick(direction, deadzoneMin, deadzoneMax);
                    float rawMagnitude = stick.magnitude;
                    float processed = PaperweightEstimateStickDeadzoneProcessedMagnitude(rawMagnitude, deadzoneMin, deadzoneMax);
                    Assert.That(float.IsFinite(stick.x) && float.IsFinite(stick.y), Is.True);
                    Assert.That(rawMagnitude, Is.GreaterThan(deadzoneMin).And.LessThan(deadzoneMax));
                    Assert.That(processed, Is.GreaterThan(0.01f).And.LessThan(0.7f));
                    Assert.That(Vector2.Angle(stick.normalized, direction.normalized), Is.LessThan(0.01f));
                }
            }
        }

        [Test]
        public void PaperweightHudPlanHandlesEvadePoisonRecoveryAndAdmissibleCosts()
        {
            var poisonThreat = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 400, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4407, 0, BattleModel.BattleTargetRange.OpponentAll, 800, 0, curesPoison: false, isMagic: false, stock: 0, admissible: false),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 322, 4, BattleModel.BattleTargetRange.OpponentAll, 55, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Item, 6204, 0, BattleModel.BattleTargetRange.OwnSingle, 0, 100, curesPoison: false, isMagic: false, stock: 10, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Item, 6230, 0, BattleModel.BattleTargetRange.OwnSingle, 0, 0, curesPoison: true, isMagic: false, stock: 8, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan curePlan = PaperweightSelectHudPlan(poisonThreat);
            Assert.That(curePlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Item));
            Assert.That(curePlan.AbilityId, Is.EqualTo(6230));
            Assert.That(curePlan.TargetId, Is.EqualTo("party:3"));

            var criticalHp = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 200, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan healPlan = PaperweightSelectHudPlan(criticalHp);
            Assert.That(healPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Item));
            Assert.That(healPlan.AbilityId, Is.EqualTo(6204));
            Assert.That(healPlan.TargetId, Is.EqualTo("party:3"));

            var duplicateHealSuppressed = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("party:3", 200, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true,
                        hasPendingHeal: true, hasPendingPoisonCure: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan noDupHealPlan = PaperweightSelectHudPlan(duplicateHealSuppressed);
            Assert.That(noDupHealPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Magic));
            Assert.That(noDupHealPlan.AbilityId, Is.EqualTo(322));

            var singleEvadeNoSp = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 625, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan evadeMagicPlan = PaperweightSelectHudPlan(singleEvadeNoSp);
            Assert.That(evadeMagicPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Magic));
            Assert.That(evadeMagicPlan.AbilityId, Is.EqualTo(322));
            Assert.That(evadeMagicPlan.Category, Is.EqualTo(4));

            var multiEnemyAoe = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:0",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("party:3", 625, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:0", 920, 920, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("enemy:1", 860, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4403, 0, BattleModel.BattleTargetRange.OpponentAll, 300, 0, curesPoison: false, isMagic: false, stock: 0, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4407, 0, BattleModel.BattleTargetRange.OpponentAll, 800, 0, curesPoison: false, isMagic: false, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan aoePlan = PaperweightSelectHudPlan(multiEnemyAoe);
            Assert.That(aoePlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Skill));
            Assert.That(aoePlan.AbilityId, Is.EqualTo(4407));

            var mixedEvadeSwitch = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:0",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:0", 920, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("enemy:1", 500, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 306, 1, BattleModel.BattleTargetRange.OpponentSingle, 28, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan switchTargetPlan = PaperweightSelectHudPlan(mixedEvadeSwitch);
            Assert.That(switchTargetPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Attack));
            Assert.That(switchTargetPlan.TargetId, Is.EqualTo("enemy:1"));

            var cleanFallback = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:1",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:1", 400, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 306, 1, BattleModel.BattleTargetRange.OpponentSingle, 28, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan fallbackPlan = PaperweightSelectHudPlan(cleanFallback);
            Assert.That(fallbackPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Attack));
            Assert.That(fallbackPlan.TargetId, Is.EqualTo("enemy:1"));
        }

        private enum PaperweightHudPlanKind
        {
            Attack,
            Skill,
            Magic,
            Item,
        }

        private readonly struct PaperweightHudActorState
        {
            internal readonly string Id;
            internal readonly int Hp;
            internal readonly int MaxHp;
            internal readonly bool Alive;
            internal readonly bool HasEvade;
            internal readonly bool HasBarrier;
            internal readonly bool HasPoison;
            internal readonly bool HasPendingHeal;
            internal readonly bool HasPendingPoisonCure;

            internal PaperweightHudActorState(string id, int hp, int maxHp, bool alive, bool hasEvade, bool hasBarrier, bool hasPoison,
                bool hasPendingHeal = false, bool hasPendingPoisonCure = false)
            {
                Id = id;
                Hp = hp;
                MaxHp = maxHp;
                Alive = alive;
                HasEvade = hasEvade;
                HasBarrier = hasBarrier;
                HasPoison = hasPoison;
                HasPendingHeal = hasPendingHeal;
                HasPendingPoisonCure = hasPendingPoisonCure;
            }
        }

        private readonly struct PaperweightHudAbilityCandidate
        {
            internal readonly PaperweightHudPlanKind Kind;
            internal readonly int AbilityId;
            internal readonly int Category;
            internal readonly BattleModel.BattleTargetRange Range;
            internal readonly int DamagePower;
            internal readonly int HealPower;
            internal readonly bool CuresPoison;
            internal readonly bool IsMagic;
            internal readonly int Stock;
            internal readonly bool Admissible;

            internal PaperweightHudAbilityCandidate(PaperweightHudPlanKind kind, int abilityId, int category,
                BattleModel.BattleTargetRange range, int damagePower, int healPower, bool curesPoison, bool isMagic, int stock, bool admissible)
            {
                Kind = kind;
                AbilityId = abilityId;
                Category = category;
                Range = range;
                DamagePower = damagePower;
                HealPower = healPower;
                CuresPoison = curesPoison;
                IsMagic = isMagic;
                Stock = stock;
                Admissible = admissible;
            }

            internal bool IsMultiEnemy => Range is BattleModel.BattleTargetRange.OpponentAll
                or BattleModel.BattleTargetRange.OpponentRow
                or BattleModel.BattleTargetRange.OpponentColumn;
        }

        private sealed class PaperweightHudDecisionSnapshot
        {
            internal readonly string ActorId;
            internal readonly string DefaultAttackTarget;
            internal readonly IReadOnlyList<PaperweightHudActorState> Allies;
            internal readonly IReadOnlyList<PaperweightHudActorState> Enemies;
            internal readonly IReadOnlyList<PaperweightHudAbilityCandidate> Abilities;
            internal readonly bool CanAttack;

            internal PaperweightHudDecisionSnapshot(string actorId, string defaultAttackTarget,
                IReadOnlyList<PaperweightHudActorState> allies, IReadOnlyList<PaperweightHudActorState> enemies,
                IReadOnlyList<PaperweightHudAbilityCandidate> abilities, bool canAttack)
            {
                ActorId = actorId;
                DefaultAttackTarget = defaultAttackTarget;
                Allies = allies;
                Enemies = enemies;
                Abilities = abilities;
                CanAttack = canAttack;
            }
        }

        private readonly struct PaperweightHudPlan
        {
            internal readonly PaperweightHudPlanKind Kind;
            internal readonly int AbilityId;
            internal readonly int Category;
            internal readonly string TargetId;
            internal readonly string Reason;

            internal PaperweightHudPlan(PaperweightHudPlanKind kind, int abilityId, int category, string targetId, string reason)
            {
                Kind = kind;
                AbilityId = abilityId;
                Category = category;
                TargetId = targetId;
                Reason = reason;
            }
        }

        private static PaperweightHudPlan PaperweightSelectHudPlan(PaperweightHudDecisionSnapshot state)
        {
            var aliveAllies = state.Allies.Where(actor => actor.Alive && actor.MaxHp > 0).ToArray();
            var aliveEnemies = state.Enemies.Where(actor => actor.Alive).ToArray();
            var nonEvadeEnemies = aliveEnemies.Where(actor => !actor.HasEvade).ToArray();
            bool anyEvadeEnemy = aliveEnemies.Any(actor => actor.HasEvade);
            bool allEnemiesEvade = aliveEnemies.Length > 0 && nonEvadeEnemies.Length == 0;
            bool anyEnemyNoBarrier = aliveEnemies.Any(actor => !actor.HasBarrier);

            // Priority 1: Critical HP recovery using existing healing stock (e.g. 6204),
            // deduplicating in-flight heals and conserving post-battle menu recovery stock.
            var criticalAlly = aliveAllies
                .Where(actor => !actor.HasPendingHeal &&
                    (actor.Hp * 100 <= actor.MaxHp * (actor.HasPoison ? 45 : 35) ||
                    (aliveAllies.Length <= 2 && actor.Hp * 100 <= actor.MaxHp * 50)))
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (criticalAlly.Id != null)
            {
                bool emergencyLastStand = aliveAllies.Length <= 2 || criticalAlly.Hp * 100 <= criticalAlly.MaxHp * 20;
                var healItem = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Item && item.Admissible && item.Stock > 0 &&
                        (emergencyLastStand || item.Stock > 4) &&
                        item.HealPower > 0 && item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.HealPower)
                    .FirstOrDefault();
                if (healItem.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Item, healItem.AbilityId, healItem.Category,
                        healItem.Range == BattleModel.BattleTargetRange.OwnAll ? null : criticalAlly.Id,
                        "critical-hp-item");
                }
            }

            // Priority 2: Cure active poison using existing antidote stock (e.g. 6230) when poison threatens survival,
            // skipping targets that already have an in-flight cure.
            var poisonedAlly = aliveAllies
                .Where(actor => actor.HasPoison && !actor.HasPendingPoisonCure &&
                    (actor.Hp * 100 <= actor.MaxHp * 75 || aliveAllies.Length <= 2 || anyEvadeEnemy))
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (poisonedAlly.Id != null)
            {
                var cureItem = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Item && item.Admissible && item.Stock > 0 &&
                        (aliveAllies.Length <= 2 || item.Stock > 2) &&
                        item.CuresPoison && item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.Stock)
                    .FirstOrDefault();
                if (cureItem.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Item, cureItem.AbilityId, cureItem.Category,
                        cureItem.Range == BattleModel.BattleTargetRange.OwnAll ? null : poisonedAlly.Id,
                        "poison-cure-item");
                }
            }

            // Priority 3: Mastered offensive AoE technique (bypasses both Evade and away-from-home),
            // preferring the smallest AoE that finishes remaining enemy HP to conserve SP across battles.
            if (aliveEnemies.Length >= 2 || anyEvadeEnemy)
            {
                int maxEnemyHp = aliveEnemies.Length > 0 ? aliveEnemies.Max(enemy => enemy.Hp) : 0;
                var aoeSkills = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Skill && item.Admissible &&
                        item.IsMultiEnemy && item.DamagePower > 0)
                    .ToArray();
                if (aoeSkills.Length > 0)
                {
                    var finisher = aoeSkills
                        .Where(item => item.DamagePower >= maxEnemyHp + 80)
                        .OrderBy(item => item.DamagePower)
                        .FirstOrDefault();
                    var aoeSkill = finisher.AbilityId != 0
                        ? finisher
                        : aoeSkills.OrderByDescending(item => item.DamagePower).First();
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Skill, aoeSkill.AbilityId, 0, null, "aoe-skill");
                }
            }

            // Priority 4: Counter Evade (or large multi-enemy pack when SP is spent) using mastered non-physical skills/magic.
            if (allEnemiesEvade)
            {
                string evadeTarget = aliveEnemies.OrderBy(actor => actor.Hp).First().Id;
                var singleSkill = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Skill && item.Admissible && item.DamagePower > 0)
                    .OrderByDescending(item => item.DamagePower)
                    .FirstOrDefault();
                if (singleSkill.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Skill, singleSkill.AbilityId, 0,
                        singleSkill.IsMultiEnemy ? null : evadeTarget,
                        "evade-counter-skill");
                }

                if (anyEnemyNoBarrier)
                {
                    var magic = state.Abilities
                        .Where(item => item.Kind == PaperweightHudPlanKind.Magic && item.Admissible && item.DamagePower > 0)
                        .OrderByDescending(item => item.IsMultiEnemy ? 1 : 0)
                        .ThenByDescending(item => item.DamagePower)
                        .FirstOrDefault();
                    if (magic.AbilityId != 0)
                    {
                        string magicTarget = aliveEnemies.Where(actor => !actor.HasBarrier).OrderBy(actor => actor.Hp).First().Id;
                        return new PaperweightHudPlan(PaperweightHudPlanKind.Magic, magic.AbilityId, magic.Category,
                            magic.IsMultiEnemy ? null : magicTarget,
                            "evade-counter-magic");
                    }
                }
            }

            if ((aliveEnemies.Length >= 3 || (aliveEnemies.Length >= 2 && anyEvadeEnemy)) && anyEnemyNoBarrier)
            {
                var aoeMagic = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Magic && item.Admissible &&
                        item.IsMultiEnemy && item.DamagePower > 0)
                    .OrderByDescending(item => item.DamagePower)
                    .FirstOrDefault();
                if (aoeMagic.AbilityId != 0)
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Magic, aoeMagic.AbilityId, aoeMagic.Category, null, "aoe-magic");
            }

            // Priority 5: Non-critical party/ally recovery via mastered SP/MP healing when an ally is moderately injured.
            var injuredAlly = aliveAllies
                .Where(actor => !actor.HasPendingHeal && actor.Hp * 100 <= actor.MaxHp * 60)
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (injuredAlly.Id != null)
            {
                var healAbility = state.Abilities
                    .Where(item => item.Kind is PaperweightHudPlanKind.Skill or PaperweightHudPlanKind.Magic &&
                        item.Admissible && item.HealPower > 0 &&
                        item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.Range == BattleModel.BattleTargetRange.OwnAll ? 1 : 0)
                    .ThenByDescending(item => item.HealPower)
                    .FirstOrDefault();
                if (healAbility.AbilityId != 0)
                {
                    return new PaperweightHudPlan(healAbility.Kind, healAbility.AbilityId, healAbility.Category,
                        healAbility.Range == BattleModel.BattleTargetRange.OwnAll ? null : injuredAlly.Id,
                        "moderate-heal-ability");
                }
            }

            // Priority 6: Ordinary physical Attack, explicitly avoiding Evade enemies when a non-Evade enemy exists.
            string attackTarget = state.DefaultAttackTarget;
            if (nonEvadeEnemies.Length > 0 && !nonEvadeEnemies.Any(actor => actor.Id == attackTarget))
                attackTarget = nonEvadeEnemies.OrderBy(actor => actor.Hp).First().Id;
            return new PaperweightHudPlan(PaperweightHudPlanKind.Attack, 0, 0, attackTarget,
                attackTarget != state.DefaultAttackTarget ? "attack-switch-non-evade" : "attack-default");
        }

        private static float?[] PaperweightScalars(Vector3 value) => new[]
        {
            float.IsFinite(value.x) ? (float?)value.x : null,
            float.IsFinite(value.y) ? (float?)value.y : null,
            float.IsFinite(value.z) ? (float?)value.z : null,
        };

        private static void PaperweightFieldTrace(string stage, GameScene scene, Vector2Int? target)
        {
            var progress = Get<PlayerProgressManager>();
            var player = PaperweightPlayer(scene);
            Vector3 position = player.Transform.Position;
            Debug.Log("PAPERWEIGHT_FIELD_DIAGNOSTIC " + JsonConvert.SerializeObject(new
            {
                stage,
                frame = Time.frameCount,
                sameScene = ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()),
                state = Get<GameStateManager>().GetCurrentState().ToString(),
                target = target.HasValue ? new[] { target.Value.x, target.Value.y } : null,
                position = PaperweightScalars(position),
                repel = progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RepelDetection),
                remaining = progress.CaptureProgress()[0].FieldExperienceBoostRemaining,
                liveEnemies = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive)
                    .Select(actor => (Actor: actor, Entity: scene.GetActorGameEntity(actor.Id)))
                    .Where(item => !item.Entity.IsNullOrDisposed())
                    .OrderBy(item => Vector3.Distance(position, item.Entity.Transform.Position)).Take(5)
                    .Select(item => new
                    {
                        id = item.Actor.Id,
                        position = PaperweightScalars(item.Entity.Transform.Position),
                        layer = item.Entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex(),
                        monsters = item.Actor.Info.MonsterIds,
                    }).ToArray(),
            }));
        }

        private const float PaperweightWalkTurnTargetProcessedMagnitude = 0.35f;

        private static float PaperweightEstimateStickDeadzoneProcessedMagnitude(
            float rawMagnitude,
            float deadzoneMin,
            float deadzoneMax)
        {
            if (!float.IsFinite(rawMagnitude) || !float.IsFinite(deadzoneMin) || !float.IsFinite(deadzoneMax))
                return 0f;
            if (deadzoneMax <= deadzoneMin || rawMagnitude <= deadzoneMin)
                return 0f;
            if (rawMagnitude >= deadzoneMax)
                return 1f;
            return (rawMagnitude - deadzoneMin) / (deadzoneMax - deadzoneMin);
        }

        private static Vector2 PaperweightComputeWalkTurnStick(
            Vector2 cameraDirection,
            float deadzoneMin,
            float deadzoneMax)
        {
            if (!float.IsFinite(cameraDirection.x) || !float.IsFinite(cameraDirection.y) ||
                cameraDirection.sqrMagnitude < 1e-8f)
            {
                return Vector2.zero;
            }

            float min = float.IsFinite(deadzoneMin) ? Mathf.Clamp(deadzoneMin, 0f, 0.45f) : 0.15f;
            float max = float.IsFinite(deadzoneMax) ? Mathf.Clamp(deadzoneMax, min + 0.25f, 1f) : 0.975f;
            float rawAmplitude = Mathf.Clamp(
                min + (PaperweightWalkTurnTargetProcessedMagnitude * (max - min)),
                min + 0.05f,
                max - 0.05f);
            return cameraDirection.normalized * rawAmplitude;
        }

        private static void PaperweightAssertNativeDeskApproach(GameScene scene, PaperweightDeskObject desk,
            Engine.Core.Abstraction.IGameEntity player)
        {
            // Explicit controlled fixture qualification in the test iterator,
            // never inside an input/state observer. This primes derived bounds/map
            // only; it does not Begin/Tick/Submit or move/activate any allocation.
            desk.GetNativePaperweightRawWidth(scene);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            map.Refresh();
            int layer = desk.ObjectInfo.LayerIndex;
            var tiles = scene.GetTilemap();
            var movement = player.GetComponent<ActorMovementController>();
            var action = player.GetComponent<ActorActionController>();
            Vector2Int from = movement.GetTilePosition();
            Assert.That(tiles.TryGetTile(from, layer, out var raw), Is.True);
            int ownerOrdinal = map.GetOwner(layer, from.x, from.y);
            bool canGoTile = map.CanGoTile(layer, from.x, from.y, desk.ObjectInfo.Id, raw.DistanceToNearestObstacle);
            Assert.That(canGoTile, Is.True,
                $"Ignoring the desk owner must not bypass a raw distance1 start. " +
                $"desk={desk.ObjectInfo.Id}, layer={layer}, from=({from.x},{from.y}), " +
                $"rawDistance={raw.DistanceToNearestObstacle}, ownerOrdinal={ownerOrdinal}, " +
                $"pos={player.Transform.Position}, facing={player.Transform.Forward}, " +
                $"moving={movement.IsMovementInProgress()}, action={action.GetCurrentAction()}");
            MethodInfo find = typeof(PaperweightDeskObject).GetMethod("TryFindApproach", Members);
            Assert.That(find, Is.Not.Null);
            object[] arguments =
            {
                new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player, InitObjectId = desk.ObjectInfo.Id, StartedByPlayer = true },
                Vector3.zero,
            };
            Assert.That((bool)find.Invoke(desk, arguments), Is.True, "Actual live native approach qualification, not a center-distance assumption.");
            Vector3 target = (Vector3)arguments[1];
            Vector2Int to = tiles.GetTilePosition(target, layer);
            float height = map.GetGroundHeight(layer, target);
            Assert.That(float.IsFinite(height), Is.True);
            Assert.That(MathF.Abs(height - player.Transform.Position.y), Is.LessThanOrEqualTo(36f / 20f));
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(from, to, (x, y) =>
                tiles.TryGetTile(new Vector2Int(x, y), layer, out var step) &&
                map.CanGoTile(layer, x, y, desk.ObjectInfo.Id, step.DistanceToNearestObstacle)), Is.True);
            Debug.Log("PAPERWEIGHT_DESK_SIDE_QUALIFIED " + JsonConvert.SerializeObject(new
            {
                desk = desk.ObjectInfo.Id,
                layer,
                from = new[] { from.x, from.y },
                rawDistance = raw.DistanceToNearestObstacle,
                ownerOrdinal,
                position = PaperweightScalars(player.Transform.Position),
                facing = PaperweightScalars(player.Transform.Forward),
                moving = movement.IsMovementInProgress(),
                currentAction = action.GetCurrentAction(),
                target = PaperweightScalars(target),
                to = new[] { to.x, to.y },
                height,
            }));
        }

        private sealed class PaperweightProbe : IDisposable,
            ICommandExecutor<DialogueRenderTextCommand>, ICommandExecutor<SceneLoadCommand>,
            ICommandExecutor<SceneActivateObjectCommand>, ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<UIDisplayNoteCommand>, ICommandExecutor<BattleActorCollideWithPlayerActorNotification>
        {
            internal int Hints, WrongHints;
            internal readonly List<PalScriptRunner> NormalFinished = new();
            internal readonly List<string> Events = new();
            internal readonly List<string> Notes = new();
            private readonly HashSet<PalScriptRunner> _owners = new();

            internal PaperweightProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(UIDisplayNoteCommand command)
            {
                Notes.Add(command.Note);
                Debug.Log("PAPERWEIGHT_NOTE_DIAGNOSTIC " + JsonConvert.SerializeObject(new
                {
                    note = command.Note,
                    frame = Time.frameCount
                }));
            }

            public void Execute(BattleActorCollideWithPlayerActorNotification command)
            {
                Debug.Log("PAPERWEIGHT_COLLISION_DIAGNOSTIC " + JsonConvert.SerializeObject(new
                {
                    command.CombatActorId,
                    command.PlayerActorId,
                    frame = Time.frameCount,
                    state = Get<GameStateManager>().GetCurrentState().ToString(),
                }));
                var scene = Get<SceneManager>().GetCurrentScene();
                if (scene != null)
                    PaperweightFieldTrace("actualBattleCollision", scene, null);
            }

            public void Execute(DialogueRenderTextCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId is not (1301 or 1302))
                    return;
                Assert.That(caller.ScriptType, Is.EqualTo(PalScriptType.Scene));
                _owners.Add(caller);
                var scene = Get<SceneManager>().GetCurrentScene();
                if (caller.ScriptId == 1301)
                {
                    Hints++;
                    Assert.That(scene.NativePaperweightSelection?.Phase, Is.EqualTo(GameScene.PaperweightSelectionPhase.Hint));
                    Assert.That(Get<ScriptManager>().NativeInteractions.ObjectCount, Is.GreaterThan(0));
                    Assert.That(Get<ScriptManager>().NativeInteractions.ScriptCount, Is.GreaterThan(0));
                    Assert.That(Field(scene.NativePaperweightSelection, "_hintRunner"), Is.SameAs(caller));
                }
                else
                    WrongHints++;
                Events.Add("dialogue:" + caller.ScriptId);
            }

            public void Execute(SceneLoadCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId is 1001 or 1002 or 1067)
                {
                    _owners.Add(caller);
                    Events.Add("scene:" + caller.ScriptId + ":" + command.SceneCityName.ToLowerInvariant() + "/" + command.SceneName.ToLowerInvariant());
                }
            }

            public void Execute(SceneActivateObjectCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId != 1303)
                    return;
                Assert.That(command.ObjectId, Is.EqualTo(26));
                Assert.That(command.IsActive, Is.EqualTo(1));
                _owners.Add(caller);
                Events.Add("1303:85(26,1)");
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.Runner == null || !_owners.Contains(command.Runner))
                    return;
                Assert.That(command.IsCanceled, Is.False, "The observed original route/hint must finish normally.");
                Assert.That(command.Matches(command.Runner), Is.True);
                NormalFinished.Add(command.Runner);
                Events.Add("normal:" + command.ScriptId);
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class PaperweightSource : IDisposable
        {
            private readonly GameResourceProvider _resources = Get<GameResourceProvider>();
            private readonly ICpkFileSystem _files;
            private readonly Dictionary<uint, string> _allBlocks;
            private readonly uint[] _keys;
            private static readonly Dictionary<uint, string> Expected = new()
            {
                [1001] = "9790dee5f1ddbce7f98a9cde9acb831f626a17fde301d902a76899b57306c9ca",
                [1002] = "f2750e622f766ef70aa480aecdb82c07f0804af75010dd9bfb548cc6590744f2",
                [1067] = "bd8f0e622b005cd8880a84cc41dfde9bd9eceb3e49b7fb2b3edaca5839f11f62",
                [1301] = "325775fae1ad4998835e3f63c058fd7fbe13760eaf1733f2377a68018201e494",
                [1302] = "4dde8f82460745dd2d9a76b5829633ceb5cb30da07daa60a460e7d3004348727",
                [1303] = "f22210d18f794efa8f5acc0d1cf6e98a800923e1e8411897fe9ae36e11423ef2",
            };

            internal PaperweightSource()
            {
                _files = (ICpkFileSystem)Field(_resources, "_fileSystem");
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "1"))), Is.EqualTo("11ccd0d4c40b7ba412f2a7bc76da3d318b8f7e35e3fcd11a46e5bd5e19a376cc"));
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "8"))), Is.EqualTo("fa1283cdbdb466aee898ab2823d47b6297205a565d143d093ff72bd0402432f3"));
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "3"))), Is.EqualTo("79dc3a3c068c2ba3f35e46b122f9c829c063f035858e26272a8cddb0fd28f2c6"));
                SceFile scripts = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("m19"));
                _allBlocks = scripts.ScriptBlocks.ToDictionary(pair => pair.Key, pair => Hash(pair.Value.ScriptData));
                _keys = scripts.ScriptBlocks.Keys.OrderBy(id => id).ToArray();
                AssertUnchanged();
            }

            private static string Hash(byte[] bytes)
            {
                using var hash = SHA256.Create();
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
            }

            internal void AssertUnchanged()
            {
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("m19"))), Is.EqualTo("5e3630a85eb06f7055395cb790a891fd2162f4b9cf4fe013d1f7293b110c3411"));
                var source = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("m19"));
                Assert.That(source.ScriptBlocks.Keys.OrderBy(id => id), Is.EqualTo(_keys));
                foreach (var expected in _allBlocks)
                    Assert.That(Hash(source.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                foreach (var expected in Expected)
                    Assert.That(Hash(source.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                if (Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().CityName.Equals("m19", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var active = (SceFile)Field(Get<ScriptManager>(), "_currentSceFile");
                    Assert.That(active.ScriptBlocks.Keys.OrderBy(id => id), Is.EqualTo(_keys));
                    foreach (var expected in _allBlocks)
                        Assert.That(Hash(active.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                }
            }

            public void Dispose() => AssertUnchanged();
        }
    }
}
#endif

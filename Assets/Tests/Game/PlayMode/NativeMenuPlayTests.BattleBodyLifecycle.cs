// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using BattleEditor;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Core.DataReader.Mv3;
    using Data;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator InitialDeadActorSurvivesPhysicsEntryAndRealRevivalAcrossRenderFrames()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var progress = Get<PlayerProgressManager>();
            var saved = progress.CaptureProgress();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var errors = new List<string>();
            void Observe(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    errors.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Observe;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                PrepareRuntimeBattleField(states);
                var team = Get<TeamManager>();
                ClearTeamMembers(team);
                team.AddActor((PlayerActorId)0);
                team.AddActor((PlayerActorId)1);
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Hp));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(1, (int)ActorAttributeType.Hp, 0));
                int revival = Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Select(BattleDefinitionCompiler.Item).Where(item => item.Supported && item.BattleUsable && item.Revives)
                    .OrderBy(item => item.Id).First().Id;
                Get<InventoryManager>().TryAdd(revival, 1);
                var scene = Get<SceneManager>().GetCurrentScene();
                int playerId = Get<PlayerActorManager>().GetPlayerActorId();
                var enemy = scene.GetAllActors().Values.First(actor => actor.IsActive && actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] > 0);
                var entity = scene.GetActorGameEntity(enemy.Id);
                var player = scene.GetActorGameEntity(playerId);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex()));
                player.Transform.Position = entity.Transform.Position;
                Physics.SyncTransforms();
                yield return Wait(() => manager.Session != null || errors.Count > 0, "physical encounter with an initially fallen ally");
                Assert.That(manager.Session, Is.Not.Null, string.Join("\n", errors));
                var session = manager.Session;
                yield return null;
                yield return null;
                Assert.That(errors, Is.Empty, "Physics entry must not reject immediate destruction or retain dead renderer references.");
                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
                Assert.That(session.Actors.Single(actor => actor.Id == "party:1").Hp, Is.Zero);
                var view = (BattlePreview)Field(manager, "_view");
                AssertCurrentBattleBodyRenderers(view);
                var actorViews = (System.Collections.IDictionary)Field(view, "_actors");
                object actorView = actorViews["party:1"];
                string deadAction = ActorConstants.ActionToNameMap[ActorActionType.Dead];
                Assert.That((string)Field(actorView, "Action"), Is.EqualTo(deadAction), "Physics entry really replaced idle with the current game's fallen pose.");
                WaitForPrimaryRepeatController(session);
                Assert.That(session.Submit(new Model.BattleCommand("party:0", Model.BattleAction.Item, "party:1", revival)), Is.True);
                for (int step = 0; step < 3000 && !session.Actors.Single(actor => actor.Id == "party:1").Alive; step++)
                {
                    if (session.WaitingActor is { } waiting)
                        session.Submit(waiting, Model.BattleAction.Defend);
                    session.Step();
                }
                Assert.That(session.Actors.Single(actor => actor.Id == "party:1").Alive, Is.True, "Real item effect revives the fallen ally.");
                for (int step = 0; step < 240; step++)
                {
                    if (session.WaitingActor is { } waiting)
                        session.Submit(waiting, Model.BattleAction.Defend);
                    session.Step();
                }
                yield return null;
                yield return null;
                Assert.That(errors, Is.Empty);
                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
                AssertCurrentBattleBodyRenderers(view);
                string action = (string)Field(actorView, "Action");
                Assert.That(action, Is.Not.EqualTo(deadAction), "Revival replaces the fallen body's action.");
                var renderer = (global::Pal3.Game.Rendering.Renderer.Mv3ModelRenderer)Field(actorView, "Renderer");
                Assert.That(renderer.IsInitialized, Is.True);
                Assert.That(renderer.GetRendererBounds().size.sqrMagnitude, Is.GreaterThan(0));
            }
            finally
            {
                Application.logMessageReceived -= Observe;
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                progress.RestoreProgress(saved);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PlayModeModelReplacementDetachesImmediatelyAndFailurePreservesThePreviousBody()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            var errors = new List<string>();
            void Observe(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    errors.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Observe;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                var preview = (BattlePreview)Field(manager, "_view");
                var data = (BattleData)Field(preview, "_data");
                var actors = (System.Collections.IDictionary)Field(preview, "_actors");
                object actor = actors["party:0"];
                var participant = (Model.BattleParticipant)Field(actor, "Actor");
                var good = (Mv3File)Field(actor, "Model");
                string path = data.ActionPath(participant, (string)Field(actor, "Action"));
                var target = preview.View.CreateObject("PlayMode replacement ownership probe");
                var first = preview.View.SetVertexModel(target, path, good);
                GameObject firstObject = first.gameObject;
                var second = preview.View.SetVertexModel(target, path, good);
                Assert.That(firstObject.activeSelf, Is.False);
                Assert.That(firstObject.transform.parent, Is.Null);
                var third = preview.View.SetVertexModel(target, path, good);
                GameObject secondObject = second.gameObject;
                Assert.That(secondObject.activeSelf, Is.False);
                Assert.That(secondObject.transform.parent, Is.Null);
                Assert.That(target.GetComponentsInChildren<global::Pal3.Game.Rendering.Renderer.Mv3ModelRenderer>(true), Is.EqualTo(new[] { third }));
                Mv3Mesh invalid = good.Meshes[0];
                invalid.Attributes = invalid.Attributes.ToArray();
                invalid.Attributes[0].MaterialId = int.MaxValue;
                var bad = new Mv3File(good.TotalGameBoxTicks, good.AnimationEvents, System.Array.Empty<Mv3TagNode>(), new[] { good.Meshes[0], invalid }, good.Materials);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Assert.Throws<System.IndexOutOfRangeException>(() => preview.View.SetVertexModel(target, path, bad));
                    Assert.That(target.GetComponentsInChildren<global::Pal3.Game.Rendering.Renderer.Mv3ModelRenderer>(true), Is.EqualTo(new[] { third }));
                    third.SampleAnimation(.1f);
                }
                yield return null;
                yield return null;
                Assert.That(firstObject == null, Is.True, "The first retired body is destroyed at frame end.");
                Assert.That(secondObject == null, Is.True, "Same-frame replacement also retires its intermediate body.");
                Assert.That(third != null && third.IsInitialized, Is.True, "Failed candidates do not retire the last successful body.");
                third.SampleAnimation(.2f);
                Assert.That(errors, Is.Empty);
            }
            finally
            {
                Application.logMessageReceived -= Observe;
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                settings.IsTurnBasedCombatEnabled = combat;
            }
        }

        private static void AssertCurrentBattleBodyRenderers(BattlePreview view)
        {
            foreach (System.Collections.DictionaryEntry entry in (System.Collections.IDictionary)Field(view, "_actors"))
            {
                object actor = entry.Value;
                var geometry = (global::Pal3.Game.Rendering.Renderer.Mv3ModelRenderer)Field(actor, "Renderer");
                var renderers = (IReadOnlyList<Renderer>)Field(actor, "Renderers");
                Assert.That(renderers, Is.Not.Empty);
                foreach (Renderer renderer in renderers)
                {
                    Assert.That(renderer != null, Is.True, "A cached renderer must survive frame-end retirement.");
                    Assert.That(renderer.transform.IsChildOf(geometry.transform), Is.True, "Only current body and weapon attachments belong to the cache.");
                }
                Assert.That(geometry.transform.parent.GetComponentsInChildren<global::Pal3.Game.Rendering.Renderer.Mv3ModelRenderer>(true).Length,
                    Is.EqualTo(1), "Retired geometry must leave the actor synchronously.");
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using GamePlay;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NpcInteractionCleanupDoesNotRebuildAnActorRemovedByItsScript() => CheckNpcInteractionCleanup(remove: true);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NpcInteractionCleanupRestoresAnActiveActorsFacingAndIdle() => CheckNpcInteractionCleanup(remove: false);

        private IEnumerator CheckNpcInteractionCleanup(bool remove)
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            var scripts = Get<ScriptManager>();
            var source = (SceFile)Field(scripts, "_currentSceFile");
            var scene = Get<Scene.SceneManager>().GetCurrentScene();
            var npc = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.StoryNpc && actor.IsActive &&
                actor.NoTurn == 0 && actor.GetScriptId() >= 1000 && source.ScriptBlocks.ContainsKey(actor.GetScriptId()) &&
                scene.GetActorGameEntity(actor.Id).GetComponent<ActorController>().GetCurrentBehaviour() == ActorBehaviourType.None);
            var entity = scene.GetActorGameEntity(npc.Id);
            var action = entity.GetComponent<ActorActionController>();
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
            string initialAction = action.GetCurrentAction();
            Quaternion initialRotation = Quaternion.Euler(0f, 73f, 0f);
            entity.Transform.Rotation = initialRotation;
            scene.GetActorGameEntity(0).Transform.Position = entity.Transform.Position + Vector3.forward * 3f;
            var block = source.ScriptBlocks[npc.GetScriptId()];
            using var bytes = new MemoryStream();
            if (remove)
            {
                using var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true);
                writer.Write((ushort)28);
                writer.Write((ushort)0);
                writer.Write(0);
                writer.Write(npc.Id);
            }
            block.ScriptData = bytes.ToArray();
            var blocks = source.ScriptBlocks.Values.Select(value => value.Id == block.Id ? block : value).ToArray();
            scripts.GetType().GetField("_currentSceFile", Members).SetValue(scripts, new SceFile(source.Indexes, blocks, source.Codepage));
            bool finished = false;
            IEnumerator Interact()
            {
                yield return (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", npc.Id, entity);
                finished = true;
            }
            try
            {
                Pal3.Instance.StartCoroutine(Interact());
                yield return Wait(() => finished, "formal NPC interaction and cleanup");
                for (int frame = 0; frame < 3; frame++)
                    yield return null;
                Assert.That(npc.IsActive, Is.EqualTo(!remove));
                if (remove)
                {
                    Assert.That(action.GetCurrentAction(), Is.Empty);
                    Assert.That(action.GetCollider(), Is.Null);
                    Assert.That(entity.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy), Is.False);
                }
                else
                {
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(initialAction));
                    Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
                    Assert.That(Quaternion.Angle(entity.Transform.Rotation, initialRotation), Is.LessThan(0.01f));
                    Assert.That(action.GetCollider(), Is.Not.Null);
                }
            }
            finally
            {
                Call(scripts, "ClearScripts");
                scripts.GetType().GetField("_currentSceFile", Members).SetValue(scripts, source);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }
    }
}

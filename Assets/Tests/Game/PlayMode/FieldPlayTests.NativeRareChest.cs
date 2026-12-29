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
    using System.Reflection;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        private static void AssertNativeBrokenChestTexture(RareChestObject chest)
        {
            var resources = Get<Data.GameResourceProvider>();
            Assert.That(resources.FileExists(FileConstants.GetGameObjectModelFileVirtualPath("wz041.tga")), Is.True);
            // Fixed canonical fixture path, independent of the product's
            // derived directory. Do not accept a missing/white replacement.
            ITexture2D expected = resources.CreateTextureResourceProvider(@"basedata.cpk\object").GetTexture("wz041.tga");
            Assert.That(expected, Is.Not.Null);
            Assert.That(expected.IsNativeObjectDisposed, Is.False);
            Assert.That(expected.Width, Is.GreaterThan(1));
            Assert.That(expected.Height, Is.GreaterThan(1));
            var renderer = chest.GetCvdModelRenderer();
            Assert.That(renderer, Is.Not.Null);
            var meshRoot = (IGameEntity)Field(renderer, "_meshRoot");
            Material[] materials = ((GameObject)meshRoot.NativeObject).GetComponentsInChildren<Renderer>(true)
                .SelectMany(mesh => mesh.sharedMaterials).ToArray();
            Assert.That(materials, Is.Not.Empty);
            foreach (Material material in materials)
                Assert.That(material.mainTexture, Is.SameAs(expected.NativeObject),
                    "Every actual CVD mesh material must hold the existing original broken-chest texture.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChestSpeechLayoutUsesAnIndependentOverlayHost()
        {
            yield return BootAndEnter();
            InformationManager information = Get<InformationManager>();
            MethodInfo clear = typeof(InformationManager).GetMethod("ClearNativeChestSpeech", Members);
            clear.Invoke(information, null);
            var hud = Get<UI.TouchControlUIManager>().Hud;
            UnityEngine.UIElements.Label label;
            try
            {
                GameScene scene = Get<SceneManager>().GetCurrentScene();
                information.ShowNativeChestSpeech(scene, "机关成功开启。");
                var speeches = (IList)Field(information, "_nativeChestSpeech");
                label = (UnityEngine.UIElements.Label)Field(speeches[0], "Caption");
                Assert.That(label.text, Is.EqualTo("机关成功开启。"));
                Assert.That(label.parent, Is.SameAs(Field(hud, "_root")));
                Assert.That(label.pickingMode, Is.EqualTo(UnityEngine.UIElements.PickingMode.Ignore));
                hud.PlaceSpeech(label, new Vector3(Screen.width / 2f, Screen.height / 2f, 1f), .5f);
                Assert.That(label.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
                Assert.That(label.style.opacity.value, Is.EqualTo(.5f));
            }
            finally
            {
                clear.Invoke(information, null);
            }
            Assert.That(label.parent, Is.Null);
            Assert.That(information.NativeChestSpeechCount, Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRareChestRealWaterSkillCommonSuccessKeepsActiveAndAwardsOnce()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(1, out var scene);
            var items = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var before = chest.ObjectInfo.Parameters.ToDictionary(id => id, items.GetQuantity);
            int oldExp = progress.GetExperience(1), oldLevel = progress.GetLevel(1);
            var information = Get<UI.TouchControlUIManager>().Hud.Messages;
            information.Clear();
            uint crt = NativeType17Random.State;
            NativeBattleRandom.Restore(0, 31); // controlled shared history, not a production seed
            RareChestRunFormalCoordinator(chest);
            yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubState == 3,
                "Actual Common entry and real Skill/c06 action precede the decision.");
            Assert.That(chest.NativeChestLastDecision, Is.Null);
            Assert.That(scene.GetActorGameEntity(1).GetComponent<ActorActionController>().NativeActionIsWaiting, Is.True);
            yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubState == 1 && !chest.HasNativeChestAction,
                "Real role waiter/model completion and reward callbacks finish.");
            Assert.That(chest.NativeChestLastDecision.Value.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(1));
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(32));
            Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            foreach (var item in before)
                Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1));
            Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50));
            string[] rewards = Notices(information).Where(entry => !entry.Note).Select(entry => NoticeText(entry.Band)).ToArray();
            Assert.That(rewards.Length, Is.GreaterThanOrEqualTo(before.Count + 1), "All six acquisitions and the experience award remain visible alongside any level-up message.");
            foreach (int item in before.Keys)
            {
                string itemName = Get<Data.GameResourceProvider>().GetGameItemInfos()[item].Name;
                Assert.That(rewards.Count(text => text.Contains(itemName)), Is.EqualTo(1), "Each item has exactly one visible acquisition message.");
            }
            string experienceLine = Get<Data.GameResourceProvider>().ReadBaseDataText(@"datascript\lang.txt").Split('\n')
                .Single(line => line.Split('$')[0].Trim().Equals("getexp", StringComparison.OrdinalIgnoreCase));
            string experienceText = experienceLine[(experienceLine.IndexOf('$') + 1)..experienceLine.LastIndexOf('&')];
            Assert.That(rewards, Does.Contain(experienceText.Replace("%d", (oldLevel * 50).ToString(System.Globalization.CultureInfo.InvariantCulture))));
            Assert.That(Notices(information).Any(entry => entry.Note), Is.False);
            for (int i = 0; i < 5; i++)
                yield return null;
            foreach (var item in before)
                Assert.That(items.GetQuantity(item.Key), Is.EqualTo(item.Value + 1));
            Assert.That(progress.GetExperience(1), Is.EqualTo(oldExp + oldLevel * 50));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRareChestRealWaterFailureRetryThenBrokenRejectsWithoutRewards()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(0, out _);
            int exp = Get<PlayerProgressManager>().GetExperience(0);
            var inventory = Get<InventoryManager>();
            var before = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            NativeBattleRandom.Restore(0, 0); // second remainder551: not the 50% destruction endpoint
            RareChestRunFormalCoordinator(chest);
            yield return Native17WaitForRendered(() => chest.NativeChestLastDecision.HasValue && !chest.HasNativeChestAction,
                "Real skill waiter reaches ordinary failure.");
            Assert.That(chest.NativeChestLastDecision.Value.Result, Is.EqualTo(NativeRareChestRules.Outcome.Fail));
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(2));
            NativeBattleRandom.Restore(1, 0); // second remainder35: destruction after success0 short-circuit
            RareChestRunFormalCoordinator(chest);
            yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubBoxState == 3,
                "Second formal attempt really reaches destruction and broken texture request.");
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Assert.That(chest.NativeChestLastDecision.Value.Result, Is.EqualTo(NativeRareChestRules.Outcome.Destroy));
            Assert.That(chest.IsActivated, Is.True);
            AssertNativeBrokenChestTexture(chest);
            for (int frame = 0; frame < 3; frame++)
                yield return null;
            AssertNativeBrokenChestTexture(chest);
            Assert.That(chest.IsDirectlyInteractable(0), Is.False);
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(2));
            Assert.That(Get<PlayerProgressManager>().GetExperience(0), Is.EqualTo(exp));
            Assert.That(inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value), Is.EqualTo(before));
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var address = scene.GetSceneInfo();
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride(address.CityName, address.SceneName,
                chest.ObjectInfo.Id, out var saved), Is.True);
            Assert.That(saved.NativeChestRecord.SubState, Is.Zero);
            Assert.That(saved.NativeChestRecord.SubBoxState, Is.EqualTo(3),
                "The callback must finish its persist tail after binding the broken texture.");
            RareChestObject previous = chest;
            scene.RestoreObjectState(chest.ObjectInfo.Id);
            chest = (RareChestObject)scene.GetSceneObject(previous.ObjectInfo.Id);
            Assert.That(chest, Is.Not.SameAs(previous));
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(3));
            AssertNativeBrokenChestTexture(chest);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(chest.ObjectInfo.Id, 0));
            Assert.That(chest.IsActivated, Is.False);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(chest.ObjectInfo.Id));
            var context = new InteractionContext
            {
                CurrentScene = Get<SceneManager>().GetCurrentScene(),
                InitObjectId = chest.ObjectInfo.Id,
                PlayerActorGameEntity = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0),
                StartedByPlayer = true,
            };
            var linked = chest.ActivateOrInteractWithObjectIfAnyAsync(context, chest.ObjectInfo.Id);
            try
            {
                Assert.That(linked.MoveNext(), Is.False);
            }
            finally { (linked as IDisposable)?.Dispose(); }
            Assert.That(chest.IsActivated, Is.False, "Linked touch2, including a controlled self-link, cannot become generic85/show.");
            Assert.That(chest.NativeChestRecord.SubBoxState, Is.EqualTo(3));
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(2));
            AssertQaAudioMuted();
        }
    }
}
#endif

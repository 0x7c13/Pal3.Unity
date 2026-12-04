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
    using Engine.Extensions;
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

    // Real resource/coordinator draft; selectors/admission have not been run.
    public sealed partial class NativeMenuPlayTests
    {
        private sealed class RareChestWorldScope : IDisposable
        {
            private readonly PlayerProgressManager _progress = Get<PlayerProgressManager>();
            private readonly InventoryManager _inventory = Get<InventoryManager>();
            private readonly Dictionary<int, PlayerProgressManager.ActorProgress> _actors;
            private readonly Dictionary<int, int> _items;
            private readonly int _money;
            private readonly SavedSceneObject[] _objects;

            internal RareChestWorldScope()
            {
                _actors = _progress.CaptureProgress();
                _items = _inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                _money = _inventory.GetTotalMoney();
                _objects = Get<SceneStateManager>().GetSceneObjectStateOverrides().Select(pair =>
                    new SavedSceneObject { City = pair.Key.cityName, Scene = pair.Key.sceneName, Id = pair.Key.objectId, State = pair.Value.Copy() }).ToArray();
            }

            public void Dispose()
            {
                Pal3.Instance.Execute(new ResetGameStateCommand()); // destroys old chest callbacks before restoring snapshots
                _inventory.RestoreInventory(_money, _items);
                _progress.RestoreProgress(_actors);
                Get<SceneStateManager>().RestoreOverrides(_objects);
            }
        }

        private sealed class RareChestUnexpectedErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal RareChestUnexpectedErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Exception or LogType.Error)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "Normal chest interaction and cleanup must not log unexpected runtime errors.");
            }
        }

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

        private static RareChestObject RareChestActualFixture(int actor, out GameScene scene)
        {
            // Fixed real-resource selector. M04/1 id63's native front point
            // lies in static NAV0, so that raw scene is not an admitted fixture.
            // This M11/5 point is independently pinned to actual NAV3; no
            // runtime fallback, fabricated NAV or relaxed predicate is used.
            scene = ObjectMovementLoad("m11", "5");
            var chest = scene.GetSceneObject(15) as RareChestObject;
            Assert.That(chest, Is.Not.Null);
            Assert.That((int)chest.ObjectInfo.Type, Is.EqualTo(26));
            Assert.That(chest.ObjectInfo.ElementType, Is.EqualTo((ObjectElementType)0));
            Assert.That(chest.ObjectInfo.RawParameters, Is.EqualTo(new float[] { 6317, 6234, 6233, 6211, 6204, 6221 }));
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(actor));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(actor, chest.ObjectInfo.LayerIndex));
            // Explicit tile setters preserve the independent raw logicalY but
            // place the renderer at its real NAV height.178 after the tile
            // would instead overwrite that renderer height with zero.
            Pal3.Instance.Execute(new ActorSetYPositionCommand(actor, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(actor, 158, 56));
            var role = scene.GetActorGameEntity(actor);
            bool admitted = chest.TryFindNativeChestApproach(scene, role, out Vector3 target);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            var tiles = scene.GetTilemap();
            Vector2Int targetTile = tiles.GetTilePosition(target, chest.ObjectInfo.LayerIndex);
            Assert.That(targetTile, Is.EqualTo(new Vector2Int(158, 56)));
            Assert.That(tiles.TryGetTile(targetTile, chest.ObjectInfo.LayerIndex, out var tile), Is.True);
            Assert.That(tile.DistanceToNearestObstacle, Is.EqualTo(3));
            Assert.That(map.CanGoMovementTile(chest.ObjectInfo.LayerIndex, targetTile.x, targetTile.y,
                tile.DistanceToNearestObstacle), Is.True);
            Assert.That(admitted, Is.True,
                "The pinned real scene/model/NAV and unmodified production admission must accept this exact front cell.");
            AssertQaAudioMuted();
            return chest;
        }

        private static void RareChestRunFormalCoordinator(RareChestObject chest)
        {
            var method = typeof(PlayerGamePlayManager).GetMethod("InteractWithSceneObjectAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            var driver = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)method.Invoke(Get<PlayerGamePlayManager>(), new object[] { chest, true }), () => false);
            try
            {
                Assert.That(driver.MoveNext(), Is.False, "Formal coordinator submits scene-owned Common without a fabricated animation wait.");
            }
            finally { (driver as IDisposable)?.Dispose(); }
            Assert.That(chest.HasNativeChestAction, Is.True);
            Assert.That(chest.NativeChestRecord.SubState, Is.Zero, "Enqueue is not the Common kind3 state2 writer.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChestSpeechLayoutUsesAnIndependentOverlayHost()
        {
            yield return BootAndEnter();
            InformationManager information = Get<InformationManager>();
            MethodInfo clear = typeof(InformationManager).GetMethod("ClearNativeChestSpeech", Members);
            clear.Invoke(information, null);
            CanvasGroup template = (CanvasGroup)Field(information, "_noteCanvasGroup");
            Assert.That(template.GetComponent<Image>(), Is.Not.Null);
            Assert.That(template.GetComponent<VerticalLayoutGroup>(), Is.Not.Null);
            Assert.That(template.GetComponent<ContentSizeFitter>(), Is.Not.Null,
                "The actual boot template still has the ordinary note banner layout.");
            GameObject root = null;
            try
            {
                GameScene scene = Get<SceneManager>().GetCurrentScene();
                information.ShowNativeChestSpeech(scene, "机关成功开启。");
                var speeches = (IList)Field(information, "_nativeChestSpeech");
                Assert.That(speeches.Count, Is.EqualTo(1));
                root = (GameObject)Field(speeches[0], "Root");
                var group = root.GetComponent<CanvasGroup>();
                var text = root.GetComponentInChildren<TextMeshProUGUI>();
                var rect = (RectTransform)root.transform;
                Assert.That(root.transform.parent, Is.SameAs(template.transform.parent));
                Assert.That(root.GetComponent<Image>(), Is.Null);
                Assert.That(root.GetComponent<LayoutGroup>(), Is.Null);
                Assert.That(root.GetComponent<ContentSizeFitter>(), Is.Null);
                Assert.That(group.blocksRaycasts || group.interactable || text.raycastTarget, Is.False);
                Assert.That(text.text, Is.EqualTo("机关成功开启。"));
                var camera = Get<global::Pal3.Game.Camera.CameraManager>().NativeChestProjectionCamera;
                int actor = Get<PlayerActorManager>().GetPlayerActorId();
                Vector3 expected = camera.WorldToScreenPoint(scene.GetActorGameEntity(actor).Transform.Position + Vector3.up * 4f);
                typeof(InformationManager).GetMethod("RenderNativeChestSpeech", Members, null,
                    new[] { typeof(UnityEngine.Camera) }, null).Invoke(information, new object[] { camera });
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)template.transform.parent);
                Canvas.ForceUpdateCanvases();
                Assert.That(Vector3.Distance(rect.position, expected), Is.LessThan(.01f));
                Assert.That(Vector3.Distance(text.rectTransform.position, rect.position), Is.LessThan(.01f));
                Assert.That(text.rectTransform.rect.size, Is.EqualTo(new Vector2(206f, 73f)));
                Vector3 position = rect.position;
                LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
                Canvas.ForceUpdateCanvases();
                Assert.That(Vector3.Distance(rect.position, position), Is.LessThan(.01f));
                Assert.That(Vector3.Distance(text.rectTransform.position, position), Is.LessThan(.01f),
                    "A canvas rebuild must not return floating speech to the note banner anchor.");
            }
            finally
            {
                clear.Invoke(information, null);
            }
            yield return null;
            Assert.That(root == null, Is.True);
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
            var information = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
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
            var informationRoot = (RectTransform)Field(information, "_root");
            string[] rewards = informationRoot.GetComponentsInChildren<TextMeshProUGUI>()
                .Where(text => text.name == "Head message").Select(text => text.text).ToArray();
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
            Assert.That(((RectTransform)Field(information, "_note")).gameObject.activeSelf, Is.False);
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

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WishPoolStoryGateSurvivesSnapshotSerializationAndMissingLegacyVariableStaysLocked()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("q02", "n05");
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            var variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            var crafting = Get<CraftingManager>();
            var previousGlobals = variables.ToDictionary(pair => pair.Key, pair => pair.Value);
            SpecialGameplayState previous = crafting.Capture();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            try
            {
                variables.Set(0x8009, 1);
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 4999 });
                var snapshot = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                var restored = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(snapshot));
                Assert.That(restored.Variables[0x8009], Is.EqualTo(1));
                Assert.That(restored.Special.SwordSkillEnabled, Is.False);
                variables.RestoreGlobals(new Dictionary<ushort, int>());
                crafting.Restore(new SpecialGameplayState { SwordSkillEnabled = true });
                Assert.That(pool.IsDirectlyInteractable(0), Is.False, "A missing old global must not be inferred from flight.");
                variables.RestoreGlobals(restored.Variables);
                crafting.Restore(restored.Special);
                Assert.That(pool.IsDirectlyInteractable(0), Is.True);
                Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(4999));
            }
            finally
            {
                variables.RestoreGlobals(previousGlobals);
                crafting.Restore(previous);
            }
        }
    }
}
#endif

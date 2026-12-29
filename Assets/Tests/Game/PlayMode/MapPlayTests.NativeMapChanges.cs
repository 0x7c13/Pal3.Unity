// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Reflection;
    using Engine.Core.Implementation;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using UnityEngine.TestTools;

    public sealed partial class MapPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeMapObserversSurviveHudRestoreAndDetachWhenTheActualSceneLeaves()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var minimap = Get<MinimapManager>();
            NativeMinimapObjectMap map = minimap.GetNativeObjectOwnershipMap(scene);
            Assert.That(map, Is.Not.Null);
            Assert.That(NativeMapTransformSourceCount(), Is.GreaterThan(0));
            var exploration = minimap.Capture();
            minimap.Restore(exploration);
            Assert.That(minimap.GetNativeObjectOwnershipMap(scene), Is.SameAs(map));
            var road = NativeRoad(scene, 1);
            road.InteractionCount = unchecked(road.InteractionCount + 1);
            map.SyncPendingChanges();
            map.AssertSynchronized();
            Call(Get<SceneManager>(), "DisposeCurrentScene", (object)null);
            Assert.That(NativeMapTransformSourceCount(), Is.Zero,
                "Scene retirement must detach all shared transform and ancestor observations immediately.");
            Assert.That(map.SyncPendingChanges(), Is.False, "A retired map must not poll the disposed scene.");
            yield return null;
            Assert.That(NativeMapTransformSourceCount(), Is.Zero);
        }

        private static int NativeMapTransformSourceCount()
        {
            var source = typeof(UnityTransform).Assembly.GetType("Engine.Core.Implementation.UnityTransformChangeSource", throwOnError: true);
            var sources = (IDictionary)source.GetField("Sources", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            return sources.Count;
        }
    }
}
#endif

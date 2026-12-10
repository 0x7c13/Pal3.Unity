// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Scene.SceneObjects;

    public sealed class NightFerryRoutingTests
    {
        [TestCase("q01", "b", 53, 287u)]
        [TestCase("q02", "ba", 53, 287u)]
        [TestCase("q01", "ba", 52, 287u)]
        [TestCase("q01", "ba", 53, 999u)]
        [TestCase(null, null, 53, 287u)]
        public void OtherScenesAndScriptsKeepTheirAuthoredRouting(string city, string scene, byte id, uint script)
        {
            var info = new ScnObjectInfo { Id = id, ScriptId = script, Name = string.Empty };
            var trigger = new AutoTriggerObject(info, new ScnSceneInfo { CityName = city, SceneName = scene });
            Assert.That(trigger.ObjectInfo.ScriptId, Is.EqualTo(script));
        }

        [TestCase(53)]
        [TestCase(54)]
        [TestCase(56)]
        public void NightSideQuayUsesTheSameStoryRulesAsItsCentre(byte id)
        {
            var info = new ScnObjectInfo { Id = id, ScriptId = 287, Name = string.Empty };
            var trigger = new AutoTriggerObject(info, new ScnSceneInfo { CityName = "Q01", SceneName = "BA" });
#if PAL3
            Assert.That(trigger.ObjectInfo.ScriptId, Is.EqualTo(313));
#elif PAL3A
            Assert.That(trigger.ObjectInfo.ScriptId, Is.EqualTo(287));
#endif
            Assert.That(info.ScriptId, Is.EqualTo(287));
        }
    }
}

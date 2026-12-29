// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Data;
    using NUnit.Framework;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecordsOriginalArchiveImportPublishesItsMatchingNativeScreenshot()
        {
            yield return BootAndEnter();
#if PAL3
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(Get<GameResourceProvider>().DataRoot,
                "..", "..", "PAL3 Installation", "save"));
            string path = System.IO.Path.Combine(folder, "pal04.arc");
#elif PAL3A
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(Get<GameResourceProvider>().DataRoot,
                "..", "..", "others", "游戏存档", "PAL3A", "save"));
            string path = System.IO.Path.Combine(folder, "pal3a04.arc");
#endif
            if (!System.IO.File.Exists(path))
                Assert.Ignore("Original local save and companion JPG are required.");
            byte[] expected = System.IO.File.ReadAllBytes(System.IO.Path.Combine(folder, "PAL3_0004.JPG"));
            Assert.That(SaveScreenshot.ReadOriginalSidecar(path), Is.EqualTo(expected));
            GameSaveSnapshot original = OriginalSaveImporter.Read(System.IO.File.ReadAllBytes(path),
                Get<GameResourceProvider>(), Get<GameSystems.Team.PlayerProgressManager>());
            var saves = Get<SaveManager>();
            int slot = Enumerable.Range(1, 99).First(index => !saves.SaveSlotExists(index));
            Assert.That(saves.TryImportOriginalSave(path, () => { }), Is.True);
            yield return Wait(() => !saves.IsRestoring, "original archive import");
            Assert.That(saves.SaveSlotExists(slot), Is.True);
            Assert.That(saves.GetSlotCardData(slot).Screenshot, Is.EqualTo(expected));
            Assert.That(Get<Scene.SceneManager>().CurrentSceneAddress,
                Is.EqualTo((original.City, original.Scene)));
            var store = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot published = store.Read(slot, _ => true).Snapshot;
            Assert.That(published.Money, Is.EqualTo(original.Money));
            Assert.That(published.Items, Is.EquivalentTo(original.Items));
            Assert.That(Newtonsoft.Json.JsonConvert.SerializeObject(published.Minimap),
                Is.EqualTo(Newtonsoft.Json.JsonConvert.SerializeObject(original.Minimap)));
            Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "imported slot reload");
            Assert.That(Get<Scene.SceneManager>().CurrentSceneAddress,
                Is.EqualTo((original.City, original.Scene)));
            Assert.That(saves.GetSlotCardData(slot).Screenshot, Is.EqualTo(expected));
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Data;
    using Dev;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecordsSaveScreenshotCapturesTheWorldWithoutMenusAndReleasesPreviewTextures()
        {
            yield return BootAndEnter();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            int previousSaveGroup = (int)Field(menu, "_nativeSaveGroup");
            Camera camera = Camera.main;
            Color previousColor = camera.backgroundColor;
            CameraClearFlags previousClear = camera.clearFlags;
            int previousMask = camera.cullingMask;
            var decoded = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                var legacy = new Texture2D(64, 64, TextureFormat.RGB24, false);
                try
                {
                    Assert.That(SaveScreenshot.IsValid(legacy.EncodeToJPG()), Is.True);
                }
                finally
                {
                    Object.Destroy(legacy);
                }
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.red;
                camera.cullingMask = 0;
                menu.ShowMenu();
                Assert.That(saves.SaveGameStateToSlot(2), Is.True);
                var card = saves.GetSlotCardData(2);
                Assert.That(SaveScreenshot.IsValid(card.Screenshot), Is.True);
                Assert.That(card.Screenshot, Is.Not.Null);
                Assert.That(ImageConversion.LoadImage(decoded, card.Screenshot), Is.True);
                Assert.That(decoded.width, Is.EqualTo(SaveScreenshot.Size));
                Assert.That(decoded.height, Is.EqualTo(SaveScreenshot.Size));
                Color pixel = decoded.GetPixel(decoded.width / 2, decoded.height / 2);
                Assert.That(pixel.r, Is.GreaterThan(.8f));
                Assert.That(pixel.g + pixel.b, Is.LessThan(.15f), "The menu must not appear in the saved scene image.");
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 0);
                yield return WaitForSaveRows();
                var thumbnail = View().Content.GetComponentsInChildren<RawImage>().Single(image =>
                    image.name == "SaveScreenshot" && image.GetComponentInParent<Button>().name == "SaveSlot_02");
                Assert.That(thumbnail.raycastTarget, Is.False);
                Assert.That(thumbnail.texture.width, Is.EqualTo(SaveScreenshot.Size));
                Texture old = thumbnail.texture;
                Capture(View(), "Records-save-screenshots");
                Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
                yield return WaitForSaveRows();
                Assert.That(View().Content.GetComponentsInChildren<RawImage>().Single(image =>
                    image.name == "SaveScreenshot" && image.GetComponentInParent<Button>().name == "SaveSlot_02").texture,
                    Is.SameAs(old), "Unchanged cards should reuse their decoded image.");
                menu.HideMenu();
                yield return null;
                Assert.That(old == null, Is.True, "Closing the menu must release decoded screenshot textures.");
            }
            finally
            {
                camera.backgroundColor = previousColor;
                camera.clearFlags = previousClear;
                camera.cullingMask = previousMask;
                UnityEngine.Object.Destroy(decoded);
                menu.HideMenu();
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, previousSaveGroup);
            }
        }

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

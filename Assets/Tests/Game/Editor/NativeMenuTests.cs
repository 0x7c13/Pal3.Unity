// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Ui;
    using Core.FileSystem;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    public sealed class NativeMenuTests
    {
        [TestCase(800, 600)]
        [TestCase(1280, 720)]
        [TestCase(1600, 720)]
        [TestCase(720, 1280)]
        public void ViewportPreservesNativeAspectAndStaysInsideSafeArea(int width, int height)
        {
            var safe = new Rect(23, 17, width - 46, height - 34);
            Rect fitted = NativeMenuView.FitViewport(safe);
            Assert.That(fitted.width / fitted.height, Is.EqualTo(4f / 3).Within(.00001));
            Assert.That(fitted.center, Is.EqualTo(safe.center));
            Assert.That(fitted.xMin, Is.GreaterThanOrEqualTo(safe.xMin));
            Assert.That(fitted.yMin, Is.GreaterThanOrEqualTo(safe.yMin));
            Assert.That(fitted.xMax, Is.LessThanOrEqualTo(safe.xMax + .001));
            Assert.That(fitted.yMax, Is.LessThanOrEqualTo(safe.yMax + .001));
        }

        [Test]
        public void FocusedDetailScrollbarChangesValueAndKeepsPerpendicularNavigation()
        {
            EventSystem previousEvents = EventSystem.current;
            GameObject previousSelection = previousEvents?.currentSelectedGameObject;
            var root = new GameObject("Scrollbar navigation test", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            var eventRoot = new GameObject("Private scrollbar events");
            eventRoot.SetActive(false);
            EventSystem events = eventRoot.AddComponent<EventSystem>();
            events.enabled = false;
            eventRoot.SetActive(true);
            try
            {
                using var view = new NativeMenuView(null, null, events, root.GetComponent<CanvasGroup>());
                view.Begin("Details", null);
                Slider left = view.Slider("Left", new Rect(240, 260, 80, 30), .5f, null);
                view.Slider("Above", new Rect(430, 100, 80, 30), .5f, null);
                view.Slider("Below", new Rect(430, 430, 80, 30), .5f, null);
                ScrollRect detail = view.Scroll("Detail", new Rect(350, 180, 140, 200), 800, focusScrollbar: true);
                view.Complete();
                Scrollbar bar = detail.verticalScrollbar;
                events.SetSelectedGameObject(bar.gameObject);
                bar.value = .5f;
                bar.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                Assert.That(bar.value, Is.LessThan(.5f), "Down must scroll instead of moving to the button below.");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(bar.gameObject));
                bar.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Up });
                Assert.That(bar.value, Is.EqualTo(.5f).Within(.0001f));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(bar.gameObject));
                bar.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Left });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(left.gameObject));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(eventRoot);
            }
            Assert.That(EventSystem.current, Is.SameAs(previousEvents));
            Assert.That(previousEvents?.currentSelectedGameObject, Is.SameAs(previousSelection));
        }

        [Test]
        public void ArtistOpaqueEditorWordDoesNotRotateOrShiftTheFirstRecord()
        {
            var entries = UiAtlas.ReadUiArtist("1236588\nUI/Menu/Test.tga\n4294967295\n3\n4\n20\n30\n1024\n1024\n5.tga\n1024\n1024\n");
            var entry = entries[@"ui\menu\test.tga"];
            Assert.That(entry.X, Is.EqualTo(3));
            Assert.That(entry.Y, Is.EqualTo(4));
            Assert.That(entry.Width, Is.EqualTo(20));
            Assert.That(entry.Height, Is.EqualTo(30));
            Assert.That(entry.Rotation, Is.Zero);
            Assert.Throws<InvalidDataException>(() => UiAtlas.ReadUiArtist("0\nui/test.tga\n"));
        }

        [Test]
        public void AtlasCannotCropOutsideItsSheetOrSilentlyAcceptATruncatedTli()
        {
            Assert.Throws<InvalidDataException>(() => new UiAtlasEntry("a", "b", int.MaxValue, 0, 4, 4, 1024, 1024));
            Assert.Throws<InvalidDataException>(() => UiAtlas.ReadTli("t_name ui/test.tga\nt_lib 1.tga\n"));
        }

        [Test, Category("LocalGameData")]
        public void ReleasedMenuAtlasIncludesTheActualTitleEquipmentAndSystemArt()
        {
#if PAL3
            string variant = "PAL3";
#elif PAL3A
            string variant = "PAL3A";
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
                Assert.Ignore("Set the game data root to validate native atlas resources.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(@"basedata/basedata.cpk", 936);
#if PAL3
            var atlas = UiAtlas.ReadTli(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UILib\UI_opt.tli")));
            Assert.That(atlas.Count, Is.EqualTo(649), "The released TLI repeats ui/menu/yun13.tga");
            Assert.That(atlas.ContainsKey(@"ui\menu\btn_xindegushi0.tga"), Is.True);
#elif PAL3A
            var atlas = UiAtlas.ReadUiArtist(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UIArtist.plug")));
            Assert.That(atlas.Count, Is.EqualTo(655));
            Assert.That(atlas.ContainsKey(@"ui\menu\btn_xdgs0.tga"), Is.True);
#endif
            Assert.That(atlas.ContainsKey(@"ui\gamemainui\equip\weapon0.tga"), Is.True);
            Assert.That(atlas.ContainsKey(@"ui\gamemainui\system\exitgame0.tga"), Is.True);
            foreach (var entry in atlas.Values)
            {
                string sheet = @"basedata.cpk\ui\UILib\" + entry.Library;
                Assert.That(files.FileExists(sheet) || files.FileExists(Path.ChangeExtension(sheet, ".dds")), Is.True, sheet);
                Assert.That(entry.Rotation, Is.Zero, entry.Name);
            }
        }
    }
}

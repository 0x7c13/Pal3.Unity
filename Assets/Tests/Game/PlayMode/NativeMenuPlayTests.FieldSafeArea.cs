// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using NUnit.Framework;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldMenuRemainsInsideAsymmetricSafeAreas()
        {
            yield return BootAndEnter();
            var view = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
            RectTransform menu = (RectTransform)view.MenuButton.transform;
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(2532, 1170), new Vector2Int(1170, 2532) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    Canvas.ForceUpdateCanvases();
                    foreach (var safe in new[]
                    {
                        new Rect(0, 0, size.x, size.y),
                        new Rect(size.x * .03f, size.y * .04f, size.x * .90f, size.y * .89f),
                        new Rect(size.x * .07f, size.y * .03f, size.x * .90f, size.y * .91f),
                    })
                    {
                        view.UpdateLayout(safe);
                        var corners = new Vector3[4];
                        menu.GetWorldCorners(corners);
                        foreach (var corner in corners)
                        {
                            var point = RectTransformUtility.WorldToScreenPoint(null, corner);
                            Assert.That(point.x, Is.InRange(safe.xMin - 1f, safe.xMax + 1f));
                            Assert.That(point.y, Is.InRange(safe.yMin - 1f, safe.yMax + 1f));
                        }
                        var topRight = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                        Assert.That(topRight.x, Is.EqualTo(safe.xMax).Within(1f));
                        Assert.That(topRight.y, Is.EqualTo(safe.yMax).Within(1f));
                        var center = RectTransformUtility.WorldToScreenPoint(null, menu.TransformPoint(menu.rect.center));
                        Assert.That(view.IsOverMenu(center), Is.True, "The visible menu retains its touch hit target.");
                    }
                    view.UpdateLayout(default);
                    var fallbackCorners = new Vector3[4];
                    menu.GetWorldCorners(fallbackCorners);
                    var fallback = RectTransformUtility.WorldToScreenPoint(null, fallbackCorners[2]);
                    Assert.That(fallback.x, Is.EqualTo(size.x).Within(1f));
                    Assert.That(fallback.y, Is.EqualTo(size.y).Within(1f));
                }
                finally
                {
                    restore();
                    view.UpdateLayout();
                }
            }
        }
    }
}

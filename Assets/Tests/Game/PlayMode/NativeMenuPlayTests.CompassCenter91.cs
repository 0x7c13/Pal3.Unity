// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Security.Cryptography;
    using Core.Command.SceCommands;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator Compass91RingStaysCenteredOnActualProbeAtEveryHeading()
        {
            yield return BootAndEnter();
#if PAL3
            SceneStorageLoad("m09", "1");
            // Independent circle fits to the original cropped TGA, in lower-left sprite pixels.
            Vector2 ringPixels = new(28.875f, 29.125f);
            Vector2 probePixels = new(29.625f, 29.875f);
            const string compassHash = "fcc3d070e6e69f6982c3863ae217f9c61e69fe700742f2b72893851c6e1eb7d3";
            const string probeHash = "cc2a114adee55dce5fef52c34f723dcf407e297045a82057b9c2cbe81efbadd2";
#elif PAL3A
            SceneStorageLoad("m12", "1");
            Vector2 ringPixels = new(31.875f, 36.125f);
            Vector2 probePixels = new(32, 37);
            const string compassHash = "2560fad6befe01794fe69dc60aebb5e9e2a7e555cf85fd006e8c390cb231b502";
            const string probeHash = "b4bfc60a04b5bb4324556ed5093e3bcae0f4d5527bd206e41d6283e7a5f71650";
#endif
            var map = Get<MinimapManager>();
            var native = (NativeMinimapView)Field(map, "_view");
            var compass = (Image)Field(native, "_compass");
            Image probe = native.Probe.image;
            Assert.That(Compass91PixelsHash(compass.sprite), Is.EqualTo(compassHash),
                "Circle-fit coordinates must be applied to the actual original compass pixels, including its native crop.");
            Assert.That(Compass91PixelsHash(probe.sprite), Is.EqualTo(probeHash));
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            cameraManager.Execute(new CameraPushStateCommand());
            try
            {
                foreach (float yaw in new[] { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f })
                {
                    cameraManager.Execute(new CameraSetYawCommand(yaw * Mathf.Deg2Rad));
                    map.LateUpdate(0f);
                    Vector3 ring = Compass91ArtworkPoint(compass, ringPixels);
                    Vector3 pearl = Compass91ArtworkPoint(probe, probePixels);
                    Transform hud = compass.transform.parent;
                    float error = Vector2.Distance(hud.InverseTransformPoint(ring), hud.InverseTransformPoint(pearl));
                    Debug.Log($"[Compass91] nativeYaw={yaw} ring={hud.InverseTransformPoint(ring)} probe={hud.InverseTransformPoint(pearl)} error={error}");
                    Assert.That(error, Is.LessThan(1f),
                        $"The loaded compass ring must stay centered on the fixed probe after its real RectTransform scale and reflection (yaw {yaw}).");
                    if (yaw % 90f == 0f)
                        CaptureMinimap(map, "Feedback91-compass-" + yaw);
                }
            }
            finally
            {
                cameraManager.Execute(new CameraPopStateCommand());
                map.LateUpdate(0f);
            }
        }

        private static Vector3 Compass91ArtworkPoint(Image image, Vector2 pixels)
        {
            RectTransform rect = image.rectTransform;
            Vector2 local = Vector2.Scale(pixels / image.sprite.rect.size - rect.pivot, rect.rect.size);
            return rect.TransformPoint(local);
        }

        private static string Compass91PixelsHash(Sprite sprite)
        {
            Rect rect = sprite.rect;
            Color32[] texture = sprite.texture.GetPixels32();
            byte[] rgba = new byte[(int)rect.width * (int)rect.height * 4];
            int offset = 0;
            for (int y = 0; y < (int)rect.height; y++)
            {
                for (int x = 0; x < (int)rect.width; x++)
                {
                    Color32 pixel = texture[((int)rect.y + y) * sprite.texture.width + (int)rect.x + x];
                    rgba[offset++] = pixel.r;
                    rgba[offset++] = pixel.g;
                    rgba[offset++] = pixel.b;
                    rgba[offset++] = pixel.a;
                }
            }
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(rgba)).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}

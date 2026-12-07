// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    internal static class MiniGameWorldSnapshot
    {
        // The caller supplies the actual world owner, never Camera.main or a
        // whole-screen grab containing the newly created minigame overlay.
        internal static Texture2D Capture(Camera camera)
        {
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new NotSupportedException("A native fly scene snapshot requires a graphics device.");
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = null;
            Texture2D image = null;
            try
            {
                try
                {
                    target = RenderTexture.GetTemporary(800, 600, 24, RenderTextureFormat.ARGB32);
                    if (GraphicsSettings.currentRenderPipeline != null)
                        RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    else
                    {
                        camera.targetTexture = target;
                        camera.Render();
                    }
                    RenderTexture.active = target;
                    // Snapshot alpha is supplied by the UI's62/255 tint, not
                    // by unspecified alpha in a world-camera render target.
                    image = new Texture2D(800, 600, TextureFormat.RGB24, false)
                    {
                        name = "Native fly world snapshot",
                        hideFlags = HideFlags.DontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                    };
                    image.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
                    image.Apply(false, false);
                }
                finally
                {
                    try
                    {
                        if (camera != null)
                            camera.targetTexture = previousTarget;
                    }
                    finally
                    {
                        try
                        {
                            RenderTexture.active = previousActive;
                        }
                        finally
                        {
                            if (target != null)
                                RenderTexture.ReleaseTemporary(target);
                        }
                    }
                }
                // Ownership transfers only after every restore/release succeeded.
                return image;
            }
            catch
            {
                if (image != null)
                    MiniGameScreen.DestroyOwned(image);
                throw;
            }
        }
    }
}
#endif

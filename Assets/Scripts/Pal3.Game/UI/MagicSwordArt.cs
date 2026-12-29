// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI
{
    using System;
    using System.Runtime.InteropServices;
    using global::Pal3.ResourceBrowser;
    using UnityEngine;

    internal static class MagicSwordArt
    {
        internal const string Folder = @"basedata.cpk\ui\GameMainUI\Sword\Data\";

        // Sword.pol names the static J131.tga. Bind the editable atlas before writing its bands.
        internal const string Skin = "J131Src.tga";

        internal static void ApplyMarkings(ResourceModelPreview preview, int faces)
        {
            // SwordUI uses five bands on each side of the blade. Both TGA
            // sheets use bottom-up rows, as do Unity's texture pixel APIs.
            Texture2D blade = preview.GetTexture(Folder + Skin);
            if (blade.width != 512 || blade.height != 256 || !blade.isReadable || blade.format != TextureFormat.RGBA32)
                return;

            const string sheetPath = Folder + "J131Dst.tga";
            using var sheet = preview.ReadArchivedTga(sheetPath);
            ReadOnlySpan<Color32> source;
            if (sheet != null)
            {
                if (sheet.Width != 128 || sheet.Height != 256)
                    return;
                source = MemoryMarshal.Cast<byte, Color32>(sheet.GetMipData(0).AsSpan());
            }
            else
            {
                // Loose files and DDS overrides still use the model texture loader.
                var marks = preview.GetTexture(sheetPath);
                if (marks.width != 128 || marks.height != 256 || !marks.isReadable || marks.format != TextureFormat.RGBA32)
                    return;
                source = marks.GetPixelData<Color32>(0).AsSpan();
            }

            var destination = blade.GetPixelData<Color32>(0).AsSpan();
            ReadOnlySpan<int> offsets = stackalloc int[] { 0, 35, 60, 86, 111, 135 };
            for (int face = 0; face < 10; face++)
            {
                if ((faces & (1 << face)) == 0)
                    continue;

                int band = face / 2;
                int y = offsets[band];
                int height = offsets[band + 1] - y;
                int x = face % 2 == 0 ? 326 : 69;
                for (int row = y; row < y + height; row++)
                    source.Slice(row * 128, 110).CopyTo(destination.Slice((102 + row) * blade.width + x));
            }
            // The preview owns this texture. Other menus and saves stay untouched.
            blade.Apply(updateMipmaps: false);
        }

        // Render the same sword once per battle. Only the small icon survives the preview.
        internal static void RenderIcon(ResourceCatalog catalog, RenderTexture target, int faces)
        {
            var entry = catalog.Find(Folder + "Sword.pol");
            using var model = ResourceModelPreview.CreateUnscaledPreview(catalog);
            model.Load(entry, ResourceFormats.Read(entry, catalog.Read(entry), catalog.Codepage), Skin);
            if (faces != 0)
                ApplyMarkings(model, faces);

            // The gauge has a single visible side. Show the face with more inscriptions.
            int balance = 0;
            for (int i = 0; i < 10; i += 2)
                balance += ((faces >> (i + 1)) & 1) - ((faces >> i) & 1);
            Bounds bounds = model.ComputeRootBounds();
            var eye = bounds.center + (balance < 0 ? Vector3.back : Vector3.forward) * 30;
            model.SetFixedOrthographicCamera(eye, bounds.center, Vector3.down, bounds.extents.y * 1.02f,
                (float)target.width / target.height, .01f, 60);
            var light = new Material(Toolkit.MenuScreen.Load<Shader>("UI/BattleSwordLight"));
            try
            {
                Graphics.Blit(model.RenderIsolated(target.width, target.height, Color.clear), target, light);
            }
            finally
            {
                UnityEngine.Object.Destroy(light);
            }
        }
    }
}
#endif

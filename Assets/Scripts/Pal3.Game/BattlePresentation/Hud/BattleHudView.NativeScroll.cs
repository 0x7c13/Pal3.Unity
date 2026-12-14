// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System.Collections.Generic;
    using Battle.Presentation;
    using Game.UI.NativeMenus;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private NativeMenuArt _scrollbarArt;
        private GUIStyle _scrollbarTrack;
        private GUIStyle _scrollbarThumb;
        private readonly List<Texture2D> _scrollbarTextures = new();

        private void PrepareNativeScrollbar()
        {
            if (_scrollbarTrack != null)
                return;
            _scrollbarArt = new NativeMenuArt(_data.Resources);
            _scrollbarTrack = new GUIStyle(GUI.skin.verticalScrollbar)
            {
                fixedWidth = 13,
                padding = new RectOffset(),
                margin = new RectOffset(),
                border = new RectOffset(),
            };
            var track = new Texture2D(3, 3, TextureFormat.RGBA32, false);
            var colors = new Color[9];
            System.Array.Fill(colors, new Color(.05f, .42f, .4f, .28f));
            track.SetPixels(colors);
            track.Apply();
            _scrollbarTextures.Add(track);
            _scrollbarTrack.normal.background = _scrollbarTrack.hover.background =
                _scrollbarTrack.active.background = _scrollbarTrack.focused.background = track;
            _scrollbarThumb = new GUIStyle(GUI.skin.verticalScrollbarThumb)
            {
                fixedWidth = 13,
                fixedHeight = 14,
                padding = new RectOffset(),
                margin = new RectOffset(),
                border = new RectOffset(),
            };
            const string path = @"ui\gamemainui\communal\scroll\scrollbar";
            _scrollbarThumb.normal.background = ScrollbarTexture(path + "0.tga");
            _scrollbarThumb.hover.background = _scrollbarThumb.focused.background = ScrollbarTexture(path + "1.tga");
            _scrollbarThumb.active.background = ScrollbarTexture(path + "2.tga");
        }

        private Texture2D RepairListPanel(Texture2D source, BattleHudPage page)
        {
            if (source == null || source.width != 256)
                return source;
            Color32[] pixels = source.GetPixels32();
            bool changed = false;
            bool Dark(int index) => pixels[index].a > 240 && pixels[index].r <= 12 && pixels[index].g <= 12 && pixels[index].b <= 12;
            // Released panels contain an opaque black well. Continue the adjacent paper through it.
            // Long vertical runs distinguish the well from the printed headers and grid lines.
            for (int x = 225; x <= 240; x++)
            {
                for (int y = 0; y < source.height; y++)
                {
                    if (!Dark(y * source.width + x))
                        continue;
                    int start = y;
                    while (y + 1 < source.height && Dark((y + 1) * source.width + x))
                        y++;
                    if (y - start < 23)
                        continue;
                    for (int row = start; row <= y; row++)
                        pixels[row * source.width + x] = pixels[row * source.width + 220];
                    changed = true;
                }
            }
            // Both games print single-pixel rules into the panel. Remove only the
            // dark horizontal strokes inside the list, leaving the header and columns intact.
            // SpriteUv crops from the bottom left, so the top is panel.height, not source.height.
            Rect panel = BattleHudText.AbilityPanelBounds(page, _layout.IsPal3A);
            Rect list = BattleHudText.ListBounds(page, _layout.IsPal3A);
            int width = source.width;
            bool Stroke(int i) => pixels[i].g + 40 < pixels[i - width].g && pixels[i].g + 40 < pixels[i + width].g;
            int top = Mathf.Min(source.height - 1, (int)(panel.height - list.yMin) - 5);
            for (int y = (int)(panel.height - list.yMax) + 5; y < top; y++)
            {
                int row = y * width;
                if (!Stroke(row + 60) || !Stroke(row + 100) || !Stroke(row + 150))
                    continue;
                for (int x = 32; x < 240; x++)
                {
                    int i = row + x;
                    if (Stroke(i))
                        pixels[i] = Color32.Lerp(pixels[i - width], pixels[i + width], .5f);
                }
                changed = true;
            }
            if (!changed)
                return source;
            var result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            result.SetPixels32(pixels);
            result.Apply();
            _scrollbarTextures.Add(result);
            return result;
        }

        private Texture2D ScrollbarTexture(string path)
        {
            Sprite sprite = _scrollbarArt.Get(path, 1);
            if (sprite == null)
                return null;
            Rect rect = sprite.rect;
            var texture = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels(sprite.texture.GetPixels((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height));
            texture.Apply();
            _scrollbarTextures.Add(texture);
            return texture;
        }

        private void ReleaseNativeScrollbar()
        {
            foreach (Texture2D texture in _scrollbarTextures)
            {
                if (Application.isPlaying)
                    Object.Destroy(texture);
                else
                    Object.DestroyImmediate(texture);
            }
            _scrollbarTextures.Clear();
            _scrollbarArt?.Dispose();
            _scrollbarArt = null;
            _scrollbarTrack = _scrollbarThumb = null;
        }
    }
}

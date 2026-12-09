// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System.Buffers;
    using Core.DataReader.Nav;
    using Engine.Core.Abstraction;
    using Color32 = UnityEngine.Color32;

    public sealed class MinimapTextureCreator
    {
        internal const int NativeSize = 256;
        private readonly ITextureFactory _textureFactory;

#if PAL3A
        internal NativeMinimapObjectMap ObjectMap
        {
            get; set;
        }

        private static readonly Color32 BackgroundColor = new(0, 128, 128, 200);
        private static readonly Color32 MechanismColor = new(0, 255, 255, 200);
        private static readonly Color32 ClimbableColor = new(255, 255, 0, 200);

        private Color32 NativePixel(NavLayer layer, MinimapLayerExploration exploration, int rank,
            int x, int y, Color32 previous)
        {
            int navX = x * layer.Width / NativeSize;
            int navY = y * layer.Height / NativeSize;
            if (exploration != null && !exploration.IsRevealed(navX, navY))
                return rank > 0 ? BackgroundColor : previous;
            if (x == 0 || y == 0 || x == NativeSize - 1 || y == NativeSize - 1)
                return BackgroundColor;
            byte distance = layer.Tiles[navX + navY * layer.Width].DistanceToNearestObstacle;
            distance = ObjectMap?.GetDistance(rank, navX, navY, distance) ?? distance;
            Color32 color = TileColor(distance, rank);
            if (rank > 0 && color.a == 0)
            {
                // Revealed void must clear its initial fog just as rebuilding the same
                // exploration does. Retain existing colored terrain/mechanism trails.
                color = previous.Equals(BackgroundColor) ? default : previous;
            }
            return ObjectMap?.IsCyan(rank, navX, navY, distance) == true ? MechanismColor : color;
        }
#endif

        public MinimapTextureCreator(ITextureFactory textureFactory)
        {
            _textureFactory = textureFactory;
        }

        internal static Color32 TileColor(byte distance, int rank)
        {
            // Original Color4ub is BGRA, not RGBA.
            if (rank == 0 && distance == 0)
                return new Color32(0, 128, 128, 200);
            if (rank == 0 ? distance is 1 or 2 : distance > 0)
                return new Color32(255, 128, 0, 156);
            return new Color32(0, 0, 0, 0);
        }

        internal void Reveal(ITexture2D texture, NavLayer layer, MinimapLayerExploration exploration, int x, int y, int rank = 0)
        {
            exploration.Reveal(x, y);
            var native = (UnityEngine.Texture2D)texture.NativeObject;
            var pixels = native.GetRawTextureData<Color32>();
            bool changed = false;
#if PAL3
            int left = System.Math.Max(0, x - 16) * NativeSize / layer.Width;
            int right = System.Math.Min(NativeSize - 1, (x + 16) * NativeSize / layer.Width);
            int top = System.Math.Max(0, y - 16) * NativeSize / layer.Height;
            int bottom = System.Math.Min(NativeSize - 1, (y + 16) * NativeSize / layer.Height);
            if (right <= left || bottom <= top)
                return;
            for (int row = top; row < bottom; row++)
            {
                int navY = row * layer.Height / NativeSize;
                for (int column = left; column < right; column++)
                {
                    int navX = column * layer.Width / NativeSize;
                    Color32 color = TileColor(layer.Tiles[navX + navY * layer.Width].DistanceToNearestObstacle, rank);
                    if (color.a == 0)
                        continue;
                    int index = column + (NativeSize - row - 1) * NativeSize;
                    if (!pixels[index].Equals(color))
                    {
                        pixels[index] = color;
                        changed = true;
                    }
                }
            }
#elif PAL3A
            for (int row = 0; row < NativeSize; row++)
            {
                for (int column = 0; column < NativeSize; column++)
                {
                    int index = column + (NativeSize - row - 1) * NativeSize;
                    Color32 color = NativePixel(layer, exploration, rank, column, row, pixels[index]);
                    if (!pixels[index].Equals(color))
                    {
                        pixels[index] = color;
                        changed = true;
                    }
                }
            }
            if (ObjectMap != null)
            {
                foreach (var center in ObjectMap.GetClimbableMarkerCenters(rank, exploration))
                {
                    for (int yy = System.Math.Max(0, center.y - 1); yy <= System.Math.Min(NativeSize - 1, center.y + 1); yy++)
                    {
                        for (int xx = System.Math.Max(0, center.x - 1); xx <= System.Math.Min(NativeSize - 1, center.x + 1); xx++)
                        {
                            int index = xx + (NativeSize - yy - 1) * NativeSize;
                            if (!pixels[index].Equals(ClimbableColor))
                            {
                                pixels[index] = ClimbableColor;
                                changed = true;
                            }
                        }
                    }
                }
            }
#endif
            if (changed)
                native.Apply(false, false);
        }

        public ITexture2D CreateMinimapTexture(NavLayer layer, MinimapLayerExploration exploration = null, int rank = 0)
        {
            byte[] pixels = ArrayPool<byte>.Shared.Rent(NativeSize * NativeSize * 4);
            try
            {
                System.Array.Clear(pixels, 0, NativeSize * NativeSize * 4);
#if PAL3
                const int limit = NativeSize - 1;
#elif PAL3A
                const int limit = NativeSize;
#endif
                for (int y = 0; y < limit; y++)
                {
                    int navY = y * layer.Height / NativeSize;
                    for (int x = 0; x < limit; x++)
                    {
                        int navX = x * layer.Width / NativeSize;
#if PAL3
                        if (exploration != null && !exploration.IsRevealed(navX, navY))
                            continue;
                        Color32 color = TileColor(layer.Tiles[navX + navY * layer.Width].DistanceToNearestObstacle, rank);
#elif PAL3A
                        Color32 color = NativePixel(layer, exploration, rank, x, y, default);
#endif
                        int at = (x + (NativeSize - y - 1) * NativeSize) * 4;
                        pixels[at] = color.r;
                        pixels[at + 1] = color.g;
                        pixels[at + 2] = color.b;
                        pixels[at + 3] = color.a;
                    }
                }
                ITexture2D texture = _textureFactory.CreateTexture(NativeSize, NativeSize, pixels);
                texture.SetWrapMode(WrapMode.Clamp);
                return texture;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(pixels);
            }
        }
    }
}

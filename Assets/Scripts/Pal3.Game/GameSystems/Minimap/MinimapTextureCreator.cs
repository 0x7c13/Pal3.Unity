// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System.Buffers;
#if PAL3A
    using System;
    using System.Runtime.CompilerServices;
#endif
    using Core.Contract.Enums;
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

        private readonly ConditionalWeakTable<ITexture2D, PaintState> _paintStates = new();

        internal sealed class PaintState
        {
            private byte[] _distances;
            private byte[] _exploration;
            private int _width, _height, _rank;
            private NativeMinimapObjectMap _map;
            private long _version;
            private uint _textureVersion;

            public bool Matches(NavLayer layer, MinimapLayerExploration exploration, int rank,
                NativeMinimapObjectMap map, uint textureVersion, bool checkTerrain = true)
            {
                if (layer.Width != _width || layer.Height != _height || _exploration == null || _map != map || _version != (map?.PaintVersion ?? 0) ||
                    rank != _rank || textureVersion != _textureVersion ||
                    !exploration.Bits.AsSpan().SequenceEqual(_exploration))
                    return false;

                // NAV is mutable independently of the overlay. Compare exactly the
                // samples used by NativePixel, including changes while standing still.
                // While collapsed, keep exploration and mechanism changes live. The first
                // visible frame checks the raw NAV samples again before showing the map.
                return !checkTerrain || SameTerrain(layer);
            }

            private bool SameTerrain(NavLayer layer)
            {
                // Below 256, each tile projects to one or more identical samples.
                int columns = Math.Min(NativeSize, layer.Width);
                int rows = Math.Min(NativeSize, layer.Height);
                int index = 0;
                for (int y = 0; y < rows; y++)
                {
                    int row = (layer.Height <= NativeSize ? y : y * layer.Height / NativeSize) * layer.Width;
                    for (int x = 0; x < columns; x++)
                    {
                        int column = layer.Width <= NativeSize ? x : x * layer.Width / NativeSize;
                        byte value = layer.Tiles[row + column].DistanceToNearestObstacle;
                        if (value != _distances[index])
                            return false;
                        index++;
                    }
                }
                return true;
            }

            public void BeginPaint(NavLayer layer)
            {
                int size = Math.Min(NativeSize, layer.Width) * Math.Min(NativeSize, layer.Height);
                if (_distances == null || _distances.Length != size)
                    _distances = new byte[size];
                _width = layer.Width;
                _height = layer.Height;
                _map = null;
                _rank = -1;
            }

            public void Sample(int x, int y, int navX, int navY, byte distance)
            {
                int row = _height <= NativeSize ? navY : y;
                int column = _width <= NativeSize ? navX : x;
                _distances[row * Math.Min(NativeSize, _width) + column] = distance;
            }

            public void Record(MinimapLayerExploration exploration, int rank,
                NativeMinimapObjectMap map, uint textureVersion)
            {
                if (_exploration == null || _exploration.Length != exploration.Bits.Length)
                    _exploration = new byte[exploration.Bits.Length];
                exploration.Bits.CopyTo(_exploration, 0);
                _rank = rank;
                _map = map;
                _version = map?.PaintVersion ?? 0;
                _textureVersion = textureVersion;
            }
        }

        private static readonly Color32 BackgroundColor = new(29, 57, 73, 229);
        private static readonly Color32 MechanismColor = new(0, 255, 255, 200);
        private static readonly Color32 ClimbableColor = new(255, 255, 0, 200);

        private Color32 NativePixel(NavLayer layer, MinimapLayerExploration exploration, int rank,
            int x, int y, Color32 previous, PaintState state = null)
        {
            int navX = x * layer.Width / NativeSize;
            int navY = y * layer.Height / NativeSize;
            byte distance = layer.Tiles[navX + navY * layer.Width].DistanceToNearestObstacle;
            state?.Sample(x, y, navX, navY, distance);
            if (exploration != null && !exploration.IsRevealed(navX, navY))
                return default;
            if (x == 0 || y == 0 || x == NativeSize - 1 || y == NativeSize - 1)
                return BackgroundColor;
            distance = ObjectMap?.GetDistance(rank, navX, navY, distance) ?? distance;
            Color32 color = TileColor(layer.Tiles[navX + navY * layer.Width], distance, rank);
            if (rank > 0 && color.a == 0)
            {
                // Keep discovered upper paths when a moving object leaves its cell.
                return previous;
            }
            if (ObjectMap?.IsCyan(rank, navX, navY, distance) == true)
                return MechanismColor;
            return Shade(color, exploration, navX, navY);
        }
#endif

        public MinimapTextureCreator(ITextureFactory textureFactory)
        {
            _textureFactory = textureFactory;
        }

        private static Color32 TileColor(NavTile tile, byte distance, int rank)
        {
            if (distance == 0)
                return rank == 0 ? new Color32(29, 57, 73, 229) : default;
            // A gold contour separates the walkable floor from the obstacle margin.
            if (distance == 1)
                return new Color32(218, 144, 69, 245);
            if (distance == 2)
                return new Color32(245, 199, 125, 248);
            if (rank > 0)
                return new Color32(232, 170, 99, 250);
            return tile.FloorType switch
            {
                FloorType.River or FloorType.Wet or FloorType.Water => new Color32(65, 151, 195, 245),
                FloorType.Snow or FloorType.Ice => new Color32(183, 220, 230, 245),
                FloorType.Plant or FloorType.Wetland or FloorType.Grass => new Color32(100, 184, 143, 245),
                FloorType.Soil or FloorType.Mud or FloorType.Wood or FloorType.Sand => new Color32(202, 161, 114, 245),
                FloorType.Rock1 or FloorType.Blood => new Color32(202, 98, 83, 245),
                FloorType.DevilWorld1 or FloorType.DevilWorld2 or FloorType.DevilWorld3 => new Color32(156, 132, 193, 245),
                _ => new Color32(101, 175, 179, 245)
            };
        }

        // Only shade discovered tiles. The fringe softens inward so unexplored paths never bleed through.
        private static Color32 Shade(Color32 color, MinimapLayerExploration mask, int x, int y)
        {
            if (mask == null || color.a == 0)
                return color;
            for (int r = 1; r <= 5; r++)
            {
                if (mask.IsRevealed(x - r, y) && mask.IsRevealed(x + r, y) &&
                    mask.IsRevealed(x, y - r) && mask.IsRevealed(x, y + r))
                    continue;
                color.a = (byte)(color.a * (r * 2 - 1) / 10);
                break;
            }
            return color;
        }

        internal void Reveal(ITexture2D texture, NavLayer layer, MinimapLayerExploration exploration, int x, int y,
            int rank = 0, bool trackExploration = true, bool checkTerrain = true)
        {
            if (texture == null)
            {
                if (trackExploration)
                    exploration.Reveal(x, y);
                return;
            }

            var native = (UnityEngine.Texture2D)texture.NativeObject;
#if PAL3
            if (trackExploration)
                exploration.Reveal(x, y);
            const int limit = NativeSize - 1;
#elif PAL3A
            // Check the previous mask before revealing. Only a matching paint can use a local update.
            PaintState state = _paintStates.GetValue(texture, static _ => new PaintState());
            bool local = state.Matches(layer, exploration, rank, ObjectMap, native.updateCount, checkTerrain);
            bool revealed = trackExploration && exploration.Reveal(x, y);
            if (local && !revealed)
                return;
            state.BeginPaint(layer);
            const int limit = NativeSize;
#endif
            // The reveal radius is 16 tiles. A changed tile can affect another five tiles of fringe.
            int left = System.Math.Max(0, x - 21) * NativeSize / layer.Width;
            int right = System.Math.Min(limit, (x + 22) * NativeSize / layer.Width + 1);
            int top = System.Math.Max(0, y - 21) * NativeSize / layer.Height;
            int bottom = System.Math.Min(limit, (y + 22) * NativeSize / layer.Height + 1);
#if PAL3A
            if (!local)
            {
                left = top = 0;
                right = bottom = NativeSize;
            }
#endif
            var pixels = native.GetRawTextureData<Color32>();
            bool changed = false;
            for (int row = top; row < bottom; row++)
            {
#if PAL3
                int navY = row * layer.Height / NativeSize;
#endif
                for (int column = left; column < right; column++)
                {
                    int index = column + (NativeSize - row - 1) * NativeSize;
#if PAL3
                    int navX = column * layer.Width / NativeSize;
                    if (trackExploration && !exploration.IsRevealed(navX, navY))
                        continue;
                    var tile = layer.Tiles[navX + navY * layer.Width];
                    Color32 color = Shade(TileColor(tile, tile.DistanceToNearestObstacle, rank),
                        trackExploration ? exploration : null, navX, navY);
#elif PAL3A
                    Color32 color = NativePixel(layer, trackExploration ? exploration : null, rank, column, row, pixels[index], state);
#endif
                    if (!pixels[index].Equals(color))
                    {
                        pixels[index] = color;
                        changed = true;
                    }
                }
            }
#if PAL3A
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
#if PAL3A
            state.Record(exploration, rank, ObjectMap, native.updateCount);
#endif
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
                        var tile = layer.Tiles[navX + navY * layer.Width];
                        Color32 color = Shade(TileColor(tile, tile.DistanceToNearestObstacle, rank), exploration, navX, navY);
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
                ((UnityEngine.Texture2D)texture.NativeObject).filterMode = UnityEngine.FilterMode.Bilinear;
                return texture;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(pixels);
            }
        }
    }
}

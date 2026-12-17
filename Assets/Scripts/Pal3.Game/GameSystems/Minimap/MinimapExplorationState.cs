// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using UnityEngine.Scripting;

    [Preserve]
    public sealed class MinimapExplorationState
    {
        public HashSet<string> VisitedScenes = new();
        public string CurrentScene;
        public List<MinimapLayerExploration> Layers = new();

        // The original keeps the last maze per NAV layer in memory only. Visiting a
        // single-layer maze leaves the previous maze's upper map intact.
        private readonly Dictionary<int, (string Key, MinimapLayerExploration Mask, bool Built)> _mazeLayers = new();

        internal static string SceneKey(string city, string scene) => (city + "/" + scene).ToLowerInvariant();

        internal bool IsValid() => VisitedScenes != null && VisitedScenes.Count <= 10000 &&
            VisitedScenes.All(ValidKey) && (CurrentScene == null || ValidKey(CurrentScene)) &&
            Layers != null && Layers.Count <= 16 && (Layers.Count == 0 || CurrentScene != null) &&
            Layers.All(layer => layer != null && layer.IsValid()) &&
            Layers.Select(layer => layer.Layer).Distinct().Count() == Layers.Count;

        private static bool ValidKey(string key)
        {
            if (key == null)
                return false;
            string[] parts = key.Split('/');
            return parts.Length == 2 && parts.All(part => part.Length is > 0 and <= 64 &&
                part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-'));
        }

        internal MinimapExplorationState Copy() => new()
        {
            VisitedScenes = new HashSet<string>(VisitedScenes),
            CurrentScene = CurrentScene,
            Layers = Layers.Select(layer => layer.Copy()).ToList(),
        };

        internal void Enter(string key)
        {
            if (CurrentScene == key)
                return;
            Leave();
            CurrentScene = key;
        }

        internal void Leave()
        {
            // A visited room is built in full only when its native map is no longer cached.
            if (CurrentScene != null)
                VisitedScenes.Add(CurrentScene);
            CurrentScene = null;
            Layers.Clear();
        }

        internal (MinimapLayerExploration Mask, bool Built) GetMapLayer(int index, int width, int height, SceneType type)
        {
            if (type == SceneType.Maze && _mazeLayers.TryGetValue(index, out var cached) && cached.Key == CurrentScene)
            {
                if (!Layers.Contains(cached.Mask))
                    Layers.Add(cached.Mask);
                return (cached.Mask, cached.Built);
            }

            bool built = type == SceneType.OutDoor || VisitedScenes.Contains(CurrentScene);
            var mask = GetLayer(index, width, height, built);
            if (type == SceneType.Maze)
                _mazeLayers[index] = (CurrentScene, mask, built);
            return (mask, built);
        }

        internal MinimapLayerExploration GetLayer(int index, int width, int height, bool revealAll)
        {
            MinimapLayerExploration layer = Layers.FirstOrDefault(item => item.Layer == index);
            if (layer == null || layer.Width != width || layer.Height != height)
            {
                if (layer != null)
                    Layers.Remove(layer);
                layer = new MinimapLayerExploration(index, width, height);
                // A loaded layer replaces the native Build mask, even in a visited room.
                // Only initialize a fully explored mask when there is no saved layer.
                if (revealAll)
                    Array.Fill(layer.Bits, byte.MaxValue);
                Layers.Add(layer);
            }
            return layer;
        }
    }

    [Preserve]
    public sealed class MinimapLayerExploration
    {
        public int Layer;
        public int Width;
        public int Height;
        public byte[] Bits;

        public MinimapLayerExploration()
        {
        }

        internal MinimapLayerExploration(int layer, int width, int height)
        {
            if (!ValidDimensions(width, height))
                throw new ArgumentOutOfRangeException(nameof(width));
            Layer = layer;
            Width = width;
            Height = height;
            Bits = new byte[(width * height + 7) / 8];
        }

        internal static bool ValidDimensions(int width, int height) => width is > 0 and <= 4096 &&
            height is > 0 and <= 4096 && (long)width * height <= 4194304;

        internal bool IsValid() => Layer is >= 0 and < 16 && ValidDimensions(Width, Height) &&
            Bits?.Length == (Width * Height + 7) / 8;

        internal MinimapLayerExploration Copy() => new()
        {
            Layer = Layer,
            Width = Width,
            Height = Height,
            Bits = (byte[])Bits.Clone(),
        };

        internal bool IsRevealed(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height)
                return false;
            int index = x + y * Width;
            return (Bits[index >> 3] & (1 << (index & 7))) != 0;
        }

        internal bool Reveal(int x, int y, int radius = 16)
        {
            bool changed = false;
            for (int row = Math.Max(0, y - radius); row <= Math.Min(Height - 1, y + radius); row++)
            {
                for (int column = Math.Max(0, x - radius); column <= Math.Min(Width - 1, x + radius); column++)
                {
                    int index = column + row * Width;
                    byte bit = (byte)(1 << (index & 7));
                    changed |= (Bits[index >> 3] & bit) == 0;
                    Bits[index >> 3] |= bit;
                }
            }
            return changed;
        }

        internal static MinimapLayerExploration FromOriginal(int index, int width, int height, ReadOnlySpan<byte> pixels)
        {
            var result = new MinimapLayerExploration(index, width, height);
            if (pixels.Length != width * height)
                throw new ArgumentException("Original map dimensions do not match its data.", nameof(pixels));
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != 0)
                    result.Bits[i >> 3] |= (byte)(1 << (i & 7));
            }
            return result;
        }
    }
}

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
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    [Preserve]
    public sealed class MinimapExplorationState
    {
        public HashSet<string> VisitedScenes = new();
        public string CurrentScene;
        public List<MinimapLayerExploration> Layers = new();

        public Dictionary<string, List<MinimapLayerExploration>> MazeHistory = new();
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool RevealCurrent;
        private bool _maze;

        [Preserve]
        public bool ShouldSerializeMazeHistory() => MazeHistory?.Count != 0;

        internal static string SceneKey(string city, string scene) => (city + "/" + scene).ToLowerInvariant();

        internal bool IsValid() => VisitedScenes != null && VisitedScenes.Count <= 10000 &&
            VisitedScenes.All(ValidKey) && (CurrentScene == null || ValidKey(CurrentScene)) &&
            ValidLayers(Layers) && (Layers.Count == 0 || CurrentScene != null) &&
            MazeHistory != null && MazeHistory.Count <= 10000 &&
            MazeHistory.All(pair => ValidKey(pair.Key) && ValidLayers(pair.Value));

        private static bool ValidLayers(List<MinimapLayerExploration> layers) =>
            layers != null && layers.Count <= 16 && layers.All(layer => layer != null && layer.IsValid()) &&
            layers.Select(layer => layer.Layer).Distinct().Count() == layers.Count;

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
            RevealCurrent = RevealCurrent,
            _maze = _maze,
            MazeHistory = MazeHistory.ToDictionary(pair => pair.Key, pair => pair.Value.Select(layer => layer.Copy()).ToList()),
            Layers = Layers.Select(layer => layer.Copy()).ToList(),
        };

        internal void Enter(string key)
        {
            if (CurrentScene == key)
                return;
            Leave();
            CurrentScene = key;
            if (MazeHistory.Remove(key, out var previous))
                Layers = previous;
        }

        internal void Leave()
        {
            if (CurrentScene != null)
            {
                VisitedScenes.Add(CurrentScene);
                if (_maze)
                {
                    MazeHistory[CurrentScene] = Layers;
                    Layers = new();
                }
            }
            CurrentScene = null;
            _maze = false;
            RevealCurrent = false;
            Layers.Clear();
        }

        internal (MinimapLayerExploration Mask, bool Built) GetMapLayer(int index, int width, int height, SceneType type)
        {
            // An old visited flag records a transition, not where the player walked.
            _maze = type == SceneType.Maze;
            bool full = type == SceneType.OutDoor || RevealCurrent;
            var mask = GetLayer(index, width, height, full);
            if (full)
                Array.Fill(mask.Bits, byte.MaxValue);
            return (mask, full);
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
                int dy = row - y;
                int reach = (int)Math.Sqrt(radius * radius - dy * dy);
                for (int column = Math.Max(0, x - reach); column <= Math.Min(Width - 1, x + reach); column++)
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

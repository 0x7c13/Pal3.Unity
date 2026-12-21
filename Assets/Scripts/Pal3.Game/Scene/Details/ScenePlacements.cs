// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using Constants;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Data;
    using UnityEngine;

    // A placement refers to a prototype by its ordinal in the sorted kit. No Unity objects,
    // baked lighting or animation state. v1 is little-endian, with full precision transforms.
    internal sealed partial class ScenePlacements : IDisposable
    {
        internal const int MaximumSize = 42000 * 40;

        internal delegate void Emit(string name, Vector3 point, float size, float yaw, float tone, Vector3 normal);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct Placement
        {
            internal int Model;
            internal Vector3 Point;
            internal float Size;
            internal float Yaw;
            internal float Tone;
            internal Vector3 Normal;

            internal bool Valid(int count) =>
                (uint)Model < count && Point.sqrMagnitude < 1e10f && Size is > 0 and <= 100 &&
                Yaw is >= -360 and <= 360 && Tone is >= 0 and <= 4 &&
                Normal.sqrMagnitude is > .99f and < 1.01f;
        }

        internal static string Key(ScenePackPlan.Winner source, int layer, ScnFile scene, NavFile nav, PolFile pol)
        {
            var info = scene.SceneInfo;
            var rule = source.Rule;
            string generator = rule.table != null ? "habitat-v3/" + rule.materialHash : rule.feature == SceneFeature.Stones ? "stones-v2" : "placements-v1";
            string fingerprint = string.Join("\n", generator, GameConstants.AppName, info.CityName, info.SceneName,
                info.Model, layer, rule.feature, rule.seed, BitConverter.SingleToInt32Bits(rule.density),
                source.Pack.KitHash, GameResourceProvider.SceneDigest(scene), GameResourceProvider.SceneDigest(nav),
                GameResourceProvider.SceneDigest(pol), string.Join("\n", rule.surfaces ?? source.Pack.Rules.grassSurfaces));
            return $"placements/{GameConstants.AppName}/{ScenePack.Digest(Encoding.UTF8.GetBytes(fingerprint))}.bin";
        }

        // PLC2 uses 22 byte planes, with no padding. Read directly from the verified ZIP
        // payload so the scene never needs a second, full-precision array.
        private readonly struct CompactPage
        {
            private const int Header = 8;
            private const int Stride = 22;
            private readonly byte[] _bytes;
            private readonly int _count;

            internal CompactPage(byte[] bytes)
            {
                _bytes = bytes;
                _count = (bytes.Length - Header) / Stride;
            }

            private int At(int i, int column) => _bytes[Header + i + column * _count];

            private int Word(int i, int column) => At(i, column) | (At(i, column + 1) << 8);

            private float Position(int i, int column) =>
                (Word(i, column) | (unchecked((sbyte)At(i, column + 2)) << 16)) * (1f / 4096);

            private float Component(int i, int column) => unchecked((short)Word(i, column)) * (1f / 8192);

            private Vector3 Normal(int i) => new(Component(i, 16), Component(i, 18), Component(i, 20));

            internal bool TryEmit(string[] names, Emit emit)
            {
                if (_count is <= 0 or > 42000 || _bytes.Length != Header + Stride * _count ||
                    BitConverter.ToInt32(_bytes, 4) != _count)
                {
                    return false;
                }

                // The signed 24-bit positions are bounded by construction. Validate all
                // remaining ranges before the first callback, just like the raw reader.
                for (int i = 0; i < _count; i++)
                {
                    if (At(i, 0) >= names.Length || Word(i, 10) == 0 || Word(i, 12) == 0x8000 ||
                        Word(i, 14) > 16384 || Normal(i).sqrMagnitude is <= .99f or >= 1.01f)
                    {
                        return false;
                    }
                }

                for (int i = 0; i < _count; i++)
                {
                    var point = new Vector3(Position(i, 1), Position(i, 4), Position(i, 7));
                    emit(names[At(i, 0)], point, Word(i, 10) * (1f / 8192),
                        unchecked((short)Word(i, 12)) * (360f / 32767), Word(i, 14) * (1f / 4096), Normal(i));
                }
                return true;
            }
        }

        private readonly ScenePack.SceneFiles _files = new();

        public void Dispose() => _files.Dispose();

        internal bool TryEmit(ScenePack pack, string key, Emit emit)
        {
            byte[] data;
            try
            {
                data = _files.Read(pack, key, MaximumSize);
                if (data == null)
                {
                    return false;
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("无法读取落点，改用实时生成 " + error.Message);
                return false;
            }
            return TryEmitPage(data, pack.Models.Names, emit);
        }

        internal static bool TryEmitPage(byte[] data, string[] names, Emit emit)
        {
            if (data.Length >= 4 && data[0] == 'P' && data[1] == 'L' && data[2] == 'C' && data[3] == '2')
            {
                return new CompactPage(data).TryEmit(names, emit);
            }
            if (data.Length > MaximumSize || data.Length % 40 != 0)
            {
                return false;
            }
            var records = MemoryMarshal.Cast<byte, Placement>(data.AsSpan());
            // Validate the entire stream before emitting anything, so fallback cannot double-place.
            foreach (ref readonly var item in records)
            {
                if (!item.Valid(names.Length))
                {
                    return false;
                }
            }
            foreach (ref readonly var item in records)
            {
                emit(names[item.Model], item.Point, item.Size, item.Yaw, item.Tone, item.Normal);
            }
            return true;
        }
    }
}

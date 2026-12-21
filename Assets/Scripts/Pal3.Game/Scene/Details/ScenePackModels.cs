// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using UnityEngine;

    // Parse and bound all data before creating any Unity objects.
    internal sealed class ScenePackModels
    {
        internal sealed class Model
        {
            internal Vector3[] Positions;
            internal bool IsBladePatch;
            internal bool IsBloom;
            internal byte[] Mineral;
            internal Color32[] Colors;
            internal Vector2[] Uv;
            internal int[] Indices;
            internal int[] Medium;
            internal int[] Distant;
        }

        internal const int MineralSize = 512;
        internal readonly Dictionary<string, Model> Kit = new();
        internal readonly string[] Names;
        internal readonly Model[] Trees = new Model[6];
        internal readonly int AtlasSize;
        internal readonly byte[] Atlas;

        internal ScenePackModels(byte[] kit, byte[] trees, SceneDetailProfile profile)
        {
            using var props = new BinaryReader(new MemoryStream(kit));
            int version = props.ReadInt32();
            if (version is not (1 or 2))
            {
                throw new InvalidDataException("不支持的构件格式");
            }
            int count = ReadCount(props, 64);
            for (int i = 0; i < count; i++)
            {
                int length = props.ReadByte();
                if (length is 0 or > 64)
                {
                    throw new InvalidDataException("构件名称长度异常");
                }
                string name = Encoding.UTF8.GetString(props.ReadBytes(length));
                var model = ReadModel(props, false);
                if (version == 2)
                {
                    model.Medium = ReadLevel(props, model.Positions.Length, model.Indices.Length);
                    model.Distant = ReadLevel(props, model.Positions.Length, model.Medium.Length);
                }
                model.IsBladePatch = name.StartsWith("Sward", System.StringComparison.Ordinal);
                model.IsBloom = name.StartsWith("Bloom", System.StringComparison.Ordinal);
                if (!Kit.TryAdd(name, model))
                {
                    throw new InvalidDataException("构件重复");
                }
            }
            Names = new string[Kit.Count];
            Kit.Keys.CopyTo(Names, 0);
            System.Array.Sort(Names, System.StringComparer.Ordinal);
            if (props.BaseStream.Position != kit.Length)
            {
                throw new InvalidDataException("构件数据尾部异常");
            }
            if (profile == null)
            {
                return;
            }
            foreach (var prop in profile.props)
            {
                Require(prop.kind);
            }
            foreach (var name in new[] { "Gravel", "Aster", "Buttercup", "Peach", "Fern", "Herb", "Grass", "Meadow", "Outcrop0", "Outcrop1", "Outcrop2" })
            {
                Require(name);
            }
            using var forest = new BinaryReader(new MemoryStream(trees));
            AtlasSize = ReadCount(forest, 1024);
            Atlas = forest.ReadBytes(AtlasSize * AtlasSize * 3);
            for (int i = 0; i < Trees.Length; i++)
            {
                Trees[i] = ReadModel(forest, true);
            }
            if (forest.BaseStream.Position != trees.Length)
            {
                throw new InvalidDataException("模型尾部数据异常");
            }
        }

        internal void Require(string name)
        {
            if (!Kit.ContainsKey(name))
            {
                throw new InvalidDataException("缺少场景所需构件");
            }
        }

        private static int ReadCount(BinaryReader reader, int limit)
        {
            int n = reader.ReadInt32();
            if (n < 1 || n > limit)
            {
                throw new InvalidDataException("模型数据超出限制");
            }
            return n;
        }

        // Version 2 shares positions, normals and animation data across all levels.
        private static int[] ReadLevel(BinaryReader reader, int vertices, int previous)
        {
            int count = ReadCount(reader, previous - 3);
            if (count % 3 != 0 || reader.BaseStream.Length - reader.BaseStream.Position < count * 2)
            {
                throw new InvalidDataException("简化网格数据不完整");
            }
            var indices = new int[count];
            for (int i = 0; i < count; i++)
            {
                int index = reader.ReadUInt16();
                if (index >= vertices)
                {
                    throw new InvalidDataException("简化网格索引超出顶点范围");
                }
                indices[i] = index;
            }
            return indices;
        }

        private static float ReadValue(BinaryReader reader)
        {
            float value = reader.ReadSingle();
            if (!(Mathf.Abs(value) <= 256))
            {
                throw new InvalidDataException("模型坐标异常");
            }
            return value;
        }

        internal static Model ReadModel(BinaryReader reader, bool tree)
        {
            int count = ReadCount(reader, 16384);
            int indices = ReadCount(reader, 98304);
            if (indices % 3 != 0 || reader.BaseStream.Length - reader.BaseStream.Position < count * (tree ? 24 : 16) + indices * 2)
            {
                throw new InvalidDataException("网格数据不完整");
            }
            var model = new Model { Positions = new Vector3[count], Colors = new Color32[count], Uv = tree ? new Vector2[count] : null, Indices = new int[indices] };
            for (int i = 0; i < count; i++)
            {
                model.Positions[i] = new Vector3(ReadValue(reader), ReadValue(reader), ReadValue(reader));
                if (tree)
                {
                    model.Uv[i] = new Vector2(ReadValue(reader), ReadValue(reader));
                }
                model.Colors[i] = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            }
            for (int i = 0; i < indices; i++)
            {
                int index = reader.ReadUInt16();
                if (index >= count)
                {
                    throw new InvalidDataException("网格索引超出顶点范围");
                }
                model.Indices[i] = index;
            }
            return model;
        }
    }
}

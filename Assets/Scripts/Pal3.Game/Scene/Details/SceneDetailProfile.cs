// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using UnityEngine;

    [Serializable]
    public sealed class SceneDetailProfile
    {
        [Serializable]
        public struct Prop
        {
            public string kind;
            public Vector3 point;
            public float scale;
            public float yaw;
        }

        [Serializable]
        public struct Brush
        {
            public Vector3 point;
            public float radius;
            public float density;
        }

        [Serializable]
        public sealed class TreeRule
        {
            public string texture;
            public int faces;
            public bool minimum;
            public int species;
            public bool wholeNode;
            public bool crownWidth;
            public float height;
            public float width;
        }

        [Serializable]
        public struct SurfaceRule
        {
            public string texture;
            public int geometry;
            public int style;
        }

        public string scene;
        public int expectedTrees;
        public TreeRule[] treeRules;
        public string[] foliage;
        public SurfaceRule[] surfaces;
        [NonSerialized] internal bool structuralDetail;
        [NonSerialized] internal Joinery joinery;
        [NonSerialized] internal SceneFinishes finishes;

        internal SurfaceRule SurfaceFor(string name)
        {
            foreach (var rule in surfaces)
            {
                if (string.Equals(rule.texture, name, StringComparison.OrdinalIgnoreCase))
                {
                    return rule;
                }
            }
            return default;
        }

        internal TreeRule Trunk(string name, int faces)
        {
            foreach (var rule in treeRules)
            {
                if (rule.texture == name && (rule.minimum ? faces >= rule.faces : faces == rule.faces))
                {
                    return rule;
                }
            }
            return null;
        }

        internal bool IsTree(string name)
        {
            name = name.ToLowerInvariant();
            foreach (var rule in treeRules)
            {
                if (rule.texture == name)
                {
                    return true;
                }
            }
            return Array.IndexOf(foliage, name) >= 0;
        }

        internal static void ValidateProp(Prop prop)
        {
            if (string.IsNullOrEmpty(prop.kind) || !(prop.scale is > 0 and <= 5) || !(Mathf.Abs(prop.yaw) <= 36000)
                || !(prop.point.sqrMagnitude <= 100000000))
            {
                throw new InvalidDataException("无效的构件位置");
            }
        }

        internal void Validate(string target)
        {
            static bool TextureName(string name) => name is { Length: > 4 and < 100 } && name.EndsWith(".tga", StringComparison.Ordinal)
                && !name.Contains("/") && !name.Contains("\\") && !name.Contains("..");
            if (scene != target || !(density is >= 0 and <= 2) || props == null || props.Count > 4096 || brushes == null || brushes.Count > 256
                || treeRules is not { Length: > 0 and <= 16 } || foliage is not { Length: <= 16 } || expectedTrees is < 1 or > 512
                || surfaces is not { Length: <= 48 })
            {
                throw new InvalidDataException("场景配置不兼容");
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in surfaces)
            {
                if (!TextureName(rule.texture) || !seen.Add(rule.texture) || rule.geometry is < 0 or > 3 || rule.style is < 0 or > 4)
                {
                    throw new InvalidDataException("无效的表面规则");
                }
            }
            foreach (var rule in treeRules)
            {
                if (rule == null || !TextureName(rule.texture) || rule.faces <= 0 || rule.species is < 0 or > 2
                    || !(rule.height is > 0 and <= 3) || !(rule.width is > 0 and <= 3))
                {
                    throw new InvalidDataException("无效的树木规则");
                }
            }
            foreach (string texture in foliage)
            {
                if (!TextureName(texture))
                {
                    throw new InvalidDataException("无效的枝叶材质");
                }
            }
            foreach (var prop in props)
            {
                ValidateProp(prop);
            }
            foreach (var brush in brushes)
            {
                if (!(brush.radius is > 0 and <= 32) || !(brush.density is >= 0 and <= 2) || !(brush.point.sqrMagnitude <= 100000000))
                {
                    throw new InvalidDataException("无效的笔刷参数");
                }
            }
        }

        public float density = 1;
        public int seed;
        public List<Prop> props = new();
        public List<Brush> brushes = new();

        public float DensityAt(Vector3 point)
        {
            for (int i = brushes.Count - 1; i >= 0; i--)
            {
                var brush = brushes[i];
                if ((brush.point - point).sqrMagnitude < brush.radius * brush.radius)
                {
                    return brush.density;
                }
            }
            return density;
        }
    }

}

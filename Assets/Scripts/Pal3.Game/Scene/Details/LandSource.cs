// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal static class LandSource
    {
        internal static IEnumerable<(string Name, MeshFilter Filter)> Find(PolyModelRenderer model, MeshRenderer[] sources = null)
        {
            var names = new Dictionary<Texture, string>();
            foreach (var pair in model.SourceTextures)
            {
                if (pair.Value?.NativeObject is Texture tex)
                {
                    names[tex] = pair.Key;
                }
            }
            foreach (var target in sources ?? model.GetComponentsInChildren<MeshRenderer>())
            {
                var mat = target.sharedMaterial;
                if (target.shadowCastingMode == ShadowCastingMode.ShadowsOnly || mat == null ||
                    mat.shader.name != "Pal3/ToonOpaque" || mat.GetFloat("_UnlitBackground") > .5f ||
                    mat.mainTexture is not Texture tex || !names.TryGetValue(tex, out string name))
                {
                    continue;
                }
                var filter = target.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh is { isReadable: true, subMeshCount: 1 })
                {
                    yield return (name, filter);
                }
            }
        }

        internal static ulong Signature(Vector3[] vertices, int[] indices)
        {
            ulong hash = 14695981039346656037UL;
            void Add(int value) => hash = unchecked((hash ^ (uint)value) * 1099511628211UL);
            Add(vertices.Length);
            foreach (var p in vertices)
            {
                Add(BitConverter.SingleToInt32Bits(p.x));
                Add(BitConverter.SingleToInt32Bits(p.y));
                Add(BitConverter.SingleToInt32Bits(p.z));
            }
            foreach (var index in indices)
            {
                Add(index);
            }
            return hash;
        }
    }
}

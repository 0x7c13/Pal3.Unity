// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Native
{
    using System.Collections.Generic;
    using System.Linq;
    using Engine.Extensions;
    using UnityEngine;
    using UnityEngine.Pool;

    // A native post-shadow scene graph must execute in URP's transparent pass,
    // including its opaque draws. Copies retain the original blend/depth state.
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class GameBoxBattleRenderPhase : MonoBehaviour
    {
        private sealed class Binding
        {
            public Renderer Renderer;
            public Material[] Sources;
            public Material[] Copies;

            public void Release()
            {
                if (Renderer != null)
                {
                    using var lease = ListPool<Material>.Get(out var current);
                    Renderer.GetSharedMaterials(current);
                    for (int i = 0; i < current.Count && i < Copies.Length; i++)
                        if (current[i] == Copies[i])
                            current[i] = Sources[i];
                    Renderer.SetSharedMaterials(current);
                }
                foreach (Material copy in Copies)
                    if (copy != null)
                        copy.Destroy();
            }
        }

        private readonly Dictionary<Renderer, Binding> _bindings = new();

        public IEnumerable<Material> SourceMaterials => _bindings.Values.SelectMany(binding => binding.Sources).Where(material => material != null);

        public static void Apply(GameObject root, int order)
        {
            var phase = root.GetComponent<GameBoxBattleRenderPhase>();
            if (phase == null && order > 0)
                phase = root.AddComponent<GameBoxBattleRenderPhase>();
            using var lease = ListPool<Renderer>.Get(out var renderers);
            root.GetComponentsInChildren(true, renderers);
            if (phase != null)
                phase.ApplyOrder(order, renderers);
            else
            {
                foreach (Renderer renderer in renderers)
                    renderer.sortingOrder = order;
            }
        }

        private void ApplyOrder(int order, List<Renderer> renderers)
        {
            if (order <= 0)
            {
                Release();
                foreach (Renderer renderer in renderers)
                    renderer.sortingOrder = order;
                return;
            }

            using var staleLease = ListPool<Renderer>.Get(out var stale);
            foreach (Renderer renderer in _bindings.Keys)
            {
                if (renderer == null || !renderer.transform.IsChildOf(transform))
                    stale.Add(renderer);
            }
            foreach (Renderer renderer in stale)
            {
                _bindings[renderer].Release();
                _bindings.Remove(renderer);
            }

            using var materialLease = ListPool<Material>.Get(out var current);
            foreach (Renderer renderer in renderers)
            {
                renderer.sortingOrder = order;
                renderer.GetSharedMaterials(current);
                if (!_bindings.TryGetValue(renderer, out Binding binding) || binding.Copies.Length != current.Count)
                {
                    if (binding != null)
                    {
                        binding.Release();
                        renderer.GetSharedMaterials(current);
                    }
                    binding = new Binding { Renderer = renderer, Sources = new Material[current.Count], Copies = new Material[current.Count] };
                    _bindings[renderer] = binding;
                }
                bool changed = false;
                for (int i = 0; i < current.Count; i++)
                {
                    Material source = current[i] == binding.Copies[i] ? binding.Sources[i] : current[i];
                    if (!ReferenceEquals(source, binding.Sources[i]) || binding.Copies[i] == null && source != null)
                    {
                        if (binding.Copies[i] != null)
                            binding.Copies[i].Destroy();
                        binding.Sources[i] = source;
                        binding.Copies[i] = source == null ? null : new Material(source)
                        {
                            name = source.name + " (combat phase)",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                    }
                    if (source != null)
                    {
                        Material copy = binding.Copies[i];
                        copy.shader = source.shader;
                        copy.CopyPropertiesFromMaterial(source);
                        copy.renderQueue = source.renderQueue <= 2500 ? 3002 : GameBoxBattleRenderOrder.TransparentQueue;
                    }
                    changed |= !ReferenceEquals(current[i], binding.Copies[i]);
                    current[i] = binding.Copies[i];
                }
                if (changed)
                    renderer.SetSharedMaterials(current);
            }
        }

        private void Release()
        {
            foreach (Binding binding in _bindings.Values)
                binding.Release();
            _bindings.Clear();
        }

        private void OnDestroy() => Release();
    }
}

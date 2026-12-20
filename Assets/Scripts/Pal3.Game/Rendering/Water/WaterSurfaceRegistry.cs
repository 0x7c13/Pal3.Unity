// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System.Collections.Generic;

    /// <summary>
    /// Maintains the live set of horizontal water candidates registered by POL renderers.
    /// </summary>
    internal sealed class WaterSurfaceRegistry
    {
        internal static WaterSurfaceRegistry Shared
        {
            get;
        } = new();

        private readonly List<WaterSurfaceCandidate> _candidates = new();

        internal event System.Action FirstSurfaceRegistered;

        internal int Version
        {
            get; private set;
        }

        internal int RegisterVersion
        {
            get; private set;
        }

        internal int Count => _candidates.Count;

        internal IReadOnlyList<WaterSurfaceCandidate> Candidates => _candidates;

        internal void Register(WaterSurfaceCandidate candidate)
        {
            if (candidate == null || _candidates.Contains(candidate))
            {
                return;
            }

            _candidates.Add(candidate);
            Version++;
            RegisterVersion++;
            if (_candidates.Count == 1)
            {
                FirstSurfaceRegistered?.Invoke();
            }
        }

        internal void Unregister(WaterSurfaceCandidate candidate)
        {
            if (candidate == null)
            {
                return;
            }

            candidate.RestoreOriginalMaterial(destroyReflectionMaterial: true);
            if (_candidates.Remove(candidate))
            {
                Version++;
            }
        }

        internal void PruneDestroyed()
        {
            bool changed = false;
            for (int i = _candidates.Count - 1; i >= 0; i--)
            {
                if (!_candidates[i].IsAlive)
                {
                    _candidates[i].RestoreOriginalMaterial(destroyReflectionMaterial: true);
                    _candidates.RemoveAt(i);
                    changed = true;
                }
            }

            if (changed)
            {
                Version++;
            }
        }

        internal void RestoreAll(bool destroyReflectionMaterials)
        {
            for (int i = 0; i < _candidates.Count; i++)
            {
                _candidates[i].RestoreOriginalMaterial(destroyReflectionMaterials);
            }
        }

        internal void Clear()
        {
            RestoreAll(destroyReflectionMaterials: true);
            if (_candidates.Count > 0)
            {
                _candidates.Clear();
                Version++;
            }
        }
    }
}

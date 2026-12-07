// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Audio
{
    using System;
    using System.Collections.Generic;

    // SoundMgr's ordered node cache and gbAudioManager's four sample handles.
    // A clip/cache entry is not a voice. Completion is supplied by the backend.
    internal sealed class Native2DSoundPolicy
    {
        internal const int SlotCount = 4;
        internal const int CacheCapacity = 32;

        internal sealed class Playback
        {
            internal readonly string Name;
            internal readonly int LoopCount;
            internal readonly int Slot;
            internal readonly int DetachedSlot;

            internal Playback(string name, int loopCount, int slot, int detachedSlot)
            {
                Name = name;
                LoopCount = loopCount;
                Slot = slot;
                DetachedSlot = detachedSlot;
            }
        }

        private sealed class Node
        {
            internal readonly string Name;
            internal int Slot = -1;
            internal bool Playing;
            internal Playback Playback;

            internal Node(string name) => Name = name;
        }

        private sealed class Handle
        {
            internal Node Owner;
            internal uint AttachedAt;
        }

        private readonly List<Node> _cache = new();
        private readonly Handle[] _handles = { new(), new(), new(), new() };
        private int _replacement;
        private uint _attachmentClock;

        internal Playback Play(string name, int loopCount)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A 2D sound requires a name.", nameof(name));
            if (loopCount < 0)
                throw new ArgumentOutOfRangeException(nameof(loopCount));

            // Only the FIRST cached same-name node is considered for reuse.
            // A later inactive same-name node does not supersede that rule.
            Node node = _cache.Find(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            int detached = -1;
            if (node == null || node.Playing)
            {
                node = new Node(name);
                if (_cache.Count < CacheCapacity)
                    _cache.Add(node);
                else
                {
                    Node retired = _cache[_replacement];
                    detached = retired.Slot;
                    if (detached >= 0)
                    {
                        _handles[detached].Owner = null;
                        retired.Slot = -1;
                    }
                    retired.Playing = false;
                    _cache[_replacement] = node;
                    _replacement = (_replacement + 1) % CacheCapacity;
                }
            }

            if (node.Slot < 0)
            {
                int selected = Array.FindIndex(_handles, handle => handle.Owner == null);
                if (selected < 0)
                    selected = Array.FindIndex(_handles, handle => !handle.Owner.Playing);
                if (selected < 0)
                {
                    selected = 0;
                    for (int slot = 1; slot < SlotCount; slot++)
                        if (_handles[slot].AttachedAt < _handles[selected].AttachedAt)
                            selected = slot;
                }

                Handle selectedHandle = _handles[selected];
                if (selectedHandle.Owner != null)
                {
                    selectedHandle.Owner.Playing = false;
                    selectedHandle.Owner.Slot = -1;
                }
                selectedHandle.Owner = node;
                selectedHandle.AttachedAt = unchecked(++_attachmentClock);
                node.Slot = selected;
            }

            // Restarting a cached node that still owns its handle does not
            // reattach and therefore must not refresh its oldest-slot age.
            node.Playback = new Playback(name, loopCount, node.Slot, detached);
            node.Playing = true;
            return node.Playback;
        }

        internal bool IsCurrent(Playback playback) => playback != null &&
            ReferenceEquals(_handles[playback.Slot].Owner?.Playback, playback);

        internal bool IsPlaying(Playback playback) => IsCurrent(playback) && _handles[playback.Slot].Owner.Playing;

        internal bool Complete(Playback playback)
        {
            if (!IsPlaying(playback))
                return false;
            _handles[playback.Slot].Owner.Playing = false;
            return true;
        }

        internal Playback StopFirst(string name)
        {
            Node node = _cache.Find(candidate => candidate.Playing &&
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (node == null)
                return null;
            node.Playing = false;
            return node.Playback;
        }

        internal void Clear()
        {
            foreach (Handle handle in _handles)
            {
                if (handle.Owner != null)
                {
                    handle.Owner.Playing = false;
                    handle.Owner.Slot = -1;
                }
                handle.Owner = null;
            }
            _cache.Clear();
            // The engine's attachment clock belongs to the audio manager,
            // not to the SoundMgr cache. ClearSndBuf also leaves the cache
            // replacement cursor unchanged; only constructing the owner
            // initializes either counter.
        }
    }
}
#endif

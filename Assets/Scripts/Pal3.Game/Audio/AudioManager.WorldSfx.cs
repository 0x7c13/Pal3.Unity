// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    [Flags]
    internal enum WorldSfxMuteReasons
    {
        None = 0,
        User = 1 << 0,
        Video = 1 << 1,
        CombatState = 1 << 2,
        OverworldBattleSuspension = 1 << 3,
        BattleMusicSession = 1 << 4,
    }

    internal interface IWorldSfxSource
    {
        bool IsAlive
        {
            get;
        }

        bool Mute
        {
            get; set;
        }

        float Volume
        {
            set;
        }

        bool HasClip
        {
            get;
        }

        bool Enabled
        {
            get;
        }

        void Play();

        void Pause();

        void UnPause();
    }

    internal sealed class UnityWorldSfxSource : IWorldSfxSource
    {
        internal readonly AudioSource Source;

        internal UnityWorldSfxSource(AudioSource source)
        {
            Source = source;
        }

        public bool IsAlive => Source != null;

        public bool Mute
        {
            get => Source != null && Source.mute;
            set
            {
                if (Source != null)
                {
                    Source.mute = value;
                }
            }
        }

        public float Volume
        {
            set => Source.volume = value;
        }

        public bool HasClip => Source != null && Source.clip != null;

        public bool Enabled => Source != null && Source.enabled;

        public void Play()
        {
            if (Source != null)
            {
                Source.Play();
            }
        }

        public void Pause()
        {
            if (Source != null)
            {
                Source.Pause();
            }
        }

        public void UnPause()
        {
            if (Source != null)
            {
                Source.UnPause();
            }
        }
    }

    internal sealed class WorldSfxMuteController
    {
        private const WorldSfxMuteReasons SuspensionMask =
            WorldSfxMuteReasons.Video |
            WorldSfxMuteReasons.CombatState |
            WorldSfxMuteReasons.OverworldBattleSuspension |
            WorldSfxMuteReasons.BattleMusicSession;

        private sealed class Entry
        {
            internal readonly IWorldSfxSource Source;
            internal float BaseVolume;
            internal bool BaseMuted;
            internal bool LoopActive;
            internal bool PausedBySuspension;
            internal bool PendingPlayOnResume;

            internal Entry(IWorldSfxSource source, bool baseMuted)
            {
                Source = source;
                BaseMuted = baseMuted;
            }
        }

        private readonly Dictionary<object, Entry> _entries = new();
        private WorldSfxMuteReasons _reasons;
        private float _volume = 1f;

        internal void SetVolume(float volume)
        {
            _volume = Mathf.Clamp01(volume);
            PruneDead();
            foreach (Entry entry in _entries.Values)
                entry.Source.Volume = entry.BaseVolume * _volume;
        }

        internal WorldSfxMuteReasons Reasons => _reasons;

        internal bool IsUserMuted => (_reasons & WorldSfxMuteReasons.User) != 0;

        internal bool IsSuspended => (_reasons & SuspensionMask) != 0;

        internal bool IsEffectiveMuted => _reasons != WorldSfxMuteReasons.None;

        internal int TrackedCount
        {
            get
            {
                PruneDead();
                return _entries.Count;
            }
        }

        internal bool SetReason(WorldSfxMuteReasons reason, bool active)
        {
            WorldSfxMuteReasons next = active ? (_reasons | reason) : (_reasons & ~reason);
            return ApplyReasons(next);
        }

        internal bool SetStateReasons(bool video, bool combatState)
        {
            WorldSfxMuteReasons next = _reasons & ~(WorldSfxMuteReasons.Video | WorldSfxMuteReasons.CombatState);
            if (video)
            {
                next |= WorldSfxMuteReasons.Video;
            }

            if (combatState)
            {
                next |= WorldSfxMuteReasons.CombatState;
            }

            return ApplyReasons(next);
        }

        private bool ApplyReasons(WorldSfxMuteReasons next)
        {
            if (next == _reasons)
            {
                return false;
            }

            bool wasSuspended = IsSuspended;
            _reasons = next;
            bool isSuspended = IsSuspended;
            bool effectiveMuted = IsEffectiveMuted;

            PruneDead();
            foreach (Entry entry in _entries.Values)
            {
                IWorldSfxSource source = entry.Source;
                if (!wasSuspended && isSuspended)
                {
                    source.Mute = true;
                    if (entry.LoopActive && !entry.PendingPlayOnResume && !entry.PausedBySuspension)
                    {
                        source.Pause();
                        entry.PausedBySuspension = true;
                    }
                }
                else if (wasSuspended && !isSuspended)
                {
                    source.Mute = entry.BaseMuted || effectiveMuted;
                    if (entry.PendingPlayOnResume)
                    {
                        entry.PendingPlayOnResume = false;
                        if (entry.LoopActive && source.Enabled && source.HasClip)
                        {
                            source.Play();
                        }
                    }
                    else if (entry.PausedBySuspension)
                    {
                        entry.PausedBySuspension = false;
                        if (entry.LoopActive && source.Enabled && source.HasClip)
                        {
                            source.UnPause();
                        }
                    }
                }
                else
                {
                    source.Mute = entry.BaseMuted || effectiveMuted;
                }
            }

            return true;
        }

        internal void Register(object key, IWorldSfxSource source, float baseVolume = 1f)
        {
            if (key == null || source == null || !source.IsAlive)
            {
                return;
            }

            PruneDead();
            if (!_entries.TryGetValue(key, out Entry entry))
            {
                entry = new Entry(source, source.Mute);
                _entries.Add(key, entry);
            }

            // Walking and running can reuse the same source at different levels.
            entry.BaseVolume = baseVolume;
            source.Volume = baseVolume * _volume;
            source.Mute = entry.BaseMuted || IsEffectiveMuted;
        }

        internal void SetSourceBaseMute(object key, bool muted)
        {
            if (key == null || !_entries.TryGetValue(key, out Entry entry))
            {
                return;
            }

            if (!entry.Source.IsAlive)
            {
                _entries.Remove(key);
                return;
            }

            entry.BaseMuted = muted;
            entry.Source.Mute = entry.BaseMuted || IsEffectiveMuted;
        }

        internal void StartLoop(object key, IWorldSfxSource source, float baseVolume = 1f)
        {
            Register(key, source, baseVolume);
            if (key == null || !_entries.TryGetValue(key, out Entry entry))
            {
                return;
            }

            entry.LoopActive = true;
            entry.PausedBySuspension = false;
            source.Mute = entry.BaseMuted || IsEffectiveMuted;
            if (IsSuspended)
            {
                entry.PendingPlayOnResume = true;
            }
            else
            {
                entry.PendingPlayOnResume = false;
                source.Play();
            }
        }

        internal void MarkStopped(object key)
        {
            if (key == null || !_entries.TryGetValue(key, out Entry entry))
            {
                return;
            }

            entry.LoopActive = false;
            entry.PausedBySuspension = false;
            entry.PendingPlayOnResume = false;
        }

        internal void Unregister(object key)
        {
            if (key != null)
            {
                _entries.Remove(key);
            }
        }

        internal void Clear()
        {
            _entries.Clear();
        }

        internal void PruneDead()
        {
            List<object> dead = null;
            foreach (KeyValuePair<object, Entry> pair in _entries)
            {
                if (!pair.Value.Source.IsAlive)
                {
                    dead ??= new List<object>();
                    dead.Add(pair.Key);
                }
            }

            if (dead != null)
            {
                foreach (object key in dead)
                {
                    _entries.Remove(key);
                }
            }
        }
    }

    public sealed partial class AudioManager
    {
        private readonly WorldSfxMuteController _worldSfx = new();

        internal bool IsWorldSfxSuspended => _worldSfx.IsSuspended;

        internal bool IsWorldSfxMuted => _worldSfx.IsEffectiveMuted;

        internal WorldSfxMuteReasons WorldSfxMuteState => _worldSfx.Reasons;

        internal void SetWorldSfxUserMuted(bool muted)
        {
            SetWorldSfxMuteReason(WorldSfxMuteReasons.User, muted);
        }

        private void OnOverworldBattleSuspensionChanged(bool suspended)
        {
            SetWorldSfxMuteReason(WorldSfxMuteReasons.OverworldBattleSuspension, suspended);
        }

        private void SetWorldSfxMuteReason(WorldSfxMuteReasons reason, bool active)
        {
            _worldSfx.SetReason(reason, active);
            SyncVariantWorldSfxState();
            if (reason == WorldSfxMuteReasons.User)
            {
                ChangeUiFeedbackMute();
            }
        }

        private void UpdateWorldSfxStateReasons(bool video, bool combatState)
        {
            _worldSfx.SetStateReasons(video, combatState);
            SyncVariantWorldSfxState();
        }

        private void SyncVariantWorldSfxState()
        {
#if PAL3
            SyncNative2DSoundSuspension();
#elif PAL3A
            // PAL3A 2D SFX runs through AttachSfxToGameEntityAndPlaySfxAsync and is tracked by _worldSfx.
#endif
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    // Snowy materials share a world-space texture covering the most recent trail.
    internal sealed class SnowTracks
    {
        private const int Resolution = 256;
        // Leave room for a forward step and the toe at the edge of the 8-unit
        // tracking radius, including half a texel of window-centre rounding.
        internal const float PixelsPerUnit = 13.5f;
        private const float Span = Resolution / PixelsPerUnit;
        private const float Life = 9;
        private const float PrintPadding = .05f;
        private const int PartySize = 5;
        private const int NpcLimit = 8;
        private const int LeaderReserve = 32;
        private const int Capacity = 96;
        private const int MaxPixels = 256;
        private static readonly int WindowId = Shader.PropertyToID("_TrackWindow");
        private static readonly int RegionId = Shader.PropertyToID("_TrackRegion");
        private static readonly int AgeId = Shader.PropertyToID("_Pal3TrackAge");
        private readonly List<Material> _materials = new();
        private readonly SnowSurface _map;
        private readonly Dictionary<string, Dictionary<string, SnowGait>> _contacts;
        private readonly byte[] _coverage;
        private readonly Texture2D _texture;
        private readonly Footprint[] _prints = new Footprint[Capacity];
        private readonly Walker[] _party = new Walker[PartySize + NpcLimit];
        private readonly Walker[] _nextNpcs = new Walker[NpcLimit];
        // Each index addresses one texel in the 256 x 256 field.
        private readonly ushort[] _touched = new ushort[Capacity * MaxPixels];
        private Vector4 _window;
        private Vector4 _region;
        private int _written;
        private int _count;
        private float _clock;
        private float _nextScan;
        private float _uploaded;
        private bool _dirty;

        internal struct Walker
        {
            internal IGameEntity Entity;
            internal ActorMovementController Movement;
            internal Vector3 Last;
            internal Quaternion Rotation;
            internal int Id;
            internal int Placement;
            internal int Layer;
            internal int Version;
            internal int Tick;
            internal bool HasPose;
            internal SnowGait Clip;
            internal float Distance;
            internal bool Walking;
        }

        internal struct Pixel
        {
            internal sbyte X;
            internal sbyte Y;
            internal byte Mask;
            internal byte Height;
        }

        internal sealed class Footprint
        {
            internal Vector3 Position;
            internal float Time;
            internal bool Leader;
            internal int Count;
            internal readonly Pixel[] Pixels = new Pixel[MaxPixels];
        }

        internal SnowTracks(SceneDetailLayer owner, SnowSurface map, byte[] data)
        {
            for (int i = 0; i < _prints.Length; i++)
            {
                _prints[i] = new Footprint();
            }
            _contacts = SnowCatalog.Contacts;
            _map = map;
            _coverage = data;
            _texture = owner.Own(new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, true)
            {
                name = "Footprints",
                wrapMode = TextureWrapMode.Clamp
            });
            // Sparse clearing only knows about texels we wrote. A new texture's
            // backing storage is not guaranteed to contain transparent black.
            var pixels = _texture.GetRawTextureData<uint>();
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = 0;
            }
        }

        internal void Bind(Material material)
        {
            _materials.Add(material);
            material.SetTexture("_SnowTracks", _texture);
            material.SetVector(WindowId, Vector4.zero);
        }

        internal void Advance(GameScene scene, int leader, float dt)
        {
            if (!(dt > 0))
            {
                return;
            }
            _clock += dt;
            var actors = scene.GetAllActorGameEntities();
            if (!actors.TryGetValue(leader, out var player) || player.IsNullOrDisposed())
            {
                Array.Clear(_party, 0, _party.Length);
                Refresh();
                return;
            }
            var focus = player.Transform.Position;
            if (_clock >= _nextScan)
            {
                SelectNpcs(actors, focus);
                _nextScan = _clock + .16f;
            }
            for (int i = 0; i < _party.Length; i++)
            {
                ref var walker = ref _party[i];
                if (i >= PartySize && walker.Entity == null)
                {
                    continue;
                }
                int id = i < PartySize ? i : walker.Id;
                if (!actors.TryGetValue(id, out var entity) || entity.IsNullOrDisposed())
                {
                    walker = default;
                    continue;
                }
                if (!ReferenceEquals(walker.Entity, entity))
                {
                    walker = new Walker { Id = id, Entity = entity, Movement = entity.GetComponent<ActorMovementController>() };
                }
                Sample(ref walker, focus, id == leader, dt);
            }
            Refresh();
        }

        internal void Clear()
        {
            Array.Clear(_party, 0, _party.Length);
            _count = 0;
            _nextScan = 0;
            _dirty = false;
            Hide();
        }

        private void SelectNpcs(Dictionary<int, IGameEntity> actors, Vector3 focus)
        {
            var previous = _party.AsSpan(PartySize);
            int count = 0;
            foreach (var (id, entity) in actors)
            {
                if (id < PartySize || entity.IsNullOrDisposed())
                {
                    continue;
                }
                float distance = (entity.Transform.Position - focus).sqrMagnitude;
                if (!(distance < 64))
                {
                    continue;
                }
                var walker = FindNpc(previous, id, entity);
                var movement = walker.Movement;
                if (movement == null || !movement.TryGetGroundPose(out var model, out var action, out var pose) ||
                    !_contacts.TryGetValue(model, out var clips) || !pose.IsVisibleToCamera())
                {
                    continue;
                }
                // Use spare slots to track a standing actor before its first contact.
                // A moving actor always outranks an idle actor, regardless of distance.
                walker.Walking = clips.TryGetValue(action, out var clip) && pose.AnimationDurationTicks == clip.Duration;
                walker.Distance = distance;
                KeepNearest(_nextNpcs, ref count, walker);
            }
            // A distant candidate must not overwrite a returning walker's phase
            // before that walker is visited later in the same scan.
            _nextNpcs.AsSpan().CopyTo(previous);
            Array.Clear(_nextNpcs, 0, count);
        }

        internal static Walker FindNpc(ReadOnlySpan<Walker> previous, int id, IGameEntity entity)
        {
            foreach (ref readonly var walker in previous)
            {
                if (walker.Id == id && ReferenceEquals(walker.Entity, entity))
                {
                    return walker;
                }
            }
            return new Walker { Id = id, Entity = entity, Movement = entity.GetComponent<ActorMovementController>() };
        }

        internal static void KeepNearest(Span<Walker> selected, ref int count, in Walker candidate)
        {
            if (count < selected.Length)
            {
                selected[count++] = candidate;
                return;
            }
            static bool Prefer(in Walker a, in Walker b) => a.Walking != b.Walking ? a.Walking : a.Distance < b.Distance;

            int farthest = 0;
            for (int i = 1; i < count; i++)
            {
                if (Prefer(selected[farthest], selected[i]))
                {
                    farthest = i;
                }
            }
            if (Prefer(candidate, selected[farthest]))
            {
                selected[farthest] = candidate;
            }
        }

        private void Sample(ref Walker walker, Vector3 focus, bool leader, float dt)
        {
            var movement = walker.Movement;
            if (movement == null || !movement.TryGetGroundPose(out var model, out var action, out var pose))
            {
                walker.HasPose = false;
                return;
            }
            var transform = walker.Entity.Transform;
            transform.GetPositionAndRotation(out var position, out var rotation);
            var scale = transform.LocalScale;
            if (!((position - focus).sqrMagnitude < 64 && scale.x > 0 && scale.z > 0))
            {
                walker.HasPose = false;
                return;
            }
            int layer = movement.GetCurrentLayerIndex();
            int tick = (int)pose.PlaybackTick;
            var delta = position - walker.Last;
            bool continuous = walker.HasPose && walker.Placement == movement.PlacementVersion &&
                walker.Layer == layer && dt < .25f && delta.sqrMagnitude < 6.25f;
            bool started = continuous && walker.Version != pose.PlaybackVersion;
            bool moved = delta.x * delta.x + delta.z * delta.z > .00000001f;
            var previous = walker.Clip;
            walker.Clip = _contacts.TryGetValue(model, out var clips) &&
                clips.TryGetValue(action, out var clip) && pose.AnimationDurationTicks == clip.Duration ? clip : null;
            // Keep idle poses so a new action can cross tick zero on the
            // first step. Arrivals and teleports only establish a baseline.
            if (started)
            {
                walker.Tick = -1;
            }
            if (continuous && moved && walker.Clip != null && (started || previous == walker.Clip))
            {
                Land(walker, walker.Clip.Left, -1, tick, position, rotation, scale, leader);
                Land(walker, walker.Clip.Right, 1, tick, position, rotation, scale, leader);
            }
            walker.Tick = SampleTick(continuous ? walker.Tick : tick, tick, moved);
            walker.HasPose = true;
            walker.Version = pose.PlaybackVersion;
            walker.Layer = layer;
            walker.Last = position;
            walker.Rotation = rotation;
            walker.Placement = movement.PlacementVersion;
        }

        // An action can hold its opening pose across several stationary updates.
        // Keep the pending contact until motion begins or playback advances.
        internal static int SampleTick(int previous, int current, bool moved) =>
            previous < 0 && !moved && current == 0 ? -1 : current;

        // Cross a key once, even if playback skips the exact tick or loops.
        internal static float Crossing(int previous, int current, int contact, int duration)
        {
            int elapsed = current - previous;
            int offset = contact - previous;
            if (elapsed < 0)
            {
                elapsed += duration;
            }
            if (offset < 0)
            {
                offset += duration;
            }
            return offset > 0 && offset <= elapsed ? (float)offset / elapsed : -1;
        }

        private void Land(in Walker walker, in SnowGait.Contact contact, int side, int tick, Vector3 position,
            Quaternion rotation, Vector3 scale, bool leader)
        {
            float t = Crossing(walker.Tick, tick, contact.Tick, walker.Clip.Duration);
            if (t < 0)
            {
                return;
            }
            var facing = Quaternion.Slerp(walker.Rotation, rotation, t);
            var foot = Vector3.Lerp(walker.Last, position, t) + facing * Vector3.Scale(contact.Sole, scale);
            if (!walker.Movement.TryProjectFoot(ref foot))
            {
                return;
            }
            Stamp(foot, facing, scale, contact, side, leader);
        }

        internal void Stamp(Vector3 foot, Quaternion facing, Vector3 scale, in SnowGait.Contact contact, int side, bool leader)
        {
            var origin = foot.y > 26 ? _map.Upper : _map.Lower;
            int x = Mathf.FloorToInt((origin.x - foot.x) / .6f);
            int z = Mathf.FloorToInt((foot.z - origin.y) / .6f);
            if ((uint)x >= _map.Width || (uint)z >= _map.Height)
            {
                return;
            }
            int index = (z * _map.Width + x) * 2;
            if (_coverage[index] < SnowCatalog.MinimumCoverage || Mathf.Abs(_coverage[index + 1] * .2f - 8 - foot.y) > .45f)
            {
                return;
            }
            var forward = facing * contact.Forward;
            var print = _prints[Reserve(leader)];
            print.Position = foot;
            print.Leader = leader;
            print.Time = _clock;
            Rasterize(print, new Vector2(forward.x, forward.z).normalized, side,
                Mathf.Clamp(contact.Width * scale.x, .16f, .55f), Mathf.Clamp(contact.Length * scale.z, .32f, 1.2f));
            _dirty = true;
        }

        private int Reserve(bool leader)
        {
            if (_count < _prints.Length)
            {
                return _count++;
            }
            int victim = 0;
            if (_prints[0].Leader && _clock - _prints[0].Time < Life)
            {
                int players = 0;
                int other = -1;
                for (int i = 0; i < _count; i++)
                {
                    if (_prints[i].Leader)
                    {
                        players++;
                    }
                    else if (other < 0)
                    {
                        other = i;
                    }
                }
                if (players + (leader ? 1 : 0) <= LeaderReserve)
                {
                    victim = other;
                }
            }
            Recycle(victim);
            return _count++;
        }

        private void Recycle(int index)
        {
            var free = _prints[index];
            _count--;
            Array.Copy(_prints, index + 1, _prints, index, _count - index);
            _prints[_count] = free;
        }

        private void Hide()
        {
            if (_window.w == 0)
            {
                return;
            }
            _window = Vector4.zero;
            foreach (var material in _materials)
            {
                material.SetVector(WindowId, _window);
            }
        }

        // Fit whole soles, newest first. A discarded print must never come back
        // when the player turns around and the texture moves over it again.
        private void FitTrail(out Vector2 min, out Vector2 max)
        {
            const float maxSpan = Span * (1 - 2 * PrintPadding);
            var newest = _prints[_count - 1].Position;
            min = max = new Vector2(newest.x, newest.z);
            for (int i = _count - 2; i >= 0; i--)
            {
                var position = _prints[i].Position;
                var point = new Vector2(position.x, position.z);
                var lower = Vector2.Min(min, point);
                var upper = Vector2.Max(max, point);
                if (upper.x - lower.x > maxSpan || upper.y - lower.y > maxSpan)
                {
                    Recycle(i);
                    continue;
                }
                min = lower;
                max = upper;
            }
        }

        internal void Refresh()
        {
            if (_count == 0)
            {
                return;
            }
            while (_count > 0 && _clock - _prints[0].Time >= Life)
            {
                Recycle(0);
            }
            if (_count == 0)
            {
                Hide();
                _dirty = false;
                return;
            }
            // Only the active scene advances this shared clock. Per-pixel
            // lifetimes are relative to the last upload and freeze on pause.
            if (!_dirty)
            {
                if (_window.w > 0)
                {
                    Shader.SetGlobalFloat(AgeId, (_clock - _uploaded) / Life);
                }
                return;
            }
            _dirty = false;
            FitTrail(out var min, out var max);
            var centerPixels = Vector2Int.RoundToInt((min + max) * (.5f * PixelsPerUnit));
            var center = (Vector2)centerPixels / PixelsPerUnit;
            var pixels = _texture.GetRawTextureData<uint>();
            for (int i = 0; i < _written; i++)
            {
                pixels[_touched[i]] = 0;
            }
            _written = 0;
            for (int i = 0; i < _count; i++)
            {
                Draw(pixels, _prints[i], centerPixels);
            }
            if (_written == 0)
            {
                Hide();
                return;
            }
            _uploaded = _clock;
            Shader.SetGlobalFloat(AgeId, 0);
            _texture.Apply(false, false);
            var window = new Vector4(center.x, center.y, 1 / Span, 1);
            min = (min - center) / Span;
            max = (max - center) / Span;
            var region = new Vector4(Mathf.Max(-.5f, min.x - PrintPadding), Mathf.Max(-.5f, min.y - PrintPadding),
                Mathf.Min(.5f, max.x + PrintPadding), Mathf.Min(.5f, max.y + PrintPadding));
            if (!_window.Equals(window))
            {
                _window = window;
                foreach (var material in _materials)
                {
                    material.SetVector(WindowId, window);
                }
            }
            if (!_region.Equals(region))
            {
                _region = region;
                foreach (var material in _materials)
                {
                    material.SetVector(RegionId, region);
                }
            }
        }

        // Rasterize each shoe once and reuse its texels across window changes.
        internal static void Rasterize(Footprint print, Vector2 dir, int side, float width, float length)
        {
            float cx = Mathf.Repeat(print.Position.x * PixelsPerUnit, 1) - .5f;
            float cy = Mathf.Repeat(print.Position.z * PixelsPerUnit, 1) - .5f;
            float level = (print.Position.y + 8) / 51;
            float across = 1.9f / (PixelsPerUnit * width);
            float along = 2.1f / (PixelsPerUnit * length);
            int radius = Mathf.CeilToInt(.61f * PixelsPerUnit * Mathf.Max(width, length)) + 1;
            print.Count = 0;
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    float u = ((x - cx) * dir.y - (y - cy) * dir.x) * across;
                    float v = ((x - cx) * dir.x + (y - cy) * dir.y) * along;
                    // A single soft oval, slightly wider in front and tilted
                    // in opposite directions for the left and right prints.
                    u = u * (1 - .13f * v) + side * .075f * v;
                    float d = u * u + v * v;
                    if (d >= 1.35f)
                    {
                        continue;
                    }
                    int weight = Mathf.RoundToInt(255 * Mathf.Clamp01(1.35f - d));
                    if (weight > 0 && print.Count < print.Pixels.Length)
                    {
                        print.Pixels[print.Count++] = new Pixel
                        {
                            X = (sbyte)x,
                            Y = (sbyte)y,
                            Mask = (byte)weight,
                            Height = (byte)Mathf.RoundToInt(weight * level)
                        };
                    }
                }
            }
        }

        internal static int RestampedMask(uint previous, byte mask, float height)
        {
            int oldMask = (byte)previous;
            int depth = Mathf.Min(oldMask, ((int)(previous >> 16) & 255) * 3 / 2);
            if (depth <= mask || Mathf.Abs((byte)(previous >> 8) * 51 - (height + 8) * oldMask) > 26 + .45f * oldMask)
            {
                return mask;
            }
            return depth;
        }

        private void Draw(Unity.Collections.NativeArray<uint> pixels, Footprint print, Vector2Int centerPixels)
        {
            int cx = Mathf.FloorToInt(print.Position.x * PixelsPerUnit) - centerPixels.x + Resolution / 2;
            int cy = Mathf.FloorToInt(print.Position.z * PixelsPerUnit) - centerPixels.y + Resolution / 2;
            float life = 1 - (_clock - print.Time) / Life;
            for (int i = 0; i < print.Count; i++)
            {
                ref var dot = ref print.Pixels[i];
                int x = cx + dot.X;
                int y = cy + dot.Y;
                if ((uint)x >= Resolution || (uint)y >= Resolution)
                {
                    continue;
                }
                int index = y * Resolution + x;
                uint previous = pixels[index];
                if (previous == 0)
                {
                    _touched[_written++] = (ushort)index;
                }
                else if (print.Time == _clock)
                {
                    // Recompress the shared area once, at landing. The newer
                    // sole owns its fade even after the older one expires.
                    int mask = RestampedMask(previous, dot.Mask, print.Position.y);
                    if (mask > dot.Mask)
                    {
                        dot.Mask = (byte)mask;
                        dot.Height = (byte)Mathf.RoundToInt(mask * ((print.Position.y + 8) / 51));
                    }
                }
                int remaining = Mathf.RoundToInt(dot.Mask * life);
                pixels[index] = (uint)(dot.Mask | (dot.Height << 8) | (remaining << 16));
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using Core.DataReader.Data;
    using Rendering.Native;
    using UnityEngine;
    using UnityEngine.Pool;
    using Color = UnityEngine.Color;

    internal sealed class EffectTaskClock
    {
        private bool _initialized, _finished;
        private float _initAt;

        public float StartedAt { get; private set; } = -1;

        public bool StartedNow
        {
            get; private set;
        }

        public bool Finished => _finished;

        public bool NativeComparison;

        public void Complete() => _finished = true;

        public void KeepRunning() => _finished = false;

        public bool Tick(float time, float dt, EffectTask task, out float elapsed)
        {
            StartedNow = false;
            elapsed = 0;
            if (_finished)
                return false;
            if (!_initialized)
            {
                _initialized = true;
                _initAt = time;
                // A negative wait means "after the previous init subtask",
                // which has already finished in this update in CTaskTpl.
                if (task.StartTime >= 0)
                    return false;
                StartedAt = time;
                StartedNow = true;
            }
            if (StartedAt < 0)
            {
                if (time - _initAt <= Mathf.Max(0, task.StartTime))
                    return false;
                StartedAt = time;
                StartedNow = true;
            }
            elapsed = dt - Mathf.Max(0, time - StartedAt - task.Duration);
            _finished = NativeComparison ? (double)time - StartedAt >= task.Duration : time - StartedAt + 0.000001f >= task.Duration;
            return true;
        }
    }

    internal abstract class EffectNode : IDisposable
    {
        private static readonly int StrokeWeightId = Shader.PropertyToID("_StrokeWeight");
        protected readonly GameObject Root;
        protected readonly EffectDefinition Definition;
        protected readonly EffectTask[] Tasks;
        protected readonly EffectTaskClock[] Clocks;
        protected readonly float Birth;
        protected Vector3 Position, Rotation, Orbit, Scale;
        protected Color Tint;
        protected float TextureOffset, LocalTime;
        protected bool Visible;

        public virtual bool Alive { get; protected set; } = true;
        public virtual int QuadCount => 0;

        internal void UseNativeClockComparisons()
        {
            foreach (EffectTaskClock clock in Clocks)
                clock.NativeComparison = true;
        }

        private int? _renderOrder;

        internal void SetRenderOrder(int order)
        {
            _renderOrder = order;
            ApplyRenderOrder();
        }

        internal void ApplyRenderOrder()
        {
            if (_renderOrder.HasValue)
                GameBoxBattleRenderPhase.Apply(Root, _renderOrder.Value);
        }

        protected EffectNode(GameObject root, EffectDefinition d, EffectTask[] tasks, Vector3 origin, float birth)
        {
            Root = root;
            Definition = d;
            Tasks = tasks ?? Array.Empty<EffectTask>();
            Birth = birth;
            Position = origin + new Vector3(d.InitXPosition, d.InitYPosition, d.InitZPosition);
            Rotation = new Vector3(d.InitXRotation, d.InitYRotation, d.InitZRotation);
            Scale = Vector3.one * d.InitSize;
            Tint = PackedColor(d.InitColor);
            Clocks = new EffectTaskClock[Tasks.Length];
            for (int i = 0; i < Clocks.Length; i++)
                Clocks[i] = new EffectTaskClock();
        }

        public virtual void Step(float time, float dt)
        {
            LocalTime = time - Birth;
            bool alive = false;
            for (int i = 0; i < Tasks.Length; i++)
            {
                if (Clocks[i].Tick(LocalTime, dt, Tasks[i], out float activeDt))
                {
                    Visible = true;
                    Apply(Tasks[i], Clocks[i], Mathf.Max(0, activeDt));
                }
                alive |= !Clocks[i].Finished;
            }
            Alive = alive;
        }

        protected virtual void Apply(EffectTask t, EffectTaskClock clock, float dt)
        {
            Position += new Vector3(t.SpeedX, t.SpeedY, t.SpeedZ) * dt;
            ApplyRotationAndStretch(t, dt);
            Tint = ChangedColor(Tint, t, dt);
            Vector3 axis = new(t.CircleAxisX, t.CircleAxisY, t.CircleAxisZ);
            Orbit = OrbitPosition(axis, (LocalTime - clock.StartedAt) * t.CircleSpeed, t.CircleRadius);
            TextureOffset += t.CreateTimeSlot * dt;
        }

        protected virtual void ApplyRotationAndStretch(EffectTask t, float dt)
        {
            Rotation += new Vector3(t.RotAxisX, t.RotAxisY, t.RotAxisZ) * dt;
            Scale += new Vector3(t.XStretchSpeed, t.YStretchSpeed, t.CreateTimeSlot) * dt;
        }

        internal int StrokeId
        {
            get; set;
        }

        // The five-element sword overlays thousands of luminous quads at
        // its apex. Retain the glyphs without washing out the new blade.
        internal void ConfigureVisuals(bool direct, float weight, MaterialPropertyBlock block)
        {
            using var lease = ListPool<Renderer>.Get(out var renderers);
            Root.GetComponentsInChildren(true, renderers);
            foreach (Renderer renderer in renderers)
            {
                if (direct)
                    renderer.sortingOrder = GameBoxBattleRenderOrder.DirectEffects;
                if (block == null)
                    continue;
                var material = renderer.sharedMaterial;
                if (!material || !material.HasProperty(StrokeWeightId))
                    continue;
                renderer.GetPropertyBlock(block);
                block.SetFloat(StrokeWeightId, weight);
                renderer.SetPropertyBlock(block);
            }
        }

        internal void SuppressVisuals()
        {
            using var lease = ListPool<Renderer>.Get(out var renderers);
            Root.GetComponentsInChildren(true, renderers);
            // RenderIsolated temporarily clears forceRenderingOff on every preview renderer.
            // Keep replacement visuals hidden independently of that camera isolation pass.
            foreach (Renderer renderer in renderers)
                renderer.enabled = false;
        }

        protected virtual float StrokeOpacity => Tint.a;

        internal virtual bool TryGetStroke(out Vector3 point, out Color tint, out float size)
        {
            point = UnityPosition(Position + Orbit);
            tint = Tint;
            tint.a = StrokeOpacity;
            size = Mathf.Abs(Scale.x) / 20f;
            return Alive && (Visible || QuadCount > 0) && tint.a > .01f && this is not (BattleControlNode or ControlEffectNode);
        }

        // Effects build their vertices before the render callbacks synchronize
        // a scripted view with the camera transform. Columns 0, 1 and 3 give
        // the eye's right, up and position in the effect's own coordinates.
        protected Matrix4x4 ViewToLocal(Camera camera)
        {
            if (camera == null)
                return Matrix4x4.Translate(new Vector3(0, 0, -10));

            var view = Root.transform.worldToLocalMatrix * camera.cameraToWorldMatrix;
            // Keep the local eye position, but don't let inverse scale cancel the billboard size.
            view.SetColumn(0, view.GetColumn(0).normalized);
            view.SetColumn(1, view.GetColumn(1).normalized);
            return view;
        }

        public abstract void Render(Camera camera);

        public virtual void Dispose()
        {
            if (Root != null)
                Root.SetActive(false);
            EffectResources.Destroy(Root);
        }

        internal static Vector3 UnityPosition(Vector3 v) => new(-v.x / 20, v.y / 20, v.z / 20);

        // A zero axis produces an identity matrix in GameBox, preserving the
        // input radius vector rather than discarding the offset.
        internal static Vector3 OrbitPosition(Vector3 axis, float angle, float radius) =>
            (axis.sqrMagnitude > 0 ? Quaternion.AngleAxis(angle, axis.normalized) : Quaternion.identity) * new Vector3(0, 0, radius);

        internal static Quaternion UnityRotation(Vector3 r) => Quaternion.AngleAxis(r.x, Vector3.right) * Quaternion.AngleAxis(-r.y, Vector3.up) * Quaternion.AngleAxis(-r.z, Vector3.forward);

        internal static Quaternion RawRotation(Vector3 r) => Quaternion.AngleAxis(r.x, Vector3.right) * Quaternion.AngleAxis(r.y, Vector3.up) * Quaternion.AngleAxis(r.z, Vector3.forward);

        internal static Color PackedColor(uint c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, (c >> 24) / 255f);

        internal static Color ChangedColor(Color c, EffectTask t, float dt) => new(Mathf.Clamp01(c.r + t.SpeedRed * dt / 255),
            Mathf.Clamp01(c.g + t.SpeedGreen * dt / 255), Mathf.Clamp01(c.b + t.SpeedBlue * dt / 255), Mathf.Clamp01(c.a + t.SpeedAlpha * dt / 255));

        protected (Vector2 min, Vector2 max) Atlas(float age)
        {
            int columns = Mathf.Max(1, Definition.FramesPerRow), rows = Mathf.Max(1, Definition.FramesPerColumn);
            int frame = Mathf.Abs(Mathf.RoundToInt(age * Definition.FramePerSecond)) % Mathf.Max(1, Definition.FrameCount);
            var uv = new Vector2((float)(frame % columns) / columns, 1f - (float)(frame / columns + 1) / rows);
            return (uv, uv + new Vector2(1f / columns, 1f / rows));
        }
    }

    internal sealed class ControlEffectNode : EffectNode
    {
        private readonly EffectPlayer _player;
        private readonly string _kind;
        private readonly byte[] _played;

        public ControlEffectNode(GameObject root, EffectDefinition d, EffectTask[] tasks, Vector3 origin, float birth, EffectPlayer player, string kind, int groupId)
            : base(root, d, tasks, origin, birth)
        {
            _player = player;
            _kind = kind;
            if (kind != "audio")
                return;

            _played = new byte[Tasks.Length];
            // Some one-second audio tasks carry later cues. Recover only real
            // gaps in the group's timeline, never prolong the group itself.
            float groupEnd = -1;
            for (int i = 0; i < Tasks.Length; i++)
            {
                EffectTask task = Tasks[i];
                for (int slot = 0; slot < EffectTask.SoundSlotCount; slot++)
                {
                    if (!task.TryGetSound(slot, out int number, out float delay) || delay <= task.Duration)
                        continue;

                    if (groupEnd < 0)
                        player.TryGetGroupDuration(groupId, out groupEnd);

                    if (number is < 1 or > 999 || Mathf.Max(0, task.StartTime) + delay > groupEnd ||
                        HasMatchingCue(i, slot, number, delay))
                        _played[i] |= (byte)(1 << slot);
                }
            }
        }

        // Prefer a cue already playable on another task. If only late copies
        // exist, keep the first. Authored in-range layers stay untouched.
        private bool HasMatchingCue(int index, int slot, int number, float delay)
        {
            for (int i = 0; i < Tasks.Length; i++)
            {
                EffectTask other = Tasks[i];
                if (other.StartTime != Tasks[index].StartTime)
                    continue;

                for (int j = 0; j < EffectTask.SoundSlotCount; j++)
                {
                    if (delay > other.Duration && (i > index || i == index && j >= slot))
                        break;

                    if (other.TryGetSound(j, out int sound, out float at) && sound == number && at == delay)
                        return true;
                }
            }
            return false;
        }

        protected override void Apply(EffectTask t, EffectTaskClock clock, float dt)
        {
            if (_kind == "callback")
            {
                if (clock.StartedNow)
                    foreach (var child in t.Callbacks())
                        _player.AddGroup(child.groupId, Position + new Vector3(child.position.X, child.position.Y, child.position.Z));
            }
            else if (_kind == "audio")
            {
                ref byte played = ref _played[Array.IndexOf(Clocks, clock)];
                float elapsed = LocalTime - clock.StartedAt;
                // Honor the clock's end-of-task tolerance for cues on the final frame.
                if (clock.Finished)
                    elapsed = Mathf.Max(elapsed, t.Duration);
                for (int slot = 0; slot < EffectTask.SoundSlotCount; slot++)
                {
                    byte mask = (byte)(1 << slot);
                    if ((played & mask) != 0 || !t.TryGetSound(slot, out int number, out float delay))
                        continue;
                    if (elapsed < delay)
                    {
                        clock.KeepRunning();
                        continue;
                    }

                    _player.Sound($"{Definition.SfxFileNamePrefix}{number:000}");
                    played |= mask;
                }
            }
        }

        public override void Render(Camera camera)
        {
        }
    }
}

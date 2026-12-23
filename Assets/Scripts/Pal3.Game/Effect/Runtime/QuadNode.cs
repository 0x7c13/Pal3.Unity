// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using Core.DataReader.Data;
    using UnityEngine;

    internal sealed class QuadNode : EffectNode
    {
        private struct Quad
        {
            public Vector3 Position, Rotation, Orbit;
            public Vector2 Size;
            public Color Color;
            public float Age;
        }

        private Quad[] _quads = Array.Empty<Quad>();
        private int _count;
        private readonly EffectMeshBuffer _mesh;
        private readonly float[] _spawnAt, _lastSpawn;
        private readonly int _loops;

        public override int QuadCount => _mesh.QuadCount;

        public QuadNode(GameObject root, EffectDefinition d, EffectTask[] tasks, Vector3 origin, float birth, EffectResources resources, bool battleContext = false, float weight = 1f)
            : base(root, d, tasks, origin, birth)
        {
            _mesh = new EffectMeshBuffer(root, resources.EffectTextureMaterial(d.TextureName, d.IsAdditiveBlend, d.IsZTestIgnored, battleContext, weight));
            _spawnAt = new float[Tasks.Length];
            _lastSpawn = new float[Tasks.Length];
            for (int i = 0; i < Tasks.Length; i++)
            {
                _spawnAt[i] = -1;
                _loops = Tasks[i].RequireLoops;
            }
        }

        public override void Step(float time, float dt)
        {
            // Compact in emission order so ModifyLast and Spawn still pick
            // the most recent survivor, even after multiple simultaneous deaths.
            int frames = Mathf.Max(1, Definition.FrameCount) * Mathf.Max(1, _loops);
            int live = 0;
            for (int i = 0; i < _count; i++)
            {
                ref Quad q = ref _quads[i];
                q.Age += dt;
                if (Definition.FramePerSecond > 0 && q.Age * Definition.FramePerSecond >= frames)
                    continue;
                if (live != i)
                    _quads[live] = q;
                live++;
            }
            _count = live;
            base.Step(time, dt);
            bool emitting = false;
            for (int i = 0; i < Tasks.Length; i++)
            {
                if (Clocks[i].StartedAt < 0)
                {
                    emitting |= !Clocks[i].Finished;
                    continue;
                }
                EffectTask t = Tasks[i];
                if (_spawnAt[i] < 0 && LocalTime > Clocks[i].StartedAt + 0.000001f)
                {
                    Spawn();
                    _spawnAt[i] = _lastSpawn[i] = LocalTime;
                }
                if (_spawnAt[i] < 0)
                {
                    emitting = true;
                    continue;
                }
                if (t.CreateNew && LocalTime - _spawnAt[i] <= t.Duration + 0.000001f)
                {
                    if (LocalTime - _lastSpawn[i] >= t.CreateTimeSlot)
                    {
                        Spawn();
                        _lastSpawn[i] = LocalTime;
                    }
                    emitting = true;
                }
            }
            Alive |= emitting;
            if (!Alive)
                _count = 0;
        }

        private void Spawn()
        {
            int limit = Mathf.Clamp(Definition.MaxQuadCount, 1, 1024);
            if (_count >= limit)
                return;
            if (_count == _quads.Length)
                Array.Resize(ref _quads, Mathf.Min(limit, Mathf.Max(4, _count * 2)));

            Quad next = _count > 0 ? _quads[_count - 1] : new Quad
            {
                Position = Position,
                Rotation = Rotation,
                Size = Vector2.one * Definition.InitSize,
                Color = Tint
            };
            next.Age = 0;
            _quads[_count++] = next;
        }

        protected override void Apply(EffectTask t, EffectTaskClock clock, float dt)
        {
            int start = t.ModifyLast ? Mathf.Max(0, _count - 1) : 0;
            Vector3 axis = new(t.CircleAxisX, t.CircleAxisY, t.CircleAxisZ);
            Vector3 orbit = OrbitPosition(axis, (LocalTime - clock.StartedAt) * t.CircleSpeed, t.CircleRadius);
            for (int i = start; i < _count; i++)
            {
                ref Quad q = ref _quads[i];
                q.Size += new Vector2(t.XStretchSpeed, t.YStretchSpeed) * dt;
                q.Position += new Vector3(t.SpeedX, t.SpeedY, t.SpeedZ) * dt;
                q.Rotation += new Vector3(t.RotAxisX, t.SpeedRot + t.RotAxisY, t.RotAxisZ) * dt;
                q.Color = ChangedColor(q.Color, t, dt);
                q.Orbit = orbit;
            }
        }

        // Quad creation and colour are per instance, independent of the
        // emitter. In particular a dormant bridge must remain invisible.
        internal override bool TryGetStroke(out Vector3 point, out Color tint, out float size)
        {
            point = default;
            tint = default;
            size = 0;
            for (int i = 0; i < _count; i++)
            {
                ref readonly Quad q = ref _quads[i];
                if (q.Color.a <= tint.a || q.Size.sqrMagnitude <= .0004f)
                    continue;
                point = UnityPosition(q.Position + q.Orbit);
                tint = q.Color;
                size = Mathf.Max(Mathf.Abs(q.Size.x), Mathf.Abs(q.Size.y)) / 20f;
            }
            return Alive && tint.a > .01f && size > .001f;
        }

        public override void Render(Camera camera)
        {
            _mesh.Clear();
            Vector3 across = Vector3.right;
            Vector3 lift = Vector3.up;
            Vector3 forward = Vector3.forward;
            if (_count > 0 && Definition.IsBillboard && camera != null)
            {
                Transform root = Root.transform;
                Transform view = camera.transform;
                across = root.InverseTransformVector(view.right);
                lift = root.InverseTransformVector(view.up);
                forward = Vector3.Cross(across, lift).normalized;
            }
            for (int i = 0; i < _count; i++)
            {
                ref readonly Quad q = ref _quads[i];
                var uv = Atlas(q.Age);
                Vector3 position = q.Position + q.Orbit;
                if (Definition.IsBillboard)
                {
                    Vector3 center = UnityPosition(position);
                    Quaternion spin = Quaternion.AngleAxis(-q.Rotation.y, forward);
                    Vector3 right = spin * across * (q.Size.x / 20);
                    Vector3 up = spin * lift * (q.Size.y / 20);
                    _mesh.Quad(center - right - up, center + right - up, center + right + up, center - right + up, uv.min, uv.max, q.Color);
                }
                else
                {
                    Quaternion r = RawRotation(q.Rotation);
                    Vector3 P(float x, float z) => UnityPosition(position + r * new Vector3(x, 0, z));
                    _mesh.Quad(P(-q.Size.x, q.Size.y), P(q.Size.x, q.Size.y), P(q.Size.x, -q.Size.y), P(-q.Size.x, -q.Size.y), uv.min, uv.max, q.Color);
                }
            }
            _mesh.Upload();
        }

        public override void Dispose()
        {
            _mesh.Dispose();
            base.Dispose();
        }
    }
}

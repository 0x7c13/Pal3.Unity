// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Effect.PostProcessing;
    using Engine.Extensions;
    using Engine.Services;
    using Newtonsoft.Json.Linq;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed partial class ScenePackRule
    {
        internal const string WildlifeAddress = "scene:/current/wildlife";
        internal Dictionary<string, WildlifeRoute[]> WildlifeMaps;
        internal byte[] WildlifeBytes;
        internal Wildlife.Model[] WildlifeModels;

        internal void ReadWildlife(JObject data, Func<string, int, byte[]> read)
        {
            WildlifeBytes = read("Wildlife.bytes", 208 * 1024);
            WildlifeModels = Wildlife.ReadModels(WildlifeBytes);
            WildlifeMaps = new();
            foreach (var pair in data)
            {
                if (pair.Value is not JArray items || items.Count is < 1 or > Wildlife.Capacity)
                {
                    throw new InvalidDataException("飞羽游鳞场景内的动物数量越界");
                }
                var routes = new WildlifeRoute[items.Count];
                for (int i = 0; i < routes.Length; i++)
                {
                    routes[i] = new WildlifeRoute(items[i]);
                    if (WildlifeModels[(int)routes[i].Kind].Vertices == 0)
                    {
                        throw new InvalidDataException("缺少动态物体模型");
                    }
                }
                WildlifeMaps.Add(pair.Key, routes);
            }
            accepts = info => WildlifeMaps.ContainsKey(ScenePack.VisualKey(info));
        }
    }

    // Archive order. The first five slots are also used by the original pack.
    internal enum WildlifeSpecies
    {
        Swallow,
        Amber,
        Azure,
        Koi,
        Gold,
        Magpie,
        Gull,
        Crane,
        Kite,
        Crucian,
        Minnow,
        BlackCarp,
        White,
        Swallowtail,
        Ringlet,
        Sparrow,
        Dove,
        Egret,
        Sulphur,
        Emperor,
        Tiger,
        Bitterling,
        GrassCarp,
        Barbel,
        Count
    }

    // Per-scene clocks. Route data is shared by the pack and must remain immutable.
    internal sealed class FlowerVisit
    {
        private readonly float _leg;
        private readonly int _count;
        private bool _first = true;
        private float _start;
        private bool _returning;
        private float _elapsed;
        private float _flight;
        private float _rest;
        internal int Offset;
        internal int Direction = 1;
        internal int NextDirection = 1;
        internal float Variation;

        internal FlowerVisit(WildlifeRoute route)
        {
            _count = route.Path.Length;
            _leg = route.Duration / _count;
            _flight = _leg * .64f;
            _rest = _leg - _flight;
            _start = Mathf.Repeat(route.Phase * _count, 1);
            _elapsed = _start * _leg;
        }

        internal void IncludeCompanion(WildlifeRoute route)
        {
            // Wait for the later arrival before advancing the shared flower pair.
            _start = Mathf.Min(_start, Mathf.Repeat(route.Phase * _count, 1));
            _elapsed = _start * _leg;
        }

        internal void Advance(float dt, System.Random random)
        {
            _elapsed += dt;
            while (_elapsed >= _flight + _rest)
            {
                _elapsed -= _flight + _rest;
                _first = false;
                Offset = (Offset + Direction + _count) % _count;
                Direction = NextDirection;
                // A return traverses the previous edge backwards, never a new chord.
                // Continue past the next flower before allowing another reversal.
                _returning = !_returning && random.Next(4) == 0;
                NextDirection = _returning ? -Direction : Direction;
                Variation = 2 * (float)random.NextDouble() - 1;
                _flight = _leg * (.51f + .20f * (float)random.NextDouble());
                _rest = .55f + 1.35f * (float)random.NextDouble();
                if (random.Next(5) == 0)
                {
                    _rest += 1.4f;
                }
            }
        }

        internal float Flight(float start, float seed)
        {
            // Paired butterflies share a clock but take off slightly apart.
            if (_first)
            {
                return Mathf.Clamp01((_elapsed + (start - _start) * _leg) / _flight);
            }
            float stagger = Mathf.Min(.35f * _flight, .12f * (1 + Mathf.Sin(seed)));
            return Mathf.InverseLerp(stagger, _flight, _elapsed);
        }

        internal float Turn => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(_flight + Mathf.Max(0, _rest - .5f), _flight + _rest, _elapsed));
    }

    internal sealed class FishPace
    {
        private float _remaining;
        private float _target = 1;
        private float _speed = 1;
        private float _lane;
        internal float Drift;
        private int _cruises;
        internal double Travel;

        internal bool Cruising => _speed > .1f;

        internal void Advance(float dt, System.Random random)
        {
            while (dt > 0)
            {
                if (_remaining <= 0)
                {
                    if (_cruises > 0 && (_cruises >= 3 || random.Next(2) == 0))
                    {
                        _target = 0;
                        _remaining = _speed * .8f + .7f + 1.5f * (float)random.NextDouble();
                        _cruises = 0;
                    }
                    else
                    {
                        _lane = 2 * (float)random.NextDouble() - 1;
                        _target = .72f + .64f * (float)random.NextDouble();
                        _remaining = 2.8f + 2.6f * (float)random.NextDouble();
                        _cruises++;
                    }
                }

                // Integrate the ramp exactly, including a frame that crosses its end.
                float step = Mathf.Min(dt, _remaining);
                float ramp = Mathf.Min(step, Mathf.Abs(_target - _speed) * .8f);
                float speed = Mathf.MoveTowards(_speed, _target, step * 1.25f);
                float distance = (_speed + speed) * .5f * ramp + speed * (step - ramp);
                Travel += distance;
                Drift = Mathf.MoveTowards(Drift, _lane, distance);
                _speed = speed;
                _remaining -= step;
                dt -= step;
            }
        }
    }

    internal sealed class WildlifeRoute
    {
        internal readonly WildlifeSpecies Kind;
        internal readonly bool Fish;
        internal readonly bool Butterfly;
        private readonly float _rate;
        internal readonly float Duration;
        internal readonly float Phase;
        internal readonly float Scale;
        internal readonly Vector3[] Path;
        internal readonly Bounds Area;

        internal WildlifeRoute(JToken value)
        {
            if (value is not JArray row || row.Count < 5 || row[0].Type != JTokenType.String)
            {
                throw new InvalidDataException("路径参数缺失");
            }
            Kind = (string)row[0] switch
            {
                "swallow" => WildlifeSpecies.Swallow,
                "amber" => WildlifeSpecies.Amber,
                "azure" => WildlifeSpecies.Azure,
                "koi" => WildlifeSpecies.Koi,
                "gold" => WildlifeSpecies.Gold,
                "magpie" => WildlifeSpecies.Magpie,
                "gull" => WildlifeSpecies.Gull,
                "crane" => WildlifeSpecies.Crane,
                "kite" => WildlifeSpecies.Kite,
                "crucian" => WildlifeSpecies.Crucian,
                "minnow" => WildlifeSpecies.Minnow,
                "blackcarp" => WildlifeSpecies.BlackCarp,
                "white" => WildlifeSpecies.White,
                "swallowtail" => WildlifeSpecies.Swallowtail,
                "ringlet" => WildlifeSpecies.Ringlet,
                "sparrow" => WildlifeSpecies.Sparrow,
                "dove" => WildlifeSpecies.Dove,
                "egret" => WildlifeSpecies.Egret,
                "sulphur" => WildlifeSpecies.Sulphur,
                "emperor" => WildlifeSpecies.Emperor,
                "tiger" => WildlifeSpecies.Tiger,
                "bitterling" => WildlifeSpecies.Bitterling,
                "grasscarp" => WildlifeSpecies.GrassCarp,
                "barbel" => WildlifeSpecies.Barbel,
                _ => throw new InvalidDataException("未知的动态物体")
            };
            Fish = Kind is WildlifeSpecies.Koi or WildlifeSpecies.Gold or WildlifeSpecies.Crucian
                or WildlifeSpecies.Minnow or WildlifeSpecies.BlackCarp or WildlifeSpecies.Bitterling or WildlifeSpecies.GrassCarp or WildlifeSpecies.Barbel;
            Butterfly = Kind is WildlifeSpecies.Amber or WildlifeSpecies.Azure
                or WildlifeSpecies.White or WildlifeSpecies.Swallowtail or WildlifeSpecies.Ringlet
                or WildlifeSpecies.Sulphur or WildlifeSpecies.Emperor or WildlifeSpecies.Tiger;
            // Angular frequency in radians per second for the wings or tail.
            _rate = Kind switch
            {
                WildlifeSpecies.White => 35,
                WildlifeSpecies.Swallowtail => 24,
                WildlifeSpecies.Ringlet => 28,
                WildlifeSpecies.Amber or WildlifeSpecies.Azure => 32,
                WildlifeSpecies.Swallow => 25,
                WildlifeSpecies.Magpie => 30,
                WildlifeSpecies.Gull => 15,
                WildlifeSpecies.Crane => 10,
                WildlifeSpecies.Kite => 12,
                WildlifeSpecies.Crucian => 7.8f,
                WildlifeSpecies.Minnow => 10.4f,
                WildlifeSpecies.BlackCarp => 5.1f,
                WildlifeSpecies.Sparrow => 34,
                WildlifeSpecies.Dove => 22,
                WildlifeSpecies.Egret => 12,
                WildlifeSpecies.Sulphur => 37,
                WildlifeSpecies.Emperor => 27,
                WildlifeSpecies.Tiger => 23,
                WildlifeSpecies.Bitterling => 11.8f,
                WildlifeSpecies.GrassCarp => 5.6f,
                WildlifeSpecies.Barbel => 8.8f,
                _ => 6.6f
            };
            Duration = Number(row[1], 2, 180);
            Phase = Number(row[2], 0, 1);
            Scale = Number(row[3], .12f, 2);
            if (row.Count is < 8 or > 36)
            {
                throw new InvalidDataException("路径节点数无效");
            }
            Path = new Vector3[row.Count - 4];
            for (int i = 0; i < Path.Length; i++)
            {
                if (row[i + 4] is not JArray point || point.Count != 3)
                {
                    throw new InvalidDataException("路径坐标缺失");
                }
                Path[i] = new Vector3(Number(point[0]), Number(point[1]), Number(point[2]));
            }
            var bounds = new Bounds(Path[0], Vector3.zero);
            var previous = Path[Path.Length - 1];
            foreach (var point in Path)
            {
                if (Fish && point.y != Path[0].y)
                {
                    throw new InvalidDataException("同一条游鱼路线必须使用相同水位");
                }
                if (Butterfly && point.x == previous.x && point.z == previous.z)
                {
                    throw new InvalidDataException("相邻花位的平面坐标必须不同");
                }
                previous = point;
                bounds.Encapsulate(point);
            }
            // A cubic segment may extend past its two endpoints.
            bounds.Expand(bounds.size * .25f + Vector3.one * 6);
            Area = bounds;
        }

        private static float Number(JToken token, float low = -2048, float high = 2048)
        {
            if (token.Type is JTokenType.Float or JTokenType.Integer && (float)token >= low && (float)token <= high)
            {
                return (float)token;
            }
            throw new InvalidDataException("路径参数越界");
        }

        // Periodic Catmull-Rom. The previous and next points straddle the seam.
        internal Vector3 Sample(double t)
        {
            int n = Path.Length;
            // Reduce to one lap before converting to single precision.
            float step = (float)((t - Math.Floor(t)) * n);
            int i = Mathf.FloorToInt(step);
            float u = step - i;
            var a = Path[(i + n - 1) % n];
            var b = Path[i % n];
            var c = Path[(i + 1) % n];
            var d = Path[(i + 2) % n];
            return b + .5f * u * (c - a + u * (2 * a - 5 * b + 4 * c - d + u * (3 * (b - c) + d - a)));
        }

        internal bool Follows(WildlifeRoute leader)
        {
            if (leader == null || leader.Kind != Kind || leader.Duration != Duration || leader.Path.Length != Path.Length)
            {
                return false;
            }
            // Formation offsets in the authored paths stay within 2.21 units.
            for (int i = 0; i < Path.Length; i++)
            {
                if ((leader.Path[i] - Path[i]).sqrMagnitude > 9)
                {
                    return false;
                }
            }
            return true;
        }

        private static float Pulse(double time, int index, float phase)
        {
            return (float)Math.Sin(time * .86 + (index * 2.73f + phase * 17));
        }

        internal Vector3 BirdPosition(double time, int index)
        {
            var position = Sample(time / Duration + Phase);
            position.y += .19f * Pulse(time, index, Phase);
            return position;
        }

        internal void Pose(double time, int index, FlowerVisit visit, FishPace pace, out Vector3 position, out Vector3 heading, out float bank, out float motion, out float fold)
        {
            float seed = index * 2.73f + Phase * 17;
            double t = time / Duration + Phase;
            bank = 0;
            fold = 0;
            if (Butterfly)
            {
                float start = Phase * Path.Length;
                int initial = Mathf.FloorToInt(start);
                int i = (initial + visit.Offset) % Path.Length;
                int j = (i + visit.Direction + Path.Length) % Path.Length;
                float variation = visit.Variation;
                float fly = visit.Flight(start - initial, seed);
                float lift = Mathf.Sin(Mathf.PI * fly);
                var a = Path[i];
                var b = Path[j];
                var side = Vector3.Cross(Vector3.up, b - a).normalized;
                position = Vector3.Lerp(a, b, Mathf.SmoothStep(0, 1, fly));
                position += lift * (Vector3.up * (.51f + .13f * variation + .085f * Mathf.Sin(17 * fly))
                    + side * (.14f * Mathf.Sin(8 * fly + seed) + .08f * variation));
                // Reuse the unit side vector so the takeoff pitch is independent of flower spacing.
                heading = Vector3.Cross(side, Vector3.up);
                float turn = visit.Turn;
                if (turn > 0)
                {
                    var next = Path[(j + visit.NextDirection + Path.Length) % Path.Length] - b;
                    next.y = 0;
                    float yaw = Vector3.SignedAngle(heading, next, Vector3.up);
                    heading = Quaternion.AngleAxis(yaw * turn, Vector3.up) * heading;
                }
                heading.y = .24f * lift * Mathf.Cos(fly * Mathf.PI);
                bank = 18 * lift * Mathf.Sin(fly * 9 + seed);
                float opened = .46f + .81f * (float)Math.Sin(time * (_rate + index * .57f) + seed);
                motion = Mathf.Lerp(.94f + .24f * (float)Math.Sin(time * 3 + seed), opened, Mathf.Clamp01(lift * 4));
                return;
            }
            if (Fish)
            {
                // Shoal members keep their phase spacing. Only the small side drift
                // and depth continue when progress along the curve is zero.
                t = pace.Travel / Duration + Phase + .006f * Math.Sin(pace.Travel * .86 + seed);
            }
            position = Sample(t);
            var before = Sample(t - .004f);
            var after = Sample(t + .004f);
            heading = after - before;
            if (Fish)
            {
                float pulse = Pulse(time, index, Phase);
                // Path points lie on the surface. Keep the backs below it.
                position.y -= .31f + .085f * pulse;
                position += Vector3.Cross(Vector3.up, heading).normalized * (.23f * Mathf.Sin(seed) + .045f * pulse + .035f * pace.Drift);
                double tailTime = .79 * pace.Travel + .21 * time;
                motion = (float)((tailTime * _rate + .62 * pulse + seed) % (2 * Math.PI));
            }
            else
            {
                // Roll follows the horizontal bend. Climbing and bobbing must
                // not turn a straight segment into an abrupt left/right bank.
                var incoming = position - before;
                var outgoing = after - position;
                float cross = incoming.z * outgoing.x - incoming.x * outgoing.z;
                float dot = incoming.x * outgoing.x + incoming.z * outgoing.z;
                float turn = Mathf.Atan2(cross, dot) * Mathf.Rad2Deg;
                position.y += .19f * Pulse(time, index, Phase);
                bool soaring = Kind is WildlifeSpecies.Kite or WildlifeSpecies.Gull or WildlifeSpecies.Crane or WildlifeSpecies.Egret;
                float limit = soaring ? 32 : 48;
                bank = Mathf.Clamp(-turn * 4.5f, -limit, limit);
                // Longer glides for broad wings. A crane beats slowly and regularly.
                float angle = (float)((time * _rate + seed) % (2 * Math.PI));
                float beat = Mathf.Sin(angle);
                // Feather tips trail the wrist during recovery, then open on the downstroke.
                fold = Mathf.Max(0, Mathf.Cos(angle));
                if (Kind is WildlifeSpecies.Crane or WildlifeSpecies.Egret)
                {
                    motion = .11f + .55f * beat;
                    return;
                }
                float cycle = soaring ? 1.18f : 2.4f;
                float duty = Kind == WildlifeSpecies.Kite ? -.93f : soaring ? -.36f : .56f;
                float flap = Mathf.SmoothStep(0, 1, Mathf.Clamp01(duty + 1.6f * (float)Math.Sin(time * cycle + seed)));
                fold *= flap;
                motion = .085f + flap * (.14f + (soaring ? .47f : .64f) * beat);
            }
        }
    }

    // One static mesh per render queue. Only the per-animal pose changes each frame.
    internal sealed class Wildlife : MonoBehaviour
    {
        internal const int Capacity = 16;
        private static readonly int Origins = Shader.PropertyToID("_LifeOrigin");
        private static readonly int Rights = Shader.PropertyToID("_LifeRight");
        private static readonly int Forwards = Shader.PropertyToID("_LifeForward");
        private readonly Vector4[] _origin = new Vector4[Capacity];
        private readonly Vector4[] _right = new Vector4[Capacity];
        private readonly Vector4[] _forward = new Vector4[Capacity];
        private static readonly int Ripples = Shader.PropertyToID("_LifeRipple");
        private readonly Vector4[] _ripples = new Vector4[Capacity];
        private MaterialPropertyBlock _block;
        private bool _night;
        private int _rippleSlot = -1;
        private WildlifeRoute[] _routes;
        private MeshRenderer _animals;
        private MeshRenderer _water;
        private GameStateManager _state;
        private PostProcessManager _weather;
        private UnityEngine.Camera _camera;
        private int _lastFrame = -1;
        private bool _hasBirds;
        private Flock[] _flocks;
        private FlowerVisit[] _visits;
        private FishPace[] _schools;
        private static readonly System.Random MovementRandom = new();
        private double _time;
        private float _flying;
        private float _visible;

        private bool Playing => _state == null || _state.GetCurrentState() is GameState.Gameplay or GameState.Debug;

        private bool CanFly => !_night && (_weather == null || (!_weather.IsRainActive && !_weather.IsSnowActive));

        private static bool IsBird(WildlifeSpecies species)
        {
            return species is WildlifeSpecies.Swallow or WildlifeSpecies.Magpie or WildlifeSpecies.Gull
                or WildlifeSpecies.Crane or WildlifeSpecies.Kite or WildlifeSpecies.Sparrow or WildlifeSpecies.Dove or WildlifeSpecies.Egret;
        }

        internal readonly struct Model
        {
            internal readonly int Offset;
            internal readonly int Vertices;
            internal readonly int Indices;
            internal readonly bool Indexed;
            internal readonly bool Feathered;
            internal readonly bool Compact;

            internal Model(BinaryReader input, WildlifeSpecies species, bool indexed)
            {
                Indexed = indexed;
                Feathered = indexed && IsBird(species);
                Compact = Feathered || species >= WildlifeSpecies.White;
                Vertices = indexed ? input.ReadUInt16() : input.ReadInt32();
                Indices = indexed ? input.ReadUInt16() : Vertices;
                Offset = (int)input.BaseStream.Position;
                if (Vertices is < 3 or > 2046 || Indices is < 3 or > 6144 || Indices % 3 != 0)
                {
                    throw new InvalidDataException("动态物体模型尺寸错误");
                }
            }
        }

        // Validate the entire archive before a rule can participate in scene loading.
        // Retain just the directory and the packed bytes, not a second vertex cache.
        internal static Model[] ReadModels(byte[] data)
        {
            var models = new Model[(int)WildlifeSpecies.Count];
            using var input = new BinaryReader(new MemoryStream(data, false));
            try
            {
                bool indexed = input.ReadUInt32() == 0x32464C56; // VLF2
                if (!indexed)
                {
                    input.BaseStream.Position = 0;
                }
                for (int k = 0; k < models.Length; k++)
                {
                    var species = (WildlifeSpecies)k;
                    if (input.BaseStream.Position == data.Length &&
                        (indexed ? species is WildlifeSpecies.White or WildlifeSpecies.Sparrow : species == WildlifeSpecies.Magpie))
                    {
                        break;
                    }
                    models[k] = new Model(input, species, indexed);
                    Geometry.Read(input, models[k]);
                }
            }
            catch (EndOfStreamException e)
            {
                throw new InvalidDataException("动态物体模型数据不完整", e);
            }
            if (input.BaseStream.Position != data.Length)
            {
                throw new InvalidDataException("动态物体模型长度错误");
            }
            return models;
        }

        internal void Prepare(SceneDetailLayer layer, ScenePackRule rule, string key, bool night, UnityEngine.Camera camera, bool preview = false)
        {
            _camera = camera;
            _block = new MaterialPropertyBlock();
            _state = preview ? null : ServiceLocator.GetExisting<GameStateManager>();
            _weather = preview ? null : ServiceLocator.GetExisting<PostProcessManager>();
            _routes = rule.WildlifeMaps[key];
            _night = night;
            _visible = Playing ? 1 : 0;
            _flying = CanFly ? 1 : 0;
            var models = rule.WildlifeModels;
            var solid = new Geometry(_routes, models, false, night);
            var effects = new Geometry(_routes, models, true, night);
            using var input = new BinaryReader(new MemoryStream(rule.WildlifeBytes, false));
            for (int i = 0; i < _routes.Length; i++)
            {
                var route = _routes[i];
                if (!route.Fish && night)
                {
                    continue;
                }
                // Decode only active models directly into their render batch.
                var batch = route.Fish ? effects : solid;
                var prior = i > 0 ? _routes[i - 1] : null;
                if (route.Butterfly)
                {
                    _visits ??= new FlowerVisit[_routes.Length];
                    bool paired = prior != null && prior.Butterfly && prior.Duration == route.Duration
                        && prior.Path.Length == route.Path.Length && (prior.Path[0] - route.Path[0]).sqrMagnitude < .04f;
                    _visits[i] = paired ? _visits[i - 1] : new FlowerVisit(route);
                    if (paired)
                    {
                        _visits[i].IncludeCompanion(route);
                    }
                }
                if (route.Fish)
                {
                    _schools ??= new FishPace[_routes.Length];
                    bool paired = prior != null && prior.Fish && prior.Duration == route.Duration
                        && (prior.Path[0] - route.Path[0]).sqrMagnitude < 1;
                    _schools[i] = paired ? _schools[i - 1] : new FishPace();
                }
                if (IsBird(route.Kind))
                {
                    _hasBirds = true;
                    _flocks ??= new Flock[_routes.Length];
                    // Companions occupy adjacent slots with the same species and lap time.
                    _flocks[i] = route.Follows(prior)
                        ? _flocks[i - 1] : new Flock(route.Kind);
                }
                var model = models[(int)route.Kind];
                input.BaseStream.Position = model.Offset;
                Geometry.Read(input, model, batch, i, route);
                if (route.Fish && _rippleSlot < 0)
                {
                    _rippleSlot = i;
                    _ripples[i].w = -1;
                    effects.Ripple(i);
                }
            }
            _animals = solid.Build(layer, _routes, false);
            _water = effects.Build(layer, _routes, true);
            if (_animals == null && _water == null)
            {
                enabled = false;
                return;
            }
            Refresh(0);
        }

        private void OnEnable()
        {
            if (_routes != null)
            {
                // The game state and weather may have changed while details were suspended.
                _visible = Playing ? 1 : 0;
                _flying = CanFly ? 1 : 0;
                Refresh(0);
            }
            RenderPipelineManager.beginCameraRendering += BeforeCamera;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeforeCamera;
        }

        // Use the final follow pose, including camera springs and scripted adjustments.
        // Repeated renders in the same frame must not advance the routes twice.
        private void BeforeCamera(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (Rendering.WorldSnapshotRenderer.SceneCamera(camera) != _camera || _routes == null)
            {
                return;
            }
            int frame = Time.frameCount;
            // Don't catch up an entire background stall in one visible frame.
            Refresh(frame == _lastFrame || _state != null && GameTimeProvider.Instance.IsPaused ? 0 : Mathf.Min(.1f, Time.deltaTime));
            _lastFrame = frame;
        }

        private sealed class Flock
        {
            // Keep the cosmetic schedule independent of the game's random sequence.
            private static readonly System.Random Random = new();
            private readonly bool _soaring;
            private bool _seen;
            private float _clearTime;
            private double _resumeAt;
            private float _nearestEdge = float.PositiveInfinity;

            internal float Delay
            {
                get; private set;
            }

            internal bool Hidden
            {
                get; private set;
            }

            internal bool Seen => _seen;

            internal Flock(WildlifeSpecies species)
            {
                _soaring = species is WildlifeSpecies.Crane or WildlifeSpecies.Egret or WildlifeSpecies.Kite or WildlifeSpecies.Gull;
            }

            internal bool Resting(double time)
            {
                return time < _resumeAt;
            }

            internal void Observe(float edge)
            {
                _nearestEdge = Mathf.Min(_nearestEdge, edge);
            }

            internal void Advance(double time, float dt)
            {
                float edge = _nearestEdge;
                _nearestEdge = float.PositiveInfinity;
                // The guard band extends 12.5% of the image past each side, beyond
                // even the largest permitted wing span. Never switch inside it.
                if (Hidden)
                {
                    // A pan may have brought the departure point back into view.
                    // Trace the route invisibly until the entire flock is clear.
                    if (!Resting(time) && edge > 1.25f)
                    {
                        _resumeAt = 0;
                        Hidden = false;
                    }
                    return;
                }

                _seen |= edge <= 1;
                if (!_seen || edge <= 1.25f)
                {
                    _clearTime = 0;
                    return;
                }

                _clearTime += Mathf.Min(dt, .1f);
                if (_clearTime < .65f)
                {
                    return;
                }

                float pause = _soaring ? Random.Next(9, 23) : Random.Next(5, 14);
                Delay += pause;
                _resumeAt = time + pause;
                WaitForClearView();
            }

            internal void WaitForClearView()
            {
                // Weather can hide a flock before its first pass, even at scene time zero.
                // Keep any scheduled rest and its route offset intact.
                Hidden = true;
                _nearestEdge = float.PositiveInfinity;
                _seen = false;
                _clearTime = 0;
            }
        }

        private readonly struct BirdView
        {
            // Allow for bank, wrist flex, the extended bill and the longest tail.
            private const float ModelRadius = 1.5f;
            private readonly Vector4 _depth;
            private readonly Matrix4x4 _clip;
            private readonly float _sizeLimit;
            private readonly bool _orthographic;

            internal BirdView(UnityEngine.Camera camera)
            {
                var view = camera.worldToCameraMatrix;
                _depth = -view.GetRow(2);
                _orthographic = camera.orthographic;
                var projection = camera.projectionMatrix;
                _clip = projection * view;
                // Project a bounding sphere, allowing for perspective near screen edges.
                // Limit full span to 6.5% of width and 11% of height, whichever is tighter.
                _sizeLimit = Mathf.Min(ScaleLimit(projection.m00, .065f), ScaleLimit(projection.m11, .11f));
            }

            private static float ScaleLimit(float focal, float fraction)
            {
                return fraction / (ModelRadius * (Mathf.Sqrt(focal * focal + 1.5f) + fraction));
            }

            internal float ScreenExtent(Vector3 position)
            {
                Vector4 clip = _clip * new Vector4(position.x, position.y, position.z, 1);
                return clip.w > 0 ? Mathf.Max(Mathf.Abs(clip.x), Mathf.Abs(clip.y)) / clip.w : float.PositiveInfinity;
            }

            internal float Fit(Vector3 position, float eyeHeight, float scale)
            {
                float below = eyeHeight - position.y;
                float depth = _depth.x * position.x + _depth.y * position.y + _depth.z * position.z + _depth.w;
                // Keep the whole bird clear of the camera. Shrink along the original
                // trajectory so the model cannot be pushed through a roof or cliff.
                float heightWeight = Mathf.InverseLerp(4, 9, below);
                float depthWeight = Mathf.InverseLerp(13, 21, depth);
                float weight = Mathf.Min(heightWeight, depthWeight);
                float projected = _sizeLimit * (_orthographic ? 1 : Mathf.Max(0, depth));
                return Mathf.Min(scale, projected) * (weight * weight * (3 - 2 * weight));
            }
        }

        internal static bool RippleAge(double previous, double current, float phase, out float age)
        {
            const double period = 5.14;
            double offset = phase * 11;
            double cycle = Math.Floor((current + offset) / period);
            age = (float)(current + offset - cycle * period);
            return cycle != Math.Floor((previous + offset) / period);
        }

        private void Refresh(float dt)
        {
            _visible = Mathf.MoveTowards(_visible, Playing ? 1 : 0, 3 * dt);
            bool wasFlying = _flying > 0;
            _flying = Mathf.MoveTowards(_flying, CanFly ? 1 : 0, dt * 1.4f);
            // Check the initial weather and the end of a fade even behind a menu.
            if (_flying == 0 && _flocks != null && (wasFlying || dt == 0))
            {
                foreach (var flock in _flocks)
                {
                    if (flock != null && !flock.Hidden)
                    {
                        flock.WaitForClearView();
                    }
                }
            }
            if (_visible == 0)
            {
                SetBatches(false, false);
                return;
            }
            double previousTime = _time;
            _time += dt;
            bool animals = false;
            bool water = false;
            bool hasCamera = _camera != null;
            Vector3 eye = hasCamera ? _camera.GetViewPosition() : default;
            var view = _hasBirds && hasCamera ? new BirdView(_camera) : default;
            for (int i = 0; i < _routes.Length; i++)
            {
                var r = _routes[i];
                // Update the cheap shared clocks even when a route is culled. Only
                // visible creatures need full poses, turn angles and wing motion.
                var visit = _visits?[i];
                var pace = _schools?[i];
                if (dt > 0)
                {
                    if (visit != null && (i == 0 || visit != _visits[i - 1]))
                    {
                        visit.Advance(dt, MovementRandom);
                    }
                    if (pace != null && (i == 0 || pace != _schools[i - 1]))
                    {
                        pace.Advance(dt, MovementRandom);
                    }
                }
                var flock = _flocks?[i];
                double routeTime = flock == null ? _time : _time - flock.Delay;
                // The outdoor camera follows from 46 units away.
                float radius = r.Fish ? 80 : r.Butterfly ? 72 : 96;
                float distance = hasCamera ? r.Area.SqrDistance(eye) : 0;
                bool aquatic = r.Fish;
                bool culled = distance >= radius * radius || (!aquatic && _flying == 0);
                if (culled || (flock != null && flock.Hidden))
                {
                    // A zoom or rain can hide a bird that is still inside the frame.
                    // Trace the center both before and after the wait, never during it.
                    if (dt > 0 && flock != null && (flock.Seen || (flock.Hidden && _flying > 0)) && !flock.Resting(_time))
                    {
                        flock.Observe(view.ScreenExtent(r.BirdPosition(routeTime, i)));
                    }
                    _right[i].w = 0;
                    _ripples[i].w = -1;
                    continue;
                }
                r.Pose(routeTime, i, visit, pace, out var pos, out var forward, out float bank, out float motion, out float fold);
                float scale = r.Scale * _visible * (aquatic ? 1 : _flying);
                scale *= Mathf.Clamp01((radius * radius - distance) * (3 / (radius * radius)));
                if (flock != null)
                {
                    scale = view.Fit(pos, eye.y, scale);
                    if (dt > 0 && (scale > 0 || flock.Seen))
                    {
                        flock.Observe(view.ScreenExtent(pos));
                    }
                    if (scale <= 0)
                    {
                        _right[i].w = 0;
                        continue;
                    }
                }
                water |= aquatic;
                animals |= r.Butterfly;
                var rotation = forward.sqrMagnitude < .000001f ? Quaternion.identity :
                    Quaternion.LookRotation(forward) * Quaternion.AngleAxis(bank, Vector3.forward);
                var right = rotation * Vector3.right;
                forward = rotation * Vector3.forward;
                _origin[i] = new Vector4(pos.x, pos.y, pos.z, motion);
                _right[i] = new Vector4(right.x, right.y, right.z, scale);
                _forward[i] = new Vector4(forward.x, forward.y, forward.z, aquatic ? r.Path[0].y : fold);
                if (i == _rippleSlot)
                {
                    // A new ripple can start only on a real period boundary. Do not
                    // restore a half-grown ring after the water batch was culled.
                    ref var ripple = ref _ripples[i];
                    if (RippleAge(previousTime, _time, r.Phase, out float age))
                    {
                        var head = pos + forward * (.46f * scale);
                        ripple = new Vector4(head.x, r.Path[0].y + .025f, head.z, pace.Cruising ? age : -1);
                    }
                    else if (ripple.w >= 0)
                    {
                        ripple.w = age;
                    }
                }
            }
            if (_flocks != null)
            {
                for (int i = 0; i < _flocks.Length; i++)
                {
                    var flock = _flocks[i];
                    if (flock == null)
                    {
                        continue;
                    }
                    if (_flying > 0 && dt > 0 && (i == 0 || flock != _flocks[i - 1]))
                    {
                        flock.Advance(_time, dt);
                    }
                    if (flock.Hidden)
                    {
                        _right[i].w = 0;
                    }
                    animals |= _right[i].w > 0;
                }
            }
            SetBatches(animals, water);
            if (!animals && !water)
            {
                return;
            }
            _block.SetVectorArray(Origins, _origin);
            _block.SetVectorArray(Rights, _right);
            _block.SetVectorArray(Forwards, _forward);
            if (animals)
            {
                _animals.SetPropertyBlock(_block);
            }
            if (water)
            {
                _block.SetVectorArray(Ripples, _ripples);
                _water.SetPropertyBlock(_block);
            }
        }

        private void SetBatches(bool animals, bool water)
        {
            if (_animals != null && _animals.enabled != animals)
            {
                _animals.enabled = animals;
            }
            if (_water != null && _water.enabled != water)
            {
                _water.enabled = water;
            }
        }

        private sealed class Geometry
        {
            private readonly List<Vector3> _vertices;
            // Color32.a stores a four-bit slot and a vertex kind. The two
            // shaders decode these tags without a separate UV stream.
            private const int LegacyWing = 1;
            private const int ButterflyWing = 2;
            private const int BirdBody = 3;
            private const int BirdWing = 4;
            private const int RippleVertex = 1;
            private readonly List<Color32> _colors;
            private readonly List<int> _indices;
            private readonly List<Vector3> _normals;

            internal Geometry(WildlifeRoute[] routes, Model[] models, bool water, bool night)
            {
                int vertices = 0;
                int indices = 0;
                bool normals = false;
                foreach (var route in routes)
                {
                    if (route.Fish != water || (night && !water))
                    {
                        continue;
                    }
                    var model = models[(int)route.Kind];
                    vertices += model.Vertices;
                    indices += model.Indices;
                    normals |= model.Feathered;
                }
                if (water && vertices > 0)
                {
                    // One ripple quad per scene.
                    vertices += 6;
                    indices += 6;
                }
                _vertices = new List<Vector3>(vertices);
                _colors = new List<Color32>(vertices);
                _indices = new List<int>(indices);
                _normals = normals ? new List<Vector3>(vertices) : null;
            }

            // A null destination checks the same format without allocating a mesh.
            internal static void Read(BinaryReader input, Model model, Geometry batch = null, int slot = 0, WildlifeRoute route = null)
            {
                int body = model.Feathered ? BirdBody : 0;
                int wing = model.Feathered ? BirdWing : LegacyWing;
                if (route != null && (route.Fish || route.Butterfly))
                {
                    wing = route.Fish ? 0 : ButterflyWing;
                }
                int first = batch?._vertices.Count ?? 0;
                for (int i = 0; i < model.Vertices; i++)
                {
                    var v = model.Compact
                        ? new Vector3(input.ReadInt16(), input.ReadInt16(), input.ReadInt16()) / 8192f
                        : new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    if (!(v.sqrMagnitude <= 9))
                    {
                        throw new InvalidDataException("动态物体模型坐标无效");
                    }
                    var color = new Color32(input.ReadByte(), input.ReadByte(), input.ReadByte(), input.ReadByte());
                    if (model.Feathered)
                    {
                        var normal = new Vector3(input.ReadSByte(), input.ReadSByte(), input.ReadSByte()) / 127f;
                        if (normal.sqrMagnitude is < .97f or > 1.03f)
                        {
                            throw new InvalidDataException("飞鸟模型法线无效");
                        }
                        batch?._normals.Add(normal);
                    }
                    else
                    {
                        batch?._normals?.Add(Vector3.up);
                    }
                    color.a = (byte)(slot + Capacity * (color.a == 0 ? body : wing));
                    batch?.Vertex(v, color);
                }
                for (int i = 0; i < model.Indices; i++)
                {
                    int index = model.Indexed ? input.ReadUInt16() : i;
                    if (index >= model.Vertices)
                    {
                        throw new InvalidDataException("动态物体模型索引越界");
                    }
                    batch?._indices.Add(first + index);
                }
            }

            private void Vertex(Vector3 v, Color32 tint)
            {
                _vertices.Add(v);
                _colors.Add(tint);
            }

            internal void Ripple(int slot)
            {
                var tint = new Color32(255, 255, 255, (byte)(slot + Capacity * RippleVertex));
                foreach (int n in new[] { 0, 1, 2, 2, 1, 3 })
                {
                    _indices.Add(_vertices.Count);
                    Vertex(new Vector3((n & 1) * 2 - 1, (n >> 1) * 2 - 1, 0), tint);
                }
            }

            internal MeshRenderer Build(SceneDetailLayer layer, WildlifeRoute[] routes, bool water)
            {
                if (_vertices.Count == 0)
                {
                    return null;
                }
                string shader = water ? "WildlifeWater" : "WildlifeWings";
                var host = new GameObject(shader) { layer = layer.gameObject.layer };
                host.transform.SetParent(layer.transform, false);
                var mesh = layer.Own(new Mesh { name = shader });
                mesh.SetVertices(_vertices);
                mesh.SetColors(_colors);
                if (_normals != null)
                {
                    mesh.SetNormals(_normals);
                }
                mesh.SetTriangles(_indices, 0, calculateBounds: false);
                var bounds = new Bounds(host.transform.InverseTransformPoint(routes[_colors[0].a % Capacity].Path[0]), Vector3.zero);
                foreach (var route in routes)
                {
                    if (route.Fish != water)
                    {
                        continue;
                    }
                    foreach (var point in route.Path)
                    {
                        bounds.Encapsulate(host.transform.InverseTransformPoint(point));
                    }
                }
                bounds.Expand(bounds.size * .25f + Vector3.one * 6);
                mesh.bounds = bounds;
                mesh.UploadMeshData(true);
                host.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = host.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                renderer.sharedMaterial = layer.CreateMaterial(shader);
                return renderer;
            }
        }
    }
}

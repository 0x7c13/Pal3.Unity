// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Data;
    using Engine.Services;
    using Rendering.Native;
    using Settings;
    using UnityEngine;

    // One simulation serves both clocks: real frame time in game, and fixed
    // steps for editor playback/seeking. Rendering never advances the clock.
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "Pal3.Game.Effect.Original", "Pal3.Game", "OriginalEffectPlayer")]
    [DefaultExecutionOrder(WorldEffectStrokes.AfterCamera)]
    public sealed class EffectPlayer : MonoBehaviour, IDisposable
    {
        public const float FixedStep = 0.02f;
        private readonly List<EffectNode> _nodes = new();
        private EffectResources _resources;
        private EffectOverrides _overrides;
        private int _groupId;
        private int? _abilityId;
        private ModernPresentation _presentation;
        private MaterialPropertyBlock _strokeProperties;
        private float? _impactSeconds;
        private bool _area;
        private EffectQuality _quality;
        private bool _hasInitialNodes;
        private ArraySegment<Vector3> _targetOffsets;
        private double _time;
        private uint _seed;
        private uint _spawnSequence;
        private float _accumulator;
        private Action<string> _sound;
        private IBattleEffectContext _battleContext;
        private GameBoxNativeLighting _nativeLighting;
        private bool _disposed, _suppressEvents;
        private float _lastRepeat;
        private double _clockOrigin, _timeControlElapsed, _fallbackElapsed, _battleAbsoluteTime = double.NaN;
        private int _pendingNode = -1, _pendingNodeCount;
        private float _pendingDelta;
        private bool _pendingAlive;

        public float Time => (float)_time;

        private float PresentationTime => Mathf.Max(0f, (float)(_time - _clockOrigin));

        // This never contributes to IsAlive or HasBlockingEffects.
        internal bool HasVisualTail => _presentation != null && PresentationTime < _presentation.VisualEnd;

        internal bool HasModernVisuals => _presentation != null;

        internal bool FollowsTargets => _presentation?.FollowsTargets == true;

        internal bool AnchorToReceiver
        {
            get; set;
        }

        internal bool DrawSharedImpact { get; set; } = true;

        internal Vector3[] TargetBuffer => _targetOffsets.Array;

        internal void SetTargetOffsets(Vector3[] offsets, int count)
        {
            _targetOffsets = new ArraySegment<Vector3>(offsets, 0, count);
            _presentation?.SetTargets(_targetOffsets.AsSpan(), AnchorToReceiver);
        }

        public bool AutoAdvance { get; set; } = true;

        internal Func<bool> SuspendAutoAdvance
        {
            get; set;
        }

        private bool IsAutoAdvanceSuspended => SuspendAutoAdvance?.Invoke() == true;

        public bool Paused
        {
            get; set;
        }

        public float Speed { get; set; } = 1;

        public bool Loop
        {
            get; set;
        }

        public bool DestroyOnComplete
        {
            get; set;
        }

        public float RepeatInterval
        {
            get; set;
        }

        // Callback groups share this list. A future task (including a delayed
        // particle emitter) must still hold the stage.
        internal bool HasBlockingEffects => _nodes.Exists(node => node is not ParticleNode { OnlyResidualParticles: true });

        public int NodeCount => _nodes.Count;

        public int QuadCount
        {
            get; private set;
        }

        public bool IsAlive
        {
            get; private set;
        }

        public string Error
        {
            get; private set;
        }

        public void Initialize(EffectResources resources, int groupId, uint seed = 1,
            EffectOverrides overrides = null, Action<string> sound = null, IBattleEffectContext battleContext = null, double clockOrigin = 0,
            GameBoxNativeLighting nativeLighting = null, float? impactSeconds = null, bool area = false,
            EffectQuality? quality = null, int? abilityId = null)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(EffectPlayer));
            if (overrides != null && overrides.Version != 1)
                throw new NotSupportedException($"Unknown original effect override version {overrides.Version}");
            _resources = resources;
            _groupId = groupId;
            _abilityId = abilityId;
            _seed = seed == 0 ? 1 : seed;
            _overrides = overrides;
            _sound = sound;
            _battleContext = battleContext;
            _nativeLighting = nativeLighting;
            _clockOrigin = clockOrigin;
            _impactSeconds = impactSeconds;
            _targetOffsets = default;
            _area = area;
            // Rebuilding a looping or scrubbed effect must retain its initial quality.
            _quality = quality ?? ModernEffects.Quality;
            ResetSimulation();
        }

        private void ResetSimulation(bool resetRandom = true)
        {
            ClearNodes();
            _pendingNode = -1;
            _time = _clockOrigin;
            _battleAbsoluteTime = double.NaN;
            _timeControlElapsed = _fallbackElapsed = 0;
            _accumulator = 0;
            _lastRepeat = Time;
            Error = null;
            if (resetRandom)
                _spawnSequence = 0;
            try
            {
                if (_quality != EffectQuality.Original && (uint)_groupId < _resources.Definitions.Groups.Length &&
                    TryGetGroupDuration(_groupId, out float duration) && _resources.GetModernMaterial() is { } material)
                {
                    _presentation = new ModernPresentation(gameObject, material, _groupId, _resources.GameVariant == "PAL3A",
                        _seed, _battleContext != null, _impactSeconds, _area, duration, _quality, abilityId: _abilityId);
                    if (_targetOffsets.Array != null)
                        _presentation.SetTargets(_targetOffsets.AsSpan(), AnchorToReceiver);
                }
                AddGroup(_groupId, Vector3.zero);
                _hasInitialNodes = _nodes.Count > 0;
                IsAlive = _hasInitialNodes;
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                ClearNodes();
                IsAlive = false;
            }
        }

        internal bool TryGetGroupDuration(int groupId, out float duration)
        {
            var objects = _resources.Definitions.Groups[groupId].Objects;
            // A deliberately empty group can still own a visual tail. Hiding every
            // object in the editor, however, must also hide the replacement.
            bool visible = objects.Length == 0;
            duration = 0;
            for (int i = 0; i < objects.Length; i++)
            {
                var edit = _overrides?.Find(groupId, i);
                if (edit?.Hidden == true)
                    continue;

                visible = true;
                foreach (var task in edit?.Tasks ?? objects[i].Tasks)
                {
                    if (task is { IsValid: true })
                        duration = Mathf.Max(duration, Mathf.Max(0, task.StartTime) + task.Duration);
                }
            }
            return visible;
        }

        internal void AddGroup(int groupId, Vector3 position)
        {
            if (groupId < 0 || groupId >= _resources.Definitions.Groups.Length)
                throw new ArgumentOutOfRangeException(nameof(groupId));
            EffectGroup group = _resources.Definitions.Groups[groupId];
            // Both PAL3 transformation groups stack three floor discs and
            // eight rising particle emitters on the same actor.
            bool transformation = groupId is 255 or 468 && _battleContext == null && _resources.GameVariant == "PAL3";
            for (int i = 0; i < group.Objects.Length; i++)
            {
                EffectGroupObject obj = group.Objects[i];
                _resources.Definitions.TryGetType(obj.TypeCrc, out EffectDefinition d);
                EffectTask[] tasks = obj.Tasks;
                if (!EffectOverrides.Resolve(_overrides, groupId, i, ref d, ref tasks))
                    continue;
                if (_nodes.Count >= 2048)
                    throw new InvalidOperationException("Original effect object limit (2048) reached");
                var root = new GameObject($"{groupId}:{i} {d.TypeName}") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
                EffectNode node = null;
                try
                {
                    root.transform.SetParent(transform, false);
                    string kind = EffectClass.Name(d.ClassNameCrc);
                    uint seed = _seed + _spawnSequence++ * 7919 + (uint)(groupId * 104729 + i);
                    node = kind switch
                    {
                        "action" or "camera" or "quake" or "bink" or "time" when _battleContext != null => new BattleControlNode(root, d, tasks, position, Time, _battleContext, kind, _resources.GameVariant == "PAL3A"),
                        "callback" or "audio" => new ControlEffectNode(root, d, tasks, position, Time, this, kind, groupId),
                        "quad" => new QuadNode(root, d, tasks, position, Time, _resources, _battleContext != null, transformation ? .65f : 1f),
                        "S-Particle" => new SparNode(root, d, tasks, position, Time, _resources, seed),
                        "particle" => new ParticleNode(root, d, tasks, position, Time, _resources, seed, _overrides,
                            transformation: transformation, battleContext: _battleContext != null),
                        "cylinder" or "grid" => new GeometryNode(root, d, tasks, position, Time, _resources, kind, _battleContext != null),
                        "meteor" or "shock" => new TrailNode(root, d, tasks, position, Time, _resources, kind, seed, _battleContext != null, _battleContext == null ? null : _battleContext.NextEffectRandom),
                        "model" => new ModelNode(root, d, tasks, position, Time, _resources, _nativeLighting),
                        "explosive" => new ExplosiveNode(root, d, tasks, position, Time, _resources, seed, _battleContext != null, _battleContext == null ? null : _battleContext.NextEffectRandom),
                        _ => throw new NotSupportedException($"Original effect class {kind}: {d.TypeName}"),
                    };
                    if (_battleContext != null)
                        node.UseNativeClockComparisons();
                    node.StrokeId = (int)_spawnSequence;
                    if (node is not (BattleControlNode or ControlEffectNode))
                    {
                        // Hidden native tasks still advance, but need no combat
                        // phase component or private copies of their materials.
                        if (_presentation is { ReplacesOriginal: true })
                        {
                            node.SuppressVisuals();
                        }
                        else
                        {
                            // Fixed battle renderers share queued materials. Models can swap
                            // materials during playback and still need phase tracking.
                            bool direct = _battleContext != null && _resources.BattleMaterials && node is not ModelNode;
                            if (_battleContext != null && !direct)
                                node.SetRenderOrder(GameBoxBattleRenderOrder.Effect(_resources.GameVariant == "PAL3A", node is ModelNode));
                            float weight = node is ModelNode ? 1f : _presentation?.OriginalWeight ?? 1f;
                            if (direct || weight < 1f)
                                node.ConfigureVisuals(direct, weight, weight < 1f ? _strokeProperties ??= new MaterialPropertyBlock() : null);
                        }
                    }
                    _nodes.Add(node);
                }
                catch
                {
                    if (node == null)
                        EffectResources.Destroy(root);
                    else
                        node.Dispose();
                    throw;
                }
            }
        }

        internal void Sound(string name)
        {
            if (!_suppressEvents)
                _sound?.Invoke(name);
        }

        public void Advance(float delta)
        {
            float elapsed = ScaledDelta(delta);
            if (elapsed <= 0)
                return;
            _accumulator += elapsed;
            while (_accumulator + 0.000001f >= FixedStep)
            {
                _accumulator -= FixedStep;
                if (!SimulateStep(FixedStep))
                    break;
            }
        }

        // Battle managers receive the float projection of the system's double
        // clock. Keep the scene viewer's delta-driven API independent.
        public void AdvanceTo(double managerTime, double absoluteTime = double.NaN)
        {
            if (_disposed || Paused || Error != null || _pendingNode >= 0 || !float.IsFinite((float)managerTime))
                return;
            float projected = (float)managerTime;
            float delta = projected - (float)_time;
            bool absoluteAdvanced = double.IsFinite(absoluteTime) &&
                (!double.IsFinite(_battleAbsoluteTime) || absoluteTime > _battleAbsoluteTime);
            if (delta < 0 || delta == 0 && !absoluteAdvanced)
                return;
            _time = projected;
            if (absoluteAdvanced)
            {
                // Account for fallback frames already counted since the last real sample,
                // then anchor the next external frame to this actual timestamp.
                double elapsed = double.IsFinite(_battleAbsoluteTime) ? absoluteTime - _battleAbsoluteTime : delta;
                double remaining = elapsed - _fallbackElapsed;
                _timeControlElapsed += remaining < -0.000001 ? delta : Math.Max(0, remaining);
                _battleAbsoluteTime = absoluteTime;
                _fallbackElapsed = 0;
            }
            else if (!double.IsFinite(absoluteTime))
                AdvanceFallbackClock(delta);
            try
            {
                AdvanceNodes(0, _nodes.Count, delta, false);
            }
            catch (Exception error)
            {
                Error = error.ToString();
                ClearNodes();
                IsAlive = false;
                Debug.LogException(error);
            }
        }

        public void AdvanceFrame(float delta)
        {
            float elapsed = ScaledDelta(delta);
            if (elapsed <= 0)
                return;
            elapsed += _accumulator;
            _accumulator = 0;
            SimulateStep(elapsed);
        }

        private float ScaledDelta(float delta)
        {
            if (_disposed || Paused || Error != null || _pendingNode >= 0 || delta <= 0 || !float.IsFinite(delta))
                return 0;
            float elapsed = delta * (float.IsFinite(Speed) ? Mathf.Clamp(Speed, 0, 16) : 1);
            return float.IsFinite(elapsed) ? elapsed : 0;
        }

        private bool SimulateStep(float delta)
        {
            _time += delta;
            AdvanceFallbackClock(delta);
            try
            {
                return AdvanceNodes(0, _nodes.Count, delta, false);
            }
            catch (Exception ex)
            {
                Error = ex.ToString();
                ClearNodes();
                IsAlive = false;
                Debug.LogException(ex);
                return false;
            }
        }

        private void AdvanceFallbackClock(float delta)
        {
            _timeControlElapsed += delta;
            if (double.IsFinite(_battleAbsoluteTime))
                _fallbackElapsed += delta;
        }

        private bool AdvanceNodes(int first, int count, float delta, bool alive)
        {
            for (int index = first; index < count; index++)
            {
                EffectNode node = _nodes[index];
                if (_suppressEvents && node is BattleControlNode silentControl)
                {
                    if (delta > 0)
                        silentControl.StepSilently(Time, delta);
                }
                else if (node is BattleControlNode { ControlsTime: true } timeControl)
                    timeControl.StepTimeControl(Time, delta, _timeControlElapsed);
                else if (delta > 0)
                    node.Step(Time, delta);
                if (!_suppressEvents && _battleContext?.IsModalPresentationRunning == true)
                {
                    _pendingNode = index;
                    _pendingNodeCount = count;
                    _pendingDelta = delta;
                    _pendingAlive = alive;
                    IsAlive = true;
                    return false;
                }
                alive |= _nodes[index].Alive;
            }
            IsAlive = alive || _nodes.Count > count;
            for (int index = _nodes.Count - 1; index >= 0; index--)
                if (!_nodes[index].Alive)
                {
                    _nodes[index].Dispose();
                    _nodes.RemoveAt(index);
                }
            // Empty or fully hidden attachments have nothing to restart. A seek
            // past the end of a real group must still allow the next loop.
            if (!Loop || !_hasInitialNodes)
                return true;

            if (RepeatInterval > 0 && Time - _lastRepeat >= RepeatInterval)
            {
                AddGroup(_groupId, Vector3.zero);
                _lastRepeat = Time;
                IsAlive = true;
            }
            if (!IsAlive && RepeatInterval <= 0)
            {
                ResetSimulation(false);
                return false;
            }
            return true;
        }

        public bool ResumeBattleStep()
        {
            if (_pendingNode < 0)
                return true;
            if (_battleContext?.IsModalPresentationRunning == true)
                return false;
            try
            {
                int index = _pendingNode;
                if (_nodes[index] is BattleControlNode control && !control.ResumeModal())
                    return false;
                _pendingNode = -1;
                return AdvanceNodes(index + 1, _pendingNodeCount, _pendingDelta, _pendingAlive || _nodes[index].Alive);
            }
            catch (Exception ex)
            {
                Error = ex.ToString();
                ClearNodes();
                IsAlive = false;
                return false;
            }
        }

        public void Seek(float time)
        {
            if (_disposed)
                return;
            time = Mathf.Clamp(float.IsFinite(time) ? time : 0, 0, 600);
            bool paused = Paused, loop = Loop;
            float speed = Speed;
            ResetSimulation();
            Paused = false;
            Loop = false;
            Speed = 1;
            _suppressEvents = true;
            try
            {
                Advance(time);
            }
            finally
            {
                _suppressEvents = false;
                Paused = paused;
                Loop = loop;
                Speed = speed;
            }
        }

        public void Render(Camera camera)
        {
            QuadCount = 0;
            if (_presentation is not { ReplacesOriginal: true })
            {
                foreach (EffectNode node in _nodes)
                {
                    node.Render(camera);
                    // Only model animation/fading can change renderer bindings
                    // after creation. The remaining nodes keep fixed materials.
                    if (node is ModelNode)
                        node.ApplyRenderOrder();
                    QuadCount += node.QuadCount;
                }
            }
            if (_presentation != null)
                QuadCount += _presentation.Draw(camera, PresentationTime, _nodes, Loop && RepeatInterval > 0, DrawSharedImpact);
        }

        private void Update()
        {
            if (!AutoAdvance || GameTimeProvider.Instance.IsPaused || IsAutoAdvanceSuspended)
            {
                return;
            }

            AdvanceFrame(UnityEngine.Time.deltaTime);
            if (DestroyOnComplete && !Loop && !IsAlive && Time > 0)
            {
                EffectResources.Destroy(gameObject);
            }
        }

        private void LateUpdate()
        {
            if (!AutoAdvance || GameTimeProvider.Instance.IsPaused || IsAutoAdvanceSuspended)
            {
                return;
            }

            Render(Camera.main);
        }

        private void ClearNodes()
        {
            _pendingNode = -1;
            foreach (EffectNode node in _nodes)
                node.Dispose();
            _nodes.Clear();
            _presentation?.Dispose();
            _presentation = null;
            QuadCount = 0;
        }

        // Editor owners must dispose explicitly: ordinary MonoBehaviour destroy
        // callbacks are not guaranteed for objects used outside Play Mode.
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            AutoAdvance = false;
            SuspendAutoAdvance = null;
            IsAlive = false;
            _pendingNode = -1;
            _accumulator = 0;
            ClearNodes();
            _strokeProperties = null;
            _targetOffsets = default;
            _resources = null;
            _overrides = null;
            _sound = null;
            _battleContext = null;
            _nativeLighting = null;
        }

        private void OnDestroy() => Dispose();
    }
}

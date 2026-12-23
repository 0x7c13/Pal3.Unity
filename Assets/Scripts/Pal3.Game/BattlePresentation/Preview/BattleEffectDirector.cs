// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Battle;
    using Core.DataReader.Data;
    using Game.Effect.Runtime;
    using Game.Settings;
    using ResourceBrowser;
    using UnityEngine;
    using Object = UnityEngine.Object;

    // Native weapon skills use the ATS manager: all child effects advance on the
    // absolute clock while the ordinary combat clock is frozen.
    public sealed class BattleEffectDirector : IBattleEffectDirector, IBattleEffectTasks, IBattleEffectTails, IBattleEffectTargets, IBattleCoAttackPreloader, IBattleModalEffects, IBattlePresentationPreparation, IBattleStagePresentation, IBattleAudio, IBattleMovementAudio, IBattleSpiritCaptureLayout, IBattleEffectContext, IEffectTimeControl, IBattleTimeScale, IDisposable
    {
        private readonly ResourceModelPreview _preview;
        private readonly EffectResources _resources;
        private readonly EffectOverrides _overrides;
        private BattleSession _session;
        private BattleRandom _effectRandom;
        private readonly BattleMoviePlayer _movies;

        public Func<string, BattleMovementPoint, BattleSpiritPoint> SpiritProjector
        {
            get; set;
        }

        public BattleSpiritPoint CaptureSpiritOrigin(string actorId, BattleMovementPoint world) =>
            SpiritProjector?.Invoke(actorId, world) ?? throw new InvalidOperationException("A capture requires its battle camera projection.");

        public BattleSpiritRect SpiritWheelTarget(int coreElement) => BattlePreview.SpiritWheelTarget(coreElement);

        public IEffectCamera Camera
        {
            get; private set;
        }

        internal Material StrokeMaterial => _resources.GetModernMaterial();

        public bool BlocksBattleTime => _movies.BlocksBattleTime;

        public bool IsPreparingPlayback => _movies.IsPreparingPlayback;

        internal void ReusePreparedMovies(BattleEffectDirector previous) => _movies.ReusePreparedMovies(previous._movies);

        public bool SkipModalPresentation() => _movies.Skip();

        public IReadOnlyList<string> MissingMovies => _movies.MissingMovies;
        public IReadOnlyList<string> MovieDiagnostics => _movies.Diagnostics;

        public IReadOnlyCollection<string> MissingBattleTextures => _resources.MissingBattleTextures;

        public bool Muted
        {
            get => _movies.Muted; set => _movies.Muted = value;
        }

        public bool AudioPlaybackEnabled
        {
            get => _movies.AudioPlaybackEnabled; set => _movies.AudioPlaybackEnabled = value;
        }

        public void Bind(BattleSession session, IEffectCamera camera)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        }

        public IEffectActor Actor(int nativeIndex, uint modelCrc = 0)
        {
            if (_session == null)
                throw new InvalidOperationException("A combat actor effect requires a bound battle session.");
            string actor = _session.EffectActorId(nativeIndex, modelCrc);
            return actor == null ? null : new ActorPort(_session, actor);
        }

        public IEffectMovie PlayMovie(string originalPath) => _movies.Play(originalPath);

        public int NextEffectRandom() => (_effectRandom ?? throw new InvalidOperationException("No original effect has started its random stream.")).Next();

        private sealed class ActorPort : IEffectActor
        {
            private readonly BattleSession _session;
            private readonly string _actor;

            public ActorPort(BattleSession session, string actor)
            {
                _session = session;
                _actor = actor;
            }

            public Vector3 Position
            {
                get
                {
                    BattleMovementPoint p = _session.EffectActor(_actor).Position;
                    return new Vector3(p.X, p.Y, p.Z);
                }
                set => _session.SetEffectActorPosition(_actor, new BattleMovementPoint(value.x, value.y, value.z));
            }

            public float FacingDegrees
            {
                get => _session.EffectActor(_actor).FacingDegrees; set => _session.SetEffectActorFacing(_actor, value);
            }

            public float Blend
            {
                get => _session.EffectActor(_actor).Blend; set => _session.SetEffectActorBlend(_actor, value);
            }

            public bool ActionOver => _session.EffectActor(_actor).ActionOver;

            public void SetExternalTask(bool controlled, object owner) => _session.SetEffectActorControlled(_actor, controlled, owner);

            public void SetAction(string action) => _session.SetEffectActorAction(_actor, action);

            public void SetLongBlade(bool enabled) => _session.SetEffectActorBlade(_actor, enabled);

            public void SetWeapons(float left, float right) => _session.SetEffectActorWeapons(_actor, left, right);
        }

        private sealed class EffectInstance
        {
            public EffectPlayer Player;
            public bool AbsoluteTime;
            public BattleEffectRequest TrackedTargets;
            public string ImpactTarget;
            public int ImpactGeneration;
        }

        private readonly Dictionary<long, EffectInstance> _players = new();
        // Native groups share camera commands and one random stream. Retire their
        // slots at the original tick so a cosmetic tail cannot reorder later groups.
        private readonly Dictionary<long, EffectInstance> _tails = new();
        private long _nextHandle, _lastFrame = -1;
        private bool _disposed;
        // A movie may suspend the pass. Keep the handle snapshot stable
        // until it resumes, including when a pending handle was cancelled.
        private readonly List<long> _pendingPlayers = new();
        private int _suspendedIndex = -1;
        private double _scaledTime, _absoluteTime;
        private readonly Dictionary<object, float> _timeScales = new();

        public float TimeScale
        {
            get
            {
                if (_timeScales.Count == 0)
                    return 1f;
                float scale = float.PositiveInfinity;
                foreach (var pair in _timeScales)
                    scale = Math.Min(scale, pair.Value);
                return scale;
            }
        }

        void IEffectTimeControl.SetTimeScale(object owner, float scale) => _timeScales[owner] = scale;

        void IEffectTimeControl.ClearTimeScale(object owner) => _timeScales.Remove(owner);

        public bool IsModalPresentationRunning => BlocksBattleTime;

        public event Action<string> SoundRequested;

        public void PlaySound(string sound) => SoundRequested?.Invoke(sound);

        public event Action<string, string, bool> MovementSoundRequested;

        public event Action<string> MovementSoundStopped;

        public event Action BodySoundsStopped;

        public void PlayMovementSound(string actor, string sound, bool loop) => MovementSoundRequested?.Invoke(actor, sound, loop);

        public void StopMovementSound(string actor) => MovementSoundStopped?.Invoke(actor);

        public void StopBodySounds() => BodySoundsStopped?.Invoke();

        public event Action<double, double> StageAdvanced;

        public void AdvanceStage(double scaledSeconds, double absoluteSeconds) => StageAdvanced?.Invoke(scaledSeconds, absoluteSeconds);

        public BattleEffectDirector(BattleData data, ResourceModelPreview preview, IBattleMovieAudioTransport audio = null)
        {
            if (data == null || preview == null)
                throw new ArgumentNullException(data == null ? nameof(data) : nameof(preview));
            _preview = preview;
            try
            {
                _movies = new BattleMoviePlayer(data, preview, audio);
                _resources = new EffectResources(data.Resources.FileSystem, data.Resources.Codepage, data.EffectDefinitions, data.EffectTextureInput, battleMaterials: true);
                _overrides = Resources.Load<EffectOverrides>(_resources.OverridesPath);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal Action<BattleSession, long?, IEnumerable<EffectTask>> PrepareActions
        {
            get; set;
        }

        internal Action<long> ReleaseActions
        {
            get; set;
        }

        public void Preload(int groupId) => PreloadActions(groupId, null);

        public void Preload(int groupId, long actionId) => PreloadActions(groupId, actionId);

        public void ReleasePreload(long actionId) => ReleaseActions?.Invoke(actionId);

        private void PreloadActions(int groupId, long? actionId)
        {
            // Only the explicit combo preload has a lead time. Start also loads dependencies,
            // but launching a speculative read there would race the first animation tick.
            var actions = _session != null && PrepareActions != null ? new List<EffectTask>() : null;
            PreloadGroup(groupId, actions);
            if (actions != null)
                PrepareActions(_session, actionId, actions);
        }

        private void PreloadGroup(int groupId, List<EffectTask> actions = null)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleEffectDirector));
            string[] errors = _resources.Diagnose(groupId, _overrides, battleContext: true);
            if (errors.Length > 0)
                throw new InvalidDataException(string.Join("\n", errors));
            var visited = new HashSet<int>();
            foreach (int id in _resources.Preload(groupId, _overrides, battleContext: true, actions))
            {
                if (!visited.Add(id))
                    continue;
                foreach (string movie in _resources.BinkMovies(id, _overrides))
                    _movies.Preload(movie);
            }
        }

        public long Start(BattleEffectRequest request)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleEffectDirector));
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            PreloadGroup(request.GroupId);
            // The original GT util singleton is separate from combat CUtil.
            // Capture one replayable visual stream, retaining it across groups.
            _effectRandom ??= new BattleRandom(unchecked((int)request.Seed));
            GameObject root = _preview.CreateObject("Battle effect " + request.GroupId);
            EffectPlayer player = null;
            try
            {
                root.transform.localPosition = BattleAnimationCatalog.UnityPosition(request.Origin);
                player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Loop = false;
                bool pal3A = _resources.GameVariant == "PAL3A";
                bool originalOnly = ModernEffectCatalog.UseOriginalGroupOnly(request.GroupId, pal3A, request.AbilityId);
                player.AnchorToReceiver = request.AnchorToReceiver;
                player.DrawSharedImpact = ModernEffectCatalog.DrawSharedImpact(request.GroupId, pal3A, request.AbilityId);
                player.Initialize(_resources, request.GroupId, request.Seed, _overrides, sound => SoundRequested?.Invoke(sound), this, request.AbsoluteTime ? _absoluteTime : _scaledTime, nativeLighting: _preview.NativeLighting,
                    impactSeconds: request.ImpactSeconds, area: request.Area,
                    quality: originalOnly ? EffectQuality.Original : null, abilityId: request.AbilityId);
                if (player.Error != null)
                    throw new InvalidDataException(player.Error);
                var instance = new EffectInstance { Player = player, AbsoluteTime = request.AbsoluteTime };
                if (player.HasModernVisuals && _session != null && request.Targets.Count > 0)
                {
                    // Critical strikes and equipment throws start a separate impact
                    // before damage can replace the monster in the same slot.
                    if (request.GroupId == 470 && request.Targets.Count == 1 && request.Targets[0] == request.Source)
                    {
                        instance.ImpactTarget = request.Source;
                        instance.ImpactGeneration = _session.MonsterGeneration(request.Source);
                    }
                    // Use the same anchor for initial placement and motion up to impact.
                    if (request.UseTargetHomes || request.AnchorToReceiver || request.Area && player.FollowsTargets)
                        instance.TrackedTargets = request;
                    UpdateTargets(player, request);
                }
                long handle = checked(++_nextHandle);
                _players.Add(handle, instance);
                return handle;
            }
            catch
            {
                player?.Dispose();
                Object.DestroyImmediate(root);
                throw;
            }
        }

        public void RefreshTargets(long handle)
        {
            if (TryGetInstance(handle, out EffectInstance instance) && instance.TrackedTargets != null && instance.Player != null)
                UpdateTargets(instance.Player, instance.TrackedTargets);
        }

        private void UpdateTargets(EffectPlayer player, BattleEffectRequest request)
        {
            Vector3 origin = BattleAnimationCatalog.UnityPosition(request.Origin);
            var offsets = player.TargetBuffer ?? new Vector3[request.Targets.Count];
            // An enemy can finish fleeing during the wind-up. Keep its exit
            // position out of the centre without changing the battle target list.
            int count = 0;
            for (int i = 0; i < request.Targets.Count; i++)
            {
                if (_session.EffectTargetPosition(request, i) is { } position)
                    offsets[count++] = BattleAnimationCatalog.UnityPosition(position) - origin;
            }
            player.SetTargetOffsets(offsets, count);
        }

        public bool IsRunning(long handle)
        {
            if (!_players.TryGetValue(handle, out EffectInstance instance) || instance.Player == null)
                return false;
            if (instance.Player.Error != null)
                throw new InvalidDataException(instance.Player.Error);
            return instance.Player.IsAlive;
        }

        private bool TryGetInstance(long handle, out EffectInstance instance) =>
            _players.TryGetValue(handle, out instance) || _tails.TryGetValue(handle, out instance);

        private bool IsReplacedImpact(EffectInstance instance) =>
            instance.ImpactTarget != null && _session.MonsterGeneration(instance.ImpactTarget) != instance.ImpactGeneration;

        public bool HasVisualTail(long handle) =>
            TryGetInstance(handle, out EffectInstance instance) && instance.Player != null &&
            instance.Player.HasVisualTail && !IsReplacedImpact(instance);

        private void RetireFinished(long handle, EffectInstance instance)
        {
            if (instance.Player.IsAlive)
                return;
            if (!instance.Player.HasVisualTail || IsReplacedImpact(instance))
            {
                Stop(handle);
                return;
            }
            if (_players.Remove(handle))
                _tails.Add(handle, instance);
        }

        // PAL3 snow and fire can otherwise freeze combat for ten more seconds.
        // Keep the handle alive for normal rendering, cancellation and cleanup.
        public bool IsEffectBlocking(long handle) =>
            IsRunning(handle) && _players[handle].Player.HasBlockingEffects;

        public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleEffectDirector));
            if (frame < _lastFrame || !float.IsFinite(scaledSeconds) || !float.IsFinite(unscaledSeconds) || scaledSeconds < 0 || unscaledSeconds < 0)
                throw new ArgumentException("Effect frames and time deltas must be ordered and finite.");
            if (frame == _lastFrame)
                return;
            _lastFrame = frame;
            _movies.Advance(ClockDelta(unscaledSeconds));
            if (BlocksBattleTime)
                return;
            int index = _suspendedIndex;
            _suspendedIndex = -1;
            if (index >= 0)
            {
                long handle = _pendingPlayers[index];
                if (_players.TryGetValue(handle, out EffectInstance suspended))
                {
                    EffectPlayer player = suspended.Player;
                    if (player == null)
                        _players.Remove(handle);
                    else if (!player.ResumeBattleStep())
                    {
                        if (player.Error != null)
                            throw new InvalidDataException(player.Error);
                        _suspendedIndex = index;
                        return;
                    }
                    else
                        RetireFinished(handle, suspended);
                }
                index++;
            }
            else
            {
                _pendingPlayers.Clear();
                foreach (var pair in _players)
                    _pendingPlayers.Add(pair.Key);
                foreach (var pair in _tails)
                    _pendingPlayers.Add(pair.Key);
                index = 0;
                _scaledTime += ClockDelta(scaledSeconds);
                _absoluteTime += ClockDelta(unscaledSeconds);
            }
            for (; index < _pendingPlayers.Count; index++)
            {
                long handle = _pendingPlayers[index];
                if (!TryGetInstance(handle, out EffectInstance instance))
                    continue;
                EffectPlayer player = instance.Player;
                if (player == null)
                {
                    Stop(handle);
                    continue;
                }
                player.AdvanceTo(instance.AbsoluteTime ? _absoluteTime : _scaledTime, _absoluteTime);
                if (player.Error != null)
                    throw new InvalidDataException(player.Error);
                if (BlocksBattleTime)
                {
                    _suspendedIndex = index;
                    return;
                }
                RetireFinished(handle, instance);
            }
        }

        private static double ClockDelta(float seconds) => seconds == (float)BattleSession.StepSeconds ? BattleSession.StepSeconds : seconds;

        public void Render(Camera camera)
        {
            if (_disposed || camera == null)
                return;
            _movies.Render(camera);
            RenderPlayers(_players, camera);
            RenderPlayers(_tails, camera);
        }

        private void RenderPlayers(Dictionary<long, EffectInstance> players, Camera camera)
        {
            foreach (EffectInstance instance in players.Values)
            {
                EffectPlayer player = instance.Player;
                if (player == null)
                    continue;
                if (IsReplacedImpact(instance))
                {
                    // Hide an already uploaded mesh and its light. AdvanceTo still
                    // drives native tasks and callbacks until their normal retirement.
                    if (player.gameObject.activeSelf)
                        player.gameObject.SetActive(false);
                    continue;
                }
                player.Render(camera);
            }
        }

        public void Stop(long handle)
        {
            if ((_players.Remove(handle, out EffectInstance instance) || _tails.Remove(handle, out instance)) && instance.Player != null)
            {
                instance.Player.Dispose();
                Object.DestroyImmediate(instance.Player.gameObject);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (long handle in _players.Keys.ToArray())
                Stop(handle);
            foreach (long handle in _tails.Keys.ToArray())
                Stop(handle);
            _movies?.Dispose();
            _resources?.Dispose();
        }
    }
}

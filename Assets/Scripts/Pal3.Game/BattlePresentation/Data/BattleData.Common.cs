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
    using System.Threading;
    using System.Threading.Tasks;
    using Battle;
    using Battle.Presentation;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Dat;
    using Core.DataReader.Mv3;
    using Engine.Core.Implementation;
    using Game.Data;
    using Game.Effect.Runtime;
    using ResourceBrowser;

    public sealed partial class BattleData
    {
        // Both sides borrow the same two textures for the lifetime of the runtime battle data.
        internal sealed class LineupTexture
        {
            private Rgba32TextureDataSource _pixels;

            internal string Path
            {
                get;
            }

            internal UnityEngine.Texture2D Texture
            {
                get; private set;
            }

            internal LineupTexture(string name)
            {
                Path = FileConstants.CombatSceneFolderVirtualPath + name + ".tga";
            }

            internal void Prepare(ResourceCatalog catalog, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                ResourceEntry entry = PreparedEnvironment.FindTexture(catalog, Path);
                if (entry == null)
                    return;
                byte[] bytes = catalog.Read(entry, ResourceCatalog.PreviewByteLimit, streamCompressedInput: true, cancellation);
                using var source = new TextureLoaderFactory().GetTextureLoader(entry.Extension)
                    .Load(ResourceImageData.Prepare(entry.Extension, bytes), out _);
                _pixels = PreparedEnvironment.DecodeBaseMip(source);
            }

            internal void Upload()
            {
                if (_pixels == null)
                    return;
                Texture = (UnityEngine.Texture2D)PreparedEnvironment.UploadTexture(_pixels).NativeObject;
                Texture.name = Path;
                Texture.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
                Texture.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                _pixels = null;
            }

            internal void Release()
            {
                _pixels = null;
                if (Texture is not null)
                    UnityEngine.Object.DestroyImmediate(Texture);
                Texture = null;
            }
        }

        internal LineupTexture Lineup { get; } = new("fivelineup");

        internal LineupTexture LineupCenter { get; } = new("fivelineup_center");

        private CancellationTokenSource _environmentCancellation;
        private Task<PreparedEnvironment> _environment;

        internal EffectResources.TextureInput EffectTextureInput { get; } = new();

        internal PreparedEnvironment EnvironmentData =>
            _environment?.IsCompletedSuccessfully == true ? _environment.Result : null;

        internal static string EnvironmentPath(string scene) =>
            FileConstants.CombatSceneFolderVirtualPath + scene + "\\" + scene + ".pol";

        internal void PrepareEnvironments(string[] paths, IEnumerable<int> monsters = null, bool includeNativeNormals = true)
        {
            ClearEnvironments();
            if (_disposed || paths.Length == 0)
                return;

            _environmentCancellation = new CancellationTokenSource();
            CancellationToken token = _environmentCancellation.Token;
            ResourceCatalog catalog = Resources;
            // Publish only through this task. A retired scene can never overwrite the new one.
            _environment = Task.Run(() => PreparedEnvironment.Read(catalog, paths, token), token);
            // Speculative failures use the normal loader if the player actually enters this battle.
            ObserveFailure(_environment);
            // Defer the last, data-only simulation warmup until a maze actually
            // needs it. Never wait for speculative work on the encounter path.
            if (TakeSessionWarmup() is { } warmup)
                ObserveFailure(Task.Run(warmup, token));
            if (monsters == null)
                return;

            // Resolve the action list on the owner thread. The worker never reads
            // live actors or mutates the animation and configuration caches.
            var pathsByAction = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in monsters)
            {
                if (!Database.CombatActorInfos.TryGetValue(id, out var info) || info.Type == CombatActorType.MainActor)
                    continue;
                var actor = new BattleParticipant { ActorId = id };
                try
                {
                    string idle = IdleAction(actor);
                    string folder = FileConstants.GetActorFolderVirtualPath(Model(actor));
                    // Ability timelines can reference additional clips beyond the
                    // normal attack, walk and hurt poses.
                    foreach (var action in Actions(actor))
                    {
                        string path = folder + action.ActionFileName;
                        bool opening = string.Equals(action.ActionName, idle, StringComparison.OrdinalIgnoreCase);
                        if (opening || !_animationMetadata.ContainsKey(path) && pathsByAction.Count < 96)
                            pathsByAction[path] = opening || pathsByAction.GetValueOrDefault(path);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // An unavailable optional monster must not prevent entering the maze.
                }

            }
            // Monster poses have priority within the shared geometry budget.
            foreach (string path in _partyIdlePaths)
                pathsByAction.TryAdd(path, true);

            if (pathsByAction.Count > 0)
            {
                _encounter = Task.Run(() => EncounterClips.Read(catalog, pathsByAction, includeNativeNormals, token), token);
                ObserveFailure(_encounter);
            }
        }

        private static void ObserveFailure(Task pending)
        {
            _ = pending.ContinueWith(task => _ = task.Exception,
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        internal void ClearEnvironments()
        {
            EffectTextureInput.Clear();
            EnvironmentData?.ReleaseTextures();
            _environment = null;
            _encounter = null;
            _environmentCancellation?.Cancel();
            _environmentCancellation?.Dispose();
            _environmentCancellation = null;
        }

        private Task<EncounterClips> _encounter;

        private EncounterClips Encounter => _encounter?.IsCompletedSuccessfully == true ? _encounter.Result : null;

        private sealed class EncounterClips
        {
            internal bool IncludesNativeNormals;
            internal readonly Dictionary<string, Mv3File> Idle = new(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string, BattleAnimationMetadata> Metadata = new(StringComparer.OrdinalIgnoreCase);

            internal static EncounterClips Read(ResourceCatalog catalog, Dictionary<string, bool> paths, bool includeNativeNormals, CancellationToken token)
            {
                var clips = new EncounterClips { IncludesNativeNormals = includeNativeNormals };
                // Bound decompressed input per maze. Only the opening pose needs geometry.
                long remaining = 12 * 1024 * 1024;
                long idleRemaining = 4 * 1024 * 1024;
                foreach (var pair in paths.OrderByDescending(item => item.Value))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var entry = catalog.Find(pair.Key);
                        if (entry == null)
                            continue;
                        long size = catalog.GetSizes(entry).length;
                        if (size > remaining)
                            continue;
                        remaining -= size;
                        byte[] bytes = catalog.Read(entry, ResourceCatalog.PreviewByteLimit, streamCompressedInput: true, token);
                        Mv3File model;
                        if (pair.Value && size <= idleRemaining)
                        {
                            model = new Mv3FileReader(includeNativeNormals).ReadForPlayback(bytes, catalog.Codepage, token);
                            idleRemaining -= size;
                            clips.Idle[entry.Path] = model;
                        }
                        else
                        {
                            model = new Mv3MetadataReader().Read(bytes, catalog.Codepage, token);
                        }

                        clips.Metadata[entry.Path] = new BattleAnimationMetadata(model);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or OverflowException or ArgumentException or NotSupportedException)
                    {
                        // An optional clip can be corrupt. Keep the other poses and
                        // let the regular loader report it if actually requested.
                    }
                }

                return clips;
            }
        }

        private readonly HashSet<string> _partyIdlePaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Mv3File> _partyModels = new(StringComparer.OrdinalIgnoreCase);
        private EffectLinkerFile _effectLinkers;
        private BattleDefinitions _commonDefinitions;

        internal EffectLinkerFile EffectLinkers
        {
            get
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(BattleData));
                return _effectLinkers ??= Read("basedata.cpk\\cbdata\\efflinker.dat", new EffectLinkerFileReader());
            }
        }

        internal BattleDefinitions CommonDefinitions
        {
            get
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(BattleData));
                // Editor data can be modified by authoring tools; only prepared runtime data keeps this snapshot.
                return _commonDefinitions ?? BattleDefinitionCompiler.BuildCommon(this);
            }
        }

        internal int PreparedIdleCount => Encounter?.Idle.Count ?? 0;

        internal int PreparedAnimationCount => _animationMetadata.Count;

        internal Mv3File ActorModel(string path, bool includeNativeNormals, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleData));
            string key = path.Replace('/', '\\');
            if (_partyModels.TryGetValue(key, out Mv3File model))
                return model;
            var clips = Encounter;
            if (clips != null && (!includeNativeNormals || clips.IncludesNativeNormals) && clips.Idle.TryGetValue(key, out model))
                return model;
            return new Mv3FileReader(includeNativeNormals).ReadForPlayback(Bytes(path, cancellation), Resources.Codepage, cancellation);
        }

        private Func<BattleSession> _sessionWarmup;

        // Ownership passes from the startup worker to the game thread with BattleData.
        internal Func<BattleSession> TakeSessionWarmup()
        {
            var warmup = _sessionWarmup;
            _sessionWarmup = null;
            return warmup;
        }

        // Compile the roster and all initial attack plans while the startup
        // worker still has exclusive access to the data and animation caches.
        internal bool TryPrepareSessionWarmup(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                PrepareCameraLists(cancellation);
                var roster = Database.CombatActorInfos;
                int hero = roster.First(pair => pair.Value.Type == CombatActorType.MainActor &&
                    PlayerIdentity(pair.Key) == 0).Key;
                int monster = roster.First(pair => pair.Value.Type == CombatActorType.Monster).Key;
                var scenario = new BattleScenario
                {
                    Variant = Variant,
                    DataFingerprint = Fingerprint,
                    Scene = Scenes.First(),
                };
                scenario.Participants.Add(CreateParticipant(hero, BattleSide.Ally, BattleSlot.Center));
                scenario.Participants.Add(CreateParticipant(monster, BattleSide.Enemy, BattleSlot.Center));
                BattleSetup setup = Capture(scenario, forBattle: true);
                BattleDefinitions definitions = BattleDefinitionCompiler.Build(this, setup);
                cancellation.ThrowIfCancellationRequested();
                var catalog = new BattleAnimationCatalog(this, setup, definitions);
                cancellation.ThrowIfCancellationRequested();
                // This private catalog already contains every timing queried by
                // the constructor. Do not bind live actors, tick or write progress.
                _sessionWarmup = () => new BattleSession(setup, catalog, definitions: definitions);
                return true;
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
            {
                // A nonstandard roster or an unavailable optional action must
                // not turn a speculative warmup into a startup requirement.
                return false;
            }
        }

        internal void PrepareCommonData(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            _ = EffectDefinitions;
            cancellation.ThrowIfCancellationRequested();
            _ = EffectLinkers;
            cancellation.ThrowIfCancellationRequested();
            _commonDefinitions ??= BattleDefinitionCompiler.BuildCommon(this);
            Lineup.Prepare(Resources, cancellation);
            LineupCenter.Prepare(Resources, cancellation);
            cancellation.ThrowIfCancellationRequested();
            // Area hits and victory can change every party model on one tick.
            // Decode these clips once on the startup worker during the existing metadata scan.
            string hurt = ActorConstants.ActionToNameMap[ActorActionType.BeAttack];
            string victory = ActorConstants.ActionToNameMap[ActorActionType.Win];
            foreach (var info in Database.CombatActorInfos.Values.Where(info => info.Type == CombatActorType.MainActor))
            {
                cancellation.ThrowIfCancellationRequested();
                var actor = new BattleParticipant { ActorId = checked((int)info.Id) };
                string folder = FileConstants.GetActorFolderVirtualPath(Model(actor));
                if (Resources.Find(folder + Model(actor) + ".ini") == null)
                    continue;
                var actions = Actions(actor);
                if (actions.Length > 0 && TryActionPath(actor, IdleAction(actor), out string opening))
                    _partyIdlePaths.Add(opening);
                foreach (var action in actions)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string path = folder + action.ActionFileName;
                    var entry = Resources.Find(path);
                    if (entry == null)
                        continue;
                    if (string.Equals(action.ActionName, hurt, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(action.ActionName, victory, StringComparison.OrdinalIgnoreCase))
                    {
                        // Native lighting needs packed normals. Toon rebuilds its own from the same vertices.
                        Mv3File model = ActorModel(entry.Path, includeNativeNormals: true, cancellation);
                        cancellation.ThrowIfCancellationRequested();
                        _partyModels[entry.Path] = model;
                        _partyIdlePaths.Remove(entry.Path);
                        _animationMetadata.TryAdd(entry.Path, new BattleAnimationMetadata(model));
                    }
                    else
                        GetAnimationMetadata(entry.Path, cancellation);
                }
            }
        }
    }
}

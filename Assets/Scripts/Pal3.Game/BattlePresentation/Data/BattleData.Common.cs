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
    using Game.Effect.Runtime;
    using ResourceBrowser;

    public sealed partial class BattleData
    {
        private CancellationTokenSource _environmentCancellation;
        private Task<PreparedEnvironment> _environment;

        internal EffectResources.TextureInput EffectTextureInput { get; } = new();

        internal PreparedEnvironment EnvironmentData =>
            _environment?.IsCompletedSuccessfully == true ? _environment.Result : null;

        internal static string EnvironmentPath(string scene) =>
            FileConstants.CombatSceneFolderVirtualPath + scene + "\\" + scene + ".pol";

        internal void PrepareEnvironments(string[] paths)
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
            _ = _environment.ContinueWith(task => _ = task.Exception,
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        internal void ClearEnvironments()
        {
            EffectTextureInput.Clear();
            _environment = null;
            _environmentCancellation?.Cancel();
            _environmentCancellation?.Dispose();
            _environmentCancellation = null;
        }

        internal const string NumberFontPath = "basedata.cpk\\gbdata\\unicode20.tft";
        private Dictionary<char, byte[]> _numberGlyphs;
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

        internal int PreparedAnimationCount => _animationMetadata.Count;

        internal byte[] PreparedNumberGlyph(char character)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleData));
            return _numberGlyphs != null && _numberGlyphs.TryGetValue(character, out byte[] glyph)
                ? (byte[])glyph.Clone() : null;
        }

        private void PrepareNumberGlyphs(CancellationToken cancellation)
        {
            // Both languages of BattleNumberProjection. Editor previews and custom text still load on demand.
            if (_numberGlyphs != null || Resources.Find(NumberFontPath) == null)
                return;
            try
            {
                _numberGlyphs = BattleNumberFont.ReadGlyphs(Bytes(NumberFontPath, cancellation), "0123456789-MIS 蛊蠱文钱錢");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OverflowException)
            {
                // A damaged optional font should still fail only when the preview requests it.
            }
        }

        internal Mv3File ActorModel(string path, bool includeNativeNormals, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleData));
            return _partyModels.TryGetValue(path.Replace('/', '\\'), out Mv3File model)
                ? model : new Mv3FileReader(includeNativeNormals).ReadForPlayback(Bytes(path, cancellation), Resources.Codepage, cancellation);
        }

        internal void PrepareCommonData(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            _ = EffectDefinitions;
            cancellation.ThrowIfCancellationRequested();
            _ = EffectLinkers;
            cancellation.ThrowIfCancellationRequested();
            _commonDefinitions ??= BattleDefinitionCompiler.BuildCommon(this);
            cancellation.ThrowIfCancellationRequested();
            PrepareNumberGlyphs(cancellation);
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
                foreach (var action in Actions(actor))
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
                        _animationMetadata.TryAdd(entry.Path, new BattleAnimationMetadata(model));
                    }
                    else
                        GetAnimationMetadata(entry.Path, cancellation);
                }
            }
        }
    }
}

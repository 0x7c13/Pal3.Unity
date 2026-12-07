// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using System.Threading;
    using Battle;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Dat;

    public sealed partial class BattleData
    {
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

        internal void PrepareCommonData(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            _ = EffectDefinitions;
            cancellation.ThrowIfCancellationRequested();
            _ = EffectLinkers;
            cancellation.ThrowIfCancellationRequested();
            _commonDefinitions ??= BattleDefinitionCompiler.BuildCommon(this);
            // Only the reusable player metadata is retained, never full meshes or textures.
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
                    if (Resources.Find(path) != null)
                        GetAnimationMetadata(path);
                }
            }
        }
    }
}

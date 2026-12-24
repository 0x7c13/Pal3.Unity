// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using Core.DataReader.Mv3;

    public sealed partial class BattleData
    {
        private readonly Dictionary<string, BattleAnimationMetadata> _animationMetadata = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public BattleAnimationMetadata GetAnimationMetadata(string path) => GetAnimationMetadata(path, default);

        private BattleAnimationMetadata GetAnimationMetadata(string path, CancellationToken cancellation)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleData));
            var entry = Resources.Find(path) ?? throw new FileNotFoundException("Missing battle animation: " + path);
            if (_animationMetadata.TryGetValue(entry.Path, out BattleAnimationMetadata metadata))
                return metadata;
            if (Encounter?.Metadata.TryGetValue(entry.Path, out metadata) == true)
            {
                _animationMetadata.Add(entry.Path, metadata);
                return metadata;
            }

            // Validate the original structure without building render geometry.
            // Only the immutable timing/bounds projection survives in this cache.
            Mv3File model = new Mv3MetadataReader().Read(Bytes(entry.Path, cancellation), Resources.Codepage, cancellation);
            cancellation.ThrowIfCancellationRequested();
            metadata = new BattleAnimationMetadata(model);
            _animationMetadata.Add(entry.Path, metadata);
            return metadata;
        }

        private void DisposeAnimationMetadata()
        {
            _disposed = true;
            _animationMetadata.Clear();
        }
    }
}

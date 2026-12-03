// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using Core.Primitives;

    // Native role coordinates stay in GB units. The caller converts the
    // cached render position to Unity only when publishing the visual pose.
    internal sealed class GhostHuntActorPose
    {
        private readonly Func<GameBoxVector3, float> _nativeGroundHeight;

        internal GhostHuntActorPose(Func<GameBoxVector3, float> nativeGroundHeight)
        {
            _nativeGroundHeight = nativeGroundHeight ?? throw new ArgumentNullException(nameof(nativeGroundHeight));
        }

        internal GameBoxVector3 Logical
        {
            get; private set;
        }

        internal GameBoxVector3 Wanted
        {
            get; private set;
        }

        internal GameBoxVector3 Ground
        {
            get; private set;
        }

        internal GameBoxVector3 Render
        {
            get; private set;
        }

        // Role.OnSetPosition 413E22 keeps logical Y while accepting native X/Z.
        // Its final UpdateRenderPos obtains ground height rather than using
        // the incoming render Y, then applies the two-GB actor render offset.
        internal void SetNativePosition(GameBoxVector3 position)
        {
            Logical = new GameBoxVector3(position.X, Logical.Y, position.Z);
            Wanted = Logical;
            SyncGroundAndRender();
        }

        // The movement owner decides when an accepted candidate becomes
        // logical position. This does not implicitly replace wanted position.
        internal void SetLogical(GameBoxVector3 position)
        {
            Logical = position;
        }

        internal void SetWanted(GameBoxVector3 position)
        {
            Wanted = position;
        }

        // Role.Update restores all three cached poses after a >45GB drop.
        // Wanted is deliberately retained, as in the original rollback tail.
        internal void RestoreCached(GameBoxVector3 logical, GameBoxVector3 ground, GameBoxVector3 render)
        {
            Logical = logical;
            Ground = ground;
            Render = render;
        }

        // Only original position/movement synchronization sites call this.
        // Idle reads and Stop must retain the previous ground/render caches.
        internal void SyncGroundAndRender()
        {
            float height = _nativeGroundHeight(Logical);
            Ground = new GameBoxVector3(Logical.X, height, Logical.Z);
            Render = new GameBoxVector3(Logical.X, height + 2f, Logical.Z);
        }
    }
}
#endif

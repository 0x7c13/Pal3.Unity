// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;
    using UnityEngine;

    public sealed class PlayerActorTilePositionUpdatedNotification : ICommand
    {
        public PlayerActorTilePositionUpdatedNotification(
            int tileXPosition,
            int tileYPosition,
            int layerIndex,
            bool movedByScript,
            Vector3? worldPosition = null)
        {
            TileXPosition = tileXPosition;
            TileYPosition = tileYPosition;
            LayerIndex = layerIndex;
            MovedByScript = movedByScript;
            WorldPosition = worldPosition;
        }

        public int TileXPosition { get; }
        public int TileYPosition { get; }
        public int LayerIndex { get; }
        public bool MovedByScript { get; }

        public Vector3? WorldPosition
        {
            get;
        }
    }
}
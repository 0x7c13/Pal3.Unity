// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Primitives;
    using Engine.Core.Implementation;
    using Engine.Services;

    public sealed class TilemapTriggerController : GameEntityScript,
        ICommandExecutor<PlayerActorTilePositionUpdatedNotification>
    {
        public event EventHandler<(int x, int y)> OnPlayerActorEntered;
        public event EventHandler<(int x, int y)> OnPlayerActorExited;

        private GameBoxRect _tileMapTriggerRect;
        private int _layerIndex;
        private double _effectiveTime;

        internal bool IsEntryDelayed => GameTimeProvider.Instance.RealTimeSinceStartup < _effectiveTime;

        internal bool WasTriggered
        {
            get; private set;
        }

#if PAL3
        private GameBoxRect? _indoorThreshold;
        private bool _approachingThreshold;
#endif

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Init(GameBoxRect tileMapTriggerRect, int layerIndex)
        {
            Init(tileMapTriggerRect, layerIndex, GameTimeProvider.Instance.RealTimeSinceStartup);
        }

        public void Init(GameBoxRect tileMapTriggerRect, int layerIndex, double effectiveTime)
        {
            _tileMapTriggerRect = tileMapTriggerRect;
            _layerIndex = layerIndex;
            _effectiveTime = effectiveTime;
        }

#if PAL3
        internal void IncludeIndoorThreshold(Tilemap map)
        {
            if (map == null || _layerIndex < 0 || _layerIndex >= map.GetLayerCount())
                return;
            var layer = map.GetLayer(_layerIndex);
            // Only a doorway flush with a single outer edge has an
            // unambiguous inside. Keep the jambs and transfer delay intact.
            GameBoxRect rect = _tileMapTriggerRect;
            if (rect.Top > 0 && rect.Bottom < layer.Height - 1 && rect.Right - rect.Left <= 3)
            {
                if (rect.Left == 0 && rect.Right < layer.Width - 2)
                    _indoorThreshold = new GameBoxRect(rect.Right + 1, rect.Top, rect.Right + 1, rect.Bottom);
                else if (rect.Right == layer.Width - 1 && rect.Left > 1)
                    _indoorThreshold = new GameBoxRect(rect.Left - 1, rect.Top, rect.Left - 1, rect.Bottom);
            }
            else if (rect.Left > 0 && rect.Right < layer.Width - 1 && rect.Bottom - rect.Top <= 3)
            {
                if (rect.Top == 0 && rect.Bottom < layer.Height - 2)
                    _indoorThreshold = new GameBoxRect(rect.Left, rect.Bottom + 1, rect.Right, rect.Bottom + 1);
                else if (rect.Bottom == layer.Height - 1 && rect.Top > 1)
                    _indoorThreshold = new GameBoxRect(rect.Left, rect.Top - 1, rect.Right, rect.Top - 1);
            }
        }
#endif

        public void Execute(PlayerActorTilePositionUpdatedNotification notification)
        {
#if PAL3
            // Several arrival scripts place the party on the threshold itself.
            // Arm the extra strip only after seeing a position inside the room.
            bool onThreshold = _indoorThreshold is { } threshold &&
                threshold.IsPointInsideRect(notification.TileXPosition, notification.TileYPosition);
            if (_indoorThreshold.HasValue)
            {
                if (notification.LayerIndex != _layerIndex || (notification.MovedByScript && onThreshold))
                    _approachingThreshold = false;
                else if (!onThreshold)
                    _approachingThreshold = !_tileMapTriggerRect.IsPointInsideRect(notification.TileXPosition, notification.TileYPosition);
            }
#endif
            if (notification.LayerIndex != _layerIndex || notification.MovedByScript) return;

            bool isInsideTriggerArea = _tileMapTriggerRect.IsPointInsideRect(notification.TileXPosition,
                notification.TileYPosition);

#if PAL3
            isInsideTriggerArea |= onThreshold && _approachingThreshold;
#endif
            if (!isInsideTriggerArea)
            {
                if (WasTriggered)
                {
                    WasTriggered = false;
                    OnPlayerActorExited?.Invoke(this, (notification.TileXPosition, notification.TileYPosition));
                }
                return;
            }

            if (IsEntryDelayed)
                return;

            if (!WasTriggered)
            {
                WasTriggered = true;
                OnPlayerActorEntered?.Invoke(this, (notification.TileXPosition, notification.TileYPosition));
            }
        }
    }
}
// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using GamePlay;

    using GameBoxRect = Core.Primitives.GameBoxRect;
    using Vector2Int = UnityEngine.Vector2Int;

    [ScnSceneObject(SceneObjectType.JumpableArea)]
    public sealed class JumpableAreaObject : SceneObject
    {
        private bool _inside;
#if PAL3
        private readonly GameBoxRect? _otherLogEnd;
#endif
        private readonly PlayerGamePlayManager _gamePlayManager;

        public JumpableAreaObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _gamePlayManager = ServiceLocator.Instance.Get<PlayerGamePlayManager>();
#if PAL3
            // Gu Teng Forest has a trigger only at the save-point end of the log.
            // Keep the other end separate so the middle and the isolated tile
            // at (91, 40) cannot become landing sites. Preserve SCN allocation order.
            if (sceneInfo.Is("m10", "2") && objectInfo.Id == 37 && objectInfo.LayerIndex == 1)
                _otherLogEnd = new GameBoxRect(87, 37, 96, 39);
#endif
        }

        internal bool Contains(int layerIndex, Vector2Int tile, Vector2Int? origin = null)
        {
            if (layerIndex != ObjectInfo.LayerIndex)
                return false;

            bool InArea(GameBoxRect area) => area.IsPointInsideRect(tile.x, tile.y) &&
                (!origin.HasValue || area.IsPointInsideRect(origin.Value.x, origin.Value.y));

#if PAL3
            if (_otherLogEnd is { } other && InArea(other))
                return true;
#endif
            return InArea(ObjectInfo.TileMapTriggerRect);
        }

        internal void UpdateContact(int layerIndex, Vector2Int tile, bool movedByScript)
        {
            // Scripts can leave a jump area. Wait for player control before
            // entering one, even if the script stops on the destination tile.
            bool inside = Contains(layerIndex, tile);
            if (!inside || !movedByScript)
                SetInside(inside);
        }

        private void SetInside(bool inside)
        {
            if (_inside == inside)
                return;

            _inside = inside;
            if (inside)
                _gamePlayManager.PlayerActorEnteredJumpableArea();
            else
                _gamePlayManager.PlayerActorExitedJumpableArea();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            yield break;
        }

        public override void Deactivate()
        {
            SetInside(false);
            base.Deactivate();
        }
    }
}

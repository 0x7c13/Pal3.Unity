// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Engine.Extensions;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        internal int? Inspect(GameScene scene, ActorMovementController player, int? pointedActor)
        {
#if PAL3A
            if (_scene.Is("q08", "q08"))
                return InspectCampSoldiers(scene, player, pointedActor);
#endif
            return null;
        }

#if PAL3A
        // All three fallen soldiers share the captain's script. It moves
        // Nangong Huang into position itself, across the roadblock.
        private static int? InspectCampSoldiers(GameScene scene, ActorMovementController player, int? pointedActor)
        {
            const int captain = 16;
            if (pointedActor is not (null or 14 or 15 or captain) || player.GetCurrentLayerIndex() != 0 ||
                scene.GetActor(captain) is not { IsActive: true } soldier || soldier.GetScriptId() != 2002 ||
                StoryStage != 90601)
                return null;

            // Trigger 2003 returns the player to (212, 160) inside these four roadblocks.
            var tile = player.GetTilePosition();
            if (tile.x is < 208 or > 215 || tile.y is < 158 or > 163)
                return null;
            if (pointedActor.HasValue)
                return scene.GetActor(pointedActor.Value) is { IsActive: true } &&
                    !scene.GetActorGameEntity(pointedActor.Value).IsNullOrDisposed() ? captain : null;

            float Facing(int id)
            {
                if (scene.GetActor(id) is not { IsActive: true })
                    return -1f;
                var entity = scene.GetActorGameEntity(id);
                if (entity.IsNullOrDisposed())
                    return -1f;
                var delta = entity.Transform.Position - player.Transform.Position;
                delta.y = 0f;
                return Vector3.Dot(player.Transform.Forward, delta.normalized);
            }

            // Keep Wen Hui's hint when the player is deliberately facing her.
            float best = MathF.Max(Facing(14), MathF.Max(Facing(15), Facing(captain)));
            return best > .87f && best > Facing((int)PlayerActorId.WenHui) ? captain : null;
        }
#endif
    }
}

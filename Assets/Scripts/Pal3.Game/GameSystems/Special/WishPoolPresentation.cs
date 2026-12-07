// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using Actor;
    using Actor.Controllers;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Vector3 = UnityEngine.Vector3;

    // This actor belongs only to the reward view, never to the scene actor list or a save.
    internal sealed class WishPoolPresentation : IDisposable
    {
        private sealed class FairyActor : ActorBase
        {
            internal FairyActor(GameResourceProvider resources) : base(resources, int.MaxValue, "368")
            {
            }
        }

        private IGameEntity _entity;

        internal WishPoolPresentation(GameResourceProvider resources, IGameEntity parent, IGameEntity player)
        {
            try
            {
                var actor = new FairyActor(resources);
                _entity = GameEntityFactory.Create("Wish pool fairy 368", parent, worldPositionStays: false);
                // sceneobj.cpp places the detached role 30 native units below the pool.
                _entity.Transform.Position = new GameBoxVector3(-5.19f, .12f - 30f, 27.82f).ToUnityPosition();
                Vector3 direction = player.Transform.Position - _entity.Transform.Position;
                direction.y = 0f;
                if (direction.sqrMagnitude > .0001f)
                    _entity.Transform.Forward = direction.normalized;
                ActorActionController action;
                if (actor.AnimationType == ActorAnimationType.Vertex)
                {
                    var vertex = _entity.AddComponent<VertexAnimationActorActionController>();
                    vertex.Init(resources, actor, false, false, true, false, Color.White);
                    action = vertex;
                }
                else
                {
                    var skeletal = _entity.AddComponent<SkeletalAnimationActorActionController>();
                    skeletal.Init(resources, actor, false, false, Color.White, autoStand: true);
                    action = skeletal;
                }
                action.PerformAction(actor.GetIdleAction(), overwrite: true);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (!_entity.IsNullOrDisposed())
                _entity.Destroy();
            _entity = null;
        }
    }
}
#endif

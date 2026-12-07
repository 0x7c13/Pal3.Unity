// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Core.Command.SceCommands;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    internal static class ScenePlaneFog
    {
        private static readonly int PlaneId = Shader.PropertyToID("_Pal3PlaneFog");
        private static readonly int ColorId = Shader.PropertyToID("_Pal3PlaneFogColor");
        private static readonly int ActorId = Shader.PropertyToID("_Pal3PlaneFogActor");
        private static bool _enabled;

        internal static void Set(SceneEnablePlaneFogCommand command)
        {
            _enabled = true;
            Shader.SetGlobalVector(PlaneId, new Vector4(command.Height.ToUnityDistance(), .2f, 1, 0));
            Shader.SetGlobalColor(ColorId, new Color(command.Red / 255f, command.Green / 255f, command.Blue / 255f, 1));
        }

        internal static void Clear()
        {
            _enabled = false;
            Shader.SetGlobalVector(PlaneId, Vector4.zero);
        }

        internal static void ApplyActor(IGameEntity actor)
        {
            if (!_enabled || actor.IsNullOrDisposed())
                return;
            var properties = new MaterialPropertyBlock();
            foreach (var renderer in actor.GetComponentsInChildren<UnityEngine.Renderer>())
            {
                renderer.GetPropertyBlock(properties);
                properties.SetFloat(ActorId, 1);
                renderer.SetPropertyBlock(properties);
            }
        }
    }
}

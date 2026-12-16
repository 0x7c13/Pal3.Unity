// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Core.Command.SceCommands;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    internal static class ScenePlaneFog
    {
        internal const float DefaultEnd = 100f;
        private static readonly int PlaneId = Shader.PropertyToID("_Pal3PlaneFog");
        private static readonly int ColorId = Shader.PropertyToID("_Pal3PlaneFogColor");
        private static readonly int ReceiverId = Shader.PropertyToID("_Pal3PlaneFogReceiver");
        private static MaterialPropertyBlock _properties;
        private static bool _enabled;

        internal static void Set(SceneEnablePlaneFogCommand command, GameBoxVector3? normal = null, float end = 0f)
        {
            // Command 139 and older snapshots use a horizontal plane with a
            // 100-unit ramp. Mirror X and convert only the distance to Unity units.
            var n = normal ?? new GameBoxVector3(0, 1, 0);
            float distance = end > 0f ? end : DefaultEnd;
            var plane = new Vector4(-n.X, n.Y, n.Z, command.Height.ToUnityDistance()) / distance.ToUnityDistance();
            // A very small positive end can underflow during unit conversion.
            if (!float.IsFinite(plane.x) || !float.IsFinite(plane.y) || !float.IsFinite(plane.z) || !float.IsFinite(plane.w))
                plane = new Vector4(0, 1f / DefaultEnd.ToUnityDistance(), 0, command.Height / DefaultEnd);
            _enabled = true;
            Shader.SetGlobalVector(PlaneId, plane);
            // Both D3D renderers pack the first color argument into the low
            // byte of D3DRS_FOGCOLOR (blue). Keep command and ARC order intact.
            Shader.SetGlobalColor(ColorId, new UnityEngine.Color(command.Blue / 255f, command.Green / 255f, command.Red / 255f, 1));
        }

        internal static void Clear()
        {
            _enabled = false;
            Shader.SetGlobalVector(PlaneId, Vector4.zero);
        }

        internal static void ApplyToModel(IGameEntity entity)
        {
            if (!_enabled || entity.IsNullOrDisposed() || entity.NativeObject is not GameObject model)
                return;

            // Mark only scene models. Preview cameras share the shaders, and
            // hidden model parts can become visible without being rebuilt.
            _properties ??= new MaterialPropertyBlock();
            foreach (var renderer in model.GetComponentsInChildren<UnityEngine.Renderer>(true))
            {
                renderer.GetPropertyBlock(_properties);
                _properties.SetFloat(ReceiverId, 1);
                renderer.SetPropertyBlock(_properties);
            }
        }
    }
}

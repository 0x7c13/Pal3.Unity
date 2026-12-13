// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Core.DataReader.Msh;
    using Core.DataReader.Mv3;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed class NativeActorInteractionGeometry
    {
        internal readonly struct RawBounds
        {
            internal readonly Vector3 Min, Max;

            internal RawBounds(Vector3 min, Vector3 max)
            {
                Min = min;
                Max = max;
            }

            internal float Radius => .4f * new Vector2(Max.x - Min.x, Max.z - Min.z).magnitude / 20f;
        }

        private readonly GameResourceProvider _resources;
        private readonly Dictionary<(string Model, string Action), RawBounds> _bounds = new();

        internal NativeActorInteractionGeometry(GameResourceProvider resources) => _resources = resources;

        internal bool TryGetBounds(GameActor actor, ActorActionController action, bool initial, out RawBounds bounds)
        {
            string name = initial ? actor.GetIdleAction() : action.GetCurrentAction();
            if (string.IsNullOrEmpty(name) || !actor.HasAction(name))
                name = actor.GetIdleAction();
            var key = (actor.Name, name);
            if (_bounds.TryGetValue(key, out bounds))
                return true;
            if (!actor.HasAction(name))
                return false;
            string path = actor.AnimationType == ActorAnimationType.Vertex
                ? actor.GetActionFilePath(name) : actor.GetMeshFilePath(name);
            if (!_resources.FileExists(path))
                return false;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            if (actor.AnimationType == ActorAnimationType.Vertex)
            {
                // Native morph actors use the action's header AABBs. The 1270
                // vertex codec scale does not apply to these floating bounds.
                foreach (var mesh in _resources.GetGameResourceFile<Mv3File>(path).Meshes)
                {
                    min = Vector3.Min(min, ToVector(mesh.GameBoxBoundsMin));
                    max = Vector3.Max(max, ToVector(mesh.GameBoxBoundsMax));
                }
            }
            else
            {
                // Bone actors compute their collision box from raw MSH vertices
                // at load time, without bone matrices or the current animation.
                foreach (var mesh in _resources.GetGameResourceFile<MshFile>(path).SubMeshes)
                    foreach (var vertex in mesh.Vertices)
                    {
                        min = Vector3.Min(min, ToVector(vertex.GameBoxPosition));
                        max = Vector3.Max(max, ToVector(vertex.GameBoxPosition));
                    }
            }
            if (!float.IsFinite(min.x) || !float.IsFinite(max.x))
                return false;
            bounds = new RawBounds(min, max);
            _bounds[key] = bounds;
            return true;
        }

        internal static bool RayHits(RawBounds bounds, Vector3 renderPosition, Ray ray)
        {
            Vector3 offset = ToVector(renderPosition.ToGameBoxPosition());
            var nativeRay = new Ray(ToVector(ray.origin.ToGameBoxPosition()), ToVector(ray.direction.ToGameBoxPosition(1f)));
            // Role.IsCollideRay adds render position only. Its collision box
            // deliberately ignores the role's facing and render scale.
            return NativeRayIntersection.HitAabb(nativeRay, bounds.Min + offset, bounds.Max + offset);
        }

        internal static bool IsInCameraView(RawBounds bounds, IGameEntity entity, Plane[] planes)
        {
            var transform = (Transform)entity.Transform.NativeObject;
            Matrix4x4 matrix = transform.localToWorldMatrix;
            foreach (Plane plane in planes)
            {
                bool inside = false;
                for (int corner = 0; corner < 8; corner++)
                {
                    var local = new GameBoxVector3((corner & 1) == 0 ? bounds.Min.x : bounds.Max.x,
                        (corner & 2) == 0 ? bounds.Min.y : bounds.Max.y,
                        (corner & 4) == 0 ? bounds.Min.z : bounds.Max.z).ToUnityPosition();
                    if (plane.GetDistanceToPoint(matrix.MultiplyPoint3x4(local)) >= 0)
                    {
                        inside = true;
                        break;
                    }
                }
                if (!inside)
                    return false;
            }
            return true;
        }

        private static Vector3 ToVector(GameBoxVector3 value) => new(value.X, value.Y, value.Z);
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        // The sampled pose changes every frame. The wider action bounds only
        // change when SetAction commits another model.
        private static Bounds? BodyBounds(ActorView actor) =>
            actor.Renderer != null && actor.Renderer.IsInitialized ? actor.Renderer.GetMeshBounds() : null;

        private static bool Selectable(ActorView actor) =>
            actor.Visible && actor.Renderer?.IsFullyTransparent != true && actor.Model?.Meshes.Length > 0;

        public bool TryActorSelectionPoint(string id, Rect viewport, out Vector2 point)
        {
            point = default;
            return _actors.TryGetValue(id, out var actor) && Selectable(actor) &&
                View.Project(actor.Object.transform.TransformPoint((BodyBounds(actor) ?? actor.ActionBounds).center), viewport, out point);
        }

        public string PickActor(Vector2 point, Rect viewport, IEnumerable<string> candidates)
        {
            if (!viewport.Contains(point))
                return null;

            Ray ray = View.ScreenRay(point, viewport);
            string body = null, pose = null, animation = null;
            float bodyDepth = float.PositiveInfinity, poseDepth = float.PositiveInfinity, animationDepth = float.PositiveInfinity;
            (ActorView Actor, Ray Ray, float Entry) pending = default;

            // The HUD reuses a list every frame. Avoid boxing its enumerator.
            if (candidates is IReadOnlyList<string> list)
            {
                for (int i = 0; i < list.Count; i++)
                    Consider(list[i]);
            }
            else
            {
                foreach (string id in candidates)
                    Consider(id);
            }
            return body ?? pose ?? animation;

            void Consider(string id)
            {
                if (!_actors.TryGetValue(id, out var actor) || !Selectable(actor))
                    return;

                Transform transform = actor.Object.transform;
                var localRay = new Ray(transform.InverseTransformPoint(ray.origin), transform.InverseTransformVector(ray.direction));
                if (BodyBounds(actor) is not { } bounds || !bounds.IntersectRay(localRay, out float distance))
                {
                    if (pose == null && actor.ActionBounds.IntersectRay(localRay, out float entry))
                    {
                        float depth = Depth(transform, localRay, entry);
                        if (depth < animationDepth)
                        {
                            animationDepth = depth;
                            animation = id;
                        }
                    }
                    return;
                }

                // With just one intersected pose, its body and the forgiving
                // bounds fallback select the same actor. Defer triangles until
                // another pose could be visible through a gap in the first.
                float boxDepth = Depth(transform, localRay, distance);
                if (pose == null)
                {
                    pending = (actor, localRay, boxDepth);
                }
                else
                {
                    // Test the nearer box first. Its surface can rule out the
                    // farther mesh even when the actor list is back to front.
                    bool nearer = pending.Actor != null && boxDepth < pending.Entry;
                    if (nearer)
                        CheckBody(id, actor, localRay);
                    if (pending.Actor != null)
                    {
                        if (pending.Entry <= bodyDepth)
                            CheckBody(pose, pending.Actor, pending.Ray, preferTie: true);
                        pending = default;
                    }
                    if (!nearer && boxDepth < bodyDepth)
                        CheckBody(id, actor, localRay);
                }
                if (boxDepth < poseDepth)
                {
                    poseDepth = boxDepth;
                    pose = id;
                }
            }

            void CheckBody(string id, ActorView actor, Ray localRay, bool preferTie = false)
            {
                if (!actor.Renderer.RaycastBody(localRay, out float hit))
                    return;
                float depth = Depth(actor.Object.transform, localRay, hit);
                // Preserve candidate order on exact ties after reordering the tests.
                if (depth < bodyDepth || preferTie && depth == bodyDepth)
                {
                    bodyDepth = depth;
                    body = id;
                }
            }

            float Depth(Transform transform, Ray localRay, float distance) =>
                distance <= 0f ? 0f : (transform.TransformPoint(localRay.GetPoint(distance)) - ray.origin).sqrMagnitude;
        }

        public void SetSelection(IReadOnlyCollection<string> actors, double presentationSeconds)
        {
            float luminance = .65f + .35f * MathF.Sin((float)presentationSeconds * 7.8f);
            foreach (var actor in _actors)
                actor.Value.Renderer?.SetSelectionLuminance(actors.Contains(actor.Key) ? luminance : -1);
        }
    }
}

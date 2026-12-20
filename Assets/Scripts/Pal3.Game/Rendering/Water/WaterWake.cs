// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using UnityEngine;

    // One wake per sailing scene. Integrate travel at the simulation rate, independently
    // of render frames, so a gear change never jumps the phase of the foam.
    internal sealed class WaterWake
    {
        private Vector2 _trailHeading;
        private float _travel;
        private float _strength;

        internal Transform Hull
        {
            get;
        }

        internal WaterWake(Transform hull = null)
        {
            Hull = hull;
        }

        internal Vector4 Frame
        {
            get; private set;
        }

        internal Vector4 Motion
        {
            get; private set;
        }

        internal void Advance(Vector3 position, Vector2 velocity, float deltaTime)
        {
            float speed = velocity.magnitude;
            float distance = speed * deltaTime;
            // Keep the wake at its last unit heading while the boat slows to a stop.
            Vector2 heading = speed > 0.001f ? velocity / speed : new Vector2(Frame.z, Frame.w);
            if (_trailHeading == Vector2.zero)
            {
                _trailHeading = heading;
            }

            _trailHeading = Vector2.Lerp(_trailHeading, heading, distance / (2.4f + distance));
            float turn = heading.x * _trailHeading.y - heading.y * _trailHeading.x;
            _travel += distance;
            _strength = Mathf.MoveTowards(_strength, Mathf.Clamp01(speed / 5f), deltaTime * 4f);
            Frame = new Vector4(position.x, position.z, heading.x, heading.y);
            Motion = new Vector4(_strength, _travel, turn, 0f);
        }
    }
}

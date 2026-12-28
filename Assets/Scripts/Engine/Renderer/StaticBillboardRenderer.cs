// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Renderer
{
    using Core.Implementation;
    using UnityEngine;

    public class StaticBillboardRenderer : TickableGameEntityScript
    {
        private Camera _camera;

        internal bool FollowCameraPitch
        {
            get; set;
        }

        protected override void OnLateUpdateGameEntity(float deltaTime)
        {
            // A leader change can create the jump marker while the world camera is disabled.
            if (_camera == null)
            {
                _camera = Camera.main;
                if (_camera == null)
                    return;
            }
            Quaternion rotation = _camera.transform.rotation;
            Transform.Rotation = FollowCameraPitch ? rotation : Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);
        }
    }
}
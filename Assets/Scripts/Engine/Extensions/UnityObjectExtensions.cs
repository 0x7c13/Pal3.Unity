// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Extensions
{
    using UnityEngine;

    public static class UnityObjectExtensions
    {
        public static Vector3 GetViewPosition(this Camera source) => source.cameraToWorldMatrix.GetColumn(3);

        public static Pose GetViewPose(this Camera source)
        {
            // A scripted view matrix can move the eye independently of the
            // camera transform. Unity view space looks down negative Z.
            Matrix4x4 viewToWorld = source.cameraToWorldMatrix;
            return new Pose(viewToWorld.GetColumn(3),
                Quaternion.LookRotation(-viewToWorld.GetColumn(2), viewToWorld.GetColumn(1)));
        }

        public static void SetPoseFromView(this Transform target, Camera source)
        {
            Pose pose = source.GetViewPose();
            target.SetPositionAndRotation(pose.position, pose.rotation);
        }

        public static void Destroy(this UnityEngine.Object obj)
        {
            if (obj != null)
            {
#if UNITY_EDITOR
                // Model renderers are also used in isolated editor preview scenes.
                if (!UnityEngine.Application.isPlaying)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                    return;
                }
#endif
                UnityEngine.Object.Destroy(obj);
            }
        }
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(360, "插值相机朝向、距离和镜头位置并等待")]
    public sealed class CameraInterpolateTransformCommand : ICommand
    {
        public CameraInterpolateTransformCommand(float yaw, float pitch, float distance, float gameBoxXPosition, float gameBoxYPosition, float gameBoxZPosition, float duration)
        {
            Yaw = yaw;
            Pitch = pitch;
            Distance = distance;
            GameBoxXPosition = gameBoxXPosition;
            GameBoxYPosition = gameBoxYPosition;
            GameBoxZPosition = gameBoxZPosition;
            Duration = duration;
        }

        public float Yaw
        {
            get;
        }

        public float Pitch
        {
            get;
        }

        public float Distance
        {
            get;
        }

        public float GameBoxXPosition
        {
            get;
        }

        public float GameBoxYPosition
        {
            get;
        }

        public float GameBoxZPosition
        {
            get;
        }

        public float Duration
        {
            get;
        }
    }
}

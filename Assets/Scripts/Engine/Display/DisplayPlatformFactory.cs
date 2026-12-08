// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    public static class DisplayPlatformFactory
    {
        public static IDisplayPlatform Create()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidDisplayPlatform(message => Engine.Logging.EngineLogger.LogWarning(message));
#else
            return new UnityDisplayPlatform();
#endif
        }
    }
}

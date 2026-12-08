// Copyright (c) 2026. See LICENSE in the project root.

namespace Engine.Utilities
{
    using UnityEngine;

    public static class AndroidDisplayRefreshRate
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private static int _requested;
        private static int _width;
        private static int _height;
        private static bool _focused;
        private static float _retryAfter;
#endif

        // RenderingSettingsManager ticks this, but JNI runs only for a changed
        // preference, focus return or resolution change, never every frame.
        public static void Apply(int requested)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Application.isFocused)
            {
                _focused = false;
                return;
            }
            if (_focused && _requested == requested && _width == Screen.width && _height == Screen.height)
                return;
            if (Time.realtimeSinceStartup < _retryAfter)
                return;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null)
                    return;
                using var bridge = new AndroidJavaClass("com.jackil.pal3.DisplayRefreshRate");
                bridge.CallStatic("apply", activity, requested);
                _requested = requested;
                _width = Screen.width;
                _height = Screen.height;
                _focused = true;
            }
            catch (System.Exception)
            {
                // Retry later if the activity or Android bridge is not ready.
                _retryAfter = Time.realtimeSinceStartup + 5;
            }
#endif
        }
    }
}

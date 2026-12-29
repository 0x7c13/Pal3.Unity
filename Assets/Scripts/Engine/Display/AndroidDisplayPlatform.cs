// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;
    using UnityEngine;

    // JNI is confined to the platform port, called by the controller at 1 Hz
    // or on an explicit preference/lifecycle change, never by the frame loop.
    public sealed class AndroidDisplayPlatform : IDisplayPlatform
    {
        [Serializable]
        private sealed class Snapshot
        {
            public int[] modeIds = null;
            public float[] refreshRates = null;
            public float currentRefreshRate = 0;
            public int completedGeneration = 0;
            public bool windowApplied = false;
            public bool surfaceApplied = false;
        }

        private readonly Action<string> _warn;
        private string _receiptState = "no receipt";
        private AndroidJavaObject _bridge;
        private DisplayCapabilities _capabilities = new(DisplayPlatformKind.Android, 60, null);
        private FrameRatePlan _plan;
        private int _generation;
        private int _awaitingGeneration;
        private bool _pending;
        private bool _hasPlan;
        private float _backoffAfter;
        private const int InitialRetrySeconds = 3;
        private int _retrySeconds = InitialRetrySeconds;
        private float _submitRetryAfter;
        private bool _dirty = true;

        public AndroidDisplayPlatform(Action<string> warn = null)
        {
            _warn = warn;
        }

        public DisplayCapabilities ReadCapabilities()
        {
            if (Time.realtimeSinceStartup < _backoffAfter)
                return _capabilities;
            try
            {
                using var activity = CurrentActivity();
                if (activity == null)
                {
                    Backoff("current Activity is unavailable");
                    return _capabilities;
                }
                _bridge ??= new AndroidJavaObject("com.jackil.pal3.DisplayRefreshRate");
                string json = _bridge.Call<string>("poll", activity);
                if (!string.IsNullOrEmpty(json))
                {
                    Snapshot snapshot = JsonUtility.FromJson<Snapshot>(json);
                    if (snapshot.modeIds != null && snapshot.refreshRates != null &&
                        snapshot.modeIds.Length == snapshot.refreshRates.Length && snapshot.modeIds.Length > 0)
                    {
                        var modes = new DisplayMode[snapshot.modeIds.Length];
                        for (int i = 0; i < modes.Length; i++)
                            modes[i] = new DisplayMode(snapshot.modeIds[i], snapshot.refreshRates[i]);
                        _capabilities = new DisplayCapabilities(DisplayPlatformKind.Android, snapshot.currentRefreshRate, modes);
                    }
                    if (_awaitingGeneration != 0 && snapshot.completedGeneration == _awaitingGeneration)
                    {
                        _pending = !snapshot.windowApplied || !snapshot.surfaceApplied;
                        if (_pending)
                            _receiptState = $"window={snapshot.windowApplied}, surface={snapshot.surfaceApplied}";
                        else
                        {
                            _retrySeconds = InitialRetrySeconds;
                            _submitRetryAfter = 0;
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                Backoff($"{exception.GetType().Name}: {exception.Message}");
            }
            return _capabilities;
        }

        public void Apply(FrameRatePlan plan)
        {
            if (_dirty || !_hasPlan || plan.FrameRate != _plan.FrameRate ||
                plan.PresentationRate != _plan.PresentationRate || !plan.Mode.Equals(_plan.Mode))
            {
                _plan = plan;
                _hasPlan = true;
                _pending = true;
                _awaitingGeneration = 0;
                _submitRetryAfter = 0;
                _retrySeconds = InitialRetrySeconds;
                _dirty = false;
            }
            if (!_pending || !_plan.Mode.HasNativeId || Time.realtimeSinceStartup < _backoffAfter ||
                Time.realtimeSinceStartup < _submitRetryAfter)
                return;
            try
            {
                using var activity = CurrentActivity();
                if (activity == null)
                {
                    Backoff("current Activity is unavailable");
                    return;
                }
                _bridge ??= new AndroidJavaObject("com.jackil.pal3.DisplayRefreshRate");
                Submit(activity);
            }
            catch (Exception exception)
            {
                Backoff($"{exception.GetType().Name}: {exception.Message}");
            }
        }

        private void Submit(AndroidJavaObject activity)
        {
            if (_awaitingGeneration != 0 && _submitRetryAfter > 0)
            {
                if (_retrySeconds == InitialRetrySeconds)
                    _warn?.Invoke($"Android display request {_awaitingGeneration} incomplete ({_receiptState}); retrying.");
                _retrySeconds = Math.Min(60, _retrySeconds * 2);
            }
            _receiptState = "no receipt";
            _generation++;
            _awaitingGeneration = _generation;
            _bridge.Call("request", activity, _generation, _plan.Mode.Id, (float)_plan.Mode.RefreshRate, (float)_plan.PresentationRate);
            // Posting is not completion. Poll the generation's receipt before
            // considering it applied; UI failures and missing surfaces retry.
            _submitRetryAfter = Time.realtimeSinceStartup + _retrySeconds;
        }

        private static AndroidJavaObject CurrentActivity()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return player.GetStatic<AndroidJavaObject>("currentActivity");
        }

        private void Backoff(string reason)
        {
            _pending = _hasPlan;
            _awaitingGeneration = 0;
            _backoffAfter = Time.realtimeSinceStartup + 3;
            _warn?.Invoke($"Android display bridge unavailable ({reason}); retrying in 3 seconds.");
        }

        public void Invalidate()
        {
            _dirty = true;
            _backoffAfter = 0;
        }

        public void Dispose()
        {
            if (_bridge == null)
                return;
            try
            {
                using var activity = CurrentActivity();
                if (activity != null)
                    _bridge.Call("close", activity);
            }
            catch (Exception exception)
            {
                // Activity teardown must not prevent the remaining services' disposal.
                _warn?.Invoke($"Android display bridge cleanup failed: {exception.GetType().Name}: {exception.Message}");
            }
            _bridge.Dispose();
            _bridge = null;
        }
    }
}

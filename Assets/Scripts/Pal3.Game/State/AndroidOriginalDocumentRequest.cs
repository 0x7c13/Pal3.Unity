// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
#if !UNITY_EDITOR && UNITY_ANDROID
    using System;
    using System.Threading;
    using Engine.Logging;
    using UnityEngine;

    internal sealed class AndroidOriginalDocumentRequest : IOriginalDocumentRequest
    {
        private const string PickerClassName = "com.jackil.pal3.OriginalSavePicker";

        // Resolved once on the Unity main thread so background Dispose continuations
        // can invoke release(token) through the app class loader after attaching JNI.
        private static AndroidJavaClass _pickerClass;

        private readonly string _token;
        private readonly AndroidJavaClass _picker;
        private readonly int _mainThreadId;
        private int _released;

        private AndroidOriginalDocumentRequest(string token, AndroidJavaClass picker, int mainThreadId)
        {
            _token = token;
            _picker = picker;
            _mainThreadId = mainThreadId;
        }

        internal static IOriginalDocumentRequest Open(OriginalDocumentKind kind)
        {
            string token = Guid.NewGuid().ToString("N");
            try
            {
                _pickerClass ??= new AndroidJavaClass(PickerClassName);
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null)
                    return null;

                bool opened = _pickerClass.CallStatic<bool>("open", activity, token, (int)kind);
                return opened
                    ? new AndroidOriginalDocumentRequest(token, _pickerClass, Environment.CurrentManagedThreadId)
                    : null;
            }
            catch (AndroidJavaException exception)
            {
                EngineLogger.LogWarning($"Unable to open Android original document picker: {exception.Message}");
                return null;
            }
        }

        public OriginalDocumentSelection Poll()
        {
            if (Volatile.Read(ref _released) != 0)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled);

            try
            {
                string json = _picker.CallStatic<string>("pollResultJson", _token);
                return OriginalDocumentSelection.FromJson(json);
            }
            catch (AndroidJavaException exception)
            {
                EngineLogger.LogWarning($"Unable to poll Android original document picker: {exception.Message}");
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: exception.Message);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;

            bool needAttach = Environment.CurrentManagedThreadId != _mainThreadId;
            bool attached = false;
            try
            {
                if (needAttach)
                    attached = AndroidJNI.AttachCurrentThread() == 0;
                if (!needAttach || attached)
                    _picker.CallStatic("release", _token);
            }
            catch (AndroidJavaException exception)
            {
                EngineLogger.LogWarning($"Unable to release Android original document request: {exception.Message}");
            }
            finally
            {
                if (attached)
                    AndroidJNI.DetachCurrentThread();
            }
        }
    }
#endif
}

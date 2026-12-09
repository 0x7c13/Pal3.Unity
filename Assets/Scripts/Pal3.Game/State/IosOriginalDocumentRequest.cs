// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
#if !UNITY_EDITOR && UNITY_IOS
    using System.Runtime.InteropServices;
    using System.Threading;
    using Engine.Logging;
#endif

    internal static class OriginalDocumentPicker
    {
        internal static Func<OriginalDocumentKind, IOriginalDocumentRequest> CreateFactory()
        {
#if !UNITY_EDITOR && UNITY_IOS
            return IosOriginalDocumentRequest.Open;
#elif !UNITY_EDITOR && UNITY_ANDROID
            return AndroidOriginalDocumentRequest.Open;
#else
            return null;
#endif
        }

        internal static Func<OriginalDocumentKind, IOriginalDocumentRequest> CreateGameDataFolderFactory()
        {
#if !UNITY_EDITOR && UNITY_IOS
            return IosOriginalDocumentRequest.Open;
#else
            return null;
#endif
        }
    }

#if !UNITY_EDITOR && UNITY_IOS
    internal sealed class IosOriginalDocumentRequest : IOriginalDocumentRequest
    {
        private readonly string _token;
        private int _released;

        private IosOriginalDocumentRequest(string token) => _token = token;

        internal static IOriginalDocumentRequest Open(OriginalDocumentKind kind)
        {
            string token = Guid.NewGuid().ToString("N");
            int nativeKind = kind == OriginalDocumentKind.SaveFolder ? (int)OriginalDocumentKind.Save : (int)kind;
            try
            {
                return PAL3OriginalDocumentsOpen(token, nativeKind) == 1 ? new IosOriginalDocumentRequest(token) : null;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                EngineLogger.LogWarning($"Unable to open iOS documents: {exception.Message}");
                return null;
            }
        }

        public OriginalDocumentSelection Poll()
        {
            if (Volatile.Read(ref _released) != 0)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled);
            IntPtr value = PAL3OriginalDocumentsCopyResult(_token);
            if (value == IntPtr.Zero)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Document request is unavailable.");
            try
            {
                return OriginalDocumentSelection.FromJson(Marshal.PtrToStringUTF8(value));
            }
            finally
            {
                PAL3OriginalDocumentsFree(value);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;
            PAL3OriginalDocumentsRelease(_token);
        }

        [DllImport("__Internal")]
        private static extern int PAL3OriginalDocumentsOpen(string token, int kind);

        [DllImport("__Internal")]
        private static extern IntPtr PAL3OriginalDocumentsCopyResult(string token);

        [DllImport("__Internal")]
        private static extern void PAL3OriginalDocumentsFree(IntPtr value);

        [DllImport("__Internal")]
        private static extern void PAL3OriginalDocumentsRelease(string token);
    }
#endif
}

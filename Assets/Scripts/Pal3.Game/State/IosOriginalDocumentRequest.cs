// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
#if !UNITY_EDITOR && UNITY_IOS
    using System.Runtime.InteropServices;
    using Engine.Logging;
    using Newtonsoft.Json;
#endif

    internal static class OriginalDocumentPicker
    {
        internal static Func<OriginalDocumentKind, IOriginalDocumentRequest> CreateFactory()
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
        private bool _released;

        private sealed class Response
        {
            public int status;
            public string[] paths;
            public string error;
        }

        private IosOriginalDocumentRequest(string token) => _token = token;

        internal static IOriginalDocumentRequest Open(OriginalDocumentKind kind)
        {
            string token = Guid.NewGuid().ToString("N");
            try
            {
                return PAL3OriginalDocumentsOpen(token, (int)kind) == 1 ? new IosOriginalDocumentRequest(token) : null;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                EngineLogger.LogWarning($"Unable to open iOS documents: {exception.Message}");
                return null;
            }
        }

        public OriginalDocumentSelection Poll()
        {
            if (_released)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled);
            IntPtr value = PAL3OriginalDocumentsCopyResult(_token);
            if (value == IntPtr.Zero)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Document request is unavailable.");
            try
            {
                Response response = JsonConvert.DeserializeObject<Response>(Marshal.PtrToStringUTF8(value));
                if (response == null || response.status is < 0 or > 3)
                    return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Invalid document-picker response.");
                return new OriginalDocumentSelection((OriginalDocumentStatus)response.status, response.paths, response.error);
            }
            catch (JsonException exception)
            {
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: exception.Message);
            }
            finally
            {
                PAL3OriginalDocumentsFree(value);
            }
        }

        public void Dispose()
        {
            if (_released)
                return;
            _released = true;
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

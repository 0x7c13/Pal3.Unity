// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    internal enum OriginalDocumentKind
    {
        Save = 0,
        Unlocks = 1,
        Completion = 2,
    }

    internal enum OriginalDocumentStatus
    {
        Pending = 0,
        Selected = 1,
        Cancelled = 2,
        Failed = 3,
    }

    internal sealed class OriginalDocumentSelection
    {
        private readonly string[] _paths;

        internal OriginalDocumentStatus Status
        {
            get;
        }

        internal string[] Paths => (string[])_paths.Clone();

        internal string Error
        {
            get;
        }

        internal OriginalDocumentSelection(OriginalDocumentStatus status, string[] paths = null, string error = null)
        {
            Status = status;
            _paths = paths == null ? Array.Empty<string>() : (string[])paths.Clone();
            Error = error;
        }
    }

    internal interface IOriginalDocumentRequest : IDisposable
    {
        OriginalDocumentSelection Poll();
    }

    internal sealed class OriginalDocumentBytes
    {
        internal OriginalArchiveBytes[] Archives;

        internal byte[] Data
        {
            get;
        }

        internal byte[] Screenshot
        {
            get;
        }

        internal Exception Error
        {
            get;
        }

        internal OriginalDocumentBytes(byte[] data, byte[] screenshot, Exception error = null)
        {
            Data = data;
            Screenshot = screenshot;
            Error = error;
        }
    }

    // The file lease belongs to this session until its worker stops reading.
    // Losing a menu owner invalidates delivery immediately, but never deletes
    // staging files underneath a reader that already owns them.
    internal sealed class OriginalDocumentSession : IDisposable
    {
        private readonly IOriginalDocumentRequest _request;
        private readonly OriginalDocumentKind _kind;
        private readonly Func<OriginalDocumentKind, string[], OriginalDocumentBytes> _reader;
        private OriginalDocumentSelection _selection;
        private Task<OriginalDocumentBytes> _read;
        private int _disposed;

        internal OriginalDocumentSession(IOriginalDocumentRequest request, OriginalDocumentKind kind,
            Func<OriginalDocumentKind, string[], OriginalDocumentBytes> reader = null)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
            if (kind is not (OriginalDocumentKind.Save or OriginalDocumentKind.Unlocks or OriginalDocumentKind.Completion))
                throw new ArgumentOutOfRangeException(nameof(kind));
            _kind = kind;
            _reader = reader ?? ReadSelection;
        }

        internal OriginalDocumentSelection Poll()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled);
            if (_selection != null)
                return _selection;
            OriginalDocumentSelection result = _request.Poll();
            if (result == null || !Enum.IsDefined(typeof(OriginalDocumentStatus), result.Status))
                result = new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Invalid document-picker response.");
            if (result.Status != OriginalDocumentStatus.Pending)
                _selection = new OriginalDocumentSelection(result.Status, result.Paths, result.Error);
            return _selection ?? result;
        }

        internal Task<OriginalDocumentBytes> StartRead()
        {
            if (Volatile.Read(ref _disposed) != 0 || _selection?.Status != OriginalDocumentStatus.Selected || _read != null)
                throw new InvalidOperationException("A document selection may be read only once by its live owner.");
            string[] paths = _selection.Paths;
            _read = Task.Run(() =>
            {
                try
                {
                    return _reader(_kind, paths);
                }
                catch (Exception exception)
                {
                    return new OriginalDocumentBytes(null, null, exception);
                }
            });
            return _read;
        }

        internal static OriginalDocumentBytes ReadSelection(OriginalDocumentKind kind, string[] paths)
        {
            try
            {
                if (kind == OriginalDocumentKind.Save && paths is { Length: 1 } && Directory.Exists(paths[0]))
                    return new OriginalDocumentBytes(null, null) { Archives = OriginalSaveFolder.Read(paths[0]) };
                string archive;
                string screenshot = null;
                if (kind == OriginalDocumentKind.Save)
                {
                    // Preserve the whole selection, including an unreadable
                    // optional JPEG, until its filename pairing is checked.
                    if (!SaveScreenshot.SelectOriginalDocuments(paths, Path.GetFileName, out archive, out screenshot))
                        throw new InvalidDataException("Choose one archive and optionally its matching screenshot.");
                }
                else
                {
                    if (kind is not (OriginalDocumentKind.Unlocks or OriginalDocumentKind.Completion) ||
                        paths is not { Length: 1 } || string.IsNullOrEmpty(paths[0]))
                        throw new InvalidDataException("Choose one original record.");
                    archive = paths[0];
                    string extension = Path.GetExtension(archive);
                    bool validExtension = kind == OriginalDocumentKind.Completion
                        ? string.Equals(extension, ".arc", StringComparison.OrdinalIgnoreCase)
                        : string.Equals(extension, ".reg", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase);
                    if (!validExtension)
                        throw new InvalidDataException("The selected document has an unsupported extension.");
                }
                int maximum = kind == OriginalDocumentKind.Unlocks
                    ? OriginalUnlockRecords.MaximumBytes : SaveSlotStore.MaximumFileBytes;
                byte[] data = ReadFile(archive, maximum);
                byte[] image = screenshot == null ? null : SaveScreenshot.ReadOptional(() =>
                    ReadFile(screenshot, SaveScreenshot.MaximumBytes));
                return new OriginalDocumentBytes(data, image);
            }
            catch (Exception exception)
            {
                // A detached reader must always observe its own failure, even
                // if its original menu no longer waits for the result.
                return new OriginalDocumentBytes(null, null, exception);
            }
        }

        private static byte[] ReadFile(string path, int maximum)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return SaveSlotStore.ReadBounded((buffer, count) => stream.Read(buffer, 0, count), maximum);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            Task<OriginalDocumentBytes> read = _read;
            if (read == null || read.IsCompleted)
            {
                _request.Dispose();
                return;
            }
            _ = read.ContinueWith(_ => _request.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}

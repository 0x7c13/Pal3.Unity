// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    internal enum OriginalDocumentKind
    {
        Save = 0,
        Unlocks = 1,
        Completion = 2,
        SaveFolder = 3,
        GameDataFolder = 4,
        Plugin = 5,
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

        internal static OriginalDocumentSelection FromJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Document request is unavailable.");
            try
            {
                JObject response = JObject.Parse(json);
                if (response["status"]?.Type != JTokenType.Integer ||
                    !int.TryParse(response["status"].ToString(), out int status) || status is < 0 or > 3)
                    return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Invalid document-picker response.");
                JToken paths = response["paths"];
                if (paths != null && paths.Type != JTokenType.Null &&
                    (paths is not JArray || paths.Any(path => path.Type is not (JTokenType.String or JTokenType.Null))))
                    return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Invalid document-picker paths.");
                return new OriginalDocumentSelection((OriginalDocumentStatus)status,
                    paths is JArray array ? array.Select(path => (string)path).ToArray() : null,
                    response["error"]?.Type == JTokenType.String ? (string)response["error"] : null);
            }
            catch (JsonException exception)
            {
                return new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: exception.Message);
            }
        }
    }

    internal interface IOriginalDocumentRequest : IDisposable
    {
        OriginalDocumentSelection Poll();
    }

    internal sealed class OriginalDocumentBytes
    {
        internal OriginalArchiveBytes[] Archives;
        internal string ArchiveName;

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
        private readonly CancellationTokenSource _cancel = new();
        private Task<OriginalDocumentBytes> _read;
        private int _disposed;

        internal OriginalDocumentSession(IOriginalDocumentRequest request, OriginalDocumentKind kind,
            Func<OriginalDocumentKind, string[], OriginalDocumentBytes> reader = null)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
            if (kind is not (OriginalDocumentKind.Save or OriginalDocumentKind.Unlocks or OriginalDocumentKind.Completion or OriginalDocumentKind.SaveFolder))
                throw new ArgumentOutOfRangeException(nameof(kind));
            _kind = kind;
            _reader = reader;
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
            var token = _cancel.Token;
            _read = Task.Run(() =>
            {
                try
                {
                    return _reader != null ? _reader(_kind, paths) : ReadSelection(_kind, paths, token);
                }
                catch (Exception exception)
                {
                    return new OriginalDocumentBytes(null, null, exception);
                }
            });
            return _read;
        }

        internal static OriginalDocumentBytes ReadSelection(OriginalDocumentKind kind, string[] paths, CancellationToken token = default)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (kind == OriginalDocumentKind.SaveFolder)
                {
                    if (paths is not { Length: 1 } || string.IsNullOrEmpty(paths[0]) || !Directory.Exists(paths[0]))
                        throw new InvalidDataException("请选择一个存档文件夹。");
                    return new OriginalDocumentBytes(null, null) { Archives = OriginalSaveFolder.Read(paths[0], token) };
                }

                if (kind == OriginalDocumentKind.Save && paths is { Length: 1 } &&
                    !string.IsNullOrEmpty(paths[0]) && Directory.Exists(paths[0]))
                    return new OriginalDocumentBytes(null, null) { Archives = OriginalSaveFolder.Read(paths[0], token) };

                if (kind == OriginalDocumentKind.Save)
                {
                    // Preserve the whole selection, including an unreadable
                    // optional JPEG, until its filename pairing is checked.
                    if (paths == null || paths.Length == 0 || paths.Length > 2 * OriginalSaveFolder.MaximumArchives ||
                        !ValidFilePaths(paths, token) ||
                        !SaveScreenshot.SelectOriginalDocumentBatch(paths, Path.GetFileName, out SaveScreenshot.SelectedOriginalArchive[] selected, token))
                        throw new InvalidDataException("Choose one or more archives and optionally their matching screenshots.");

                    if (selected.Length == 1)
                    {
                        byte[] singleData = ReadFile(selected[0].ArchivePath, SaveSlotStore.MaximumFileBytes);
                        token.ThrowIfCancellationRequested();
                        byte[] singleImage = selected[0].ScreenshotPath == null ? null : SaveScreenshot.ReadOptional(() =>
                            ReadFile(selected[0].ScreenshotPath, SaveScreenshot.MaximumBytes));
                        return new OriginalDocumentBytes(singleData, singleImage) { ArchiveName = Path.GetFileName(selected[0].ArchivePath) };
                    }

                    return new OriginalDocumentBytes(null, null) { Archives = ReadSelectedArchives(selected, token) };
                }

                if (kind is not (OriginalDocumentKind.Unlocks or OriginalDocumentKind.Completion) ||
                    paths is not { Length: 1 } || string.IsNullOrEmpty(paths[0]))
                    throw new InvalidDataException("Choose one original record.");

                string archive = paths[0];
                string extension = Path.GetExtension(archive);
                bool validExtension = kind == OriginalDocumentKind.Completion
                    ? (string.Equals(extension, ".arc", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(extension, ".save", StringComparison.OrdinalIgnoreCase))
                    : string.Equals(extension, ".reg", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase);
                if (!validExtension)
                    throw new InvalidDataException("The selected document has an unsupported extension.");

                int maximum = kind == OriginalDocumentKind.Unlocks
                    ? OriginalUnlockRecords.MaximumBytes : SaveSlotStore.MaximumFileBytes;
                byte[] data = ReadFile(archive, maximum);
                return new OriginalDocumentBytes(data, null);
            }
            catch (Exception exception)
            {
                // A detached reader must always observe its own failure, even
                // if its original menu no longer waits for the result.
                return new OriginalDocumentBytes(null, null, exception);
            }
        }

        private static bool ValidFilePaths(string[] paths, CancellationToken token)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(path) || Directory.Exists(path))
                    return false;
                string full;
                try
                {
                    full = Path.GetFullPath(path);
                }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return false;
                }

                if (!seen.Add(full))
                    return false;
            }

            return true;
        }

        private static OriginalArchiveBytes[] ReadSelectedArchives(SaveScreenshot.SelectedOriginalArchive[] selected, CancellationToken token)
        {
            var archives = new List<OriginalArchiveBytes>(selected.Length);
            long total = 0;
            foreach (SaveScreenshot.SelectedOriginalArchive entry in selected
                .OrderBy(item => Path.GetFileName(item.ArchivePath), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.ArchivePath, StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                byte[] data = ReadFile(entry.ArchivePath, SaveSlotStore.MaximumFileBytes);
                token.ThrowIfCancellationRequested();
                byte[] image = entry.ScreenshotPath == null ? null : SaveScreenshot.ReadOptional(() =>
                    ReadFile(entry.ScreenshotPath, SaveScreenshot.MaximumBytes));
                OriginalSaveFolder.AddToTotal(ref total, data, image);
                archives.Add(new OriginalArchiveBytes
                {
                    Name = Path.GetFileName(entry.ArchivePath),
                    Data = data,
                    Screenshot = image,
                });
            }

            return archives.ToArray();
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
            _cancel.Cancel();
            _cancel.Dispose();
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

    internal sealed class GameDataFolderImportOutcome
    {
        internal string InstalledPath
        {
            get;
        }

        internal Exception Error
        {
            get;
        }

        internal GameDataFolderImportOutcome(string installedPath, Exception error = null)
        {
            InstalledPath = installedPath;
            Error = error;
        }
    }

    // Holds the native staging lease until the off-main-thread import/validation worker stops.
    // Disposing cancels cooperative copy work immediately without deleting staged files under an active reader.
    internal sealed class GameDataFolderSession : IDisposable
    {
        private readonly IOriginalDocumentRequest _request;
        private readonly Func<string, CancellationToken, string> _importer;
        private readonly CancellationTokenSource _cancellation = new();
        private OriginalDocumentSelection _selection;
        private Task<GameDataFolderImportOutcome> _importTask;
        private int _disposed;

        internal GameDataFolderSession(
            IOriginalDocumentRequest request,
            Func<string, CancellationToken, string> importer)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
            _importer = importer ?? throw new ArgumentNullException(nameof(importer));
        }

        internal OriginalDocumentSelection Poll()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return new OriginalDocumentSelection(OriginalDocumentStatus.Cancelled);
            }

            if (_selection != null)
            {
                return _selection;
            }

            OriginalDocumentSelection result = _request.Poll();
            if (result == null || !Enum.IsDefined(typeof(OriginalDocumentStatus), result.Status))
            {
                result = new OriginalDocumentSelection(OriginalDocumentStatus.Failed, error: "Invalid document-picker response.");
            }

            if (result.Status != OriginalDocumentStatus.Pending)
            {
                _selection = new OriginalDocumentSelection(result.Status, result.Paths, result.Error);
            }

            return _selection ?? result;
        }

        internal Task<GameDataFolderImportOutcome> StartImport()
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                _selection?.Status != OriginalDocumentStatus.Selected ||
                _importTask != null)
            {
                throw new InvalidOperationException("A game data folder selection may be imported only once by its live owner.");
            }

            string[] paths = _selection.Paths;
            if (paths is not { Length: 1 } || string.IsNullOrEmpty(paths[0]))
            {
                throw new InvalidDataException("请选择原始游戏数据文件夹根目录。");
            }

            string stagedPath = paths[0];
            CancellationToken token = _cancellation.Token;
            _importTask = Task.Run(() =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    string installedPath = _importer(stagedPath, token);
                    return new GameDataFolderImportOutcome(installedPath);
                }
                catch (Exception exception)
                {
                    return new GameDataFolderImportOutcome(null, exception);
                }
            });
            return _importTask;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore concurrent disposal.
            }

            Task<GameDataFolderImportOutcome> task = _importTask;
            if (task == null || task.IsCompleted)
            {
                _request.Dispose();
                _cancellation.Dispose();
                return;
            }

            _ = task.ContinueWith(_ =>
            {
                _request.Dispose();
                _cancellation.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}

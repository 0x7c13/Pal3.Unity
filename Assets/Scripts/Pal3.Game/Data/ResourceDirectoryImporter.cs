// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Threading;
    using Core.FileSystem;

    /// <summary>Owns only the three local resource directories, never the source or Saves.</summary>
    internal sealed class ResourceDirectoryImporter
    {
        private static readonly ConcurrentDictionary<string, object> Owners = new(StringComparer.Ordinal);
        private readonly object _owner;
        private readonly Func<string, ICpkFileSystem> _validate;
        private readonly Action<string, string> _move;

        internal string TargetPath
        {
            get;
        }

        internal string StagePath => TargetPath + ".importing";

        internal string BackupPath => TargetPath + ".previous";

        internal string ReadyPath => TargetPath + ".import-ready";

        private const string ReadyMarker = "Pal3.ResourceDirectoryImporter/1\n";

        internal ResourceDirectoryImporter(string targetPath, Func<string, ICpkFileSystem> validate,
            Action<string, string> moveDirectory = null)
        {
            TargetPath = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar);
            _owner = Owners.GetOrAdd(TargetPath, _ => new object());
            _validate = validate ?? throw new ArgumentNullException(nameof(validate));
            _move = moveDirectory ?? Directory.Move;
        }

        internal void Recover()
        {
            lock (_owner)
            {
                RecoverCore();
            }
        }

        private void RecoverCore()
        {
            if (Directory.Exists(BackupPath))
            {
                if (!Directory.Exists(TargetPath))
                {
                    if (Directory.Exists(StagePath) && File.Exists(ReadyPath))
                    {
                        if (File.ReadAllText(ReadyPath) != ReadyMarker)
                        {
                            throw new IOException("Unrecognized resource import marker; recovery copies were retained.");
                        }

                        // A failed rollback may have moved the fully checked new copy back to stage.
                        if (CanLoad(StagePath))
                        {
                            _move(StagePath, TargetPath);
                            Load(TargetPath);
                            TryDelete(BackupPath);
                        }
                        else if (CanLoad(BackupPath))
                        {
                            _move(BackupPath, TargetPath);
                        }
                        else
                        {
                            throw new IOException("Neither checked stage nor previous resources could be validated; both were retained.");
                        }
                    }
                    else
                    {
                        _move(BackupPath, TargetPath);
                    }
                }
                else if (CanLoad(TargetPath))
                {
                    TryDelete(BackupPath);
                }
                else if (CanLoad(BackupPath))
                {
                    Directory.Delete(TargetPath, true);
                    _move(BackupPath, TargetPath);
                }
                else
                {
                    throw new IOException("Neither resource directory could be validated; both copies were retained. Retry when storage is accessible.");
                }
            }

            // Any remaining stage is uncommitted; a usable copy has already been retained above.
            if (Directory.Exists(StagePath))
            {
                Directory.Delete(StagePath, true);
            }

            File.Delete(ReadyPath);
        }

        internal ICpkFileSystem Import(Action<string, CancellationToken> copy, CancellationToken cancellationToken)
        {
            lock (_owner)
            {
                return ImportCore(copy, cancellationToken);
            }
        }

        private ICpkFileSystem ImportCore(Action<string, CancellationToken> copy, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecoverCore();
            if (Directory.Exists(BackupPath))
            {
                throw new IOException("The previous resource copy could not be cleaned up. Retry when storage is accessible.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(StagePath);
            bool movedPrevious = false;
            bool promoted = false;
            bool retainRecoveryCopies = false;
            try
            {
                copy(StagePath, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Load(StagePath);
                cancellationToken.ThrowIfCancellationRequested();
                File.WriteAllText(ReadyPath, ReadyMarker);

                // The two renames and rollback form a non-cancelable commit section.
                if (Directory.Exists(TargetPath))
                {
                    _move(TargetPath, BackupPath);
                    movedPrevious = true;
                }

                _move(StagePath, TargetPath);
                promoted = true;
                // CPK instances remember absolute paths: publish a fresh final-root instance.
                ICpkFileSystem result = Load(TargetPath);
                TryDelete(BackupPath);
                return result;
            }
            catch (Exception failure)
            {
                try
                {
                    if (promoted)
                    {
                        _move(TargetPath, StagePath);
                    }

                    if (movedPrevious)
                    {
                        _move(BackupPath, TargetPath);
                    }
                }
                catch (Exception rollbackFailure)
                {
                    retainRecoveryCopies = true;
                    throw new AggregateException("Resource import failed; recovery copies were retained for the next startup.", failure, rollbackFailure);
                }

                throw;
            }
            finally
            {
                if (!retainRecoveryCopies)
                {
                    TryDelete(StagePath);
                    try
                    {
                        File.Delete(ReadyPath);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private bool CanLoad(string path)
        {
            try
            {
                Load(path);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private ICpkFileSystem Load(string path)
        {
            return _validate(path) ?? throw new InvalidDataException("Resource validation returned no file system.");
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

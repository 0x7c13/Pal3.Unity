// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Cpk
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using Lzo;
    using Utilities;

    /// <summary>
    /// Load and create a structural mapping of the internal
    /// file system model within the CPK archive for accessing
    /// the file entities stored inside the archive.
    /// </summary>
    public sealed class CpkArchive
    {
        private const uint CPK_VERSION = 1;
        private const uint CPK_HEADER_MAGIC = 0x_1A_54_53_52;  // CPK header magic label

        private readonly string _filePath;
        private readonly Crc32Hash _crcHash;
        private readonly int _codepage;

        private bool _isInitialized;
        private IDictionary<uint, CpkTableEntity> _crcToTableEntityMap;
        private IDictionary<uint, HashSet<uint>> _fatherCrcToChildCrcTableIndexMap;

        // Lazy init since it's not needed for core functionality
        private Lazy<IDictionary<uint, string>> _crcToFileNameMap;

        // Each reader keeps its own snapshot even if memory pressure evicts the archive mid-read.
        private volatile byte[] _inMemoryArchiveData;

        // A reader or the runtime may still hold the previous buffer after eviction.
        // Never pin it just to accelerate another visit to the same city.
        private WeakReference<byte[]> _previousPreload;

        public CpkArchive(string cpkFilePath, Crc32Hash crcHash, int codepage)
        {
            _filePath = cpkFilePath;
            _crcHash = crcHash;
            _codepage = codepage;
        }

        /// <summary>
        /// Load the CPK file from file system and read header + index table.
        /// </summary>
        public void Init()
        {
            if (_isInitialized) return;

            using Stream stream = _inMemoryArchiveData is { } archiveData ?
                new MemoryStream(archiveData) :
                new FileStream(_filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: 8196,
                    FileOptions.SequentialScan); // Use SequentialScan option to increase reading speed

            CpkHeader header = CoreUtility.ReadStruct<CpkHeader>(stream);

            if (!IsValidCpkHeader(header))
            {
                throw new InvalidDataException($"File: <{_filePath}> is not a valid CPK file");
            }

            int cpkTableEntitySize = Marshal.SizeOf(typeof(CpkTableEntity));
            if (header.TableStart < Marshal.SizeOf<CpkHeader>() || header.TableStart > stream.Length ||
                header.MaxFileCount > (stream.Length - header.TableStart) / cpkTableEntitySize)
                throw new InvalidDataException("CPK index table is outside the archive");
            int indexTableSize = checked(cpkTableEntitySize * (int)header.MaxFileCount);
            byte[] indexTableBuffer = ArrayPool<byte>.Shared.Rent(indexTableSize);

            try
            {
                // Read the whole index table into memory before processing
                // to avoid I/O overhead
                stream.Seek(header.TableStart, SeekOrigin.Begin);
                CoreUtility.ReadExactly(stream, indexTableBuffer.AsSpan(0, indexTableSize));

                uint numOfFiles = header.NumberOfFiles;
                int filesFound = 0;
                int indexTableOffset = 0;

                _crcToTableEntityMap = new Dictionary<uint, CpkTableEntity>((int)numOfFiles);
                _fatherCrcToChildCrcTableIndexMap = new Dictionary<uint, HashSet<uint>>((int)numOfFiles);

                for (uint i = 0; i < header.MaxFileCount; i++)
                {
                    CpkTableEntity tableEntity = CoreUtility.ReadStruct<CpkTableEntity>(
                        indexTableBuffer.AsSpan(), indexTableOffset);
                    indexTableOffset += cpkTableEntitySize;

                    // Skip empty and deleted entries
                    if (tableEntity.IsEmpty() || tableEntity.IsDeleted()) continue;

                    _crcToTableEntityMap[tableEntity.CRC] = tableEntity;

                    if (_fatherCrcToChildCrcTableIndexMap.TryGetValue(
                            tableEntity.FatherCRC, out HashSet<uint> childCrcTable))
                    {
                        childCrcTable.Add(tableEntity.CRC);
                    }
                    else
                    {
                        _fatherCrcToChildCrcTableIndexMap[tableEntity.FatherCRC] =
                            new HashSet<uint> {tableEntity.CRC};
                    }

                    if (++filesFound == numOfFiles) break; // break early if all files are found
                }

                // File names are not needed for core functionality, so we lazy init it.
                // It will only be used for Search/Extract operations.
                _crcToFileNameMap = new Lazy<IDictionary<uint, string>>(GenerateFileNameMap);
                _isInitialized = true;
            }
            finally
            {
                 ArrayPool<byte>.Shared.Return(indexTableBuffer);
            }
        }

        private IDictionary<uint, string> GenerateFileNameMap()
        {
            Dictionary<uint, string> crcToFileNameMap = new (_crcToTableEntityMap.Values.Count);

            using Stream stream = _inMemoryArchiveData is { } archiveData ?
                new MemoryStream(archiveData) :
                new FileStream(_filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: 8196,
                    FileOptions.RandomAccess);

            foreach ((uint crc, CpkTableEntity entity) in _crcToTableEntityMap)
            {
                int extraInfoSize = (int)entity.ExtraInfoSize;
                byte[] extraInfoBuffer = ArrayPool<byte>.Shared.Rent(extraInfoSize);

                try
                {
                    long extraInfoOffset = entity.StartPos + entity.PackedSize;
                    stream.Seek(extraInfoOffset, SeekOrigin.Begin);
                    CoreUtility.ReadExactly(stream, extraInfoBuffer.AsSpan(0, extraInfoSize));
                    int terminator = Array.IndexOf(extraInfoBuffer, (byte)0, 0, extraInfoSize);
                    if (terminator < 0) throw new InvalidDataException("CPK filename has no terminator");
                    string fileName = Encoding.GetEncoding(_codepage).GetString(extraInfoBuffer, 0, terminator);
                    crcToFileNameMap[crc] = fileName;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(extraInfoBuffer);
                }
            }

            return crcToFileNameMap;
        }

        /// <summary>
        /// Check if file exists inside the archive.
        /// </summary>
        /// <param name="fileVirtualPath">Virtualized file path inside CPK archive</param>
        /// <param name="filePathCrcHash">CRC hash of the file path</param>
        /// <returns>True if file exists</returns>
        public bool FileExists(string fileVirtualPath, out uint filePathCrcHash)
        {
            if (!_isInitialized)
            {
                throw new InvalidOperationException("Initialize the archive before accessing its content");
            }
            filePathCrcHash = _crcHash.Compute(fileVirtualPath.Replace('/', CpkConstants.DirectorySeparatorChar).ToLowerInvariant(), _codepage);
            return _crcToTableEntityMap.ContainsKey(filePathCrcHash);
        }

        /// <summary>Read sizes from the index without allocating or decompressing file content.</summary>
        public (long length, long packedLength) GetFileSizes(uint filePathCrcHash)
        {
            if (!_isInitialized)
                throw new InvalidOperationException("Initialize the archive before accessing its content");
            if (!_crcToTableEntityMap.TryGetValue(filePathCrcHash, out CpkTableEntity entry) || entry.IsDirectory())
                throw new FileNotFoundException($"File entry not found: {filePathCrcHash}");
            return (entry.IsCompressed() ? entry.OriginSize : entry.PackedSize, entry.PackedSize);
        }

        /// <summary>
        /// Read all bytes of the give file stored inside the archive.
        /// </summary>
        /// <param name="fileVirtualPathCrcHash">CRC32 hash of the virtualized file path inside CPK archive</param>
        /// <returns>File content in byte array</returns>
        public byte[] ReadAllBytes(uint fileVirtualPathCrcHash) => ReadAllBytes(fileVirtualPathCrcHash, streamCompressedInput: false);

        internal byte[] ReadAllBytes(uint fileVirtualPathCrcHash, bool streamCompressedInput, CancellationToken cancellation = default,
            byte[] destination = null)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_isInitialized)
            {
                throw new InvalidOperationException("Initialize the archive before accessing its content");
            }

            if (!_crcToTableEntityMap.TryGetValue(fileVirtualPathCrcHash, out CpkTableEntity entity))
            {
                throw new FileNotFoundException(
                    $"File <{fileVirtualPathCrcHash}> does not exists in the archive");
            }

            if (entity.IsDirectory())
            {
                throw new InvalidOperationException(
                    $"Cannot read file <{fileVirtualPathCrcHash}> since it is a directory");
            }

            if (destination != null && destination.Length < (entity.IsCompressed() ? entity.OriginSize : entity.PackedSize))
                throw new ArgumentException("Destination is smaller than the archive entry.", nameof(destination));

            if (_inMemoryArchiveData is { } archiveData)
            {
                Span<byte> rawData = archiveData.AsSpan()
                    .Slice((int)entity.StartPos, length: (int)entity.PackedSize);
                if (entity.IsCompressed())
                    return DecompressDataInArchive(rawData, entity.OriginSize, destination);
                if (destination == null)
                    return rawData.ToArray();
                rawData.CopyTo(destination);
                return destination;
            }
            else
            {
                using FileStream stream = new(_filePath, FileMode.Open, FileAccess.Read);
                stream.Seek(entity.StartPos, SeekOrigin.Begin);
                int length = checked((int)entity.PackedSize);
                if (!entity.IsCompressed())
                {
                    var data = destination ?? new byte[length];
                    ReadPayload(stream, data, length, cancellation);
                    return data;
                }

                // Opt in only on workers with preparation time. Incremental decoding trades
                // throughput for bounded scratch space and must not slow synchronous loads.
                if (destination == null && streamCompressedInput && (cancellation.CanBeCanceled || length > 1024 * 1024))
                    return LzoStreamReader.Read(stream, length, checked((int)entity.OriginSize), cancellation);

                // Only the decompressed payload escapes. Keep oversized entries out of the pool.
                bool pooled = length <= 1024 * 1024;
                byte[] buffer = pooled ? ArrayPool<byte>.Shared.Rent(length) : new byte[length];
                try
                {
                    ReadPayload(stream, buffer, length, cancellation);
                    return DecompressDataInArchive(buffer.AsSpan(0, length), entity.OriginSize, destination);
                }
                finally
                {
                    if (pooled)
                        ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        /// <summary>
        /// Open a read-only seekable stream for the given file stored inside the archive.
        /// Uncompressed on-disk entries are streamed directly without reading the whole file into memory.
        /// </summary>
        public Stream OpenRead(uint fileVirtualPathCrcHash)
        {
            if (!_isInitialized)
            {
                throw new InvalidOperationException("Initialize the archive before accessing its content");
            }

            if (!_crcToTableEntityMap.TryGetValue(fileVirtualPathCrcHash, out CpkTableEntity entity))
            {
                throw new FileNotFoundException(
                    $"File <{fileVirtualPathCrcHash}> does not exists in the archive");
            }

            if (entity.IsDirectory())
            {
                throw new InvalidOperationException(
                    $"Cannot read file <{fileVirtualPathCrcHash}> since it is a directory");
            }

            if (_inMemoryArchiveData is { } archiveData)
            {
                if (!entity.IsCompressed())
                {
                    return new MemoryStream(archiveData, (int)entity.StartPos, (int)entity.PackedSize, writable: false);
                }

                Span<byte> rawData = archiveData.AsSpan()
                    .Slice((int)entity.StartPos, length: (int)entity.PackedSize);
                return new MemoryStream(DecompressDataInArchive(rawData, entity.OriginSize), writable: false);
            }

            if (!entity.IsCompressed())
            {
                FileStream fileStream = new(_filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    bufferSize: 65536,
                    FileOptions.RandomAccess);
                try
                {
                    // A mounted optional archive can be truncated after its index was read.
                    // Seek alone succeeds past EOF and would hide the next movie candidate.
                    if ((long)entity.StartPos + entity.PackedSize > fileStream.Length)
                        throw new EndOfStreamException("Truncated archive entry.");
                    return new CpkSubStream(fileStream, entity.StartPos, entity.PackedSize, leaveOpen: false);
                }
                catch
                {
                    fileStream.Dispose();
                    throw;
                }
            }

            return new MemoryStream(ReadAllBytes(fileVirtualPathCrcHash), writable: false);
        }

        // Mono's Stream.Read(Span<byte>) can rent another buffer as large as the payload.
        private static void ReadPayload(FileStream stream, byte[] buffer, int length, CancellationToken cancellation)
        {
            int offset = 0;
            while (offset < length)
            {
                cancellation.ThrowIfCancellationRequested();
                int remaining = length - offset;
                int read = stream.Read(buffer, offset, cancellation.CanBeCanceled ? Math.Min(remaining, 64 * 1024) : remaining);
                if (read == 0)
                    throw new EndOfStreamException("Truncated archive entry.");
                offset += read;
            }
        }

        private static byte[] DecompressDataInArchive(Span<byte> compressedData, uint originSize, byte[] destination = null)
        {
            byte[] decompressedData = destination ?? new byte[originSize];
            // The LZO decoder validates the exact output length, even for oversized rentals.
            MiniLzo.DecompressInto(compressedData, decompressedData.AsSpan(0, checked((int)originSize)));
            return decompressedData;
        }

        /// <summary>
        /// Preload archive into memory for faster read performance.
        /// </summary>
        public void LoadArchiveIntoMemory()
        {
            if (_inMemoryArchiveData != null)
                return;
            if (_previousPreload != null && _previousPreload.TryGetTarget(out byte[] previous) &&
                MatchesFile(previous))
            {
                _inMemoryArchiveData = previous;
                return;
            }

            byte[] data = File.ReadAllBytes(_filePath);
            _previousPreload = new WeakReference<byte[]>(data);
            _inMemoryArchiveData = data;
        }

        private bool MatchesFile(byte[] previous)
        {
            // Mods can replace an archive without changing its length or timestamp.
            // Compare in chunks instead of allocating another archive-sized array.
            using var stream = File.OpenRead(_filePath);
            if (stream.Length != previous.Length)
                return false;

            byte[] chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
            try
            {
                for (int offset = 0; offset < previous.Length;)
                {
                    int count = stream.Read(chunk, 0, Math.Min(chunk.Length, previous.Length - offset));
                    if (count == 0 || !chunk.AsSpan(0, count).SequenceEqual(previous.AsSpan(offset, count)))
                        return false;
                    offset += count;
                }
                return true;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }

        /// <summary>
        /// Dispose in-memory archive data.
        /// </summary>
        public void DisposeInMemoryArchive()
        {
            _inMemoryArchiveData = null;
        }

        /// <summary>
        /// Build a tree structure map of the internal file system
        /// and return the root nodes in CpkEntry format.
        /// </summary>
        /// <returns>Root level CpkEntry nodes</returns>
        public IEnumerable<CpkEntry> GetRootEntries()
        {
            if (!_isInitialized)
            {
                throw new InvalidOperationException("Initialize the archive before accessing its content");
            }

            return GetChildren(0); // 0 is the CRC of the root directory
        }

        private IEnumerable<CpkEntry> GetChildren(uint fatherCrc, string rootPath = "")
        {
            if (!_fatherCrcToChildCrcTableIndexMap.ContainsKey(fatherCrc))
            {
                yield break;
            }

            if (!string.IsNullOrEmpty(rootPath))
            {
                rootPath += CpkConstants.DirectorySeparatorChar;
            }

            foreach (uint childCrc in _fatherCrcToChildCrcTableIndexMap[fatherCrc])
            {
                CpkTableEntity child = _crcToTableEntityMap[childCrc];
                string fileName = _crcToFileNameMap.Value[child.CRC];

                string virtualPath = rootPath + fileName;

                if (child.IsDirectory())
                {
                    yield return new CpkEntry(virtualPath, true, GetChildren(child.CRC, virtualPath));
                }
                else
                {
                    yield return new CpkEntry(virtualPath, false);
                }
            }
        }

        private static bool IsValidCpkHeader(CpkHeader header)
        {
            if (header.Label != CPK_HEADER_MAGIC) return false;
            if (header.Version != CPK_VERSION) return false;
            if (header.TableStart == 0) return false;
            if (header.NumberOfFiles > header.MaxFileCount) return false;
            if (header.ValidTableNum > header.MaxTableNum) return false;
            if (header.NumberOfFiles > header.ValidTableNum) return false;

            return true;
        }
    }
}
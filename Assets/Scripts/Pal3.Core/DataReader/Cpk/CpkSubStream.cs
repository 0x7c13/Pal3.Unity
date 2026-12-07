// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Cpk
{
    using System;
    using System.IO;

    internal sealed class CpkSubStream : Stream
    {
        private readonly Stream _baseStream;
        private readonly long _baseOffset;
        private readonly long _length;
        private readonly bool _leaveOpen;
        private long _position;
        private bool _disposed;

        public CpkSubStream(Stream baseStream, long baseOffset, long length, bool leaveOpen = false)
        {
            _baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            if (!baseStream.CanRead || !baseStream.CanSeek)
            {
                throw new ArgumentException("Base stream must be readable and seekable.", nameof(baseStream));
            }
            if (baseOffset < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(baseOffset));
            }
            if (length < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }

            _baseOffset = baseOffset;
            _length = length;
            _leaveOpen = leaveOpen;
            _baseStream.Seek(_baseOffset, SeekOrigin.Begin);
        }

        public override bool CanRead => !_disposed;
        public override bool CanSeek => !_disposed;
        public override bool CanWrite => false;

        public override long Length
        {
            get
            {
                EnsureNotDisposed();
                return _length;
            }
        }

        public override long Position
        {
            get
            {
                EnsureNotDisposed();
                return _position;
            }
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset + count > buffer.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            EnsureNotDisposed();

            if (_position >= _length || buffer.IsEmpty)
            {
                return 0;
            }

            long remaining = _length - _position;
            int toRead = buffer.Length > remaining ? (int)remaining : buffer.Length;
            long targetOffset = _baseOffset + _position;
            if (_baseStream.Position != targetOffset)
            {
                _baseStream.Seek(targetOffset, SeekOrigin.Begin);
            }

            int bytesRead = _baseStream.Read(buffer.Slice(0, toRead));
            _position += bytesRead;
            return bytesRead;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            EnsureNotDisposed();

            long newPosition = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };

            if (newPosition < 0)
            {
                throw new IOException("Attempted to seek before the beginning of the stream.");
            }

            _position = newPosition;
            if (_position <= _length)
            {
                _baseStream.Seek(_baseOffset + _position, SeekOrigin.Begin);
            }

            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (disposing && !_leaveOpen)
            {
                _baseStream.Dispose();
            }

            base.Dispose(disposing);
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(CpkSubStream));
            }
        }
    }
}

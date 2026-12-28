using System;
using System.IO;
using System.Threading;

namespace PsenY7.PackageInspector.Security
{
    /// <summary>
    /// Wraps a stream and enforces an upper bound on bytes read (archive-bomb defense) plus CancellationToken checks.
    /// </summary>
    public sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maxBytes;
        private readonly bool _leaveOpen;
        private readonly CancellationToken _cancellationToken;
        private readonly string _entryName;
        private long _bytesRead;

        public BoundedReadStream(
            Stream inner,
            long maxBytes,
            bool leaveOpen = true,
            CancellationToken cancellationToken = default,
            string entryName = "")
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _maxBytes = maxBytes;
            _leaveOpen = leaveOpen;
            _cancellationToken = cancellationToken;
            _entryName = entryName ?? "";
        }

        public long BytesRead => _bytesRead;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _bytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (count <= 0) return 0;

            int read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _bytesRead += read;
                if (_maxBytes > 0 && _bytesRead > _maxBytes)
                {
                    throw new InvalidDataExceptionWithEntry(
                        $"Stream exceeded byte limit ({_bytesRead} > {_maxBytes}).", _entryName);
                }
            }
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_leaveOpen)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

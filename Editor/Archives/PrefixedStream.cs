using System;
using System.IO;

namespace PsenY7.PackageInspector.Archives
{
    /// <summary>
    /// Zero-copy prefix stream used to replay magic-byte probing without buffering the entire input stream.
    /// </summary>
    public sealed class PrefixedStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly int _prefixLength;
        private readonly Stream _baseStream;
        private readonly bool _leaveOpen;
        private int _prefixOffset;

        public PrefixedStream(byte[] prefix, int prefixLength, Stream baseStream, bool leaveOpen = false)
        {
            _prefix = prefix ?? throw new ArgumentNullException(nameof(prefix));
            _prefixLength = Math.Min(Math.Max(0, prefixLength), prefix.Length);
            _baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            _leaveOpen = leaveOpen;
        }

        public override bool CanRead => _baseStream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _baseStream.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int totalRead = 0;
            if (_prefixOffset < _prefixLength && count > 0)
            {
                int toCopy = Math.Min(count, _prefixLength - _prefixOffset);
                Array.Copy(_prefix, _prefixOffset, buffer, offset, toCopy);
                _prefixOffset += toCopy;
                totalRead += toCopy;
                offset += toCopy;
                count -= toCopy;
            }

            if (count > 0)
            {
                int r = _baseStream.Read(buffer, offset, count);
                if (r > 0) totalRead += r;
            }

            return totalRead;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_leaveOpen)
            {
                _baseStream.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

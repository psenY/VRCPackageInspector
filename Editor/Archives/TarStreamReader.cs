using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PsenY7.PackageInspector.Security;

namespace PsenY7.PackageInspector.Archives
{
    public sealed class TarEntryHeader
    {
        public string Name { get; set; } = "";
        public string LinkName { get; set; } = "";
        public long Size { get; set; }
        public char TypeFlag { get; set; } = '0';
        public bool IsDirectory => TypeFlag == '5' || Name.EndsWith("/", StringComparison.Ordinal);
        public bool IsRegularFile => TypeFlag == '0' || TypeFlag == '\0';
    }

    /// <summary>
    /// Clean-room streaming POSIX TAR reader supporting:
    /// - POSIX ustar (prefix + name)
    /// - GNU LongName ('L') and GNU LongLink ('K')
    /// - PAX per-entry ('x') and global ('g') UTF-8 byte-counted extended headers (path, linkpath, size)
    /// - Standard octal ASCII and GNU base-256 (high-bit 0x80) numeric fields
    /// - 512-byte block padding, two consecutive zero-block EOF, and bounded CancellationToken streaming.
    /// </summary>
    public sealed class TarStreamReader : IDisposable
    {
        private const int BlockSize = 512;
        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly ArchiveLimits _limits;
        private readonly byte[] _headerBuf = new byte[BlockSize];
        private readonly Dictionary<string, string> _paxGlobal = new Dictionary<string, string>(StringComparer.Ordinal);
        private Dictionary<string, string> _paxNext;
        private string _gnuLongName;
        private string _gnuLongLink;
        private long _remainingEntryBytes;
        private long _entryPaddingBytes;
        private int _entryCount;
        private long _totalUncompressedBytes;
        private bool _eof;
        private bool _disposed;

        public TarStreamReader(Stream stream, ArchiveLimits limits = null, bool leaveOpen = true)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _limits = limits ?? ArchiveLimits.Default;
            _leaveOpen = leaveOpen;
        }

        public TarEntryHeader GetNextEntry(CancellationToken cancellationToken = default)
        {
            if (_eof) return null;

            // Skip unread payload + padding of previous entry
            SkipCurrentEntryRemainder(cancellationToken);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int headerRead = ReadExactAllowEof(_stream, _headerBuf, 0, BlockSize, cancellationToken);
                if (headerRead == 0)
                {
                    _eof = true;
                    return null;
                }
                if (headerRead < BlockSize)
                {
                    throw new InvalidDataException("Truncated TAR header block.");
                }

                if (IsAllZero(_headerBuf))
                {
                    // Check for second zero block (standard EOF) or stop gracefully at EOF
                    int second = ReadExactAllowEof(_stream, _headerBuf, 0, BlockSize, cancellationToken);
                    _eof = true;
                    if (second == 0 || IsAllZero(_headerBuf))
                    {
                        return null;
                    }
                    return null;
                }

                char typeFlag = (char)_headerBuf[156];
                long rawSize = ParseNumericField(_headerBuf, 124, 12);
                string rawName = ReadNullTerminatedUtf8(_headerBuf, 0, 100);
                string rawLink = ReadNullTerminatedUtf8(_headerBuf, 157, 100);
                string ustarMagic = Encoding.ASCII.GetString(_headerBuf, 257, 6);
                bool isUstar = ustarMagic.StartsWith("ustar", StringComparison.Ordinal);
                string ustarPrefix = isUstar ? ReadNullTerminatedUtf8(_headerBuf, 345, 155) : "";

                // Handle GNU LongName ('L') metadata header
                if (typeFlag == 'L')
                {
                    _limits.ValidateEntrySize(rawSize, "GNU_LongName");
                    if (rawSize > _limits.MaxPaxHeaderBytes)
                    {
                        throw new InvalidDataExceptionWithEntry("GNU LongName exceeds MaxPaxHeaderBytes.", rawName);
                    }
                    byte[] data = ReadBoundedBytes(rawSize, cancellationToken);
                    SkipPadding(rawSize, cancellationToken);
                    _gnuLongName = DecodeNullTerminatedUtf8(data);
                    continue;
                }

                // Handle GNU LongLink ('K') metadata header
                if (typeFlag == 'K')
                {
                    _limits.ValidateEntrySize(rawSize, "GNU_LongLink");
                    if (rawSize > _limits.MaxPaxHeaderBytes)
                    {
                        throw new InvalidDataExceptionWithEntry("GNU LongLink exceeds MaxPaxHeaderBytes.", rawName);
                    }
                    byte[] data = ReadBoundedBytes(rawSize, cancellationToken);
                    SkipPadding(rawSize, cancellationToken);
                    _gnuLongLink = DecodeNullTerminatedUtf8(data);
                    continue;
                }

                // Handle PAX extended header ('x' per-entry, 'g' global)
                if (typeFlag == 'x' || typeFlag == 'g')
                {
                    if (rawSize < 0 || rawSize > _limits.MaxPaxHeaderBytes)
                    {
                        throw new InvalidDataExceptionWithEntry(
                            $"PAX header size out of bounds ({rawSize}).", rawName);
                    }
                    byte[] data = ReadBoundedBytes(rawSize, cancellationToken);
                    SkipPadding(rawSize, cancellationToken);
                    var parsed = ParsePaxRecords(data);
                    if (typeFlag == 'g')
                    {
                        foreach (var kv in parsed)
                        {
                            if (string.IsNullOrEmpty(kv.Value)) _paxGlobal.Remove(kv.Key);
                            else _paxGlobal[kv.Key] = kv.Value;
                        }
                    }
                    else
                    {
                        _paxNext = parsed;
                    }
                    continue;
                }

                // Resolve effective name / linkname / size (precedence: PAX 'x' > GNU 'L'/'K' > PAX 'g' > ustar prefix+name)
                string effectiveName = rawName;
                if (!string.IsNullOrEmpty(ustarPrefix))
                {
                    effectiveName = ustarPrefix.TrimEnd('/') + "/" + rawName;
                }
                string effectiveLink = rawLink;
                long effectiveSize = rawSize;

                if (_paxGlobal.TryGetValue("path", out string gPath)) effectiveName = gPath;
                if (_paxGlobal.TryGetValue("linkpath", out string gLink)) effectiveLink = gLink;
                if (_paxGlobal.TryGetValue("size", out string gSize) &&
                    long.TryParse(gSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out long gSz))
                {
                    effectiveSize = gSz;
                }

                if (!string.IsNullOrEmpty(_gnuLongName))
                {
                    effectiveName = _gnuLongName;
                }
                if (!string.IsNullOrEmpty(_gnuLongLink))
                {
                    effectiveLink = _gnuLongLink;
                }

                if (_paxNext != null)
                {
                    if (_paxNext.TryGetValue("path", out string xPath)) effectiveName = xPath;
                    if (_paxNext.TryGetValue("linkpath", out string xLink)) effectiveLink = xLink;
                    if (_paxNext.TryGetValue("size", out string xSize) &&
                        long.TryParse(xSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out long xSz))
                    {
                        effectiveSize = xSz;
                    }
                }

                // Clear single-entry overrides
                _gnuLongName = null;
                _gnuLongLink = null;
                _paxNext = null;

                _entryCount++;
                if (_entryCount > _limits.MaxEntryCount)
                {
                    throw new InvalidDataExceptionWithEntry(
                        $"TAR entry count exceeds MaxEntryCount ({_limits.MaxEntryCount}).", effectiveName);
                }

                _limits.ValidateEntrySize(effectiveSize, effectiveName);
                _totalUncompressedBytes += effectiveSize;
                if (_totalUncompressedBytes > _limits.MaxTotalUncompressedBytes)
                {
                    throw new InvalidDataExceptionWithEntry(
                        $"Total uncompressed size exceeds MaxTotalUncompressedBytes ({_limits.MaxTotalUncompressedBytes}).", effectiveName);
                }

                _remainingEntryBytes = effectiveSize;
                _entryPaddingBytes = (BlockSize - (effectiveSize % BlockSize)) % BlockSize;

                return new TarEntryHeader
                {
                    Name = effectiveName ?? "",
                    LinkName = effectiveLink ?? "",
                    Size = effectiveSize,
                    TypeFlag = typeFlag
                };
            }
        }

        public int ReadEntryData(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_remainingEntryBytes <= 0 || count <= 0) return 0;

            int toRead = (int)Math.Min(count, _remainingEntryBytes);
            int read = _stream.Read(buffer, offset, toRead);
            if (read <= 0)
            {
                throw new InvalidDataException("Unexpected EOF while reading TAR entry payload.");
            }
            _remainingEntryBytes -= read;
            return read;
        }

        public Stream OpenCurrentEntryStream(CancellationToken cancellationToken = default)
        {
            return new EntryPayloadStream(this, cancellationToken);
        }

        public byte[] ReadCurrentEntryAllBytes(int maxBytes, CancellationToken cancellationToken = default)
        {
            if (_remainingEntryBytes > maxBytes)
            {
                throw new InvalidDataExceptionWithEntry(
                    $"Entry payload exceeds requested buffer cap ({_remainingEntryBytes} > {maxBytes}).", "");
            }
            int size = (int)_remainingEntryBytes;
            byte[] data = new byte[size];
            int offset = 0;
            while (offset < size)
            {
                int r = ReadEntryData(data, offset, size - offset, cancellationToken);
                if (r <= 0) throw new InvalidDataException("Unexpected EOF while reading TAR entry.");
                offset += r;
            }
            return data;
        }

        public void SkipCurrentEntryRemainder(CancellationToken cancellationToken = default)
        {
            if (_remainingEntryBytes > 0)
            {
                SkipBytes(_stream, _remainingEntryBytes, cancellationToken);
                _remainingEntryBytes = 0;
            }
            if (_entryPaddingBytes > 0)
            {
                SkipBytes(_stream, _entryPaddingBytes, cancellationToken);
                _entryPaddingBytes = 0;
            }
        }

        private byte[] ReadBoundedBytes(long size, CancellationToken cancellationToken)
        {
            int len = checked((int)size);
            byte[] data = new byte[len];
            int offset = 0;
            while (offset < len)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int r = _stream.Read(data, offset, len - offset);
                if (r <= 0) throw new InvalidDataException("Unexpected EOF reading TAR metadata entry.");
                offset += r;
            }
            return data;
        }

        private void SkipPadding(long size, CancellationToken cancellationToken)
        {
            long padding = (BlockSize - (size % BlockSize)) % BlockSize;
            if (padding > 0)
            {
                SkipBytes(_stream, padding, cancellationToken);
            }
        }

        /// <summary>
        /// Parses POSIX PAX extended header records: "&lt;length&gt; &lt;key&gt;=&lt;value&gt;\n"
        /// where &lt;length&gt; is counted in UTF-8 BYTES, not UTF-16 chars!
        /// </summary>
        public static Dictionary<string, string> ParsePaxRecords(byte[] data)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (data == null || data.Length == 0) return result;

            int pos = 0;
            while (pos < data.Length)
            {
                // Skip trailing NUL padding if present
                if (data[pos] == 0) break;

                int spaceIdx = pos;
                while (spaceIdx < data.Length && data[spaceIdx] != (byte)' ')
                {
                    spaceIdx++;
                }
                if (spaceIdx >= data.Length || spaceIdx == pos) break;

                string lenStr = Encoding.ASCII.GetString(data, pos, spaceIdx - pos);
                if (!int.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int recordLen) ||
                    recordLen <= (spaceIdx - pos + 1) ||
                    pos + recordLen > data.Length)
                {
                    break;
                }

                int kvStart = spaceIdx + 1;
                int kvEnd = pos + recordLen;
                // Trim trailing '\n'
                if (kvEnd > kvStart && data[kvEnd - 1] == (byte)'\n')
                {
                    kvEnd--;
                }

                int eqIdx = kvStart;
                while (eqIdx < kvEnd && data[eqIdx] != (byte)'=')
                {
                    eqIdx++;
                }

                if (eqIdx > kvStart && eqIdx < kvEnd)
                {
                    string key = Encoding.UTF8.GetString(data, kvStart, eqIdx - kvStart);
                    string value = Encoding.UTF8.GetString(data, eqIdx + 1, kvEnd - eqIdx - 1);
                    result[key] = value;
                }

                pos += recordLen;
            }

            return result;
        }

        private static long ParseNumericField(byte[] header, int offset, int length)
        {
            if (length <= 0) return 0;

            // GNU base-256 binary encoding (MSB of first byte set)
            if ((header[offset] & 0x80) != 0)
            {
                bool negative = (header[offset] & 0x40) != 0;
                if (negative)
                {
                    throw new InvalidDataException("Negative GNU base-256 TAR numeric field is not supported.");
                }
                long val = header[offset] & 0x3F;
                for (int i = 1; i < length; i++)
                {
                    val = checked((val << 8) | header[offset + i]);
                }
                return val;
            }

            // Standard octal ASCII encoding
            int start = offset;
            int end = offset + length;
            while (start < end && (header[start] == ' ' || header[start] == '\0')) start++;
            long result = 0;
            bool anyDigit = false;
            for (int i = start; i < end; i++)
            {
                byte b = header[i];
                if (b == '\0' || b == ' ') break;
                if (b < '0' || b > '7')
                {
                    throw new InvalidDataException($"Invalid octal character '0x{b:X2}' in TAR numeric field.");
                }
                anyDigit = true;
                result = checked((result << 3) | (long)(b - '0'));
            }
            return anyDigit ? result : 0;
        }

        private static bool IsAllZero(byte[] block)
        {
            for (int i = 0; i < block.Length; i++)
            {
                if (block[i] != 0) return false;
            }
            return true;
        }

        private static string ReadNullTerminatedUtf8(byte[] buf, int offset, int maxLen)
        {
            int end = offset;
            int limit = offset + maxLen;
            while (end < limit && buf[end] != 0) end++;
            return Encoding.UTF8.GetString(buf, offset, end - offset).TrimEnd();
        }

        private static string DecodeNullTerminatedUtf8(byte[] data)
        {
            int len = data.Length;
            while (len > 0 && data[len - 1] == 0) len--;
            return Encoding.UTF8.GetString(data, 0, len);
        }

        private static int ReadExactAllowEof(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
        {
            int total = 0;
            while (total < count)
            {
                ct.ThrowIfCancellationRequested();
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0) return total;
                total += read;
            }
            return total;
        }

        private static void SkipBytes(Stream stream, long count, CancellationToken ct)
        {
            if (count <= 0) return;
            byte[] skipBuf = new byte[Math.Min(count, 16384)];
            long remaining = count;
            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(remaining, skipBuf.Length);
                int read = stream.Read(skipBuf, 0, toRead);
                if (read <= 0) throw new InvalidDataException("Unexpected EOF while skipping TAR padding/payload.");
                remaining -= read;
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                if (!_leaveOpen) _stream.Dispose();
            }
        }

        private sealed class EntryPayloadStream : Stream
        {
            private readonly TarStreamReader _owner;
            private readonly CancellationToken _ct;

            public EntryPayloadStream(TarStreamReader owner, CancellationToken ct)
            {
                _owner = owner;
                _ct = ct;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count)
            {
                return _owner.ReadEntryData(buffer, offset, count, _ct);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PsenY7.PackageInspector.Tests
{
    /// <summary>
    /// Helper that synthesizes real binary TAR / GZip (.unitypackage), ZIP, and image header fixtures for EditMode tests.
    /// </summary>
    internal sealed class SyntheticTarBuilder
    {
        private readonly MemoryStream _tar = new MemoryStream();

        public void AddFile(string name, byte[] content, char typeFlag = '0', string linkName = "", string ustarPrefix = "")
        {
            content = content ?? Array.Empty<byte>();
            byte[] header = CreateHeader(name, content.Length, typeFlag, linkName, ustarPrefix);
            _tar.Write(header, 0, 512);
            if (content.Length > 0)
            {
                _tar.Write(content, 0, content.Length);
                int pad = (512 - (content.Length % 512)) % 512;
                if (pad > 0) _tar.Write(new byte[pad], 0, pad);
            }
        }

        public void AddUtf8File(string name, string text)
        {
            AddFile(name, Encoding.UTF8.GetBytes(text ?? ""));
        }

        public void AddGnuLongNameFile(string longName, byte[] content)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(longName + "\0");
            AddFile("././@LongLink", nameBytes, 'L');
            string truncated = longName.Length > 99 ? longName.Substring(0, 99) : longName;
            AddFile(truncated, content, '0');
        }

        public void AddGnuLongLinkEntry(string name, string longLinkTarget)
        {
            byte[] linkBytes = Encoding.UTF8.GetBytes(longLinkTarget + "\0");
            AddFile("././@LongLink", linkBytes, 'K');
            AddFile(name, Array.Empty<byte>(), '2', "truncated");
        }

        public void AddPaxFile(string utf8Path, byte[] content, bool global = false)
        {
            byte[] paxBytes = BuildPaxRecord("path", utf8Path);
            AddFile("PaxHeader/entry", paxBytes, global ? 'g' : 'x');
            AddFile("fallback_ascii_name", content, '0');
        }

        public void AddBase256SizeFile(string name, byte[] content)
        {
            content = content ?? Array.Empty<byte>();
            byte[] header = CreateHeader(name, 0, '0', "", "");
            // Encode size in GNU base-256 format (high bit 0x80 set on byte 124)
            header[124] = 0x80;
            long val = content.Length;
            for (int i = 11; i >= 1; i--)
            {
                header[124 + i] = (byte)(val & 0xFF);
                val >>= 8;
            }
            WriteChecksum(header);
            _tar.Write(header, 0, 512);
            if (content.Length > 0)
            {
                _tar.Write(content, 0, content.Length);
                int pad = (512 - (content.Length % 512)) % 512;
                if (pad > 0) _tar.Write(new byte[pad], 0, pad);
            }
        }

        public void AddUnityPackageAsset(string guid, string assetPath, byte[] assetBytes, string metaText = null, byte[] previewPng = null, bool usePax = false, bool useGnuLong = false)
        {
            string normGuid = guid.ToLowerInvariant();
            string pathEntry = $"{normGuid}/pathname";
            byte[] pathData = Encoding.UTF8.GetBytes(assetPath + "\n00");
            if (usePax) AddPaxFile(pathEntry, pathData);
            else if (useGnuLong) AddGnuLongNameFile(pathEntry, pathData);
            else AddFile(pathEntry, pathData);

            if (assetBytes != null)
            {
                AddFile($"{normGuid}/asset", assetBytes);
            }
            if (metaText != null)
            {
                AddUtf8File($"{normGuid}/asset.meta", metaText);
            }
            if (previewPng != null)
            {
                AddFile($"{normGuid}/preview.png", previewPng);
            }
        }

        public byte[] BuildTarBytes()
        {
            // Two consecutive 512-byte zero blocks for standard EOF
            var outMs = new MemoryStream((int)_tar.Length + 1024);
            _tar.Position = 0;
            _tar.CopyTo(outMs);
            outMs.Write(new byte[1024], 0, 1024);
            return outMs.ToArray();
        }

        public byte[] BuildGzipTarBytes()
        {
            byte[] tarBytes = BuildTarBytes();
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                {
                    gz.Write(tarBytes, 0, tarBytes.Length);
                }
                return ms.ToArray();
            }
        }

        public static byte[] BuildPaxRecord(string key, string value)
        {
            // POSIX PAX format: "<byteLen> <key>=<value>\n" where byteLen includes itself
            string body = $" {key}={value}\n";
            int bodyBytes = Encoding.UTF8.GetByteCount(body);
            int total = bodyBytes + 2;
            while (true)
            {
                string lenStr = total.ToString(CultureInfo.InvariantCulture);
                int candidate = lenStr.Length + bodyBytes;
                if (candidate == total)
                {
                    return Encoding.UTF8.GetBytes(lenStr + body);
                }
                total = candidate;
            }
        }

        public static byte[] BuildPngHeaderBytes(int width, int height, byte bitDepth = 8, byte colorType = 6)
        {
            var ms = new MemoryStream();
            // Signature
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            // IHDR length = 13
            ms.Write(new byte[] { 0x00, 0x00, 0x00, 0x0D }, 0, 4);
            // Chunk type "IHDR"
            ms.Write(Encoding.ASCII.GetBytes("IHDR"), 0, 4);
            // Width BE
            WriteInt32BE(ms, width);
            // Height BE
            WriteInt32BE(ms, height);
            ms.WriteByte(bitDepth);
            ms.WriteByte(colorType);
            ms.WriteByte(0); // compression
            ms.WriteByte(0); // filter
            ms.WriteByte(0); // interlace
            // Dummy CRC
            ms.Write(new byte[] { 0, 0, 0, 0 }, 0, 4);
            return ms.ToArray();
        }

        public static byte[] BuildTgaHeaderBytes(ushort width, ushort height, byte bpp = 32)
        {
            byte[] header = new byte[18];
            header[2] = 2; // uncompressed true-color
            header[12] = (byte)(width & 0xFF);
            header[13] = (byte)((width >> 8) & 0xFF);
            header[14] = (byte)(height & 0xFF);
            header[15] = (byte)((height >> 8) & 0xFF);
            header[16] = bpp;
            return header;
        }

        public static byte[] BuildPsdHeaderBytes(int width, int height, ushort channels = 4, ushort depth = 8)
        {
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes("8BPS"), 0, 4);
            WriteUInt16BE(ms, 1); // PSD v1
            ms.Write(new byte[6], 0, 6); // reserved
            WriteUInt16BE(ms, channels);
            WriteInt32BE(ms, height);
            WriteInt32BE(ms, width);
            WriteUInt16BE(ms, depth);
            WriteUInt16BE(ms, 3); // RGB color mode
            return ms.ToArray();
        }

        public static byte[] BuildDdsHeaderBytes(int width, int height, string fourCc = "DXT5", int mipCount = 10)
        {
            byte[] b = new byte[128];
            Encoding.ASCII.GetBytes("DDS ").CopyTo(b, 0);
            BitConverter.GetBytes(124).CopyTo(b, 4); // dwSize
            BitConverter.GetBytes(height).CopyTo(b, 12);
            BitConverter.GetBytes(width).CopyTo(b, 16);
            BitConverter.GetBytes(mipCount).CopyTo(b, 28);
            BitConverter.GetBytes(32).CopyTo(b, 76); // ddspf.dwSize
            Encoding.ASCII.GetBytes(fourCc.PadRight(4, ' ')).CopyTo(b, 84);
            return b;
        }

        private static byte[] CreateHeader(string name, long size, char typeFlag, string linkName, string ustarPrefix)
        {
            byte[] h = new byte[512];
            WriteAscii(h, 0, 100, name ?? "");
            WriteAscii(h, 100, 8, "0000644\0");
            WriteAscii(h, 108, 8, "0000000\0");
            WriteAscii(h, 116, 8, "0000000\0");
            string sizeOctal = Convert.ToString(size, 8).PadLeft(11, '0') + "\0";
            WriteAscii(h, 124, 12, sizeOctal);
            WriteAscii(h, 136, 12, "00000000000\0");
            h[156] = (byte)typeFlag;
            WriteAscii(h, 157, 100, linkName ?? "");
            WriteAscii(h, 257, 6, "ustar\0");
            WriteAscii(h, 263, 2, "00");
            if (!string.IsNullOrEmpty(ustarPrefix))
            {
                WriteAscii(h, 345, 155, ustarPrefix);
            }
            WriteChecksum(h);
            return h;
        }

        private static void WriteChecksum(byte[] h)
        {
            for (int i = 148; i < 156; i++) h[i] = (byte)' ';
            int sum = 0;
            for (int i = 0; i < 512; i++) sum += h[i];
            string chk = Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ";
            WriteAscii(h, 148, 8, chk);
        }

        private static void WriteAscii(byte[] dst, int offset, int maxLen, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int len = Math.Min(bytes.Length, maxLen);
            Array.Copy(bytes, 0, dst, offset, len);
        }

        private static void WriteInt32BE(Stream s, int v)
        {
            s.WriteByte((byte)((v >> 24) & 0xFF));
            s.WriteByte((byte)((v >> 16) & 0xFF));
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static void WriteUInt16BE(Stream s, ushort v)
        {
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)(v & 0xFF));
        }
    }
}

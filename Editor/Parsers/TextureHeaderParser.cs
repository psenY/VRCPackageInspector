using System;
using System.Globalization;
using System.IO;
using System.Text;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Parsers
{
    /// <summary>
    /// Zero-full-decode header-only texture dimension and format parser for PNG, JPEG, TGA, PSD/PSB, DDS, and EXR.
    /// </summary>
    public static class TextureHeaderParser
    {
        public static bool TryParseHeader(Stream stream, string fileExtension, TextureImportSettings metaSettings, out TextureAssetInfo info)
        {
            info = null;
            if (stream == null) return false;

            string ext = (fileExtension ?? "").ToLowerInvariant();
            byte[] buf = new byte[Math.Min(65536, 4096)];
            int initialRead = ReadUpTo(stream, buf, 0, Math.Min(buf.Length, 128));
            if (initialRead < 12) return false;

            bool parsed = false;
            if (IsPng(buf, initialRead))
            {
                parsed = TryParsePng(buf, initialRead, out info);
            }
            else if (IsJpeg(buf, initialRead))
            {
                parsed = TryParseJpeg(buf, initialRead, stream, out info);
            }
            else if (IsPsd(buf, initialRead))
            {
                parsed = TryParsePsd(buf, initialRead, out info);
            }
            else if (IsDds(buf, initialRead))
            {
                parsed = TryParseDds(buf, initialRead, out info);
            }
            else if (IsExr(buf, initialRead))
            {
                parsed = TryParseExr(buf, initialRead, stream, out info);
            }
            else if (ext == ".tga")
            {
                parsed = TryParseTga(buf, initialRead, out info);
            }

            if (parsed && info != null)
            {
                TextureVramEstimator.PopulateEstimates(info, metaSettings);
                return true;
            }
            return false;
        }

        private static bool IsPng(byte[] b, int len)
        {
            return len >= 26 &&
                   b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
                   b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
        }

        private static bool TryParsePng(byte[] b, int len, out TextureAssetInfo info)
        {
            info = null;
            if (len < 26) return false;
            // IHDR starts at offset 12 ("IHDR")
            if (b[12] != 'I' || b[13] != 'H' || b[14] != 'D' || b[15] != 'R') return false;

            int width = ReadInt32BE(b, 16);
            int height = ReadInt32BE(b, 20);
            int bitDepth = b[24];
            int colorType = b[25];
            if (width <= 0 || height <= 0 || width > 65536 || height > 65536) return false;

            bool hasAlpha = colorType == 4 || colorType == 6;
            int channels = colorType == 0 ? 1 : colorType == 2 ? 3 : colorType == 4 ? 2 : colorType == 6 ? 4 : 1;

            info = new TextureAssetInfo
            {
                Format = "PNG",
                Width = width,
                Height = height,
                BitsPerPixel = bitDepth * channels,
                HasAlpha = hasAlpha
            };
            return true;
        }

        private static bool IsJpeg(byte[] b, int len)
        {
            return len >= 4 && b[0] == 0xFF && b[1] == 0xD8;
        }

        private static bool TryParseJpeg(byte[] initial, int initialLen, Stream stream, out TextureAssetInfo info)
        {
            info = null;
            // Read up to 64 KB into a local buffer for marker scanning
            byte[] data = initial;
            int totalLen = initialLen;
            if (initialLen < 65536)
            {
                byte[] expanded = new byte[65536];
                Array.Copy(initial, 0, expanded, 0, initialLen);
                int extra = ReadUpTo(stream, expanded, initialLen, expanded.Length - initialLen);
                data = expanded;
                totalLen = initialLen + extra;
            }

            int pos = 2;
            while (pos + 4 < totalLen)
            {
                if (data[pos] != 0xFF)
                {
                    pos++;
                    continue;
                }
                while (pos < totalLen && data[pos] == 0xFF) pos++;
                if (pos >= totalLen) break;

                byte marker = data[pos++];
                if (marker == 0xD8 || marker == 0xD9 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    continue;
                }
                if (pos + 2 > totalLen) break;
                int segLen = ReadUInt16BE(data, pos);
                if (segLen < 2) break;

                // SOF0..SOF3, SOF5..SOF7, SOF9..SOF11, SOF13..SOF15 (skip DHT=C4, JPG=C8, DAC=CC)
                bool isSof = (marker >= 0xC0 && marker <= 0xCF) &&
                             marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                if (isSof)
                {
                    if (pos + 8 > totalLen) break;
                    int precision = data[pos + 2];
                    int height = ReadUInt16BE(data, pos + 3);
                    int width = ReadUInt16BE(data, pos + 5);
                    int components = data[pos + 7];
                    if (width > 0 && height > 0)
                    {
                        info = new TextureAssetInfo
                        {
                            Format = "JPEG",
                            Width = width,
                            Height = height,
                            BitsPerPixel = precision * Math.Max(1, components),
                            HasAlpha = false
                        };
                        return true;
                    }
                    break;
                }
                pos += segLen;
            }
            return false;
        }

        private static bool IsPsd(byte[] b, int len)
        {
            return len >= 26 && b[0] == '8' && b[1] == 'B' && b[2] == 'P' && b[3] == 'S';
        }

        private static bool TryParsePsd(byte[] b, int len, out TextureAssetInfo info)
        {
            info = null;
            int version = ReadUInt16BE(b, 4);
            if (version != 1 && version != 2) return false;

            int channels = ReadUInt16BE(b, 12);
            int height = ReadInt32BE(b, 14);
            int width = ReadInt32BE(b, 18);
            int depth = ReadUInt16BE(b, 22);
            if (width <= 0 || height <= 0 || channels <= 0) return false;

            info = new TextureAssetInfo
            {
                Format = version == 2 ? "PSB" : "PSD",
                Width = width,
                Height = height,
                BitsPerPixel = depth * channels,
                HasAlpha = channels >= 4
            };
            return true;
        }

        private static bool IsDds(byte[] b, int len)
        {
            return len >= 128 && b[0] == 'D' && b[1] == 'D' && b[2] == 'S' && b[3] == ' ';
        }

        private static bool TryParseDds(byte[] b, int len, out TextureAssetInfo info)
        {
            info = null;
            int height = ReadInt32LE(b, 12);
            int width = ReadInt32LE(b, 16);
            int mipCount = ReadInt32LE(b, 28);
            if (width <= 0 || height <= 0) return false;

            string fourCc = Encoding.ASCII.GetString(b, 84, 4).Trim('\0');
            bool hasAlpha = fourCc == "DXT5" || fourCc == "DXT3" || fourCc == "BC7 " || fourCc == "DX10";
            string hint = string.IsNullOrEmpty(fourCc) ? "DDS" : $"DDS ({fourCc.Trim()})";

            info = new TextureAssetInfo
            {
                Format = hint,
                Width = width,
                Height = height,
                BitsPerPixel = (fourCc == "DXT1" || fourCc == "BC1 ") ? 4 : 8,
                HasAlpha = hasAlpha,
                HasMipMaps = mipCount > 1,
                CompressionHint = fourCc.Trim()
            };
            return true;
        }

        private static bool IsExr(byte[] b, int len)
        {
            return len >= 8 && b[0] == 0x76 && b[1] == 0x2F && b[2] == 0x31 && b[3] == 0x01;
        }

        private static bool TryParseExr(byte[] initial, int initialLen, Stream stream, out TextureAssetInfo info)
        {
            info = null;
            byte[] data = initial;
            int totalLen = initialLen;
            if (initialLen < 4096)
            {
                byte[] expanded = new byte[4096];
                Array.Copy(initial, 0, expanded, 0, initialLen);
                int extra = ReadUpTo(stream, expanded, initialLen, expanded.Length - initialLen);
                data = expanded;
                totalLen = initialLen + extra;
            }

            int pos = 8; // skip magic (4) + version/flags (4)
            while (pos < totalLen)
            {
                string attrName = ReadNullTerminatedAscii(data, totalLen, ref pos);
                if (string.IsNullOrEmpty(attrName)) break;
                string attrType = ReadNullTerminatedAscii(data, totalLen, ref pos);
                if (pos + 4 > totalLen) break;
                int attrSize = ReadInt32LE(data, pos);
                pos += 4;
                if (attrSize < 0 || pos + attrSize > totalLen) break;

                if (attrName == "dataWindow" && attrType == "box2i" && attrSize == 16)
                {
                    int xMin = ReadInt32LE(data, pos);
                    int yMin = ReadInt32LE(data, pos + 4);
                    int xMax = ReadInt32LE(data, pos + 8);
                    int yMax = ReadInt32LE(data, pos + 12);
                    int width = xMax - xMin + 1;
                    int height = yMax - yMin + 1;
                    if (width > 0 && height > 0)
                    {
                        info = new TextureAssetInfo
                        {
                            Format = "EXR",
                            Width = width,
                            Height = height,
                            BitsPerPixel = 64,
                            HasAlpha = true
                        };
                        return true;
                    }
                    break;
                }
                pos += attrSize;
            }
            return false;
        }

        private static bool TryParseTga(byte[] b, int len, out TextureAssetInfo info)
        {
            info = null;
            if (len < 18) return false;
            byte colorMapType = b[1];
            byte imageType = b[2];
            if (colorMapType > 1) return false;
            if (imageType != 1 && imageType != 2 && imageType != 3 && imageType != 9 && imageType != 10 && imageType != 11)
            {
                return false;
            }

            int width = ReadUInt16LE(b, 12);
            int height = ReadUInt16LE(b, 14);
            int bpp = b[16];
            if (width <= 0 || height <= 0 || (bpp != 8 && bpp != 16 && bpp != 24 && bpp != 32))
            {
                return false;
            }

            info = new TextureAssetInfo
            {
                Format = "TGA",
                Width = width,
                Height = height,
                BitsPerPixel = bpp,
                HasAlpha = bpp == 32
            };
            return true;
        }

        private static int ReadUpTo(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = stream.Read(buffer, offset + total, count - total);
                if (r <= 0) break;
                total += r;
            }
            return total;
        }

        private static int ReadInt32BE(byte[] b, int o) =>
            (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];

        private static int ReadUInt16BE(byte[] b, int o) =>
            (b[o] << 8) | b[o + 1];

        private static int ReadInt32LE(byte[] b, int o) =>
            b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);

        private static int ReadUInt16LE(byte[] b, int o) =>
            b[o] | (b[o + 1] << 8);

        private static string ReadNullTerminatedAscii(byte[] b, int totalLen, ref int pos)
        {
            int start = pos;
            while (pos < totalLen && b[pos] != 0) pos++;
            string s = Encoding.ASCII.GetString(b, start, pos - start);
            if (pos < totalLen && b[pos] == 0) pos++;
            return s;
        }

        public static string FormatDimensions(TextureAssetInfo info)
        {
            if (info == null) return "-";
            return string.Format(CultureInfo.InvariantCulture, "{0}x{1}", info.Width, info.Height);
        }
    }
}

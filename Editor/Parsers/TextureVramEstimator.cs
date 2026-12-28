using System;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Parsers
{
    public static class TextureVramEstimator
    {
        public static void PopulateEstimates(TextureAssetInfo info, TextureImportSettings metaSettings)
        {
            if (info == null || info.Width <= 0 || info.Height <= 0) return;

            bool mipMaps = metaSettings != null && metaSettings.HasSettings ? metaSettings.EnableMipMap : info.HasMipMaps;
            int maxSize = (metaSettings != null && metaSettings.HasSettings && metaSettings.MaxTextureSize > 0)
                ? metaSettings.MaxTextureSize
                : int.MaxValue;
            bool compressed = metaSettings == null || !metaSettings.HasSettings || metaSettings.TextureCompression != 0;

            info.HasMipMaps = mipMaps;

            int effW = info.Width;
            int effH = info.Height;
            if (Math.Max(effW, effH) > maxSize)
            {
                double scale = (double)maxSize / Math.Max(effW, effH);
                effW = Math.Max(1, (int)Math.Round(effW * scale));
                effH = Math.Max(1, (int)Math.Round(effH * scale));
            }
            info.EffectiveWidth = effW;
            info.EffectiveHeight = effH;

            // Source dimensions VRAM
            info.EstimatedRgba32Bytes = CalculateBytes(info.Width, info.Height, 32, mipMaps);
            double compBpp = DetermineCompressedBpp(info);
            info.EstimatedCompressedBytes = compressed
                ? CalculateBytes(info.Width, info.Height, compBpp, mipMaps)
                : info.EstimatedRgba32Bytes;

            // Effective imported dimensions VRAM (honoring .meta maxTextureSize / mipmaps / compression)
            info.EffectiveRgba32Bytes = CalculateBytes(effW, effH, 32, mipMaps);
            info.EffectiveCompressedBytes = compressed
                ? CalculateBytes(effW, effH, compBpp, mipMaps)
                : info.EffectiveRgba32Bytes;

            if (string.IsNullOrEmpty(info.CompressionHint))
            {
                info.CompressionHint = !compressed ? "RGBA32 (Uncompressed)" : (info.HasAlpha ? "BC7/DXT5 (8 bpp)" : "DXT1/BC1 (4 bpp)");
            }
        }

        public static long CalculateBytes(int width, int height, double bitsPerPixel, bool withMipMaps)
        {
            if (width <= 0 || height <= 0 || bitsPerPixel <= 0) return 0;
            double baseBytes = (double)width * height * (bitsPerPixel / 8.0);
            if (withMipMaps)
            {
                baseBytes *= 4.0 / 3.0;
            }
            return (long)Math.Round(baseBytes);
        }

        private static double DetermineCompressedBpp(TextureAssetInfo info)
        {
            if (info.Format != null && info.Format.StartsWith("DDS", StringComparison.OrdinalIgnoreCase))
            {
                if (info.CompressionHint.Equals("DXT1", StringComparison.OrdinalIgnoreCase) ||
                    info.CompressionHint.Equals("BC1", StringComparison.OrdinalIgnoreCase))
                {
                    return 4.0;
                }
                return 8.0;
            }
            return info.HasAlpha ? 8.0 : 4.0;
        }
    }
}

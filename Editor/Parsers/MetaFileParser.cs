using System;
using System.Globalization;
using System.IO;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Parsers
{
    public static class MetaFileParser
    {
        public static string ExtractGuid(string metaText)
        {
            if (string.IsNullOrEmpty(metaText)) return "";
            using (var reader = new StringReader(metaText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("guid:", StringComparison.Ordinal))
                    {
                        return trimmed.Substring(5).Trim();
                    }
                }
            }
            return "";
        }

        public static TextureImportSettings ParseTextureImporter(string metaText)
        {
            var settings = new TextureImportSettings();
            if (string.IsNullOrEmpty(metaText)) return settings;

            bool inTextureImporter = false;
            bool inPlatformDefault = false;

            using (var reader = new StringReader(metaText))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0) continue;

                    if (trimmed.StartsWith("TextureImporter:", StringComparison.Ordinal))
                    {
                        inTextureImporter = true;
                        settings.HasSettings = true;
                        continue;
                    }

                    if (!inTextureImporter) continue;

                    if (trimmed.StartsWith("enableMipMap:", StringComparison.Ordinal))
                    {
                        if (TryParseIntAfterColon(trimmed, out int mip))
                        {
                            settings.EnableMipMap = mip != 0;
                        }
                    }
                    else if (trimmed.StartsWith("maxTextureSize:", StringComparison.Ordinal) && !inPlatformDefault)
                    {
                        if (TryParseIntAfterColon(trimmed, out int maxSz) && maxSz > 0)
                        {
                            settings.MaxTextureSize = maxSz;
                        }
                    }
                    else if (trimmed.StartsWith("textureCompression:", StringComparison.Ordinal) && !inPlatformDefault)
                    {
                        if (TryParseIntAfterColon(trimmed, out int comp))
                        {
                            settings.TextureCompression = comp;
                        }
                    }
                    else if (trimmed.Contains("buildTarget: DefaultTexturePlatform"))
                    {
                        inPlatformDefault = true;
                    }
                    else if (inPlatformDefault)
                    {
                        if (trimmed.StartsWith("- serializedVersion:", StringComparison.Ordinal))
                        {
                            inPlatformDefault = false;
                        }
                        else if (trimmed.StartsWith("maxTextureSize:", StringComparison.Ordinal))
                        {
                            if (TryParseIntAfterColon(trimmed, out int maxSz) && maxSz > 0)
                            {
                                settings.MaxTextureSize = maxSz;
                            }
                        }
                        else if (trimmed.StartsWith("textureCompression:", StringComparison.Ordinal))
                        {
                            if (TryParseIntAfterColon(trimmed, out int comp))
                            {
                                settings.TextureCompression = comp;
                            }
                        }
                    }
                }
            }

            return settings;
        }

        private static bool TryParseIntAfterColon(string line, out int value)
        {
            value = 0;
            int idx = line.IndexOf(':');
            if (idx < 0 || idx + 1 >= line.Length) return false;
            string part = line.Substring(idx + 1).Trim();
            return int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;

namespace PsenY7.PackageInspector.Security
{
    public static class PathSecurityValidator
    {
        private static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly char[] InvalidWindowsFileNameChars = { '<', '>', ':', '"', '|', '?', '*' };

        /// <summary>
        /// Validates and normalizes an archive-internal relative path (forward slashes, no traversal,
        /// no rooted/UNC/drive paths, no control/invalid chars, no Windows reserved device names).
        /// </summary>
        public static bool TryValidateRelativePath(string rawPath, out string normalizedPath, out string reason)
        {
            normalizedPath = "";
            reason = "";

            if (rawPath == null)
            {
                reason = "Path is null.";
                return false;
            }

            // Strip UTF-8 BOM if present at start
            string s = rawPath.Length > 0 && rawPath[0] == '\uFEFF' ? rawPath.Substring(1) : rawPath;
            s = s.Trim('\r', '\n');

            if (string.IsNullOrWhiteSpace(s))
            {
                reason = "Path is empty.";
                return false;
            }

            // Reject NUL or ASCII control characters
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\0' || c < 0x20)
                {
                    reason = $"Path contains invalid control character (0x{(int)c:X2}).";
                    return false;
                }
            }

            // Reject UNC or rooted paths before normalizing slashes
            if (s.StartsWith("\\\\", StringComparison.Ordinal) ||
                s.StartsWith("//", StringComparison.Ordinal) ||
                s.StartsWith("/", StringComparison.Ordinal) ||
                s.StartsWith("\\", StringComparison.Ordinal))
            {
                reason = "Rooted or UNC paths are forbidden.";
                return false;
            }

            // Reject Windows drive prefix (e.g. C:\ or C:foo)
            if (s.Length >= 2 && IsAsciiLetter(s[0]) && s[1] == ':')
            {
                reason = "Drive-letter paths are forbidden.";
                return false;
            }

            string slashNormalized = s.Replace('\\', '/');

            // Collapse leading "./" segments safely
            while (slashNormalized.StartsWith("./", StringComparison.Ordinal))
            {
                slashNormalized = slashNormalized.Substring(2);
            }

            if (slashNormalized == "." || string.IsNullOrEmpty(slashNormalized))
            {
                reason = "Path resolves to empty root.";
                return false;
            }

            // Reject trailing slash only after stripping? Keep track but trim for segment checks
            string trimmed = slashNormalized.TrimEnd('/');
            string[] segments = trimmed.Split('/');
            var cleanSegments = new List<string>(segments.Length);

            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (string.IsNullOrEmpty(seg) || seg == ".")
                {
                    continue;
                }
                if (seg == "..")
                {
                    reason = "Path traversal segment ('..') is forbidden.";
                    return false;
                }
                if (seg.IndexOfAny(InvalidWindowsFileNameChars) >= 0)
                {
                    reason = $"Path segment '{seg}' contains forbidden Windows characters.";
                    return false;
                }
                if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal))
                {
                    reason = $"Path segment '{seg}' ends with a trailing dot or space.";
                    return false;
                }

                string baseName = seg;
                int dotIdx = seg.IndexOf('.');
                if (dotIdx >= 0)
                {
                    baseName = seg.Substring(0, dotIdx);
                }
                if (WindowsReservedNames.Contains(baseName))
                {
                    reason = $"Path segment '{seg}' uses a reserved Windows device name.";
                    return false;
                }

                cleanSegments.Add(seg);
            }

            if (cleanSegments.Count == 0)
            {
                reason = "Path has no valid segments.";
                return false;
            }

            normalizedPath = string.Join("/", cleanSegments);
            return true;
        }

        /// <summary>
        /// Validates a .unitypackage pathname entry: strips BOM, takes only the first line (Unity may append "\n00"),
        /// validates against traversal/reserved names, and ensures it resides under "Assets/".
        /// </summary>
        public static bool TryValidateUnityPackageAssetPath(string rawPathname, out string normalizedAssetPath, out string reason)
        {
            normalizedAssetPath = "";
            reason = "";

            if (string.IsNullOrEmpty(rawPathname))
            {
                reason = "Empty pathname.";
                return false;
            }

            string cleaned = rawPathname[0] == '\uFEFF' ? rawPathname.Substring(1) : rawPathname;
            int nulIdx = cleaned.IndexOf('\0');
            if (nulIdx >= 0)
            {
                cleaned = cleaned.Substring(0, nulIdx);
            }

            int lfIdx = cleaned.IndexOf('\n');
            if (lfIdx >= 0)
            {
                cleaned = cleaned.Substring(0, lfIdx);
            }
            cleaned = cleaned.TrimEnd('\r');

            if (!TryValidateRelativePath(cleaned, out string rel, out reason))
            {
                return false;
            }

            if (!rel.Equals("Assets", StringComparison.OrdinalIgnoreCase) &&
                !rel.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                reason = $"UnityPackage asset path must reside under 'Assets/' (got '{rel}').";
                return false;
            }

            // Normalize exact root prefix casing to "Assets"
            if (rel.Equals("Assets", StringComparison.OrdinalIgnoreCase))
            {
                normalizedAssetPath = "Assets";
            }
            else
            {
                normalizedAssetPath = "Assets/" + rel.Substring(7);
            }
            return true;
        }

        /// <summary>
        /// Resolves a validated relative path strictly inside allowedRootDir and rejects any escape.
        /// </summary>
        public static bool TryResolveSafeDestination(string allowedRootDir, string relativePath, out string fullDestPath, out string reason)
        {
            fullDestPath = "";
            reason = "";

            if (string.IsNullOrWhiteSpace(allowedRootDir))
            {
                reason = "Allowed root directory is empty.";
                return false;
            }

            if (!TryValidateRelativePath(relativePath, out string safeRel, out reason))
            {
                return false;
            }

            try
            {
                string rootFull = Path.GetFullPath(allowedRootDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string rootWithSep = rootFull + Path.DirectorySeparatorChar;
                string candidate = Path.GetFullPath(Path.Combine(rootFull, safeRel.Replace('/', Path.DirectorySeparatorChar)));

                StringComparison cmp = Path.DirectorySeparatorChar == '\\'
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;

                if (!candidate.StartsWith(rootWithSep, cmp))
                {
                    reason = $"Resolved destination '{candidate}' escapes allowed root '{rootFull}'.";
                    return false;
                }

                fullDestPath = candidate;
                return true;
            }
            catch (Exception ex)
            {
                reason = $"Failed to resolve destination path: {ex.Message}";
                return false;
            }
        }

        public static bool IsForbiddenTarTypeFlag(char typeFlag, out string reason)
        {
            switch (typeFlag)
            {
                case '1':
                    reason = "TAR hardlink entry ('1') rejected.";
                    return true;
                case '2':
                    reason = "TAR symlink entry ('2') rejected.";
                    return true;
                case '3':
                    reason = "TAR character device entry ('3') rejected.";
                    return true;
                case '4':
                    reason = "TAR block device entry ('4') rejected.";
                    return true;
                case '6':
                    reason = "TAR FIFO entry ('6') rejected.";
                    return true;
                default:
                    reason = "";
                    return false;
            }
        }

        public static bool IsZipEntryUnixSymlink(int externalAttributes)
        {
            int unixFileType = (externalAttributes >> 16) & 0xF000;
            return unixFileType == 0xA000;
        }

        public static bool IsValidGuidHex32(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 32) return false;
            for (int i = 0; i < 32; i++)
            {
                char c = value[i];
                bool isHex = (c >= '0' && c <= '9') ||
                             (c >= 'a' && c <= 'f') ||
                             (c >= 'A' && c <= 'F');
                if (!isHex) return false;
            }
            return true;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using PsenY7.PackageInspector.Archives;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Security;
using UnityEditor;

namespace PsenY7.PackageInspector.Importer
{
    public sealed class SelectiveImportReport
    {
        public int ImportedFiles { get; set; }
        public int WrittenMetaFiles { get; set; }
        public int SkippedEntries { get; set; }
        public int RejectedEntries { get; set; }
        public List<string> ImportedPaths { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// Safely extracts user-checked files from a .unitypackage directly into a target Unity project root
    /// (preserving original .meta files so GUIDs remain intact).
    /// Enforces strict Zip Slip validation and batches AssetDatabase updates.
    /// </summary>
    public static class SelectivePackageImporter
    {
        public static SelectiveImportReport ImportSelectedToProject(
            string unityPackagePath,
            IEnumerable<string> selectedGuids,
            ArchiveLimits limits = null,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            string projectRoot = Directory.GetCurrentDirectory();
            SelectiveImportReport report;

            AssetDatabase.StartAssetEditing();
            try
            {
                report = ImportSelectedToRoot(unityPackagePath, selectedGuids, projectRoot, limits, progress, ct);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh(ImportAssetOptions.Default);
            }

            return report;
        }

        /// <summary>
        /// Pure filesystem selective import (also used by EditMode tests with isolated temp directories).
        /// Every destination path must resolve strictly inside &lt;targetProjectRoot&gt;/Assets/.
        /// </summary>
        public static SelectiveImportReport ImportSelectedToRoot(
            string unityPackagePath,
            IEnumerable<string> selectedGuids,
            string targetProjectRoot,
            ArchiveLimits limits = null,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            var report = new SelectiveImportReport();
            limits = limits ?? ArchiveLimits.Default;

            if (string.IsNullOrEmpty(unityPackagePath) || !File.Exists(unityPackagePath))
            {
                report.Errors.Add($"Archive not found: {unityPackagePath}");
                return report;
            }

            if (string.IsNullOrEmpty(targetProjectRoot))
            {
                report.Errors.Add("Target project root is empty.");
                return report;
            }

            var wantedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedGuids != null)
            {
                foreach (string g in selectedGuids)
                {
                    if (!string.IsNullOrWhiteSpace(g)) wantedGuids.Add(g.Trim());
                }
            }
            if (wantedGuids.Count == 0)
            {
                return report;
            }

            string allowedAssetsRoot = Path.Combine(Path.GetFullPath(targetProjectRoot), "Assets");
            Directory.CreateDirectory(allowedAssetsRoot);

            var buckets = new Dictionary<string, ImportBucket>(StringComparer.OrdinalIgnoreCase);
            long totalFileSize = new FileInfo(unityPackagePath).Length;

            using (var fs = File.OpenRead(unityPackagePath))
            {
                byte[] magic = new byte[2];
                int read = fs.Read(magic, 0, 2);
                bool isGzip = read == 2 && magic[0] == 0x1F && magic[1] == 0x8B;
                fs.Position = 0;

                Stream tarStream = isGzip
                    ? (Stream)new GZipStream(fs, CompressionMode.Decompress, leaveOpen: true)
                    : fs;

                using (var bounded = new BoundedReadStream(tarStream, limits.MaxTotalUncompressedBytes, leaveOpen: !isGzip, ct, unityPackagePath))
                using (var tar = new TarStreamReader(bounded, limits, leaveOpen: true))
                {
                    // Stage in a private temp dir first so we handle arbitrary TAR entry ordering (asset before pathname!)
                    string tempStage = Path.Combine(Path.GetTempPath(), "VrcPkgInsp_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tempStage);

                    try
                    {
                        TarEntryHeader header;
                        while ((header = tar.GetNextEntry(ct)) != null)
                        {
                            ct.ThrowIfCancellationRequested();

                            if (PathSecurityValidator.IsForbiddenTarTypeFlag(header.TypeFlag, out string linkReason))
                            {
                                report.RejectedEntries++;
                                report.Errors.Add($"{header.Name}: {linkReason}");
                                continue;
                            }

                            if (!PathSecurityValidator.TryValidateRelativePath(header.Name, out string safeTarPath, out string pathReason))
                            {
                                report.RejectedEntries++;
                                report.Errors.Add($"{header.Name}: {pathReason}");
                                continue;
                            }

                            if (header.IsDirectory) continue;

                            string[] parts = safeTarPath.Split('/');
                            if (parts.Length < 2) continue;

                            string guid = parts[0];
                            string kind = parts[1].ToLowerInvariant();
                            if (!wantedGuids.Contains(guid)) continue;

                            if (!buckets.TryGetValue(guid, out var bucket))
                            {
                                bucket = new ImportBucket { Guid = guid };
                                buckets[guid] = bucket;
                            }

                            if (kind == "pathname")
                            {
                                byte[] bytes = tar.ReadCurrentEntryAllBytes(limits.MaxPathnameBytes, ct);
                                string rawPathname = Encoding.UTF8.GetString(bytes);
                                if (PathSecurityValidator.TryValidateUnityPackageAssetPath(rawPathname, out string assetPath, out string reason))
                                {
                                    bucket.AssetPath = assetPath;
                                }
                                else
                                {
                                    bucket.Rejected = true;
                                    report.RejectedEntries++;
                                    report.Errors.Add($"{guid}: {reason}");
                                }
                            }
                            else if (kind == "asset.meta")
                            {
                                bucket.MetaBytes = tar.ReadCurrentEntryAllBytes(limits.MaxMetaBytes, ct);
                            }
                            else if (kind == "asset")
                            {
                                limits.ValidateEntrySize(header.Size, safeTarPath);
                                string stagedFile = Path.Combine(tempStage, guid + ".bin");
                                using (var src = tar.OpenCurrentEntryStream(ct))
                                using (var dst = File.Create(stagedFile))
                                {
                                    CopyWithCancellation(src, dst, ct);
                                }
                                bucket.StagedAssetFile = stagedFile;
                            }

                            if (progress != null && totalFileSize > 0)
                            {
                                progress.Report(Math.Min(0.85f, (float)fs.Position / totalFileSize));
                            }
                        }

                        // Commit staged entries into <targetProjectRoot>/Assets/...
                        foreach (var bucket in buckets.Values)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (bucket.Rejected || string.IsNullOrEmpty(bucket.AssetPath))
                            {
                                report.SkippedEntries++;
                                continue;
                            }

                            // Strip leading "Assets/" before resolving inside allowedAssetsRoot
                            if (bucket.AssetPath.Equals("Assets", StringComparison.OrdinalIgnoreCase))
                            {
                                report.SkippedEntries++;
                                continue;
                            }

                            string relUnderAssets = bucket.AssetPath.Substring("Assets/".Length);
                            if (!PathSecurityValidator.TryResolveSafeDestination(allowedAssetsRoot, relUnderAssets, out string destAssetPath, out string destReason))
                            {
                                report.RejectedEntries++;
                                report.Errors.Add($"{bucket.AssetPath}: {destReason}");
                                continue;
                            }

                            if (HasReparsePointAncestor(allowedAssetsRoot, destAssetPath))
                            {
                                report.RejectedEntries++;
                                report.Errors.Add($"{bucket.AssetPath}: destination contains a symlink/junction (reparse point).");
                                continue;
                            }

                            string metaDest = destAssetPath + ".meta";
                            bool isFolderMeta = bucket.MetaBytes != null &&
                                                Encoding.UTF8.GetString(bucket.MetaBytes).IndexOf("folderAsset: yes", StringComparison.OrdinalIgnoreCase) >= 0;

                            if (isFolderMeta && string.IsNullOrEmpty(bucket.StagedAssetFile))
                            {
                                Directory.CreateDirectory(destAssetPath);
                                WriteBytesAtomically(metaDest, bucket.MetaBytes);
                                report.WrittenMetaFiles++;
                                report.ImportedPaths.Add(bucket.AssetPath);
                                continue;
                            }

                            if (!string.IsNullOrEmpty(bucket.StagedAssetFile) && File.Exists(bucket.StagedAssetFile))
                            {
                                string parentDir = Path.GetDirectoryName(destAssetPath);
                                if (!string.IsNullOrEmpty(parentDir))
                                {
                                    Directory.CreateDirectory(parentDir);
                                }

                                File.Copy(bucket.StagedAssetFile, destAssetPath, overwrite: true);
                                report.ImportedFiles++;
                                report.ImportedPaths.Add(bucket.AssetPath);

                                if (bucket.MetaBytes != null)
                                {
                                    WriteBytesAtomically(metaDest, bucket.MetaBytes);
                                    report.WrittenMetaFiles++;
                                }
                            }
                            else
                            {
                                report.SkippedEntries++;
                            }
                        }
                    }
                    finally
                    {
                        TryDeleteDirectory(tempStage);
                    }
                }
            }

            progress?.Report(1f);
            return report;
        }

        private static void WriteBytesAtomically(string targetPath, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tempPath, bytes);
                if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                }
                File.Move(tempPath, targetPath);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private static bool HasReparsePointAncestor(string rootDir, string destPath)
        {
            string rootFull = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string current = Path.GetDirectoryName(Path.GetFullPath(destPath));
            while (!string.IsNullOrEmpty(current) && current.Length >= rootFull.Length)
            {
                if (Directory.Exists(current))
                {
                    var attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }
                if (string.Equals(current, rootFull, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                current = Path.GetDirectoryName(current);
            }
            return false;
        }

        private static void CopyWithCancellation(Stream src, Stream dst, CancellationToken ct)
        {
            byte[] buf = new byte[32768];
            int r;
            while ((r = src.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                dst.Write(buf, 0, r);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup of temp staging dir
            }
        }

        private sealed class ImportBucket
        {
            public string Guid = "";
            public string AssetPath = "";
            public string StagedAssetFile;
            public byte[] MetaBytes;
            public bool Rejected;
        }
    }
}

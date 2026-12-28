using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Parsers;
using PsenY7.PackageInspector.Security;

namespace PsenY7.PackageInspector.Archives
{
    public sealed class ZipArchiveReader
    {
        private readonly ArchiveLimits _limits;

        public ZipArchiveReader(ArchiveLimits limits = null)
        {
            _limits = limits ?? ArchiveLimits.Default;
        }

        public static ZipArchive OpenWithAutoEncoding(Stream fs)
        {
            long startPos = fs.CanSeek ? fs.Position : 0;

            // 1. UTF-8 first
            try
            {
                var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
                if (!HasReplacementChar(zip))
                {
                    return zip;
                }
                zip.Dispose();
                if (fs.CanSeek) fs.Position = startPos;
            }
            catch
            {
                if (fs.CanSeek) fs.Position = startPos;
            }

            // 2. Try Shift-JIS (CP932) for BOOTH Japanese archives (may throw if CodePages not registered)
            try
            {
                Encoding sjis = Encoding.GetEncoding(932);
                var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: sjis);
                if (!HasReplacementChar(zip))
                {
                    return zip;
                }
                zip.Dispose();
                if (fs.CanSeek) fs.Position = startPos;
            }
            catch
            {
                if (fs.CanSeek) fs.Position = startPos;
            }

            // 3. Fallback to system default / UTF-8
            if (fs.CanSeek) fs.Position = startPos;
            return new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
        }

        private static bool HasReplacementChar(ZipArchive zip)
        {
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName != null && entry.FullName.IndexOf('\uFFFD') >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public void DiscoverUnityPackages(string zipPath, List<DiscoveredPackageItem> results, CancellationToken ct = default)
        {
            using (var fs = File.OpenRead(zipPath))
            using (var zip = OpenWithAutoEncoding(fs))
            {
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (PathSecurityValidator.IsZipEntryUnixSymlink(entry.ExternalAttributes)) continue;
                    if (!PathSecurityValidator.TryValidateRelativePath(entry.FullName, out string safePath, out _)) continue;

                    if (safePath.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(new DiscoveredPackageItem
                        {
                            PackageName = Path.GetFileName(safePath),
                            ContainerArchivePath = zipPath,
                            InternalRelativePath = safePath,
                            SourceType = PackageSourceType.InsideZip,
                            EstimatedSizeBytes = entry.Length
                        });
                    }
                }
            }
        }

        /// <summary>
        /// Inspects a .zip archive directly (listing all entries, rejecting Zip Slip/symlinks/bombs,
        /// and parsing texture headers / YAML / materials).
        /// </summary>
        public PackageSummary InspectZipArchive(
            string zipPath,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            using (var fs = File.OpenRead(zipPath))
            {
                return InspectZipStream(fs, Path.GetFileName(zipPath), zipPath, fs.Length, progress, ct);
            }
        }

        public PackageSummary InspectZipStream(
            Stream stream,
            string packageName,
            string sourcePath,
            long knownSizeBytes,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            var summary = new PackageSummary
            {
                PackageName = packageName ?? "",
                SourcePath = sourcePath ?? "",
                SourceType = PackageSourceType.InsideZip,
                TotalPackageBytes = knownSizeBytes
            };

            long totalUncompressed = 0;
            int count = 0;

            using (var zip = OpenWithAutoEncoding(stream))
            {
                int totalEntries = Math.Max(1, zip.Entries.Count);
                foreach (var zEntry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    count++;
                    if (count > _limits.MaxEntryCount)
                    {
                        throw new InvalidDataExceptionWithEntry(
                            $"ZIP entry count exceeds MaxEntryCount ({_limits.MaxEntryCount}).", zEntry.FullName);
                    }

                    if (PathSecurityValidator.IsZipEntryUnixSymlink(zEntry.ExternalAttributes))
                    {
                        summary.SecurityRejections.Add(new SecurityRejection
                        {
                            EntryName = zEntry.FullName,
                            Reason = "ZIP Unix symlink entry rejected."
                        });
                        continue;
                    }

                    if (!PathSecurityValidator.TryValidateRelativePath(zEntry.FullName, out string safePath, out string reason))
                    {
                        summary.SecurityRejections.Add(new SecurityRejection
                        {
                            EntryName = zEntry.FullName,
                            Reason = reason
                        });
                        continue;
                    }

                    // Skip directory entries
                    if (zEntry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                        zEntry.FullName.EndsWith("\\", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    _limits.ValidateEntrySize(zEntry.Length, safePath);
                    _limits.ValidateCompressionRatio(zEntry.CompressedLength, zEntry.Length, safePath);

                    long remainingBudget = _limits.MaxTotalUncompressedBytes - totalUncompressed;
                    if (remainingBudget <= 0)
                    {
                        throw new InvalidDataExceptionWithEntry(
                            $"ZIP total uncompressed size exceeds limit ({_limits.MaxTotalUncompressedBytes}).", safePath);
                    }
                    long entryBudget = Math.Min(_limits.MaxEntrySizeBytes, remainingBudget);

                    string ext = AssetClassifier.GetNormalizedExtension(safePath);
                    var entry = new PackageArchiveEntry
                    {
                        AssetPath = safePath,
                        SizeBytes = zEntry.Length,
                        Category = AssetClassifier.Classify(safePath)
                    };

                    try
                    {
                        using (var raw = zEntry.Open())
                        using (var bounded = new BoundedReadStream(raw, entryBudget, leaveOpen: true, ct, safePath))
                        {
                            if (ext == ".mat" && zEntry.Length <= _limits.MaxYamlReadBytes)
                            {
                                entry.MaterialInfo = UnityYamlAnalyzer.AnalyzeMaterialStream(bounded, safePath, ct);
                                summary.Materials.Add(entry.MaterialInfo);
                            }
                            else if ((ext == ".prefab" || ext == ".unity") && zEntry.Length <= _limits.MaxYamlReadBytes)
                            {
                                var stat = UnityYamlAnalyzer.AnalyzeStream(bounded, safePath, ct);
                                summary.PrefabStats.Add(stat);
                            }
                            else if (AssetClassifier.IsTextureExtension(ext))
                            {
                                if (TextureHeaderParser.TryParseHeader(bounded, ext, null, out var tex))
                                {
                                    entry.TextureInfo = tex;
                                }
                            }
                            else if (AssetClassifier.IsMeshModelExtension(ext))
                            {
                                entry.MeshInfo = MeshInfoEstimator.EstimateFromStream(bounded, ext, zEntry.Length);
                            }

                            // Track ACTUAL decompressed bytes when streamed; fall back to validated header length for unparsed types
                            long actualBytes = bounded.BytesRead > 0 ? bounded.BytesRead : zEntry.Length;
                            totalUncompressed += actualBytes;
                            if (totalUncompressed > _limits.MaxTotalUncompressedBytes)
                            {
                                throw new InvalidDataExceptionWithEntry(
                                    $"ZIP total uncompressed size exceeds limit ({_limits.MaxTotalUncompressedBytes}).", safePath);
                            }
                            if (bounded.BytesRead > 0)
                            {
                                _limits.ValidateCompressionRatio(zEntry.CompressedLength, bounded.BytesRead, safePath);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (InvalidDataExceptionWithEntry)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        summary.Warnings.Add($"Skipped entry '{safePath}': {ex.Message}");
                    }

                    summary.Entries.Add(entry);
                    if (progress != null && count % 25 == 0)
                    {
                        progress.Report(Math.Min(0.95f, (float)count / totalEntries));
                    }
                }
            }

            summary.AggregateMetrics();
            summary.BuildTree();
            progress?.Report(1f);
            return summary;
        }

        public PackageSummary InspectNestedUnityPackage(
            string zipPath,
            string internalRelativePath,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            var pkgReader = new UnityPackageReader(_limits);
            using (var fs = File.OpenRead(zipPath))
            using (var zip = OpenWithAutoEncoding(fs))
            {
                ZipArchiveEntry target = FindEntryCaseInsensitive(zip, internalRelativePath);
                if (target == null)
                {
                    return new PackageSummary
                    {
                        PackageName = Path.GetFileName(internalRelativePath),
                        SourcePath = zipPath,
                        SourceType = PackageSourceType.InsideZip,
                        ParseError = $"Entry '{internalRelativePath}' not found inside ZIP archive."
                    };
                }

                if (PathSecurityValidator.IsZipEntryUnixSymlink(target.ExternalAttributes))
                {
                    return new PackageSummary
                    {
                        PackageName = Path.GetFileName(internalRelativePath),
                        SourcePath = zipPath,
                        SourceType = PackageSourceType.InsideZip,
                        ParseError = "Target entry inside ZIP is a symlink and was rejected."
                    };
                }

                _limits.ValidateEntrySize(target.Length, internalRelativePath);
                _limits.ValidateCompressionRatio(target.CompressedLength, target.Length, internalRelativePath);

                using (var entryStream = target.Open())
                using (var bounded = new BoundedReadStream(entryStream, _limits.MaxEntrySizeBytes, leaveOpen: true, ct, internalRelativePath))
                {
                    return pkgReader.InspectStream(
                        bounded,
                        Path.GetFileName(internalRelativePath),
                        zipPath,
                        PackageSourceType.InsideZip,
                        target.Length,
                        progress,
                        ct);
                }
            }
        }

        public static ZipArchiveEntry FindEntryCaseInsensitive(ZipArchive zip, string relativePath)
        {
            if (!PathSecurityValidator.TryValidateRelativePath(relativePath, out string normalizedTarget, out _))
            {
                return null;
            }
            foreach (var entry in zip.Entries)
            {
                if (!PathSecurityValidator.TryValidateRelativePath(entry.FullName, out string norm, out _))
                {
                    continue;
                }
                if (string.Equals(norm, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
            return null;
        }
    }
}

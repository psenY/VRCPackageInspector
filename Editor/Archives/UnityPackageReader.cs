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
    public sealed class UnityPackageReader
    {
        private readonly ArchiveLimits _limits;

        public UnityPackageReader(ArchiveLimits limits = null)
        {
            _limits = limits ?? ArchiveLimits.Default;
        }

        public PackageSummary InspectStream(
            Stream inputStream,
            string packageName,
            string sourcePath,
            PackageSourceType sourceType,
            long knownCompressedSizeBytes,
            IProgress<float> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (inputStream == null) throw new ArgumentNullException(nameof(inputStream));

            var summary = new PackageSummary
            {
                PackageName = packageName ?? "",
                SourcePath = sourcePath ?? "",
                SourceType = sourceType,
                TotalPackageBytes = knownCompressedSizeBytes
            };

            byte[] magic = new byte[2];
            int magicRead = ReadUpTo(inputStream, magic, 2);
            if (magicRead < 2)
            {
                summary.ParseError = "Stream is too short to be a valid .unitypackage archive.";
                return summary;
            }

            bool isGzip = magic[0] == 0x1F && magic[1] == 0x8B;
            Stream rawStream;
            if (inputStream.CanSeek)
            {
                inputStream.Position = 0;
                rawStream = inputStream;
            }
            else
            {
                rawStream = new PrefixedStream(magic, magicRead, inputStream, leaveOpen: true);
            }

            Stream tarInput = isGzip
                ? (Stream)new GZipStream(rawStream, CompressionMode.Decompress, leaveOpen: true)
                : rawStream;

            // Enforce total decompression bound + CancellationToken right at the GZip output layer
            long maxTotal = _limits.MaxTotalUncompressedBytes;
            using (var boundedTarStream = new BoundedReadStream(tarInput, maxTotal, leaveOpen: false, cancellationToken, packageName))
            using (var tar = new TarStreamReader(boundedTarStream, _limits, leaveOpen: true))
            {
                var guidBuckets = new Dictionary<string, GuidBucket>(StringComparer.OrdinalIgnoreCase);

                // First pass streams entries without buffering whole assets in memory.
                // YAML/Texture/Mesh headers are parsed inline as each 'asset' entry streams by!
                TarEntryHeader header;
                int seen = 0;
                while ((header = tar.GetNextEntry(cancellationToken)) != null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    seen++;
                    if (seen % 50 == 0 && progress != null && inputStream.CanSeek && inputStream.Length > 0)
                    {
                        progress.Report(Math.Min(0.95f, (float)inputStream.Position / inputStream.Length));
                    }

                    // Reject symlinks, hardlinks, char/block devices, FIFOs
                    if (PathSecurityValidator.IsForbiddenTarTypeFlag(header.TypeFlag, out string linkReason))
                    {
                        summary.SecurityRejections.Add(new SecurityRejection
                        {
                            EntryName = header.Name,
                            Reason = linkReason
                        });
                        continue;
                    }

                    if (!PathSecurityValidator.TryValidateRelativePath(header.Name, out string safeTarPath, out string pathReason))
                    {
                        summary.SecurityRejections.Add(new SecurityRejection
                        {
                            EntryName = header.Name,
                            Reason = pathReason
                        });
                        continue;
                    }

                    if (header.IsDirectory) continue;

                    // Expect "<guid>/<kind>" (after leading "./" stripping inside TryValidateRelativePath)
                    string[] parts = safeTarPath.Split('/');
                    if (parts.Length < 2) continue;

                    string guid = parts[0];
                    string kind = parts[1].ToLowerInvariant();

                    if (!PathSecurityValidator.IsValidGuidHex32(guid))
                    {
                        // Non-standard entry inside tar; still validated above, skip bucket
                        continue;
                    }

                    if (!guidBuckets.TryGetValue(guid, out var bucket))
                    {
                        bucket = new GuidBucket { Guid = guid.ToLowerInvariant() };
                        guidBuckets[guid] = bucket;
                    }

                    if (kind == "pathname")
                    {
                        byte[] bytes = tar.ReadCurrentEntryAllBytes(_limits.MaxPathnameBytes, cancellationToken);
                        string rawPathname = Encoding.UTF8.GetString(bytes);
                        if (PathSecurityValidator.TryValidateUnityPackageAssetPath(rawPathname, out string assetPath, out string assetReason))
                        {
                            bucket.AssetPath = assetPath;
                            if (bucket.PendingYaml != null)
                            {
                                ApplyYamlForBucket(bucket, summary);
                            }
                            else if (bucket.PendingAssetHeader != null)
                            {
                                ApplyHeaderForBucket(bucket);
                            }
                        }
                        else
                        {
                            bucket.RejectedReason = assetReason;
                            summary.SecurityRejections.Add(new SecurityRejection
                            {
                                EntryName = $"{guid}/pathname -> {rawPathname}",
                                Reason = assetReason
                            });
                        }
                    }
                    else if (kind == "asset.meta")
                    {
                        byte[] bytes = tar.ReadCurrentEntryAllBytes(_limits.MaxMetaBytes, cancellationToken);
                        bucket.HasMeta = true;
                        bucket.MetaText = Encoding.UTF8.GetString(bytes);
                        bucket.MetaTextureSettings = MetaFileParser.ParseTextureImporter(bucket.MetaText);
                        if (bucket.TextureInfo != null)
                        {
                            TextureVramEstimator.PopulateEstimates(bucket.TextureInfo, bucket.MetaTextureSettings);
                        }
                    }
                    else if (kind == "preview.png")
                    {
                        bucket.HasPreview = true;
                        if (header.Size <= _limits.MaxPreviewPngBytes)
                        {
                            bucket.PreviewPngBytes = tar.ReadCurrentEntryAllBytes(_limits.MaxPreviewPngBytes, cancellationToken);
                        }
                    }
                    else if (kind == "asset")
                    {
                        bucket.AssetSizeBytes = header.Size;
                        string ext = !string.IsNullOrEmpty(bucket.AssetPath)
                            ? AssetClassifier.GetNormalizedExtension(bucket.AssetPath)
                            : "";

                        using (var entryStream = tar.OpenCurrentEntryStream(cancellationToken))
                        {
                            if (!string.IsNullOrEmpty(ext))
                            {
                                ParseAssetStreamInline(entryStream, bucket, ext, header.Size, cancellationToken);
                            }
                            else
                            {
                                // Unknown path order (asset appeared before pathname in TAR):
                                // peek up to 256 bytes or parse small YAML safely.
                                BufferUnknownOrderAsset(entryStream, bucket, header.Size, cancellationToken);
                            }
                        }
                    }
                }

                // Check compression ratio bomb heuristic if compressed input size is known
                if (knownCompressedSizeBytes > 0)
                {
                    _limits.ValidateCompressionRatio(knownCompressedSizeBytes, boundedTarStream.BytesRead, packageName);
                }

                // Finalize all valid buckets into summary entries
                foreach (var bucket in guidBuckets.Values)
                {
                    if (!string.IsNullOrEmpty(bucket.RejectedReason) || string.IsNullOrEmpty(bucket.AssetPath))
                    {
                        continue;
                    }

                    string ext = AssetClassifier.GetNormalizedExtension(bucket.AssetPath);
                    var entry = new PackageArchiveEntry
                    {
                        Guid = bucket.Guid,
                        AssetPath = bucket.AssetPath,
                        SizeBytes = bucket.AssetSizeBytes,
                        Category = AssetClassifier.Classify(bucket.AssetPath),
                        HasMeta = bucket.HasMeta,
                        HasPreview = bucket.HasPreview,
                        MetaText = bucket.MetaText,
                        PreviewPngBytes = bucket.PreviewPngBytes,
                        MetaTextureSettings = bucket.MetaTextureSettings,
                        TextureInfo = bucket.TextureInfo,
                        MaterialInfo = bucket.MaterialInfo,
                        MeshInfo = bucket.MeshInfo
                    };

                    if (bucket.YamlSummary != null)
                    {
                        if (ext == ".prefab" || ext == ".unity")
                        {
                            summary.PrefabStats.Add(bucket.YamlSummary);
                        }
                    }
                    else if (bucket.PendingYaml != null)
                    {
                        ApplyYamlForBucket(bucket, summary);
                        if (bucket.YamlSummary != null && (ext == ".prefab" || ext == ".unity"))
                        {
                            summary.PrefabStats.Add(bucket.YamlSummary);
                        }
                        entry.MaterialInfo = bucket.MaterialInfo;
                    }

                    if (bucket.PendingAssetHeader != null)
                    {
                        ApplyHeaderForBucket(bucket);
                        entry.TextureInfo = bucket.TextureInfo;
                        entry.MeshInfo = bucket.MeshInfo;
                    }

                    if (entry.MaterialInfo != null)
                    {
                        summary.Materials.Add(entry.MaterialInfo);
                    }

                    summary.Entries.Add(entry);
                }
            }

            summary.AggregateMetrics();
            summary.BuildTree();
            progress?.Report(1f);
            return summary;
        }

        private void ParseAssetStreamInline(Stream entryStream, GuidBucket bucket, string ext, long size, CancellationToken ct)
        {
            if (ext == ".mat" && size <= _limits.MaxYamlReadBytes)
            {
                bucket.MaterialInfo = UnityYamlAnalyzer.AnalyzeMaterialStream(entryStream, bucket.AssetPath, ct);
            }
            else if (AssetClassifier.IsYamlCandidate(ext) && size <= _limits.MaxYamlReadBytes)
            {
                bucket.YamlSummary = UnityYamlAnalyzer.AnalyzeStream(entryStream, bucket.AssetPath, ct);
            }
            else if (AssetClassifier.IsTextureExtension(ext))
            {
                if (TextureHeaderParser.TryParseHeader(entryStream, ext, bucket.MetaTextureSettings, out var texInfo))
                {
                    bucket.TextureInfo = texInfo;
                }
            }
            else if (AssetClassifier.IsMeshModelExtension(ext))
            {
                bucket.MeshInfo = MeshInfoEstimator.EstimateFromStream(entryStream, ext, size);
            }
        }

        private void BufferUnknownOrderAsset(Stream entryStream, GuidBucket bucket, long size, CancellationToken ct)
        {
            // Peek first 8 bytes to identify YAML vs image header without buffering huge blobs
            byte[] peek = new byte[Math.Min(8, (int)Math.Min(size, 8))];
            int peekLen = ReadUpTo(entryStream, peek, peek.Length);
            if (peekLen == 0) return;

            bool looksYaml = (peekLen >= 5 && peek[0] == '%' && peek[1] == 'Y' && peek[2] == 'A') ||
                             (peekLen >= 4 && peek[0] == '-' && peek[1] == '-' && peek[2] == '-');

            if (looksYaml && size <= Math.Min(_limits.MaxYamlReadBytes, 16 * 1024 * 1024))
            {
                using (var prefixed = new PrefixedStream(peek, peekLen, entryStream, leaveOpen: true))
                using (var ms = new MemoryStream((int)Math.Min(size, 65536)))
                {
                    CopyWithToken(prefixed, ms, ct);
                    bucket.PendingYaml = ms.ToArray();
                }
            }
            else if (size > 0)
            {
                // Buffer up to 64 KB for header parsing (PNG/JPG/TGA/PSD/DDS/EXR)
                int cap = (int)Math.Min(size, 65536);
                using (var prefixed = new PrefixedStream(peek, peekLen, entryStream, leaveOpen: true))
                {
                    byte[] headerBytes = new byte[cap];
                    int total = 0;
                    while (total < cap)
                    {
                        ct.ThrowIfCancellationRequested();
                        int r = prefixed.Read(headerBytes, total, cap - total);
                        if (r <= 0) break;
                        total += r;
                    }
                    bucket.PendingAssetHeader = headerBytes;
                    bucket.PendingAssetHeaderLength = total;
                }
            }
        }

        private void ApplyYamlForBucket(GuidBucket bucket, PackageSummary summary)
        {
            if (bucket.PendingYaml == null || string.IsNullOrEmpty(bucket.AssetPath)) return;
            string ext = AssetClassifier.GetNormalizedExtension(bucket.AssetPath);
            using (var ms = new MemoryStream(bucket.PendingYaml, writable: false))
            {
                if (ext == ".mat")
                {
                    bucket.MaterialInfo = UnityYamlAnalyzer.AnalyzeMaterialStream(ms, bucket.AssetPath);
                }
                else if (AssetClassifier.IsYamlCandidate(ext))
                {
                    bucket.YamlSummary = UnityYamlAnalyzer.AnalyzeStream(ms, bucket.AssetPath);
                }
            }
            bucket.PendingYaml = null;
        }

        private void ApplyHeaderForBucket(GuidBucket bucket)
        {
            if (bucket.PendingAssetHeader == null || string.IsNullOrEmpty(bucket.AssetPath)) return;
            string ext = AssetClassifier.GetNormalizedExtension(bucket.AssetPath);
            if (AssetClassifier.IsTextureExtension(ext))
            {
                using (var ms = new MemoryStream(bucket.PendingAssetHeader, 0, bucket.PendingAssetHeaderLength, writable: false))
                {
                    if (TextureHeaderParser.TryParseHeader(ms, ext, bucket.MetaTextureSettings, out var texInfo))
                    {
                        bucket.TextureInfo = texInfo;
                    }
                }
            }
            else if (AssetClassifier.IsMeshModelExtension(ext))
            {
                using (var ms = new MemoryStream(bucket.PendingAssetHeader, 0, bucket.PendingAssetHeaderLength, writable: false))
                {
                    bucket.MeshInfo = MeshInfoEstimator.EstimateFromStream(ms, ext, bucket.AssetSizeBytes);
                }
            }
            bucket.PendingAssetHeader = null;
        }

        private static int ReadUpTo(Stream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = s.Read(buf, total, count - total);
                if (r <= 0) break;
                total += r;
            }
            return total;
        }

        private static void CopyWithToken(Stream src, Stream dst, CancellationToken ct)
        {
            byte[] buf = new byte[16384];
            int r;
            while ((r = src.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                dst.Write(buf, 0, r);
            }
        }

        private sealed class GuidBucket
        {
            public string Guid = "";
            public string AssetPath = "";
            public string RejectedReason;
            public long AssetSizeBytes;
            public bool HasMeta;
            public bool HasPreview;
            public string MetaText;
            public byte[] PreviewPngBytes;
            public TextureImportSettings MetaTextureSettings;
            public TextureAssetInfo TextureInfo;
            public MaterialAssetInfo MaterialInfo;
            public MeshAssetInfo MeshInfo;
            public YamlComponentSummary YamlSummary;
            public byte[] PendingYaml;
            public byte[] PendingAssetHeader;
            public int PendingAssetHeaderLength;
        }
    }
}

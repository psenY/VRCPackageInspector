using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Security;

namespace PsenY7.PackageInspector.Archives
{
    public sealed class ArchiveScanner
    {
        private readonly ArchiveLimits _limits;
        private readonly UnityPackageReader _unityPackageReader;
        private readonly ZipArchiveReader _zipReader;

        public ArchiveScanner(ArchiveLimits limits = null)
        {
            _limits = limits ?? ArchiveLimits.Default;
            _unityPackageReader = new UnityPackageReader(_limits);
            _zipReader = new ZipArchiveReader(_limits);
        }

        public List<DiscoveredPackageItem> ScanPaths(IEnumerable<string> paths, CancellationToken ct = default)
        {
            var results = new List<DiscoveredPackageItem>();
            if (paths == null) return results;

            foreach (string rawPath in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(rawPath)) continue;

                string clean;
                try { clean = Path.GetFullPath(rawPath.Trim()); }
                catch { continue; }

                if (File.Exists(clean))
                {
                    ScanFile(clean, results, ct);
                }
                else if (Directory.Exists(clean))
                {
                    ScanDirectory(clean, results, ct);
                }
            }

            SortAndGroup(results);
            return results;
        }

        private void ScanDirectory(string dir, List<DiscoveredPackageItem> results, CancellationToken ct)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                ScanFile(file, results, ct);
            }
        }

        private void ScanFile(string filePath, List<DiscoveredPackageItem> results, CancellationToken ct)
        {
            string ext = AssetClassifier.GetNormalizedExtension(filePath);
            long size = 0;
            try { size = new FileInfo(filePath).Length; } catch { }

            if (ext == ".unitypackage")
            {
                results.Add(new DiscoveredPackageItem
                {
                    PackageName = Path.GetFileName(filePath),
                    ContainerArchivePath = filePath,
                    InternalRelativePath = "",
                    SourceType = PackageSourceType.Direct,
                    EstimatedSizeBytes = size
                });
            }
            else if (ext == ".zip")
            {
                int before = results.Count;
                try
                {
                    _zipReader.DiscoverUnityPackages(filePath, results, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Fallback to direct .zip inspection item
                }

                // If ZIP has no nested .unitypackage, expose the ZIP itself for direct inspection
                if (results.Count == before)
                {
                    results.Add(new DiscoveredPackageItem
                    {
                        PackageName = Path.GetFileName(filePath),
                        ContainerArchivePath = filePath,
                        InternalRelativePath = "",
                        SourceType = PackageSourceType.InsideZip,
                        EstimatedSizeBytes = size
                    });
                }
            }
            else if (ext == ".rar" || ext == ".7z")
            {
                try
                {
                    var nested = ExternalArchiveTool.ListUnityPackages(filePath, null, 15000, ct);
                    results.AddRange(nested);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // External extractor unavailable or archive unreadable
                }
            }
        }

        public PackageSummary InspectItem(
            DiscoveredPackageItem item,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));

            if (item.SourceType == PackageSourceType.Direct)
            {
                using (var fs = File.OpenRead(item.ContainerArchivePath))
                {
                    return _unityPackageReader.InspectStream(
                        fs,
                        item.PackageName,
                        item.ContainerArchivePath,
                        PackageSourceType.Direct,
                        fs.Length,
                        progress,
                        ct);
                }
            }

            if (item.SourceType == PackageSourceType.InsideZip)
            {
                if (string.IsNullOrEmpty(item.InternalRelativePath))
                {
                    return _zipReader.InspectZipArchive(item.ContainerArchivePath, progress, ct);
                }
                return _zipReader.InspectNestedUnityPackage(
                    item.ContainerArchivePath,
                    item.InternalRelativePath,
                    progress,
                    ct);
            }

            return ExternalArchiveTool.InspectViaStdoutPipe(item, _limits, null, 60000, progress, ct);
        }

        public static void SortAndGroup(List<DiscoveredPackageItem> list)
        {
            if (list == null || list.Count <= 1) return;
            list.Sort((a, b) =>
            {
                int cmp = string.Compare(a.PackageName, b.PackageName, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0) return cmp;
                return a.SourceType.CompareTo(b.SourceType);
            });
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Parsers;

namespace PsenY7.PackageInspector.ProjectDiff
{
    public static class ProjectDiffEngine
    {
        private static readonly Regex VersionHintRegex = new Regex(
            @"(?:^|[_\-\s/])v?(\d+\.\d+(?:\.\d+)?)(?:$|[_\-\s/\.])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static ProjectDiffSummary ComputeDiff(PackageSummary packageSummary, ProjectSnapshot snapshot)
        {
            var diffSummary = new ProjectDiffSummary();
            if (packageSummary == null || snapshot == null)
            {
                return diffSummary;
            }

            var archiveGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < packageSummary.Entries.Count; i++)
            {
                var entry = packageSummary.Entries[i];
                if (!string.IsNullOrEmpty(entry.Guid))
                {
                    archiveGuids.Add(entry.Guid);
                }
            }

            var detectedVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Match pkgVer = VersionHintRegex.Match(packageSummary.PackageName ?? "");
            if (pkgVer.Success)
            {
                detectedVersions.Add($"Package name version hint: {pkgVer.Groups[1].Value}");
            }

            for (int i = 0; i < packageSummary.Entries.Count; i++)
            {
                var entry = packageSummary.Entries[i];
                string normPath = (entry.AssetPath ?? "").Replace('\\', '/');
                string guid = (entry.Guid ?? "").ToLowerInvariant();

                var result = new ProjectDiffResult
                {
                    ArchiveGuid = guid,
                    ArchivePath = normPath
                };

                string existingPathForGuid = "";
                bool hasGuidInProject = !string.IsNullOrEmpty(guid) &&
                                        snapshot.GuidToPath.TryGetValue(guid, out existingPathForGuid);
                if (!hasGuidInProject) existingPathForGuid = "";

                string existingGuidAtPath = "";
                bool hasPathInProject = !string.IsNullOrEmpty(normPath) &&
                                        snapshot.PathToGuid.TryGetValue(normPath, out existingGuidAtPath);
                if (!hasPathInProject) existingGuidAtPath = "";

                result.ExistingProjectPathForGuid = existingPathForGuid;
                result.ExistingProjectGuidAtPath = existingGuidAtPath;

                if (hasPathInProject && snapshot.PathToFileSize.TryGetValue(normPath, out long existingSize))
                {
                    result.ExistingFileSizeBytes = existingSize;
                }

                if (hasGuidInProject && string.Equals(existingPathForGuid, normPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (result.ExistingFileSizeBytes >= 0 && result.ExistingFileSizeBytes == entry.SizeBytes)
                    {
                        result.Status = DiffStatus.Same;
                        result.Detail = "Same GUID, path, and size.";
                        diffSummary.SameCount++;
                    }
                    else
                    {
                        result.Status = DiffStatus.Overwrite;
                        result.Detail = $"Same GUID & path; size {result.ExistingFileSizeBytes} -> {entry.SizeBytes} bytes.";
                        diffSummary.OverwriteCount++;
                    }
                }
                else if (hasGuidInProject && !string.Equals(existingPathForGuid, normPath, StringComparison.OrdinalIgnoreCase))
                {
                    result.Status = DiffStatus.Moved;
                    result.Detail = $"GUID already exists at '{existingPathForGuid}'.";
                    diffSummary.MovedCount++;
                }
                else if (hasPathInProject && !string.IsNullOrEmpty(guid) &&
                         !string.Equals(existingGuidAtPath, guid, StringComparison.OrdinalIgnoreCase))
                {
                    result.Status = DiffStatus.GuidConflict;
                    result.Detail = $"Target path exists with different GUID ({existingGuidAtPath}).";
                    diffSummary.GuidConflictCount++;
                }
                else
                {
                    result.Status = DiffStatus.New;
                    result.Detail = "New asset (not in project).";
                    diffSummary.NewCount++;
                }

                // Version hint from package asset path
                Match pathVer = VersionHintRegex.Match(normPath);
                if (pathVer.Success && result.Status == DiffStatus.Moved)
                {
                    result.VersionHint = pathVer.Groups[1].Value;
                    detectedVersions.Add($"Potential version change at '{normPath}' (existing: '{existingPathForGuid}')");
                }

                entry.DiffResult = result;
                diffSummary.Results.Add(result);
            }

            // Detect missing shaders referenced by materials in the archive
            var missingMap = new Dictionary<string, MissingShaderInfo>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < packageSummary.Materials.Count; i++)
            {
                var mat = packageSummary.Materials[i];
                if (string.IsNullOrEmpty(mat.ShaderGuid)) continue;
                if (UnityGuidDatabase.BuiltInUnityResourceGuids.Contains(mat.ShaderGuid)) continue;
                if (archiveGuids.Contains(mat.ShaderGuid)) continue;
                if (snapshot.KnownShaderGuids.Contains(mat.ShaderGuid) || snapshot.GuidToPath.ContainsKey(mat.ShaderGuid)) continue;

                if (!missingMap.TryGetValue(mat.ShaderGuid, out var missing))
                {
                    missing = new MissingShaderInfo { ShaderGuid = mat.ShaderGuid };
                    missingMap[mat.ShaderGuid] = missing;
                }
                missing.ReferencingMaterials.Add(mat.AssetPath);
            }

            foreach (var info in missingMap.Values)
            {
                diffSummary.MissingShaders.Add(info);
            }

            foreach (string hint in detectedVersions)
            {
                diffSummary.VersionHints.Add(hint);
            }

            packageSummary.DiffSummary = diffSummary;
            return diffSummary;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using PsenY7.PackageInspector.ProjectDiff;

namespace PsenY7.PackageInspector.Models
{
    public enum PackageSourceType
    {
        Direct = 0,
        InsideZip = 1,
        InsideRar = 2,
        Inside7z = 3
    }

    public sealed class DiscoveredPackageItem
    {
        public string PackageName { get; set; } = "";
        public string ContainerArchivePath { get; set; } = "";
        public string InternalRelativePath { get; set; } = "";
        public PackageSourceType SourceType { get; set; }
        public long EstimatedSizeBytes { get; set; }
        public PackageSummary Summary { get; set; }
    }

    public sealed class PackageArchiveEntry
    {
        public string Guid { get; set; } = "";
        public string AssetPath { get; set; } = "";
        public long SizeBytes { get; set; }
        public AssetCategory Category { get; set; }
        public bool HasMeta { get; set; }
        public bool HasPreview { get; set; }
        public string MetaText { get; set; }
        public byte[] PreviewPngBytes { get; set; }
        public TextureAssetInfo TextureInfo { get; set; }
        public MaterialAssetInfo MaterialInfo { get; set; }
        public MeshAssetInfo MeshInfo { get; set; }
        public TextureImportSettings MetaTextureSettings { get; set; }
        public bool IsSelectedForImport { get; set; } = true;
        public ProjectDiffResult DiffResult { get; set; }
    }

    public sealed class YamlComponentSummary
    {
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsBinaryOrUnsupported { get; set; }

        public int GameObjectCount { get; set; }
        public int TransformCount { get; set; }
        public int SkinnedMeshCount { get; set; }
        public int MeshRendererCount { get; set; }
        public int ParticleSystemCount { get; set; }
        public int AnimatorCount { get; set; }
        public int AudioSourceCount { get; set; }
        public int LightCount { get; set; }

        public int PhysBoneCount { get; set; }
        public int PhysBoneColliderCount { get; set; }
        public int DynamicBoneCount { get; set; }
        public int DynamicBoneColliderCount { get; set; }
        public int VrcFuryCount { get; set; }
        public int ModularAvatarCount { get; set; }
        public int AaoComponentCount { get; set; }
        public int NDMFComponentCount { get; set; }
        public int MonoBehaviourCount { get; set; }
        public bool HasVrcAvatarDescriptor { get; set; }
        public bool HasVrcExpressionsMenu { get; set; }

        public HashSet<string> ReferencedShaderGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ReferencedTextureGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> VrcFuryFeatureTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ModularAvatarComponentNames { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AaoComponentNames { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class MaterialAssetInfo
    {
        public string AssetPath { get; set; } = "";
        public string MaterialName { get; set; } = "";
        public string ShaderGuid { get; set; } = "";
        public long ShaderFileId { get; set; }
        public HashSet<string> ReferencedTextureGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class TextureImportSettings
    {
        public bool HasSettings { get; set; }
        public int MaxTextureSize { get; set; } = 2048;
        public bool EnableMipMap { get; set; } = true;
        public int TextureCompression { get; set; } = 1; // 0=Uncompressed, 1=Normal, 2=High, 3=Low
    }

    public sealed class TextureAssetInfo
    {
        public string Format { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public int EffectiveWidth { get; set; }
        public int EffectiveHeight { get; set; }
        public int BitsPerPixel { get; set; }
        public bool HasAlpha { get; set; }
        public bool HasMipMaps { get; set; } = true;
        public string CompressionHint { get; set; } = "";
        public long EstimatedRgba32Bytes { get; set; }
        public long EstimatedCompressedBytes { get; set; }
        public long EffectiveRgba32Bytes { get; set; }
        public long EffectiveCompressedBytes { get; set; }
    }

    public sealed class MeshAssetInfo
    {
        public string Format { get; set; } = "";
        public long FileSizeBytes { get; set; }
        public int EstimatedVertexCount { get; set; }
        public int EstimatedTriangleCount { get; set; }
        public bool HasExactCounts { get; set; }
    }

    public sealed class SecurityRejection
    {
        public string EntryName { get; set; } = "";
        public string Reason { get; set; } = "";
    }

    public sealed class PackageSummary
    {
        public string PackageName { get; set; } = "";
        public string SourcePath { get; set; } = "";
        public PackageSourceType SourceType { get; set; }
        public long TotalPackageBytes { get; set; }
        public long TotalUncompressedAssetBytes { get; set; }
        public string ParseError { get; set; }
        public DateTime InspectedUtc { get; set; } = DateTime.UtcNow;

        public List<PackageArchiveEntry> Entries { get; } = new List<PackageArchiveEntry>();
        public Dictionary<string, int> FileTypeCounts { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<AssetCategory, int> CategoryCounts { get; } = new Dictionary<AssetCategory, int>();
        public List<YamlComponentSummary> PrefabStats { get; } = new List<YamlComponentSummary>();
        public List<MaterialAssetInfo> Materials { get; } = new List<MaterialAssetInfo>();
        public List<SecurityRejection> SecurityRejections { get; } = new List<SecurityRejection>();
        public List<string> Warnings { get; } = new List<string>();
        public HashSet<string> AllReferencedShaderGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AllReferencedTextureGuids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public FileTreeNode RootNode { get; private set; }
        public ProjectDiffSummary DiffSummary { get; set; }

        public int TotalPhysBones { get; set; }
        public int TotalPhysBoneColliders { get; set; }
        public int TotalDynamicBones { get; set; }
        public int TotalDynamicBoneColliders { get; set; }
        public int TotalVrcFuryComponents { get; set; }
        public int TotalModularAvatarComponents { get; set; }
        public int TotalAaoComponents { get; set; }
        public int TotalSkinnedMeshes { get; set; }
        public int TotalMeshRenderers { get; set; }
        public int TotalParticleSystems { get; set; }
        public int TotalAnimators { get; set; }
        public int TotalAudioSources { get; set; }
        public int TotalLights { get; set; }
        public int TotalTransforms { get; set; }
        public int TotalAvatarDescriptors { get; set; }

        public int TextureCount { get; set; }
        public long TotalEstimatedTextureRgba32Bytes { get; set; }
        public long TotalEstimatedTextureCompressedBytes { get; set; }
        public long TotalEffectiveTextureRgba32Bytes { get; set; }
        public long TotalEffectiveTextureCompressedBytes { get; set; }

        public int EstimatedMeshVertices { get; set; }
        public int EstimatedMeshTriangles { get; set; }
        public string EstimatedPerformanceTierHint { get; set; } = "Unknown";

        public void AggregateMetrics()
        {
            TotalPhysBones = 0;
            TotalPhysBoneColliders = 0;
            TotalDynamicBones = 0;
            TotalDynamicBoneColliders = 0;
            TotalVrcFuryComponents = 0;
            TotalModularAvatarComponents = 0;
            TotalAaoComponents = 0;
            TotalSkinnedMeshes = 0;
            TotalMeshRenderers = 0;
            TotalParticleSystems = 0;
            TotalAnimators = 0;
            TotalAudioSources = 0;
            TotalLights = 0;
            TotalTransforms = 0;
            TotalAvatarDescriptors = 0;
            TotalUncompressedAssetBytes = 0;
            FileTypeCounts.Clear();
            CategoryCounts.Clear();
            AllReferencedShaderGuids.Clear();
            AllReferencedTextureGuids.Clear();
            TextureCount = 0;
            TotalEstimatedTextureRgba32Bytes = 0;
            TotalEstimatedTextureCompressedBytes = 0;
            TotalEffectiveTextureRgba32Bytes = 0;
            TotalEffectiveTextureCompressedBytes = 0;
            EstimatedMeshVertices = 0;
            EstimatedMeshTriangles = 0;

            for (int i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                TotalUncompressedAssetBytes += entry.SizeBytes;

                string ext = AssetClassifier.GetNormalizedExtension(entry.AssetPath);
                if (string.IsNullOrEmpty(ext)) ext = "(no-ext)";
                FileTypeCounts[ext] = FileTypeCounts.TryGetValue(ext, out int fc) ? fc + 1 : 1;

                CategoryCounts[entry.Category] = CategoryCounts.TryGetValue(entry.Category, out int cc) ? cc + 1 : 1;

                if (entry.TextureInfo != null)
                {
                    TextureCount++;
                    TotalEstimatedTextureRgba32Bytes += entry.TextureInfo.EstimatedRgba32Bytes;
                    TotalEstimatedTextureCompressedBytes += entry.TextureInfo.EstimatedCompressedBytes;
                    TotalEffectiveTextureRgba32Bytes += entry.TextureInfo.EffectiveRgba32Bytes;
                    TotalEffectiveTextureCompressedBytes += entry.TextureInfo.EffectiveCompressedBytes;
                }

                if (entry.MaterialInfo != null)
                {
                    if (!string.IsNullOrEmpty(entry.MaterialInfo.ShaderGuid))
                    {
                        AllReferencedShaderGuids.Add(entry.MaterialInfo.ShaderGuid);
                    }
                    foreach (string texGuid in entry.MaterialInfo.ReferencedTextureGuids)
                    {
                        AllReferencedTextureGuids.Add(texGuid);
                    }
                }

                if (entry.MeshInfo != null)
                {
                    EstimatedMeshVertices += entry.MeshInfo.EstimatedVertexCount;
                    EstimatedMeshTriangles += entry.MeshInfo.EstimatedTriangleCount;
                }
            }

            for (int i = 0; i < PrefabStats.Count; i++)
            {
                var stat = PrefabStats[i];
                TotalPhysBones += stat.PhysBoneCount;
                TotalPhysBoneColliders += stat.PhysBoneColliderCount;
                TotalDynamicBones += stat.DynamicBoneCount;
                TotalDynamicBoneColliders += stat.DynamicBoneColliderCount;
                TotalVrcFuryComponents += stat.VrcFuryCount;
                TotalModularAvatarComponents += stat.ModularAvatarCount;
                TotalAaoComponents += stat.AaoComponentCount;
                TotalSkinnedMeshes += stat.SkinnedMeshCount;
                TotalMeshRenderers += stat.MeshRendererCount;
                TotalParticleSystems += stat.ParticleSystemCount;
                TotalAnimators += stat.AnimatorCount;
                TotalAudioSources += stat.AudioSourceCount;
                TotalLights += stat.LightCount;
                TotalTransforms += stat.TransformCount;
                if (stat.HasVrcAvatarDescriptor) TotalAvatarDescriptors++;

                foreach (string sg in stat.ReferencedShaderGuids) AllReferencedShaderGuids.Add(sg);
                foreach (string tg in stat.ReferencedTextureGuids) AllReferencedTextureGuids.Add(tg);
            }

            EstimatedPerformanceTierHint = ComputePerformanceTierHint();
        }

        private string ComputePerformanceTierHint()
        {
            // Conservative VRChat PC Avatar heuristic hint based on inspected package totals
            long vramMb = TotalEffectiveTextureCompressedBytes / (1024L * 1024L);
            if (TotalPhysBones > 32 || TotalSkinnedMeshes > 16 || vramMb > 150 || TotalDynamicBones > 0 || TotalLights > 1)
            {
                return "Very Poor (Hint)";
            }
            if (TotalPhysBones > 16 || TotalSkinnedMeshes > 8 || vramMb > 110 || TotalParticleSystems > 0)
            {
                return "Poor (Hint)";
            }
            if (TotalPhysBones > 8 || TotalSkinnedMeshes > 2 || vramMb > 75)
            {
                return "Medium (Hint)";
            }
            if (TotalPhysBones > 4 || vramMb > 40)
            {
                return "Good (Hint)";
            }
            return "Excellent (Hint)";
        }

        public void BuildTree()
        {
            RootNode = new FileTreeNode
            {
                Name = "Assets",
                FullPath = "Assets",
                IsDirectory = true,
                IsExpanded = true
            };

            for (int idx = 0; idx < Entries.Count; idx++)
            {
                var entry = Entries[idx];
                if (string.IsNullOrEmpty(entry.AssetPath)) continue;

                string normalized = entry.AssetPath.Replace('\\', '/').Trim('/');
                string[] parts = normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                int startIdx = parts[0].Equals("Assets", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                FileTreeNode current = RootNode;
                string currentPath = "Assets";

                for (int i = startIdx; i < parts.Length; i++)
                {
                    string part = parts[i];
                    currentPath += "/" + part;
                    bool isLast = (i == parts.Length - 1);

                    if (isLast)
                    {
                        bool looksLikeFolderMarker = entry.SizeBytes == 0 && entry.HasMeta &&
                                                     entry.MetaText != null &&
                                                     entry.MetaText.IndexOf("folderAsset: yes", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (looksLikeFolderMarker)
                        {
                            if (!current.Children.TryGetValue(part, out var dirNode))
                            {
                                dirNode = new FileTreeNode
                                {
                                    Name = part,
                                    FullPath = currentPath,
                                    IsDirectory = true,
                                    IsExpanded = false,
                                    Entry = entry
                                };
                                current.Children[part] = dirNode;
                            }
                            else
                            {
                                dirNode.IsDirectory = true;
                                dirNode.Entry = entry;
                            }
                        }
                        else
                        {
                            // Never treat 0-byte extensionless files as directories!
                            current.Children[part] = new FileTreeNode
                            {
                                Name = part,
                                FullPath = normalized,
                                IsDirectory = false,
                                SizeBytes = entry.SizeBytes,
                                Entry = entry
                            };
                        }
                    }
                    else
                    {
                        if (!current.Children.TryGetValue(part, out var childNode))
                        {
                            childNode = new FileTreeNode
                            {
                                Name = part,
                                FullPath = currentPath,
                                IsDirectory = true,
                                IsExpanded = i <= 1
                            };
                            current.Children[part] = childNode;
                        }
                        else
                        {
                            childNode.IsDirectory = true;
                        }
                        current = childNode;
                    }
                }
            }

            CalculateDirSizes(RootNode);
        }

        private static long CalculateDirSizes(FileTreeNode node)
        {
            if (node == null) return 0;
            if (!node.IsDirectory) return node.SizeBytes;

            long total = 0;
            foreach (var child in node.Children.Values)
            {
                total += CalculateDirSizes(child);
            }
            node.SizeBytes = total;
            return total;
        }
    }

    public sealed class FileTreeNode
    {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public bool IsDirectory { get; set; }
        public long SizeBytes { get; set; }
        public bool IsExpanded { get; set; } = true;
        public PackageArchiveEntry Entry { get; set; }
        public SortedDictionary<string, FileTreeNode> Children { get; } =
            new SortedDictionary<string, FileTreeNode>(StringComparer.OrdinalIgnoreCase);

        public void SetSelectionRecursive(bool selected)
        {
            if (Entry != null)
            {
                Entry.IsSelectedForImport = selected;
            }
            foreach (var child in Children.Values)
            {
                child.SetSelectionRecursive(selected);
            }
        }

        public bool AreAllSelected()
        {
            if (!IsDirectory)
            {
                return Entry == null || Entry.IsSelectedForImport;
            }
            bool hasAny = false;
            foreach (var child in Children.Values)
            {
                hasAny = true;
                if (!child.AreAllSelected()) return false;
            }
            return hasAny && (Entry == null || Entry.IsSelectedForImport);
        }

        public bool IsAnySelected()
        {
            if (!IsDirectory)
            {
                return Entry != null && Entry.IsSelectedForImport;
            }
            foreach (var child in Children.Values)
            {
                if (child.IsAnySelected()) return true;
            }
            return Entry != null && Entry.IsSelectedForImport;
        }
    }
}

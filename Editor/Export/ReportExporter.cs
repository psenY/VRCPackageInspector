using System;
using System.Globalization;
using System.IO;
using System.Text;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Export
{
    /// <summary>
    /// Dependency-free JSON and Markdown inspection report exporter (UTF-8 without BOM, InvariantCulture).
    /// </summary>
    public static class ReportExporter
    {
        public static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string ToJson(PackageSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            var sb = new StringBuilder(4096);
            sb.AppendLine("{");
            AppendJsonProp(sb, "packageName", summary.PackageName, 1, true);
            AppendJsonProp(sb, "sourcePath", summary.SourcePath, 1, true);
            AppendJsonProp(sb, "sourceType", summary.SourceType.ToString(), 1, true);
            AppendJsonProp(sb, "inspectedUtc", summary.InspectedUtc.ToString("O", CultureInfo.InvariantCulture), 1, true);
            AppendJsonProp(sb, "totalPackageBytes", summary.TotalPackageBytes, 1, true);
            AppendJsonProp(sb, "totalUncompressedAssetBytes", summary.TotalUncompressedAssetBytes, 1, true);
            AppendJsonProp(sb, "entryCount", summary.Entries.Count, 1, true);
            AppendJsonProp(sb, "prefabCount", summary.PrefabStats.Count, 1, true);
            AppendJsonProp(sb, "estimatedPerformanceTierHint", summary.EstimatedPerformanceTierHint, 1, true);

            // Totals
            sb.AppendLine("  \"totals\": {");
            AppendJsonProp(sb, "physBones", summary.TotalPhysBones, 2, true);
            AppendJsonProp(sb, "physBoneColliders", summary.TotalPhysBoneColliders, 2, true);
            AppendJsonProp(sb, "dynamicBones", summary.TotalDynamicBones, 2, true);
            AppendJsonProp(sb, "dynamicBoneColliders", summary.TotalDynamicBoneColliders, 2, true);
            AppendJsonProp(sb, "vrcFuryComponents", summary.TotalVrcFuryComponents, 2, true);
            AppendJsonProp(sb, "modularAvatarComponents", summary.TotalModularAvatarComponents, 2, true);
            AppendJsonProp(sb, "aaoComponents", summary.TotalAaoComponents, 2, true);
            AppendJsonProp(sb, "skinnedMeshes", summary.TotalSkinnedMeshes, 2, true);
            AppendJsonProp(sb, "meshRenderers", summary.TotalMeshRenderers, 2, true);
            AppendJsonProp(sb, "particleSystems", summary.TotalParticleSystems, 2, true);
            AppendJsonProp(sb, "animators", summary.TotalAnimators, 2, true);
            AppendJsonProp(sb, "audioSources", summary.TotalAudioSources, 2, true);
            AppendJsonProp(sb, "lights", summary.TotalLights, 2, true);
            AppendJsonProp(sb, "transforms", summary.TotalTransforms, 2, true);
            AppendJsonProp(sb, "textureCount", summary.TextureCount, 2, true);
            AppendJsonProp(sb, "estimatedTextureRgba32Bytes", summary.TotalEstimatedTextureRgba32Bytes, 2, true);
            AppendJsonProp(sb, "estimatedTextureCompressedBytes", summary.TotalEstimatedTextureCompressedBytes, 2, true);
            AppendJsonProp(sb, "effectiveTextureCompressedBytes", summary.TotalEffectiveTextureCompressedBytes, 2, false);
            sb.AppendLine("  },");

            // Security rejections
            sb.AppendLine("  \"securityRejections\": [");
            for (int i = 0; i < summary.SecurityRejections.Count; i++)
            {
                var r = summary.SecurityRejections[i];
                sb.Append("    { \"entry\": \"");
                sb.Append(EscapeJson(r.EntryName));
                sb.Append("\", \"reason\": \"");
                sb.Append(EscapeJson(r.Reason));
                sb.Append("\" }");
                sb.AppendLine(i + 1 < summary.SecurityRejections.Count ? "," : "");
            }
            sb.AppendLine("  ],");

            // Prefabs
            sb.AppendLine("  \"prefabs\": [");
            for (int i = 0; i < summary.PrefabStats.Count; i++)
            {
                var p = summary.PrefabStats[i];
                sb.AppendLine("    {");
                AppendJsonProp(sb, "name", p.Name, 3, true);
                AppendJsonProp(sb, "path", p.Path, 3, true);
                AppendJsonProp(sb, "physBones", p.PhysBoneCount, 3, true);
                AppendJsonProp(sb, "physBoneColliders", p.PhysBoneColliderCount, 3, true);
                AppendJsonProp(sb, "dynamicBones", p.DynamicBoneCount, 3, true);
                AppendJsonProp(sb, "vrcFury", p.VrcFuryCount, 3, true);
                AppendJsonProp(sb, "modularAvatar", p.ModularAvatarCount, 3, true);
                AppendJsonProp(sb, "aao", p.AaoComponentCount, 3, true);
                AppendJsonProp(sb, "skinnedMeshes", p.SkinnedMeshCount, 3, true);
                AppendJsonProp(sb, "transforms", p.TransformCount, 3, true);
                AppendJsonProp(sb, "hasAvatarDescriptor", p.HasVrcAvatarDescriptor, 3, false);
                sb.Append("    }");
                sb.AppendLine(i + 1 < summary.PrefabStats.Count ? "," : "");
            }
            sb.AppendLine("  ],");

            // Entries
            sb.AppendLine("  \"entries\": [");
            for (int i = 0; i < summary.Entries.Count; i++)
            {
                var e = summary.Entries[i];
                sb.Append("    { \"guid\": \"");
                sb.Append(EscapeJson(e.Guid));
                sb.Append("\", \"path\": \"");
                sb.Append(EscapeJson(e.AssetPath));
                sb.Append("\", \"category\": \"");
                sb.Append(e.Category.ToString());
                sb.Append("\", \"sizeBytes\": ");
                sb.Append(e.SizeBytes.ToString(CultureInfo.InvariantCulture));
                sb.Append(", \"diffStatus\": \"");
                sb.Append(e.DiffResult != null ? e.DiffResult.Status.ToString() : "Unknown");
                sb.Append("\" }");
                sb.AppendLine(i + 1 < summary.Entries.Count ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static string ToMarkdown(PackageSummary summary)
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));
            var sb = new StringBuilder(2048);

            sb.AppendLine($"# Package Inspection Report: {summary.PackageName}");
            sb.AppendLine();
            sb.AppendLine($"- **Source:** `{summary.SourcePath}` ({summary.SourceType})");
            sb.AppendLine($"- **Inspected (UTC):** {summary.InspectedUtc.ToString("O", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"- **Package Size:** {FormatBytes(summary.TotalPackageBytes)}");
            sb.AppendLine($"- **Uncompressed Asset Size:** {FormatBytes(summary.TotalUncompressedAssetBytes)}");
            sb.AppendLine($"- **Total Entries:** {summary.Entries.Count}");
            sb.AppendLine($"- **Performance Tier Hint:** {summary.EstimatedPerformanceTierHint}");
            sb.AppendLine();

            sb.AppendLine("## VRChat & Component Summary");
            sb.AppendLine();
            sb.AppendLine("| Metric | Count |");
            sb.AppendLine("|---|---:|");
            sb.AppendLine($"| VRC PhysBone | {summary.TotalPhysBones} |");
            sb.AppendLine($"| VRC PhysBone Collider | {summary.TotalPhysBoneColliders} |");
            sb.AppendLine($"| Legacy DynamicBone | {summary.TotalDynamicBones} |");
            sb.AppendLine($"| Legacy DynamicBone Collider | {summary.TotalDynamicBoneColliders} |");
            sb.AppendLine($"| VRCFury Components | {summary.TotalVrcFuryComponents} |");
            sb.AppendLine($"| Modular Avatar Components | {summary.TotalModularAvatarComponents} |");
            sb.AppendLine($"| AAO Components | {summary.TotalAaoComponents} |");
            sb.AppendLine($"| SkinnedMeshRenderer | {summary.TotalSkinnedMeshes} |");
            sb.AppendLine($"| MeshRenderer | {summary.TotalMeshRenderers} |");
            sb.AppendLine($"| ParticleSystem | {summary.TotalParticleSystems} |");
            sb.AppendLine($"| Transforms | {summary.TotalTransforms} |");
            sb.AppendLine($"| Textures | {summary.TextureCount} |");
            sb.AppendLine($"| Texture VRAM (RGBA32 est.) | {FormatBytes(summary.TotalEstimatedTextureRgba32Bytes)} |");
            sb.AppendLine($"| Texture VRAM (Compressed eff. est.) | {FormatBytes(summary.TotalEffectiveTextureCompressedBytes)} |");
            sb.AppendLine();

            if (summary.DiffSummary != null)
            {
                sb.AppendLine("## Project Diff Summary");
                sb.AppendLine();
                sb.AppendLine($"- New: {summary.DiffSummary.NewCount}");
                sb.AppendLine($"- Same: {summary.DiffSummary.SameCount}");
                sb.AppendLine($"- Overwrite: {summary.DiffSummary.OverwriteCount}");
                sb.AppendLine($"- Moved: {summary.DiffSummary.MovedCount}");
                sb.AppendLine($"- GUID Conflict: {summary.DiffSummary.GuidConflictCount}");
                sb.AppendLine($"- Missing Shaders: {summary.DiffSummary.MissingShaders.Count}");
                sb.AppendLine();
            }

            if (summary.SecurityRejections.Count > 0)
            {
                sb.AppendLine("## Security Rejections");
                sb.AppendLine();
                for (int i = 0; i < summary.SecurityRejections.Count; i++)
                {
                    var r = summary.SecurityRejections[i];
                    sb.AppendLine($"- `{r.EntryName}`: {r.Reason}");
                }
                sb.AppendLine();
            }

            if (summary.PrefabStats.Count > 0)
            {
                sb.AppendLine("## Prefabs");
                sb.AppendLine();
                sb.AppendLine("| Name | PhysBone | DynamicBone | VRCFury | MA | SkinnedMesh | Transforms |");
                sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
                for (int i = 0; i < summary.PrefabStats.Count; i++)
                {
                    var p = summary.PrefabStats[i];
                    sb.AppendLine($"| {p.Name} | {p.PhysBoneCount} | {p.DynamicBoneCount} | {p.VrcFuryCount} | {p.ModularAvatarCount} | {p.SkinnedMeshCount} | {p.TransformCount} |");
                }
                sb.AppendLine();
            }

            return sb.ToString();
        }

        public static void SaveJson(PackageSummary summary, string outputPath)
        {
            File.WriteAllText(outputPath, ToJson(summary), Utf8NoBom);
        }

        public static void SaveMarkdown(PackageSummary summary, string outputPath)
        {
            File.WriteAllText(outputPath, ToMarkdown(summary), Utf8NoBom);
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int idx = 0;
            double value = bytes;
            while (value >= 1024.0 && idx < units.Length - 1)
            {
                value /= 1024.0;
                idx++;
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1}", value, units[idx]);
        }

        private static void AppendJsonProp(StringBuilder sb, string key, string val, int indent, bool trailingComma)
        {
            sb.Append(' ', indent * 2);
            sb.Append('"').Append(EscapeJson(key)).Append("\": \"").Append(EscapeJson(val ?? "")).Append('"');
            sb.AppendLine(trailingComma ? "," : "");
        }

        private static void AppendJsonProp(StringBuilder sb, string key, long val, int indent, bool trailingComma)
        {
            sb.Append(' ', indent * 2);
            sb.Append('"').Append(EscapeJson(key)).Append("\": ").Append(val.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine(trailingComma ? "," : "");
        }

        private static void AppendJsonProp(StringBuilder sb, string key, bool val, int indent, bool trailingComma)
        {
            sb.Append(' ', indent * 2);
            sb.Append('"').Append(EscapeJson(key)).Append("\": ").Append(val ? "true" : "false");
            sb.AppendLine(trailingComma ? "," : "");
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using PsenY7.PackageInspector.Export;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.ProjectDiff;
using UnityEditor;
using UnityEngine;

namespace PsenY7.PackageInspector.UI
{
    public sealed class DashboardView
    {
        private Vector2 _overviewScroll;
        private Vector2 _prefabScroll;
        private Vector2 _diffScroll;
        private string _prefabFilter = "";
        private int _prefabSortMode;

        private GUIStyle _richLabel;
        private GUIStyle _richBold;

        private void EnsureStyles()
        {
            if (_richLabel == null) _richLabel = new GUIStyle(EditorStyles.label) { richText = true };
            if (_richBold == null) _richBold = new GUIStyle(EditorStyles.boldLabel) { richText = true };
        }

        public void DrawOverview(PackageSummary sum, DiscoveredPackageItem item)
        {
            EnsureStyles();
            _overviewScroll = EditorGUILayout.BeginScrollView(_overviewScroll, false, false, GUILayout.ExpandHeight(true));

            EditorGUILayout.LabelField("Package Summary", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Package Name:", sum.PackageName);
            EditorGUILayout.LabelField("Source:", $"{sum.SourceType}  |  {sum.SourcePath}");
            if (item != null && !string.IsNullOrEmpty(item.InternalRelativePath))
            {
                EditorGUILayout.LabelField("Internal Entry:", item.InternalRelativePath);
            }
            EditorGUILayout.LabelField("Compressed Size:", ReportExporter.FormatBytes(sum.TotalPackageBytes));
            EditorGUILayout.LabelField("Uncompressed Assets:", $"{ReportExporter.FormatBytes(sum.TotalUncompressedAssetBytes)} ({sum.Entries.Count} entries)");
            EditorGUILayout.LabelField("Performance Tier Hint:", sum.EstimatedPerformanceTierHint);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("VRChat & NDMF Component Dashboard", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            DrawMetricRow("VRC PhysBone", sum.TotalPhysBones, sum.TotalPhysBones > 0 ? Color.cyan : Color.white);
            DrawMetricRow("VRC PhysBone Collider", sum.TotalPhysBoneColliders, Color.white);
            if (sum.TotalDynamicBones > 0 || sum.TotalDynamicBoneColliders > 0)
            {
                DrawMetricRow("Legacy DynamicBone", sum.TotalDynamicBones, new Color(1f, 0.8f, 0.3f));
                DrawMetricRow("Legacy DynamicBone Collider", sum.TotalDynamicBoneColliders, new Color(1f, 0.8f, 0.3f));
            }
            DrawMetricRow("VRCFury Components", sum.TotalVrcFuryComponents, sum.TotalVrcFuryComponents > 0 ? new Color(0.55f, 0.9f, 1f) : Color.white);
            DrawMetricRow("Modular Avatar Components", sum.TotalModularAvatarComponents, sum.TotalModularAvatarComponents > 0 ? new Color(0.5f, 1f, 0.65f) : Color.white);
            DrawMetricRow("AAO Components", sum.TotalAaoComponents, sum.TotalAaoComponents > 0 ? new Color(0.85f, 0.7f, 1f) : Color.white);
            DrawMetricRow("VRCAvatarDescriptor", sum.TotalAvatarDescriptors, Color.white);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Rendering & VRAM Estimates", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            DrawMetricRow("SkinnedMeshRenderer", sum.TotalSkinnedMeshes, Color.white);
            DrawMetricRow("MeshRenderer", sum.TotalMeshRenderers, Color.white);
            DrawMetricRow("ParticleSystem", sum.TotalParticleSystems, Color.white);
            DrawMetricRow("Animator / Audio / Light", $"{sum.TotalAnimators} / {sum.TotalAudioSources} / {sum.TotalLights}");
            DrawMetricRow("Transforms", sum.TotalTransforms, Color.white);
            DrawMetricRow("Textures (header parsed)", sum.TextureCount, Color.white);
            DrawMetricRow("VRAM RGBA32 (source est.)", ReportExporter.FormatBytes(sum.TotalEstimatedTextureRgba32Bytes));
            DrawMetricRow("VRAM Compressed (source est.)", ReportExporter.FormatBytes(sum.TotalEstimatedTextureCompressedBytes));
            DrawMetricRow("VRAM Compressed (meta eff.)", ReportExporter.FormatBytes(sum.TotalEffectiveTextureCompressedBytes));
            if (sum.EstimatedMeshVertices > 0 || sum.EstimatedMeshTriangles > 0)
            {
                DrawMetricRow("OBJ Mesh Verts / Tris", $"{sum.EstimatedMeshVertices} / {sum.EstimatedMeshTriangles}");
            }
            EditorGUILayout.EndVertical();

            if (sum.SecurityRejections.Count > 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox(
                    $"Blocked {sum.SecurityRejections.Count} unsafe archive entries (Zip Slip / symlinks / invalid paths). Inspect details below.",
                    MessageType.Warning);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                int maxShow = Math.Min(sum.SecurityRejections.Count, 20);
                for (int i = 0; i < maxShow; i++)
                {
                    var r = sum.SecurityRejections[i];
                    EditorGUILayout.LabelField($"[BLOCKED] {r.EntryName}", r.Reason, EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();
            }

            if (sum.Warnings.Count > 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField($"Warnings ({sum.Warnings.Count})", EditorStyles.boldLabel);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                int maxW = Math.Min(sum.Warnings.Count, 15);
                for (int i = 0; i < maxW; i++)
                {
                    EditorGUILayout.LabelField(sum.Warnings[i], EditorStyles.wordWrappedMiniLabel);
                }
                EditorGUILayout.EndVertical();
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Asset Types", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foreach (var kv in sum.FileTypeCounts)
            {
                EditorGUILayout.LabelField($"  {kv.Key}", kv.Value.ToString());
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndScrollView();
        }

        public void DrawPrefabs(PackageSummary sum)
        {
            EnsureStyles();
            if (sum.PrefabStats.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "No .prefab or .unity assets detected in this package (material/texture/shader pack).",
                    MessageType.Info);
                return;
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            _prefabFilter = EditorGUILayout.TextField("Search", _prefabFilter);
            _prefabSortMode = EditorGUILayout.Popup(_prefabSortMode, new[]
            {
                "Default Order",
                "PhysBone Desc",
                "DynamicBone Desc",
                "VRCFury + MA Desc",
                "SkinnedMesh Desc",
                "Transforms Desc"
            }, GUILayout.Width(160));
            EditorGUILayout.EndHorizontal();

            var list = new List<YamlComponentSummary>(sum.PrefabStats);
            if (!string.IsNullOrEmpty(_prefabFilter))
            {
                list.RemoveAll(p =>
                    p.Name.IndexOf(_prefabFilter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    p.Path.IndexOf(_prefabFilter, StringComparison.OrdinalIgnoreCase) < 0);
            }

            switch (_prefabSortMode)
            {
                case 1: list.Sort((a, b) => b.PhysBoneCount.CompareTo(a.PhysBoneCount)); break;
                case 2: list.Sort((a, b) => b.DynamicBoneCount.CompareTo(a.DynamicBoneCount)); break;
                case 3: list.Sort((a, b) => (b.VrcFuryCount + b.ModularAvatarCount).CompareTo(a.VrcFuryCount + a.ModularAvatarCount)); break;
                case 4: list.Sort((a, b) => b.SkinnedMeshCount.CompareTo(a.SkinnedMeshCount)); break;
                case 5: list.Sort((a, b) => b.TransformCount.CompareTo(a.TransformCount)); break;
            }

            _prefabScroll = EditorGUILayout.BeginScrollView(_prefabScroll, false, false, GUILayout.ExpandHeight(true));
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();

                EditorGUILayout.BeginVertical(GUILayout.MinWidth(220), GUILayout.MaxWidth(320));
                GUILayout.Label(p.Name, _richBold);
                EditorGUILayout.LabelField(p.Path, EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(130));
                EditorGUILayout.LabelField($"PB: {p.PhysBoneCount}  Col: {p.PhysBoneColliderCount}");
                if (p.DynamicBoneCount > 0 || p.DynamicBoneColliderCount > 0)
                {
                    EditorGUILayout.LabelField($"DB: {p.DynamicBoneCount}  Col: {p.DynamicBoneColliderCount}", EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(130));
                EditorGUILayout.LabelField($"VF: {p.VrcFuryCount}  MA: {p.ModularAvatarCount}");
                if (p.AaoComponentCount > 0)
                {
                    EditorGUILayout.LabelField($"AAO: {p.AaoComponentCount}", EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(120));
                EditorGUILayout.LabelField($"SMR: {p.SkinnedMeshCount}  MR: {p.MeshRendererCount}");
                EditorGUILayout.LabelField($"Tf: {p.TransformCount}", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical();
                var tags = new List<string>();
                if (p.HasVrcAvatarDescriptor) tags.Add("AvatarDescriptor");
                if (p.ParticleSystemCount > 0) tags.Add($"PS x{p.ParticleSystemCount}");
                if (p.LightCount > 0) tags.Add($"Light x{p.LightCount}");
                if (p.AudioSourceCount > 0) tags.Add($"Audio x{p.AudioSourceCount}");
                if (p.VrcFuryFeatureTypes.Count > 0) tags.Add("VF:" + string.Join(",", p.VrcFuryFeatureTypes));
                if (p.IsBinaryOrUnsupported) tags.Add("Binary Asset");
                EditorGUILayout.LabelField(tags.Count > 0 ? string.Join(" | ", tags) : "-", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();
        }

        public void DrawProjectDiff(PackageSummary sum, Action runDiffAction)
        {
            EnsureStyles();
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            if (GUILayout.Button("Refresh Project Diff", GUILayout.Width(160)))
            {
                runDiffAction?.Invoke();
            }
            if (sum.DiffSummary != null)
            {
                var d = sum.DiffSummary;
                EditorGUILayout.LabelField(
                    $"New: {d.NewCount}  |  Same: {d.SameCount}  |  Overwrite: {d.OverwriteCount}  |  Moved: {d.MovedCount}  |  GUID Conflict: {d.GuidConflictCount}  |  Missing Shaders: {d.MissingShaders.Count}",
                    EditorStyles.miniLabel);
            }
            EditorGUILayout.EndHorizontal();

            if (sum.DiffSummary == null)
            {
                EditorGUILayout.HelpBox("Click 'Refresh Project Diff' to compare package GUIDs, paths, and shaders against this Unity project.", MessageType.Info);
                return;
            }

            var diff = sum.DiffSummary;
            _diffScroll = EditorGUILayout.BeginScrollView(_diffScroll, false, false, GUILayout.ExpandHeight(true));

            if (diff.VersionHints.Count > 0)
            {
                EditorGUILayout.HelpBox(string.Join("\n", diff.VersionHints), MessageType.Info);
            }

            if (diff.MissingShaders.Count > 0)
            {
                EditorGUILayout.LabelField($"Missing Shaders ({diff.MissingShaders.Count})", EditorStyles.boldLabel);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                foreach (var ms in diff.MissingShaders)
                {
                    EditorGUILayout.LabelField($"GUID: {ms.ShaderGuid}", $"Used by {ms.ReferencingMaterials.Count} material(s)", EditorStyles.miniLabel);
                }
                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(4);
            }

            EditorGUILayout.LabelField("Conflicts / Overwrites / Moved Assets", EditorStyles.boldLabel);
            int shown = 0;
            for (int i = 0; i < diff.Results.Count; i++)
            {
                var r = diff.Results[i];
                if (r.Status == DiffStatus.New || r.Status == DiffStatus.Same) continue;
                shown++;
                string color = r.Status == DiffStatus.GuidConflict ? "#ff5252" :
                               r.Status == DiffStatus.Moved ? "#ffb142" : "#34ace0";
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                GUILayout.Label($"<color={color}><b>[{r.Status}]</b></color> {r.ArchivePath}", _richLabel);
                EditorGUILayout.LabelField(r.Detail, EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
                if (shown >= 300)
                {
                    EditorGUILayout.LabelField("... truncated at 300 items (export JSON/Markdown for full report).", EditorStyles.miniLabel);
                    break;
                }
            }
            if (shown == 0)
            {
                EditorGUILayout.HelpBox("No GUID conflicts, moved files, or overwrites detected.", MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        private static void DrawMetricRow(string label, int value, Color valueColor)
        {
            Color prev = GUI.color;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(220));
            GUI.color = valueColor;
            EditorGUILayout.LabelField(value.ToString(), EditorStyles.boldLabel);
            GUI.color = prev;
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawMetricRow(string label, string value)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(220));
            EditorGUILayout.LabelField(value, EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();
        }
    }
}

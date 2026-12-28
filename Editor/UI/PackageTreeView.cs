using System;
using PsenY7.PackageInspector.Export;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Parsers;
using PsenY7.PackageInspector.ProjectDiff;
using UnityEditor;
using UnityEngine;

namespace PsenY7.PackageInspector.UI
{
    public sealed class PackageTreeView
    {
        private Vector2 _scroll;
        private string _searchFilter = "";
        private int _categoryFilterIndex; // 0 = All
        private readonly string[] _categoryLabels;
        private PackageArchiveEntry _previewedEntry;
        private GUIStyle _richLabel;
        private GUIStyle _richFoldout;

        public PackageArchiveEntry PreviewedEntry => _previewedEntry;

        public PackageTreeView()
        {
            var values = Enum.GetValues(typeof(AssetCategory));
            _categoryLabels = new string[values.Length + 1];
            _categoryLabels[0] = "All Categories";
            for (int i = 0; i < values.Length; i++)
            {
                _categoryLabels[i + 1] = values.GetValue(i).ToString();
            }
        }

        private void EnsureStyles()
        {
            if (_richLabel == null) _richLabel = new GUIStyle(EditorStyles.label) { richText = true };
            if (_richFoldout == null) _richFoldout = new GUIStyle(EditorStyles.foldout) { richText = true };
        }

        public void Draw(
            PackageSummary summary,
            TexturePreviewController previewController,
            Action importSelectedAction)
        {
            EnsureStyles();
            if (summary.RootNode == null && summary.Entries.Count > 0)
            {
                summary.BuildTree();
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            _searchFilter = EditorGUILayout.TextField(_searchFilter, EditorStyles.toolbarSearchField, GUILayout.MinWidth(160));
            _categoryFilterIndex = EditorGUILayout.Popup(_categoryFilterIndex, _categoryLabels, EditorStyles.toolbarPopup, GUILayout.Width(130));
            if (GUILayout.Button("Expand", EditorStyles.toolbarButton, GUILayout.Width(55)))
            {
                SetAllExpanded(summary.RootNode, true);
            }
            if (GUILayout.Button("Collapse", EditorStyles.toolbarButton, GUILayout.Width(62)))
            {
                SetAllExpanded(summary.RootNode, false);
            }
            if (GUILayout.Button("All", EditorStyles.toolbarButton, GUILayout.Width(35)))
            {
                summary.RootNode?.SetSelectionRecursive(true);
            }
            if (GUILayout.Button("None", EditorStyles.toolbarButton, GUILayout.Width(42)))
            {
                summary.RootNode?.SetSelectionRecursive(false);
            }
            if (summary.SourceType == PackageSourceType.Direct &&
                GUILayout.Button("Import Checked", EditorStyles.toolbarButton, GUILayout.Width(100)))
            {
                importSelectedAction?.Invoke();
            }
            EditorGUILayout.EndHorizontal();

            AssetCategory? filterCategory = _categoryFilterIndex > 0
                ? (AssetCategory?)(_categoryFilterIndex - 1)
                : null;

            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));

            // Tree pane
            _scroll = EditorGUILayout.BeginScrollView(_scroll, false, false, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (summary.RootNode != null)
            {
                DrawNode(summary.RootNode, 0, _searchFilter, filterCategory, previewController);
            }
            EditorGUILayout.EndScrollView();

            // Right preview sidebar (guaranteed Texture2D disposal handled by previewController)
            if (previewController != null && _previewedEntry != null)
            {
                DrawPreviewPane(_previewedEntry, previewController);
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawPreviewPane(PackageArchiveEntry entry, TexturePreviewController previewController)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(210), GUILayout.ExpandHeight(true));
            EditorGUILayout.LabelField("Asset Details", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(System.IO.Path.GetFileName(entry.AssetPath), EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Category: {entry.Category}", EditorStyles.miniLabel);
            EditorGUILayout.LabelField($"Size: {ReportExporter.FormatBytes(entry.SizeBytes)}", EditorStyles.miniLabel);
            if (!string.IsNullOrEmpty(entry.Guid))
            {
                EditorGUILayout.LabelField($"GUID: {entry.Guid}", EditorStyles.miniLabel);
            }
            if (entry.TextureInfo != null)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"Format: {entry.TextureInfo.Format}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"Dims: {TextureHeaderParser.FormatDimensions(entry.TextureInfo)}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"Eff: {entry.TextureInfo.EffectiveWidth}x{entry.TextureInfo.EffectiveHeight}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"RGBA32: {ReportExporter.FormatBytes(entry.TextureInfo.EstimatedRgba32Bytes)}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"Comp: {ReportExporter.FormatBytes(entry.TextureInfo.EffectiveCompressedBytes)}", EditorStyles.miniLabel);
            }
            if (entry.DiffResult != null)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"Diff: {entry.DiffResult.Status}", EditorStyles.miniLabel);
            }

            if (previewController.ActiveTexture != null)
            {
                EditorGUILayout.Space(6);
                Rect rect = GUILayoutUtility.GetRect(180, 180, GUILayout.ExpandWidth(false));
                GUI.DrawTexture(rect, previewController.ActiveTexture, ScaleMode.ScaleToFit);
            }
            else if (entry.HasPreview)
            {
                EditorGUILayout.LabelField("(Preview unavailable)", EditorStyles.miniLabel);
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndVertical();
        }

        private void DrawNode(
            FileTreeNode node,
            int indent,
            string search,
            AssetCategory? category,
            TexturePreviewController previewController)
        {
            if (node == null) return;
            if (!NodeMatches(node, search, category)) return;

            if (node.IsDirectory)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indent * 14f);

                bool allSel = node.AreAllSelected();
                bool newAllSel = EditorGUILayout.Toggle(allSel, GUILayout.Width(16));
                if (newAllSel != allSel)
                {
                    node.SetSelectionRecursive(newAllSel);
                }

                bool expanded = (!string.IsNullOrEmpty(search) || category.HasValue) || node.IsExpanded;
                bool newExpanded = EditorGUILayout.Foldout(
                    expanded,
                    $"<b>{node.Name}</b>  <color=#8e99a4>({ReportExporter.FormatBytes(node.SizeBytes)})</color>",
                    true,
                    _richFoldout);
                if (string.IsNullOrEmpty(search) && !category.HasValue)
                {
                    node.IsExpanded = newExpanded;
                }
                EditorGUILayout.EndHorizontal();

                if (expanded)
                {
                    foreach (var child in node.Children.Values)
                    {
                        DrawNode(child, indent + 1, search, category, previewController);
                    }
                }
            }
            else
            {
                var entry = node.Entry;
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indent * 14f + 16f);

                if (entry != null)
                {
                    entry.IsSelectedForImport = EditorGUILayout.Toggle(entry.IsSelectedForImport, GUILayout.Width(16));
                }

                string icon = entry != null ? AssetClassifier.GetCategoryIcon(entry.Category) : "[F]";
                string color = entry != null ? AssetClassifier.GetCategoryColorHex(entry.Category) : "#dcdde1";
                string badge = "";
                if (entry?.DiffResult != null && entry.DiffResult.Status != DiffStatus.Unknown)
                {
                    badge = $" <color=#95a5a6>[{entry.DiffResult.Status}]</color>";
                }

                string extra = "";
                if (entry?.TextureInfo != null)
                {
                    extra = $"  <color=#7f8c8d>{entry.TextureInfo.Width}x{entry.TextureInfo.Height}</color>";
                }

                if (GUILayout.Button($"{icon} <color={color}>{node.Name}</color>{extra}{badge}", _richLabel))
                {
                    _previewedEntry = entry;
                    if (previewController != null && entry != null)
                    {
                        previewController.ShowPngBytes(entry.Guid + ":" + entry.AssetPath, entry.PreviewPngBytes);
                    }
                }

                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField(ReportExporter.FormatBytes(node.SizeBytes), EditorStyles.miniLabel, GUILayout.Width(72));
                EditorGUILayout.EndHorizontal();
            }
        }

        private static bool NodeMatches(FileTreeNode node, string search, AssetCategory? category)
        {
            bool hasSearch = !string.IsNullOrEmpty(search);
            if (!hasSearch && !category.HasValue) return true;

            if (!node.IsDirectory)
            {
                bool matchSearch = !hasSearch || node.FullPath.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                bool matchCat = !category.HasValue || (node.Entry != null && node.Entry.Category == category.Value);
                return matchSearch && matchCat;
            }

            foreach (var child in node.Children.Values)
            {
                if (NodeMatches(child, search, category)) return true;
            }
            return false;
        }

        private static void SetAllExpanded(FileTreeNode node, bool expanded)
        {
            if (node == null) return;
            node.IsExpanded = expanded;
            foreach (var child in node.Children.Values)
            {
                if (child.IsDirectory) SetAllExpanded(child, expanded);
            }
        }

        public void ResetPreview()
        {
            _previewedEntry = null;
        }
    }
}

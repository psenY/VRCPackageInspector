using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PsenY7.PackageInspector.Archives;
using PsenY7.PackageInspector.Export;
using PsenY7.PackageInspector.Importer;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.ProjectDiff;
using PsenY7.PackageInspector.Security;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PsenY7.PackageInspector.UI
{
    public sealed class PackageInspectorWindow : EditorWindow
    {
        private const string PrefSidebarWidth = "VRCPackageInspector_SidebarWidth_v2";
        private const float MinSidebarWidth = 200f;
        private const float MinDetailWidth = 420f;

        private readonly ArchiveScanner _scanner = new ArchiveScanner(ArchiveLimits.Default);
        private readonly DashboardView _dashboardView = new DashboardView();
        private readonly PackageTreeView _treeView = new PackageTreeView();
        private TexturePreviewController _previewController;

        private string _inputPath = "";
        private string _packageFilter = "";
        private readonly List<DiscoveredPackageItem> _discovered = new List<DiscoveredPackageItem>();
        private List<DiscoveredPackageItem> _filtered = new List<DiscoveredPackageItem>();
        private DiscoveredPackageItem _selectedItem;
        private PackageSummary _activeSummary;
        private int _selectedTab; // 0: Prefabs, 1: Overview, 2: Files & Import, 3: Project Diff

        private float _sidebarWidth = 310f;
        private bool _isResizingSidebar;
        private Vector2 _sidebarScroll;

        // Async orchestration with CancellationToken + generation ID (eliminates race conditions!)
        private CancellationTokenSource _activeCts;
        private readonly ManualResetEventSlim _pauseGate = new ManualResetEventSlim(true);
        private bool _destroyed;
        private int _activeTaskCount;
        private int _operationGeneration;
        private volatile bool _isBusy;
        private volatile bool _isBatchRunning;
        private volatile bool _isPaused;
        private volatile float _progress;
        private volatile string _statusText = "";
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private readonly Queue<Action> _mainThreadQueue = new Queue<Action>();
        private readonly object _queueLock = new object();

        private GUIStyle _richBold;
        private GUIStyle _richMini;

        [MenuItem("Tools/VRC Package Inspector (v2.0)")]
        public static void ShowWindow()
        {
            var win = GetWindow<PackageInspectorWindow>("VRC Package Inspector");
            win.minSize = new Vector2(960, 620);
            win.Show();
        }

        private void OnEnable()
        {
            _sidebarWidth = EditorPrefs.GetFloat(PrefSidebarWidth, 310f);
            _previewController = new TexturePreviewController();
            EditorApplication.update += OnGlobalUpdate;
        }

        private void OnDisable()
        {
            EditorPrefs.SetFloat(PrefSidebarWidth, _sidebarWidth);
            EditorApplication.update -= OnGlobalUpdate;
            CancelActiveOperation();
            _previewController?.Dispose();
            _previewController = null;
        }

        private void OnDestroy()
        {
            _destroyed = true;
            CancelActiveOperation();
            if (Interlocked.CompareExchange(ref _activeTaskCount, 0, 0) == 0)
            {
                _pauseGate.Dispose();
            }
        }

        private void OnGlobalUpdate()
        {
            DrainMainThreadQueue();
            if (_isBusy)
            {
                Repaint();
            }
        }

        private void EnqueueMain(Action action)
        {
            if (action == null) return;
            lock (_queueLock)
            {
                _mainThreadQueue.Enqueue(action);
            }
        }

        private void DrainMainThreadQueue()
        {
            List<Action> batch = null;
            lock (_queueLock)
            {
                if (_mainThreadQueue.Count > 0)
                {
                    batch = new List<Action>(_mainThreadQueue);
                    _mainThreadQueue.Clear();
                }
            }
            if (batch == null) return;
            for (int i = 0; i < batch.Count; i++)
            {
                try
                {
                    batch[i]();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private void EnsureStyles()
        {
            if (_richBold == null) _richBold = new GUIStyle(EditorStyles.boldLabel) { richText = true };
            if (_richMini == null) _richMini = new GUIStyle(EditorStyles.miniLabel) { richText = true };
        }

        private void OnGUI()
        {
            EnsureStyles();
            if (Event.current.type == EventType.Layout)
            {
                _filtered = string.IsNullOrEmpty(_packageFilter)
                    ? _discovered
                    : _discovered.FindAll(p => p.PackageName.IndexOf(_packageFilter, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            DrawHeader();
            DrawInputAndDropZone();
            HandleKeyboardNavigation();

            if (_discovered.Count == 0)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox(
                    "Drop any .unitypackage, .zip, .rar, .7z archive or folder above to inspect without importing.\n" +
                    "v2.0 features: streaming POSIX/GNU/PAX TAR, Zip Slip & bomb defenses, VRChat/VRCFury/MA/AAO YAML analysis, VRAM estimates, ProjectDiff, and selective .meta-preserving import.",
                    MessageType.Info);
                GUILayout.FlexibleSpace();
                return;
            }

            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawSidebar();
            DrawSplitter();
            DrawDetailPane();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("VRC Package Inspector v2.0 (Zero-Import Stream Engine)", EditorStyles.boldLabel);

            bool prevEnabled = GUI.enabled;
            if (_discovered.Count > 0 && !_isBatchRunning)
            {
                GUI.enabled = !_isBusy;
                if (GUILayout.Button("Analyze All", GUILayout.Width(90)))
                {
                    StartBatchAnalyze();
                }
                if (_activeSummary != null)
                {
                    if (GUILayout.Button("Export JSON", GUILayout.Width(86)))
                    {
                        ExportReport(isJson: true);
                    }
                    if (GUILayout.Button("Export MD", GUILayout.Width(76)))
                    {
                        ExportReport(isJson: false);
                    }
                }
                if (GUILayout.Button("Clear", GUILayout.Width(55)))
                {
                    CancelActiveOperation();
                    _discovered.Clear();
                    _selectedItem = null;
                    _activeSummary = null;
                    _treeView.ResetPreview();
                    _previewController?.Clear();
                }
                GUI.enabled = prevEnabled;
            }
            else if (_isBusy)
            {
                if (_isBatchRunning)
                {
                    if (GUILayout.Button(_isPaused ? "Resume" : "Pause", GUILayout.Width(68)))
                    {
                        _isPaused = !_isPaused;
                        if (_isPaused) _pauseGate.Reset();
                        else _pauseGate.Set();
                    }
                }
                if (GUILayout.Button("Cancel", GUILayout.Width(68)))
                {
                    CancelActiveOperation();
                }
            }
            EditorGUILayout.EndHorizontal();

            if (_isBusy)
            {
                Rect rect = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                string timeStr = $"{_stopwatch.Elapsed.TotalSeconds:0.#}s";
                EditorGUI.ProgressBar(rect, Mathf.Clamp01(_progress), $"{_statusText} ({timeStr})");
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawInputAndDropZone()
        {
            EditorGUILayout.BeginHorizontal();
            GUI.SetNextControlName("InputPathField");
            _inputPath = EditorGUILayout.TextField("Target Path", _inputPath);
            if (GUILayout.Button("File...", GUILayout.Width(55)))
            {
                string path = EditorUtility.OpenFilePanel("Select Archive", "", "unitypackage,zip,rar,7z");
                if (!string.IsNullOrEmpty(path))
                {
                    _inputPath = path;
                    StartScan(new[] { path });
                }
            }
            if (GUILayout.Button("Folder...", GUILayout.Width(65)))
            {
                string path = EditorUtility.OpenFolderPanel("Select Folder", "", "");
                if (!string.IsNullOrEmpty(path))
                {
                    _inputPath = path;
                    StartScan(new[] { path });
                }
            }
            if (GUILayout.Button("Scan", GUILayout.Width(55)))
            {
                if (!string.IsNullOrEmpty(_inputPath) && (File.Exists(_inputPath) || Directory.Exists(_inputPath)))
                {
                    StartScan(new[] { _inputPath });
                }
                else
                {
                    EditorUtility.DisplayDialog("Invalid Path", "Please provide an existing archive file or folder path.", "OK");
                }
            }
            EditorGUILayout.EndHorizontal();

            Rect dropRect = GUILayoutUtility.GetRect(0, 28, GUILayout.ExpandWidth(true));
            GUI.Box(dropRect, "Drop .unitypackage / .zip / .rar / .7z files or folders here", EditorStyles.helpBox);
            HandleDragAndDrop(dropRect);
        }

        private void HandleDragAndDrop(Rect dropRect)
        {
            Event evt = Event.current;
            if ((evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform) && dropRect.Contains(evt.mousePosition))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (evt.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    if (DragAndDrop.paths != null && DragAndDrop.paths.Length > 0)
                    {
                        _inputPath = DragAndDrop.paths[0];
                        StartScan(DragAndDrop.paths);
                    }
                }
                evt.Use();
            }
        }

        private void HandleKeyboardNavigation()
        {
            // Do not hijack arrow keys while user is editing a TextField!
            if (EditorGUIUtility.editingTextField) return;
            Event evt = Event.current;
            if (evt.type != EventType.KeyDown || _filtered.Count == 0) return;

            int delta = evt.keyCode == KeyCode.DownArrow ? 1 : evt.keyCode == KeyCode.UpArrow ? -1 : 0;
            if (delta == 0) return;

            int idx = _selectedItem != null ? _filtered.IndexOf(_selectedItem) : -1;
            int next = Mathf.Clamp(idx + delta, 0, _filtered.Count - 1);
            if (next != idx)
            {
                SelectItem(_filtered[next]);
                evt.Use();
                Repaint();
            }
        }

        private void DrawSidebar()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(_sidebarWidth), GUILayout.ExpandHeight(true));
            EditorGUILayout.LabelField($"Packages ({_discovered.Count})", EditorStyles.boldLabel);
            GUI.SetNextControlName("PackageFilterField");
            _packageFilter = EditorGUILayout.TextField("Filter", _packageFilter);

            _sidebarScroll = EditorGUILayout.BeginScrollView(_sidebarScroll, false, false, GUILayout.ExpandHeight(true));
            Color prevBg = GUI.backgroundColor;
            try
            {
                for (int i = 0; i < _filtered.Count; i++)
                {
                    var item = _filtered[i];
                    bool isSel = item == _selectedItem;
                    GUI.backgroundColor = isSel ? new Color(0.28f, 0.56f, 0.95f, 0.9f) : Color.white;

                    Rect card = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    GUI.backgroundColor = prevBg;

                    string badge = item.SourceType == PackageSourceType.InsideZip ? "<color=#ffa502>[ZIP]</color> " :
                                   item.SourceType == PackageSourceType.InsideRar ? "<color=#ff4757>[RAR]</color> " :
                                   item.SourceType == PackageSourceType.Inside7z ? "<color=#ff6348>[7Z]</color> " :
                                   "<color=#747d8c>[PKG]</color> ";
                    if (item.Summary?.SecurityRejections.Count > 0)
                    {
                        badge += "<color=#ff4757>[SEC]</color> ";
                    }
                    GUILayout.Label(badge + item.PackageName, _richBold);

                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(ReportExporter.FormatBytes(item.EstimatedSizeBytes), EditorStyles.miniLabel, GUILayout.Width(70));
                    string stats = item.Summary == null ? "<color=#7f8c8d>(click to inspect)</color>" :
                                   !string.IsNullOrEmpty(item.Summary.ParseError) ? "<color=#ff4757>Error</color>" :
                                   $"PB:{item.Summary.TotalPhysBones} VF:{item.Summary.TotalVrcFuryComponents} MA:{item.Summary.TotalModularAvatarComponents}";
                    GUILayout.Label(stats, _richMini);
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();

                    EditorGUIUtility.AddCursorRect(card, MouseCursor.Link);
                    if (Event.current.type == EventType.MouseDown && card.Contains(Event.current.mousePosition))
                    {
                        SelectItem(item);
                        Event.current.Use();
                    }
                }
            }
            finally
            {
                GUI.backgroundColor = prevBg;
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawSplitter()
        {
            Rect r = GUILayoutUtility.GetRect(6f, 0f, GUILayout.Width(6f), GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(new Rect(r.x + 2f, r.y, 2f, r.height), new Color(0.2f, 0.2f, 0.2f, 0.45f));

            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && r.Contains(evt.mousePosition))
            {
                _isResizingSidebar = true;
                evt.Use();
            }
            else if (_isResizingSidebar && evt.type == EventType.MouseDrag)
            {
                _sidebarWidth = Mathf.Clamp(evt.mousePosition.x, MinSidebarWidth, Mathf.Max(MinSidebarWidth, position.width - MinDetailWidth));
                Repaint();
                evt.Use();
            }
            else if (_isResizingSidebar && evt.type == EventType.MouseUp)
            {
                _isResizingSidebar = false;
                EditorPrefs.SetFloat(PrefSidebarWidth, _sidebarWidth);
                evt.Use();
            }
        }

        private void DrawDetailPane()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (_selectedItem == null)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox("Select a package on the left to inspect its assets, VRChat components, VRAM footprint, and project diff.", MessageType.Info);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndVertical();
                return;
            }

            if (_activeSummary == null)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField($"Inspecting {_selectedItem.PackageName}...", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndVertical();
                return;
            }

            if (!string.IsNullOrEmpty(_activeSummary.ParseError))
            {
                EditorGUILayout.HelpBox($"Inspection failed: {_activeSummary.ParseError}", MessageType.Error);
                EditorGUILayout.EndVertical();
                return;
            }

            _selectedTab = GUILayout.Toolbar(_selectedTab, new[]
            {
                $"Prefabs ({_activeSummary.PrefabStats.Count})",
                "Overview & VRChat",
                $"Files & Import ({_activeSummary.Entries.Count})",
                "Project Diff"
            });
            EditorGUILayout.Space(4);

            switch (_selectedTab)
            {
                case 0:
                    _dashboardView.DrawPrefabs(_activeSummary);
                    break;
                case 1:
                    _dashboardView.DrawOverview(_activeSummary, _selectedItem);
                    break;
                case 2:
                    _treeView.Draw(_activeSummary, _previewController, ImportCheckedAssets);
                    break;
                case 3:
                    _dashboardView.DrawProjectDiff(_activeSummary, RunProjectDiffForActive);
                    break;
            }

            EditorGUILayout.EndVertical();
        }

        private void StartScan(string[] paths)
        {
            CancelActiveOperation();
            int gen = ++_operationGeneration;
            var cts = new CancellationTokenSource();
            _activeCts = cts;
            var ct = cts.Token;

            _discovered.Clear();
            _selectedItem = null;
            _activeSummary = null;
            _treeView.ResetPreview();
            _previewController?.Clear();

            _isBusy = true;
            _isBatchRunning = false;
            _statusText = "Scanning archives...";
            _progress = 0.1f;
            _stopwatch.Restart();

            Interlocked.Increment(ref _activeTaskCount);
            Task.Run(() =>
            {
                List<DiscoveredPackageItem> found = null;
                Exception error = null;
                try
                {
                    found = _scanner.ScanPaths(paths, ct);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    cts.Dispose();
                    if (Interlocked.Decrement(ref _activeTaskCount) == 0 && _destroyed)
                    {
                        try { _pauseGate.Dispose(); } catch { }
                    }
                }

                EnqueueMain(() =>
                {
                    if (gen != _operationGeneration) return;
                    if (_activeCts == cts) _activeCts = null;
                    _isBusy = false;
                    _stopwatch.Stop();
                    if (error != null && !(error is OperationCanceledException))
                    {
                        Debug.LogWarning($"[VRCPackageInspector] Scan error: {error.Message}");
                    }
                    if (found != null)
                    {
                        _discovered.AddRange(found);
                        if (_discovered.Count > 0)
                        {
                            SelectItem(_discovered[0]);
                        }
                    }
                    Repaint();
                });
            }, ct);
        }

        private void SelectItem(DiscoveredPackageItem item)
        {
            if (item == null) return;
            _selectedItem = item;
            _treeView.ResetPreview();
            _previewController?.Clear();

            // Reuse already-parsed summary only for true same-name + matching-size duplicates (Direct > ZIP > RAR > 7Z)
            var dupGroup = _discovered.FindAll(p =>
                string.Equals(p.PackageName, item.PackageName, StringComparison.OrdinalIgnoreCase) &&
                item.EstimatedSizeBytes > 0 &&
                p.EstimatedSizeBytes == item.EstimatedSizeBytes);
            if (dupGroup.Count == 0)
            {
                dupGroup = new List<DiscoveredPackageItem> { item };
            }

            foreach (var dup in dupGroup)
            {
                if (dup.Summary != null && string.IsNullOrEmpty(dup.Summary.ParseError))
                {
                    item.Summary = dup.Summary;
                    _activeSummary = dup.Summary;
                    return;
                }
            }

            if (item.Summary != null)
            {
                _activeSummary = item.Summary;
                return;
            }

            DiscoveredPackageItem primaryItem = item;
            foreach (var dup in dupGroup)
            {
                if (dup.SourceType < primaryItem.SourceType)
                {
                    primaryItem = dup;
                }
            }

            CancelActiveOperation();
            int gen = ++_operationGeneration;
            var cts = new CancellationTokenSource();
            _activeCts = cts;
            var ct = cts.Token;

            _activeSummary = null;
            _isBusy = true;
            _isBatchRunning = false;
            _statusText = $"Inspecting {primaryItem.PackageName}";
            _progress = 0.05f;
            _stopwatch.Restart();

            var progress = new Progress<float>(p => _progress = p);
            Interlocked.Increment(ref _activeTaskCount);
            Task.Run(() =>
            {
                PackageSummary summary;
                try
                {
                    summary = _scanner.InspectItem(primaryItem, progress, ct);
                }
                catch (OperationCanceledException)
                {
                    summary = null;
                }
                catch (Exception ex)
                {
                    summary = new PackageSummary
                    {
                        PackageName = primaryItem.PackageName,
                        SourcePath = primaryItem.ContainerArchivePath,
                        SourceType = primaryItem.SourceType,
                        ParseError = ex.Message
                    };
                }
                finally
                {
                    cts.Dispose();
                    if (Interlocked.Decrement(ref _activeTaskCount) == 0 && _destroyed)
                    {
                        try { _pauseGate.Dispose(); } catch { }
                    }
                }

                EnqueueMain(() =>
                {
                    if (gen != _operationGeneration) return;
                    if (_activeCts == cts) _activeCts = null;
                    _isBusy = false;
                    _stopwatch.Stop();
                    if (summary != null)
                    {
                        foreach (var dup in dupGroup)
                        {
                            dup.Summary = summary;
                        }
                        if (_selectedItem == item || dupGroup.Contains(_selectedItem))
                        {
                            _activeSummary = summary;
                        }
                    }
                    Repaint();
                });
            }, ct);
        }

        private void StartBatchAnalyze()
        {
            CancelActiveOperation();
            int gen = ++_operationGeneration;
            var cts = new CancellationTokenSource();
            _activeCts = cts;
            var ct = cts.Token;
            _pauseGate.Set();
            _isPaused = false;

            var snapshotList = new List<DiscoveredPackageItem>(_discovered);
            _isBusy = true;
            _isBatchRunning = true;
            _progress = 0f;
            _stopwatch.Restart();

            Interlocked.Increment(ref _activeTaskCount);
            Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < snapshotList.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        _pauseGate.Wait(ct);

                        var item = snapshotList[i];
                        if (item.Summary != null) continue;

                        _statusText = $"Batch ({i + 1}/{snapshotList.Count}): {item.PackageName}";
                        _progress = (float)i / Math.Max(1, snapshotList.Count);

                        PackageSummary sum;
                        try
                        {
                            sum = _scanner.InspectItem(item, null, ct);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            sum = new PackageSummary
                            {
                                PackageName = item.PackageName,
                                SourcePath = item.ContainerArchivePath,
                                SourceType = item.SourceType,
                                ParseError = ex.Message
                            };
                        }

                        var capturedItem = item;
                        var capturedSum = sum;
                        EnqueueMain(() =>
                        {
                            if (gen != _operationGeneration) return;
                            capturedItem.Summary = capturedSum;
                            if (_selectedItem == capturedItem)
                            {
                                _activeSummary = capturedSum;
                            }
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    // Clean cancellation
                }
                catch (ObjectDisposedException)
                {
                    // Safe exit if window destroyed concurrently
                }
                finally
                {
                    cts.Dispose();
                    if (Interlocked.Decrement(ref _activeTaskCount) == 0 && _destroyed)
                    {
                        try { _pauseGate.Dispose(); } catch { }
                    }
                    EnqueueMain(() =>
                    {
                        if (gen != _operationGeneration) return;
                        if (_activeCts == cts) _activeCts = null;
                        _isBusy = false;
                        _isBatchRunning = false;
                        _isPaused = false;
                        _progress = 1f;
                        _stopwatch.Stop();
                        Repaint();
                    });
                }
            }, ct);
        }

        private void RunProjectDiffForActive()
        {
            if (_activeSummary == null) return;
            var snapshot = ProjectSnapshot.CaptureFromAssetDatabase();
            ProjectDiffEngine.ComputeDiff(_activeSummary, snapshot);
            Repaint();
        }

        private void ImportCheckedAssets()
        {
            if (_selectedItem == null || _activeSummary == null || _selectedItem.SourceType != PackageSourceType.Direct)
            {
                return;
            }

            var guids = new List<string>();
            for (int i = 0; i < _activeSummary.Entries.Count; i++)
            {
                var e = _activeSummary.Entries[i];
                if (e.IsSelectedForImport && !string.IsNullOrEmpty(e.Guid))
                {
                    guids.Add(e.Guid);
                }
            }

            if (guids.Count == 0)
            {
                EditorUtility.DisplayDialog("Nothing Selected", "Check at least one asset before importing.", "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog(
                "Confirm Selective Import",
                $"Import {guids.Count} checked asset(s) from '{_selectedItem.PackageName}' into Assets/ (preserving original .meta GUIDs)?",
                "Import",
                "Cancel"))
            {
                return;
            }

            var report = SelectivePackageImporter.ImportSelectedToProject(
                _selectedItem.ContainerArchivePath,
                guids,
                ArchiveLimits.Default);

            EditorUtility.DisplayDialog(
                "Selective Import Complete",
                $"Imported files: {report.ImportedFiles}\nWritten .meta files: {report.WrittenMetaFiles}\nSkipped: {report.SkippedEntries}\nRejected: {report.RejectedEntries}",
                "OK");
        }

        private void ExportReport(bool isJson)
        {
            if (_activeSummary == null) return;
            string ext = isJson ? "json" : "md";
            string defaultName = Path.GetFileNameWithoutExtension(_activeSummary.PackageName) + "_report." + ext;
            string outPath = EditorUtility.SaveFilePanel("Export Inspection Report", "", defaultName, ext);
            if (string.IsNullOrEmpty(outPath)) return;

            if (isJson) ReportExporter.SaveJson(_activeSummary, outPath);
            else ReportExporter.SaveMarkdown(_activeSummary, outPath);
            EditorUtility.RevealInFinder(outPath);
        }

        private void CancelActiveOperation()
        {
            _operationGeneration++;
            try { _pauseGate.Set(); } catch (ObjectDisposedException) { }
            var cts = _activeCts;
            _activeCts = null;
            if (cts != null)
            {
                // Dispose happens in Task.Run finally block so ct.Register never hits ObjectDisposedException
                try { cts.Cancel(); } catch (ObjectDisposedException) { }
            }
            _isBusy = false;
            _isBatchRunning = false;
            _isPaused = false;
            _stopwatch.Stop();
        }
    }
}

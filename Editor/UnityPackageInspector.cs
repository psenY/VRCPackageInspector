#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PsenY7.PackageInspector
{
    public class UnityPackageInspector : EditorWindow
    {
        private string inputPath = "";
        private List<DiscoveredPackageItem> discoveredPackages = new List<DiscoveredPackageItem>();
        private DiscoveredPackageItem selectedItem = null;
        private PackageSummary activeSummary = null;
        private List<DiscoveredPackageItem> renderedPackages = new List<DiscoveredPackageItem>();

        // 异步后台解析状态 (主线程安全绑定与全局即时同步)
        private volatile bool isAsyncBusy = false;
        private volatile bool isBatchRunning = false;
        private volatile bool isBatchPaused = false;
        private volatile bool isBatchCancelled = false;
        private volatile string currentAnalyzingFileName = "";
        private long currentAnalyzingFileSize = 0;
        private volatile int currentBatchIndex = 0;
        private volatile float asyncProgress = 0f;
        private Stopwatch currentItemStopwatch = new Stopwatch();

        // 界面实际尺寸计算 (严格约束视口，杜绝底部截断)
        private float headerBottomY = 110f;

        // 左右两栏分栏与拖拽宽度
        private float sidebarWidth = 310f;
        private bool isResizingSidebar = false;
        private const float MinSidebarWidth = 180f;
        private const float MinDetailWidth = 380f;

        private Vector2 sidebarScrollPos;
        private Vector2 detailScrollPos;
        private Vector2 fileTreeScrollPos;
        private Vector2 prefabListScrollPos;

        private int selectedTab = 0; // 0: 🎭 预制件详细列表, 1: 📊 包体总览统计, 2: 📁 资产文件树
        private string searchFilter = "";
        private string packageListFilter = "";
        private string prefabFilter = "";
        private int prefabSortMode = 0;

        private GUIStyle richLabelStyle;
        private GUIStyle richBoldLabelStyle;
        private GUIStyle richMiniLabelStyle;
        private GUIStyle richFoldoutStyle;

        [MenuItem("Tools/UnityPackage 包信息预览器 (无需导入)")]
        public static void ShowWindow()
        {
            var window = GetWindow<UnityPackageInspector>("Package Inspector");
            window.minSize = new Vector2(950, 600);

            Rect mainPos = window.position;
            mainPos.width = Mathf.Max(mainPos.width, 1150);
            mainPos.height = Mathf.Max(mainPos.height, 720);
            window.position = mainPos;

            window.Show();
        }

        private readonly Queue<Action> mainThreadActions = new Queue<Action>();
        private readonly object queueLock = new object();

        private void EnqueueMainThreadAction(Action action)
        {
            if (action == null) return;
            lock (queueLock)
            {
                mainThreadActions.Enqueue(action);
            }
        }

        private void ExecutePendingMainThreadActions()
        {
            List<Action> actionsToRun = null;
            lock (queueLock)
            {
                if (mainThreadActions.Count > 0)
                {
                    actionsToRun = new List<Action>(mainThreadActions);
                    mainThreadActions.Clear();
                }
            }

            if (actionsToRun != null)
            {
                for (int i = 0; i < actionsToRun.Count; i++)
                {
                    try { actionsToRun[i](); } catch { }
                }
            }
        }

        private void OnEnable()
        {
            sidebarWidth = EditorPrefs.GetFloat("UnityPackageInspector_SidebarWidth", 310f);
            EditorApplication.update += OnEditorGlobalUpdate;
        }

        private void OnDisable()
        {
            EditorPrefs.SetFloat("UnityPackageInspector_SidebarWidth", sidebarWidth);
            EditorApplication.update -= OnEditorGlobalUpdate;
        }

        private void OnEditorGlobalUpdate()
        {
            ExecutePendingMainThreadActions();
            if (isAsyncBusy)
            {
                Repaint();
            }
        }

        private void Update()
        {
            ExecutePendingMainThreadActions();
            if (isAsyncBusy)
            {
                Repaint();
            }
        }

        private void InitStyles()
        {
            if (richLabelStyle == null)
            {
                richLabelStyle = new GUIStyle(EditorStyles.label) { richText = true };
            }
            if (richBoldLabelStyle == null)
            {
                richBoldLabelStyle = new GUIStyle(EditorStyles.boldLabel) { richText = true };
            }
            if (richMiniLabelStyle == null)
            {
                richMiniLabelStyle = new GUIStyle(EditorStyles.miniLabel) { richText = true };
            }
            if (richFoldoutStyle == null)
            {
                richFoldoutStyle = new GUIStyle(EditorStyles.foldout) { richText = true };
            }
        }

        private void OnGUI()
        {
            InitStyles();

            if (Event.current.type == EventType.Layout)
            {
                renderedPackages = GetFilteredPackages();
            }

            DrawHeader();
            DrawPathInputAndDropArea();

            if (Event.current.type == EventType.Repaint)
            {
                Rect lastRect = GUILayoutUtility.GetLastRect();
                headerBottomY = lastRect.yMax;
            }

            float availableHeight = Mathf.Max(200f, position.height - headerBottomY - 10f);

            HandleKeyboardNavigation(availableHeight);

            if (discoveredPackages.Count > 0)
            {
                EditorGUILayout.BeginHorizontal(GUILayout.Height(availableHeight));
                DrawSidebar(availableHeight);
                DrawSplitter(availableHeight);
                DrawMainDetailView(availableHeight);
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox("💡 请将任意【文件夹】、【.unitypackage】、【.zip】或【.rar】文件拖入上方虚线框中。\n⚡ 采用【零磁盘纯内存管道流引擎】，无需解压即可秒级探查任意压缩包内的全部资产！", MessageType.Info);
                GUILayout.FlexibleSpace();
            }
        }

        private void HandleKeyboardNavigation(float availableHeight)
        {
            Event evt = Event.current;
            if (evt.type == EventType.KeyDown && discoveredPackages.Count > 0)
            {
                if (evt.keyCode == KeyCode.DownArrow)
                {
                    NavigatePackageSelection(1, availableHeight);
                    evt.Use();
                }
                else if (evt.keyCode == KeyCode.UpArrow)
                {
                    NavigatePackageSelection(-1, availableHeight);
                    evt.Use();
                }
            }
        }

        private void NavigatePackageSelection(int direction, float availableHeight)
        {
            if (renderedPackages.Count == 0) return;

            int currentIndex = selectedItem != null ? renderedPackages.IndexOf(selectedItem) : -1;
            int targetIndex = Mathf.Clamp(currentIndex + direction, 0, renderedPackages.Count - 1);

            if (targetIndex != currentIndex && targetIndex >= 0 && targetIndex < renderedPackages.Count)
            {
                var targetItem = renderedPackages[targetIndex];
                SelectItemAsync(targetItem);

                float itemEstimatedHeight = 62f;
                float targetY = targetIndex * itemEstimatedHeight;
                float visibleScrollViewHeight = Mathf.Max(120f, availableHeight - 65f);

                if (targetY < sidebarScrollPos.y)
                {
                    sidebarScrollPos.y = targetY;
                }
                else if (targetY + itemEstimatedHeight > sidebarScrollPos.y + visibleScrollViewHeight)
                {
                    sidebarScrollPos.y = targetY + itemEstimatedHeight - visibleScrollViewHeight;
                }

                Repaint();
            }
        }

        private List<DiscoveredPackageItem> GetFilteredPackages()
        {
            if (string.IsNullOrEmpty(packageListFilter))
            {
                return discoveredPackages;
            }
            return discoveredPackages.FindAll(p => p.PackageName.IndexOf(packageListFilter, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("📦 UnityPackage 极速预览与动骨分析器 (零磁盘流式引擎)", EditorStyles.boldLabel);

            if (discoveredPackages.Count > 0)
            {
                if (!isBatchRunning)
                {
                    GUI.enabled = !isAsyncBusy;
                    if (GUILayout.Button("一键分析所有包数据", GUILayout.Width(130)))
                    {
                        BatchAnalyzeAllAsync();
                    }
                    if (GUILayout.Button("清空列表", GUILayout.Width(75)))
                    {
                        discoveredPackages.Clear();
                        selectedItem = null;
                        activeSummary = null;
                    }
                    GUI.enabled = true;
                }
                else
                {
                    GUI.backgroundColor = isBatchPaused ? new Color(0.3f, 0.85f, 0.4f) : new Color(1.0f, 0.78f, 0.25f);
                    if (GUILayout.Button(isBatchPaused ? "▶️ 继续解析" : "⏸️ 暂停解析", GUILayout.Width(95)))
                    {
                        isBatchPaused = !isBatchPaused;
                        if (!isBatchPaused)
                        {
                            currentItemStopwatch.Start();
                        }
                        else
                        {
                            currentItemStopwatch.Stop();
                        }
                    }

                    GUI.backgroundColor = new Color(1.0f, 0.35f, 0.35f);
                    if (GUILayout.Button("⏹️ 终止解析", GUILayout.Width(85)))
                    {
                        isBatchCancelled = true;
                        isBatchPaused = false;
                    }
                    GUI.backgroundColor = Color.white;
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (isAsyncBusy)
            {
                float elapsed = (float)currentItemStopwatch.Elapsed.TotalSeconds;
                string timeStr = elapsed < 10f ? $"{elapsed:0.#}s" : $"{Mathf.RoundToInt(elapsed)}s";
                string sizeStr = FormatBytes(currentAnalyzingFileSize);

                string statusLabel;
                if (isBatchPaused)
                {
                    statusLabel = $"⏸️ 已暂停解析：({currentBatchIndex}/{discoveredPackages.Count}) {currentAnalyzingFileName} (已分析 {asyncProgress * 100:0.#}%)";
                }
                else if (isBatchRunning)
                {
                    statusLabel = $"正在解析：({currentBatchIndex}/{discoveredPackages.Count}) {currentAnalyzingFileName} ( {sizeStr} / {timeStr} )";
                }
                else
                {
                    statusLabel = $"正在解析：{currentAnalyzingFileName} ( {sizeStr} / {timeStr} )";
                }

                Rect progressRect = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(progressRect, asyncProgress, statusLabel);
            }
            else
            {
                EditorGUILayout.LabelField("采用零磁盘内存管道流技术，像压缩软件一样无需解压即可秒速读取包内层级、动骨与模型数据。", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(2);
        }

        private void DrawPathInputAndDropArea()
        {
            EditorGUILayout.BeginHorizontal();
            inputPath = EditorGUILayout.TextField("目标路径 (文件/文件夹)", inputPath);
            if (GUILayout.Button("选择文件...", GUILayout.Width(75)))
            {
                string path = EditorUtility.OpenFilePanel("选择 Package 或压缩包", "", "unitypackage,zip,rar,7z");
                if (!string.IsNullOrEmpty(path))
                {
                    inputPath = path;
                    ScanPathAsync(inputPath);
                }
            }
            if (GUILayout.Button("选择文件夹...", GUILayout.Width(85)))
            {
                string path = EditorUtility.OpenFolderPanel("选择要扫描的文件夹", "", "");
                if (!string.IsNullOrEmpty(path))
                {
                    inputPath = path;
                    ScanPathAsync(inputPath);
                }
            }
            if (GUILayout.Button("扫描", GUILayout.Width(60)))
            {
                if (!string.IsNullOrEmpty(inputPath) && (File.Exists(inputPath) || Directory.Exists(inputPath)))
                {
                    ScanPathAsync(inputPath);
                }
                else
                {
                    EditorUtility.DisplayDialog("提示", "请输入或选择有效的文件或文件夹路径！", "确定");
                }
            }
            EditorGUILayout.EndHorizontal();

            // 拖拽区域
            Rect dropArea = GUILayoutUtility.GetRect(0.0f, 30.0f, GUILayout.ExpandWidth(true));
            GUI.Box(dropArea, "📂 拖入任意【文件夹】/【.unitypackage】/【.zip】/【.rar】到此处自动穿透分析", EditorStyles.helpBox);
            HandleDragAndDrop(dropArea);

            EditorGUILayout.Space(3);
        }

        private void HandleDragAndDrop(Rect dropArea)
        {
            Event evt = Event.current;
            if (evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform)
            {
                if (!dropArea.Contains(evt.mousePosition)) return;

                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;

                if (evt.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    if (DragAndDrop.paths.Length > 0)
                    {
                        inputPath = DragAndDrop.paths[0];
                        ScanMultiplePathsAsync(DragAndDrop.paths);
                    }
                }
                evt.Use();
            }
        }

        private void DrawSplitter(float height)
        {
            Rect splitterRect = GUILayoutUtility.GetRect(6f, height, GUILayout.Width(6f), GUILayout.Height(height));
            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeHorizontal);

            Rect lineRect = new Rect(splitterRect.x + 2f, splitterRect.y, 2f, splitterRect.height);
            EditorGUI.DrawRect(lineRect, isResizingSidebar ? new Color(0.3f, 0.6f, 1f, 0.8f) : new Color(0.15f, 0.15f, 0.15f, 0.4f));

            Event evt = Event.current;
            if (evt.type == EventType.MouseDown && splitterRect.Contains(evt.mousePosition))
            {
                isResizingSidebar = true;
                evt.Use();
            }

            if (isResizingSidebar)
            {
                if (evt.type == EventType.MouseDrag)
                {
                    float maxAllowedWidth = Mathf.Max(MinSidebarWidth, position.width - MinDetailWidth);
                    sidebarWidth = Mathf.Clamp(evt.mousePosition.x, MinSidebarWidth, maxAllowedWidth);
                    Repaint();
                    evt.Use();
                }
                else if (evt.type == EventType.MouseUp)
                {
                    isResizingSidebar = false;
                    EditorPrefs.SetFloat("UnityPackageInspector_SidebarWidth", sidebarWidth);
                    evt.Use();
                }
            }
        }

        private void DrawSidebar(float height)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(sidebarWidth), GUILayout.Height(height));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"已发现包体 ({discoveredPackages.Count})", EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();

            packageListFilter = EditorGUILayout.TextField("🔍 搜索包名", packageListFilter);
            EditorGUILayout.Space(2);

            sidebarScrollPos = EditorGUILayout.BeginScrollView(sidebarScrollPos, false, false, GUILayout.ExpandHeight(true));

            for (int i = 0; i < renderedPackages.Count; i++)
            {
                var item = renderedPackages[i];
                bool isSelected = (selectedItem == item);

                if (isSelected)
                {
                    GUI.backgroundColor = new Color(0.25f, 0.55f, 0.95f, 0.85f);
                }
                else if (item.SourceType == PackageSourceType.InsideZip)
                {
                    GUI.backgroundColor = new Color(1.0f, 0.92f, 0.80f, 0.45f);
                }
                else if (item.SourceType == PackageSourceType.InsideRar)
                {
                    GUI.backgroundColor = new Color(1.0f, 0.85f, 0.85f, 0.45f);
                }
                else
                {
                    GUI.backgroundColor = Color.white;
                }

                Rect cardRect = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                GUI.backgroundColor = Color.white;

                string sourceBadge = "";
                if (item.SourceType == PackageSourceType.InsideZip)
                {
                    sourceBadge = "<color=#FF9F1A><b>[🗜️ZIP]</b></color> ";
                }
                else if (item.SourceType == PackageSourceType.InsideRar)
                {
                    sourceBadge = "<color=#FF3838><b>[🗜️RAR]</b></color> ";
                }
                else
                {
                    sourceBadge = "<color=#7f8c8d>[📦]</color> ";
                }

                // 检测是否包含同名副本/镜像
                bool hasDuplicate = discoveredPackages.Exists(p => p != item && string.Equals(p.PackageName, item.PackageName, StringComparison.OrdinalIgnoreCase));
                if (hasDuplicate)
                {
                    sourceBadge += "<color=#3498db><b>[🔗 镜像]</b></color> ";
                }

                if (item.Summary != null)
                {
                    if (!string.IsNullOrEmpty(item.Summary.ParseError))
                    {
                        sourceBadge += "<color=#FF4444><b>[⚠️ 异常]</b></color> ";
                    }
                    else if (item.Summary.PrefabStats.Count == 0)
                    {
                        sourceBadge += "<color=#FF9900><b>[🎨 纯材质包]</b></color> ";
                    }
                }

                // 恒定单一 Label 承载标题与来源，严格保证控件结构恒定（1 Label + 1 Horizontal Row）
                string cardTitleText = sourceBadge + item.PackageName;
                if (item.SourceType != PackageSourceType.Direct)
                {
                    string containerColor = item.SourceType == PackageSourceType.InsideZip ? "#D35400" : "#C0392B";
                    cardTitleText += $"\n<size=10><color={containerColor}>来自: {Path.GetFileName(item.ContainerArchivePath)}</color></size>";
                }
                GUILayout.Label(cardTitleText, richBoldLabelStyle);

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(FormatBytes(item.EstimatedSizeBytes), EditorStyles.miniLabel, GUILayout.MinWidth(45), GUILayout.MaxWidth(65));
                GUILayout.Label(GetSidebarItemStatsText(item), richMiniLabelStyle, GUILayout.ExpandWidth(false));
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();

                EditorGUIUtility.AddCursorRect(cardRect, MouseCursor.Link);
                if (Event.current.type == EventType.MouseDown && cardRect.Contains(Event.current.mousePosition))
                {
                    SelectItemAsync(item);
                    Event.current.Use();
                }

                EditorGUILayout.Space(2);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawMainDetailView(float height)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.Height(height));

            if (selectedItem == null)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox("👈 请在左侧列表中点击选择一个包体以查看详细 Prefab 列表（支持键盘【↑】【↓】快速切换）。", MessageType.Info);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndVertical();
                return;
            }

            if (activeSummary == null)
            {
                float elapsed = (float)currentItemStopwatch.Elapsed.TotalSeconds;
                string timeStr = elapsed < 10f ? $"{elapsed:0.#}s" : $"{Mathf.RoundToInt(elapsed)}s";
                string sizeStr = FormatBytes(selectedItem.EstimatedSizeBytes);

                GUILayout.FlexibleSpace();
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField($"⚡ 正在解析：{selectedItem.PackageName} ( {sizeStr} / {timeStr} )", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndVertical();
                return;
            }

            if (!string.IsNullOrEmpty(activeSummary.ParseError))
            {
                EditorGUILayout.LabelField($"⚠️ 包体解析异常: {selectedItem.PackageName}", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox($"无法完整读取该包内容:\n{activeSummary.ParseError}\n\n可能原因：\n1. 文件尚未下载完毕或本身已损坏。\n2. 压缩包内含有非标准加密或编码。\n3. 该文件并非标准的 gzip 格式 UnityPackage。\n\n提示：该异常已被安全隔离，不会影响其他包体的分析与预览。", MessageType.Warning);
                EditorGUILayout.EndVertical();
                return;
            }

            selectedTab = GUILayout.Toolbar(selectedTab, new string[] {
                $"🎭 预制件详细清单 ({activeSummary.PrefabStats.Count})",
                "📊 包体总览统计",
                "📁 资产文件树"
            });
            EditorGUILayout.Space(4);

            switch (selectedTab)
            {
                case 0:
                    DrawPrefabBreakdownTable(activeSummary);
                    break;
                case 1:
                    DrawOverviewTab(activeSummary);
                    break;
                case 2:
                    DrawFileListTab(activeSummary);
                    break;
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawPrefabBreakdownTable(PackageSummary sum)
        {
            bool hasDynamicBone = (sum.TotalDynamicBones > 0 || sum.TotalDynamicBoneColliders > 0);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"🎭 预制件列表清单（共包含 {sum.PrefabStats.Count} 个 Prefab）", EditorStyles.boldLabel);
            if (sum.PrefabStats.Count == 0)
            {
                GUI.color = new Color(1f, 0.75f, 0.2f);
                EditorGUILayout.LabelField("✓ 纯材质/贴图资源包 (包内无模型 Prefab)", EditorStyles.boldLabel, GUILayout.Width(280));
                GUI.color = Color.white;
            }
            else if (!hasDynamicBone)
            {
                GUI.color = Color.green;
                EditorGUILayout.LabelField("✓ 全为新动骨标准 (已自动隐藏旧动骨列)", EditorStyles.miniLabel, GUILayout.Width(220));
                GUI.color = Color.white;
            }
            EditorGUILayout.EndHorizontal();

            if (sum.PrefabStats.Count == 0)
            {
                EditorGUILayout.Space(10);
                EditorGUILayout.HelpBox($"🎨 【纯材质/贴图资源包】\n该包内未检测到任何 .prefab 模型预制件。它是一个专门提供材质球 (.mat)、贴图 (.png/.tga) 或着色器 (.shader) 的外观拓展包。\n\n• 材质球数量: {GetFileTypeCount(sum, ".mat")} 个\n• 贴图图片数量: {GetFileTypeCount(sum, ".png") + GetFileTypeCount(sum, ".tga") + GetFileTypeCount(sum, ".jpg") + GetFileTypeCount(sum, ".psd")} 个\n• Shader数量: {GetFileTypeCount(sum, ".shader")} 个\n\n👉 请切换到上方【📁 资产文件树】选项卡查看材质与贴图的具体层级分布。", MessageType.Info);
                return;
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            prefabFilter = EditorGUILayout.TextField("🔍 搜索 Prefab 名字", prefabFilter);
            GUILayout.Space(10);
            EditorGUILayout.LabelField("排序方式:", GUILayout.Width(60));

            string[] sortOptions = hasDynamicBone ? new string[] {
                "默认顺序",
                "新动骨 (PhysBone) 降序",
                "旧动骨 (DynamicBone) 降序",
                "蒙皮网格 (SkinnedMesh) 降序",
                "骨骼总数 (Transforms) 降序"
            } : new string[] {
                "默认顺序",
                "新动骨 (PhysBone) 降序",
                "蒙皮网格 (SkinnedMesh) 降序",
                "骨骼总数 (Transforms) 降序"
            };

            prefabSortMode = EditorGUILayout.Popup(prefabSortMode, sortOptions, GUILayout.Width(180));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3);

            List<PrefabStat> displayList = new List<PrefabStat>(sum.PrefabStats);
            if (!string.IsNullOrEmpty(prefabFilter))
            {
                displayList = displayList.FindAll(p => p.Name.IndexOf(prefabFilter, StringComparison.OrdinalIgnoreCase) >= 0 || p.Path.IndexOf(prefabFilter, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (hasDynamicBone)
            {
                switch (prefabSortMode)
                {
                    case 1: displayList.Sort((a, b) => b.PhysBoneCount.CompareTo(a.PhysBoneCount)); break;
                    case 2: displayList.Sort((a, b) => b.DynamicBoneCount.CompareTo(a.DynamicBoneCount)); break;
                    case 3: displayList.Sort((a, b) => b.SkinnedMeshCount.CompareTo(a.SkinnedMeshCount)); break;
                    case 4: displayList.Sort((a, b) => b.TransformCount.CompareTo(a.TransformCount)); break;
                }
            }
            else
            {
                switch (prefabSortMode)
                {
                    case 1: displayList.Sort((a, b) => b.PhysBoneCount.CompareTo(a.PhysBoneCount)); break;
                    case 2: displayList.Sort((a, b) => b.SkinnedMeshCount.CompareTo(a.SkinnedMeshCount)); break;
                    case 3: displayList.Sort((a, b) => b.TransformCount.CompareTo(a.TransformCount)); break;
                }
            }

            float nameColWidth = hasDynamicBone ? 260 : 340;

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("预制件名称 (Prefab)", EditorStyles.boldLabel, GUILayout.Width(nameColWidth));
            GUILayout.Label("新动骨 (PhysBone)", EditorStyles.boldLabel, GUILayout.Width(140));
            if (hasDynamicBone)
            {
                GUILayout.Label("旧动骨 (DynamicBone)", EditorStyles.boldLabel, GUILayout.Width(140));
            }
            GUILayout.Label("网格渲染 (Mesh)", EditorStyles.boldLabel, GUILayout.Width(140));
            GUILayout.Label("骨骼节点", EditorStyles.boldLabel, GUILayout.Width(90));
            GUILayout.Label("附加组件与特征", EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();

            prefabListScrollPos = EditorGUILayout.BeginScrollView(prefabListScrollPos, false, false, GUILayout.ExpandHeight(true));

            for (int i = 0; i < displayList.Count; i++)
            {
                var p = displayList[i];

                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();

                EditorGUILayout.BeginVertical(GUILayout.Width(nameColWidth));
                GUILayout.Label($"🎯 {p.Name}", richBoldLabelStyle);
                EditorGUILayout.LabelField(p.Path, EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(140));
                if (p.PhysBoneCount > 0 || p.PhysBoneColliderCount > 0)
                {
                    GUI.color = Color.cyan;
                    EditorGUILayout.LabelField($"• PB 动骨: {p.PhysBoneCount} 个");
                    EditorGUILayout.LabelField($"• PB 碰撞体: {p.PhysBoneColliderCount} 个", EditorStyles.miniLabel);
                    GUI.color = Color.white;
                }
                else
                {
                    GUI.color = Color.gray;
                    EditorGUILayout.LabelField("无 PhysBone", EditorStyles.miniLabel);
                    GUI.color = Color.white;
                }
                EditorGUILayout.EndVertical();

                if (hasDynamicBone)
                {
                    EditorGUILayout.BeginVertical(GUILayout.Width(140));
                    if (p.DynamicBoneCount > 0 || p.DynamicBoneColliderCount > 0)
                    {
                        GUI.color = new Color(1f, 0.85f, 0.35f);
                        EditorGUILayout.LabelField($"• DB 动骨: {p.DynamicBoneCount} 个");
                        EditorGUILayout.LabelField($"• DB 碰撞体: {p.DynamicBoneColliderCount} 个", EditorStyles.miniLabel);
                        GUI.color = Color.white;
                    }
                    else
                    {
                        GUI.color = Color.gray;
                        EditorGUILayout.LabelField("无 DynamicBone", EditorStyles.miniLabel);
                        GUI.color = Color.white;
                    }
                    EditorGUILayout.EndVertical();
                }

                EditorGUILayout.BeginVertical(GUILayout.Width(140));
                EditorGUILayout.LabelField($"蒙皮 (Skinned): {p.SkinnedMeshCount}");
                EditorGUILayout.LabelField($"静态 (Mesh): {p.MeshRendererCount}", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical(GUILayout.Width(90));
                EditorGUILayout.LabelField($"{p.TransformCount} 节点", EditorStyles.boldLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical();
                string others = "";
                if (p.ParticleSystemCount > 0) others += $"粒子×{p.ParticleSystemCount} ";
                if (p.AudioSourceCount > 0) others += $"音频×{p.AudioSourceCount} ";
                if (p.LightCount > 0) others += $"灯光×{p.LightCount} ";
                if (p.AnimatorCount > 0) others += $"动画机×{p.AnimatorCount} ";
                if (p.HasVRCDescriptor) others += $"[VRC Avatar] ";
                if (string.IsNullOrEmpty(others)) others = "无附加组件";
                EditorGUILayout.LabelField(others, EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawOverviewTab(PackageSummary sum)
        {
            detailScrollPos = EditorGUILayout.BeginScrollView(detailScrollPos, false, false, GUILayout.ExpandHeight(true));

            EditorGUILayout.LabelField("📦 包体来源与规格", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            string titlePrefix = selectedItem.SourceType == PackageSourceType.InsideZip ? "<color=#FF9F1A><b>[🗜️ 来自 ZIP 压缩包]</b></color> " :
                                 selectedItem.SourceType == PackageSourceType.InsideRar ? "<color=#FF3838><b>[🗜️ 来自 RAR 压缩包]</b></color> " :
                                 "<color=#7f8c8d>[📦 本地独立包]</color> ";

            if (sum.PrefabStats.Count == 0)
            {
                titlePrefix += "<color=#FF9900><b>[🎨 纯材质/贴图资源包]</b></color> ";
            }
            else
            {
                titlePrefix += "<color=#2ecc71><b>[👤 包含模型预制件]</b></color> ";
            }

            GUILayout.Label($"包名称: {titlePrefix}{selectedItem.PackageName}", richLabelStyle);

            if (selectedItem.SourceType != PackageSourceType.Direct)
            {
                EditorGUILayout.LabelField($"压缩包路径: {selectedItem.ContainerArchivePath}");
                EditorGUILayout.LabelField($"包内相对路径: {selectedItem.InternalRelativePath}");
            }
            else
            {
                EditorGUILayout.LabelField($"物理文件路径: {selectedItem.ContainerArchivePath}");
            }
            EditorGUILayout.LabelField($"包体大小: {FormatBytes(sum.TotalPackageBytes)}");
            EditorGUILayout.LabelField($"包含资产文件数: {sum.Files.Count} 个");
            EditorGUILayout.LabelField($"包含 Prefab 预制件: {sum.PrefabStats.Count} 个");
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            EditorGUILayout.LabelField("🦴 动骨与物理骨骼总计 (所有 Prefab 汇总)", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            GUI.color = sum.TotalPhysBones > 0 ? Color.cyan : Color.white;
            EditorGUILayout.LabelField($"• VRC PhysBone 动骨组件数: {sum.TotalPhysBones} 个");
            EditorGUILayout.LabelField($"• VRC PhysBone 碰撞体 (Colliders): {sum.TotalPhysBoneColliders} 个");
            GUI.color = Color.white;

            if (sum.TotalDynamicBones > 0 || sum.TotalDynamicBoneColliders > 0)
            {
                GUI.color = new Color(1f, 0.85f, 0.4f);
                EditorGUILayout.LabelField($"• Dynamic Bone 动骨组件数: {sum.TotalDynamicBones} 个");
                EditorGUILayout.LabelField($"• Dynamic Bone 碰撞体 (Colliders): {sum.TotalDynamicBoneColliders} 个");
                GUI.color = Color.white;
            }

            EditorGUILayout.LabelField($"• 骨骼与层级节点总数 (Transforms): {sum.TotalTransforms} 个");
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            EditorGUILayout.LabelField("🎨 渲染与模型组件总计", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"• 蒙皮网格 (SkinnedMeshRenderer): {sum.TotalSkinnedMeshes} 个");
            EditorGUILayout.LabelField($"• 静态网格 (MeshRenderer): {sum.TotalMeshRenderers} 个");
            EditorGUILayout.LabelField($"• 粒子系统 (ParticleSystem): {sum.TotalParticleSystems} 个");
            EditorGUILayout.LabelField($"• 动画控制器 (Animator): {sum.TotalAnimators} 个");
            EditorGUILayout.LabelField($"• 音效组件 (AudioSource): {sum.TotalAudioSources} 个");
            EditorGUILayout.LabelField($"• 灯光组件 (Light): {sum.TotalLights} 个");
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            EditorGUILayout.LabelField("📂 资产格式类型分布", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foreach (var pair in sum.FileTypeCounts)
            {
                EditorGUILayout.LabelField($"• {pair.Key} : {pair.Value} 个");
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndScrollView();
        }

        private void DrawFileListTab(PackageSummary sum)
        {
            if (sum.RootNode == null && sum.Files.Count > 0)
            {
                sum.BuildTree();
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            searchFilter = EditorGUILayout.TextField(searchFilter, EditorStyles.toolbarSearchField);
            if (GUILayout.Button("展开全部", EditorStyles.toolbarButton, GUILayout.Width(65)))
            {
                SetAllExpanded(sum.RootNode, true);
            }
            if (GUILayout.Button("折叠全部", EditorStyles.toolbarButton, GUILayout.Width(65)))
            {
                SetAllExpanded(sum.RootNode, false);
            }
            if (GUILayout.Button("重新构建树", EditorStyles.toolbarButton, GUILayout.Width(75)))
            {
                sum.BuildTree();
            }
            GUILayout.Space(10);
            EditorGUILayout.LabelField($"共 {sum.Files.Count} 个资产 (总未压缩大小: {FormatBytes(sum.RootNode != null ? sum.RootNode.SizeBytes : sum.TotalPackageBytes)})", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(2);

            fileTreeScrollPos = EditorGUILayout.BeginScrollView(fileTreeScrollPos, false, false, GUILayout.ExpandHeight(true));
            if (sum.RootNode != null)
            {
                DrawTreeNode(sum.RootNode, 0, searchFilter);
            }
            EditorGUILayout.EndScrollView();
        }

        private void SetAllExpanded(FileTreeNode node, bool expanded)
        {
            if (node == null) return;
            node.IsExpanded = expanded;
            foreach (var child in node.Children.Values)
            {
                if (child.IsDirectory) SetAllExpanded(child, expanded);
            }
        }

        private bool NodeMatchesSearch(FileTreeNode node, string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            if (node.FullPath.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.IsDirectory)
            {
                foreach (var child in node.Children.Values)
                {
                    if (NodeMatchesSearch(child, filter)) return true;
                }
            }
            return false;
        }

        private void DrawTreeNode(FileTreeNode node, int indentLevel, string filter)
        {
            if (node == null) return;

            if (!string.IsNullOrEmpty(filter) && !NodeMatchesSearch(node, filter))
            {
                return;
            }

            if (node.IsDirectory)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indentLevel * 14f);

                bool isExpanded = node.IsExpanded;
                if (!string.IsNullOrEmpty(filter)) isExpanded = true;

                GUI.color = new Color(1f, 0.88f, 0.45f);
                bool newExpanded = EditorGUILayout.Foldout(isExpanded, $"📁 {node.Name}  <color=#999999>({FormatBytes(node.SizeBytes)})</color>", true, richFoldoutStyle);
                GUI.color = Color.white;

                if (string.IsNullOrEmpty(filter))
                {
                    node.IsExpanded = newExpanded;
                }
                EditorGUILayout.EndHorizontal();

                if (isExpanded)
                {
                    foreach (var child in node.Children.Values)
                    {
                        DrawTreeNode(child, indentLevel + 1, filter);
                    }
                }
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(indentLevel * 14f + 16f);

                string icon = GetFileIcon(node.Name);
                string ext = Path.GetExtension(node.Name).ToLower();
                string colorHex = GetFileColor(ext);

                GUILayout.Label($"{icon} <color={colorHex}>{node.Name}</color>", richLabelStyle);
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField(FormatBytes(node.SizeBytes), EditorStyles.miniLabel, GUILayout.Width(70));
                EditorGUILayout.EndHorizontal();
            }
        }

        private static string GetFileIcon(string filename)
        {
            string ext = Path.GetExtension(filename).ToLower();
            switch (ext)
            {
                case ".prefab": return "🎯";
                case ".mat": return "🎨";
                case ".png":
                case ".tga":
                case ".jpg":
                case ".jpeg":
                case ".psd":
                case ".tif": return "🖼️";
                case ".fbx":
                case ".obj": return "🗿";
                case ".shader":
                case ".cginc":
                case ".hlsl": return "✨";
                case ".anim":
                case ".controller":
                case ".overridecontroller": return "🎬";
                case ".wav":
                case ".mp3":
                case ".ogg": return "🔊";
                case ".cs": return "📜";
                case ".unity": return "🏞️";
                default: return "📄";
            }
        }

        private static string GetFileColor(string ext)
        {
            switch (ext)
            {
                case ".prefab": return "#2ecc71"; // green
                case ".mat": return "#f39c12"; // orange
                case ".png":
                case ".tga":
                case ".jpg":
                case ".jpeg":
                case ".psd": return "#3498db"; // blue
                case ".fbx":
                case ".obj": return "#9b59b6"; // purple
                case ".shader":
                case ".cginc":
                case ".hlsl": return "#e056fd"; // magenta
                case ".anim":
                case ".controller": return "#1abc9c"; // turquoise
                case ".wav":
                case ".mp3":
                case ".ogg": return "#e67e22"; // orange-red
                case ".cs": return "#f1c40f"; // yellow
                default: return "#ecf0f1"; // white
            }
        }

        private static string GetSidebarItemStatsText(DiscoveredPackageItem item)
        {
            if (item.Summary == null)
            {
                return "<color=#7f8c8d>(点击条目分析)</color>";
            }

            if (!string.IsNullOrEmpty(item.Summary.ParseError))
            {
                return "<color=#FF4444>文件损坏/解包异常</color>";
            }

            if (item.Summary.PrefabStats.Count > 0)
            {
                string text = "";
                if (item.Summary.TotalPhysBones > 0)
                {
                    text += $"<color=#00FFFF>PB:{item.Summary.TotalPhysBones}</color> ";
                }
                if (item.Summary.TotalDynamicBones > 0)
                {
                    text += $"<color=#FFD700>DB:{item.Summary.TotalDynamicBones}</color> ";
                }
                text += $"P:{item.Summary.PrefabStats.Count}";
                return text;
            }
            else
            {
                return "<color=#FFA500>无Prefab(纯材质)</color>";
            }
        }

        private static int GetFileTypeCount(PackageSummary sum, string ext)
        {
            if (sum == null || sum.FileTypeCounts == null) return 0;
            if (sum.FileTypeCounts.TryGetValue(ext.ToLower(), out int count))
            {
                return count;
            }
            return 0;
        }

        #region Multi-Threaded Streaming Engine (零磁盘管道流 + 智能多编码自适应)

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                return Path.GetFullPath(path.Trim());
            }
            catch
            {
                return path.Replace('/', '\\').Trim();
            }
        }

        private void ScanMultiplePathsAsync(string[] paths)
        {
            discoveredPackages.Clear();
            selectedItem = null;
            activeSummary = null;

            isAsyncBusy = true;
            currentAnalyzingFileName = "正在极速扫描目录与压缩包...";
            currentAnalyzingFileSize = 0;
            asyncProgress = 0.1f;

            Task.Run(() =>
            {
                var list = new List<DiscoveredPackageItem>();
                try
                {
                    foreach (var p in paths)
                    {
                        ScanPathInternal(p, list);
                    }
                    SortAndGroupDiscoveredPackages(list);
                }
                finally
                {
                    EditorApplication.delayCall += () =>
                    {
                        discoveredPackages.AddRange(list);
                        SortAndGroupDiscoveredPackages(discoveredPackages);
                        isAsyncBusy = false;
                        if (discoveredPackages.Count > 0)
                        {
                            SelectItemAsync(discoveredPackages[0]);
                        }
                        Repaint();
                    };
                }
            });
        }

        private static void SortAndGroupDiscoveredPackages(List<DiscoveredPackageItem> list)
        {
            if (list == null || list.Count <= 1) return;

            // 按包名同名归类分组，并且同名组内优先排 Direct(本地unitypackage) > InsideZip > InsideRar
            list.Sort((a, b) =>
            {
                int nameComp = string.Compare(a.PackageName, b.PackageName, StringComparison.OrdinalIgnoreCase);
                if (nameComp != 0) return nameComp;

                return a.SourceType.CompareTo(b.SourceType);
            });
        }

        private List<DiscoveredPackageItem> FindDuplicateGroup(DiscoveredPackageItem item)
        {
            if (item == null) return new List<DiscoveredPackageItem>();
            return discoveredPackages.FindAll(p => string.Equals(p.PackageName, item.PackageName, StringComparison.OrdinalIgnoreCase));
        }

        private static DiscoveredPackageItem GetPrimaryItemForAnalysis(List<DiscoveredPackageItem> group)
        {
            if (group == null || group.Count == 0) return null;

            // 1. 如果组内已有解析完成的项，直接复用
            var already = group.Find(p => p.Summary != null && string.IsNullOrEmpty(p.Summary.ParseError));
            if (already != null) return already;

            // 2. 优先级：Direct (.unitypackage) > InsideZip > InsideRar
            var direct = group.Find(p => p.SourceType == PackageSourceType.Direct);
            if (direct != null) return direct;

            var zip = group.Find(p => p.SourceType == PackageSourceType.InsideZip);
            if (zip != null) return zip;

            return group[0];
        }

        private void ScanPathAsync(string path)
        {
            ScanMultiplePathsAsync(new string[] { path });
        }

        private void ScanPathInternal(string path, List<DiscoveredPackageItem> list)
        {
            string cleanPath = NormalizePath(path);
            if (File.Exists(cleanPath))
            {
                ProcessSingleFile(cleanPath, list);
            }
            else if (Directory.Exists(cleanPath))
            {
                ProcessDirectory(cleanPath, list);
            }
        }

        private void ProcessDirectory(string dir, List<DiscoveredPackageItem> list)
        {
            try
            {
                string[] allFiles = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories);
                for (int i = 0; i < allFiles.Length; i++)
                {
                    ProcessSingleFile(allFiles[i], list);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PackageInspector] 扫描文件夹 {dir} 遇到问题: {ex.Message}");
            }
        }

        private void ProcessSingleFile(string filePath, List<DiscoveredPackageItem> list)
        {
            string cleanPath = NormalizePath(filePath);
            string ext = Path.GetExtension(cleanPath).ToLower();

            if (ext == ".unitypackage")
            {
                list.Add(new DiscoveredPackageItem
                {
                    PackageName = Path.GetFileName(cleanPath),
                    ContainerArchivePath = cleanPath,
                    InternalRelativePath = "",
                    SourceType = PackageSourceType.Direct,
                    EstimatedSizeBytes = new FileInfo(cleanPath).Length
                });
            }
            else if (ext == ".zip")
            {
                ScanZipArchive(cleanPath, list);
            }
            else if (ext == ".rar" || ext == ".7z")
            {
                ScanRarOr7zArchive(cleanPath, list);
            }
        }

        private static ZipArchive OpenZipWithAutoEncoding(Stream fs)
        {
            long startPos = fs.CanSeek ? fs.Position : 0;
            ZipArchive zip = null;

            // 1. 先尝试 UTF-8
            try
            {
                zip = new ZipArchive(fs, ZipArchiveMode.Read, true, Encoding.UTF8);
                bool hasMojibake = false;
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.Contains("\uFFFD"))
                    {
                        hasMojibake = true;
                        break;
                    }
                }
                if (!hasMojibake)
                {
                    return zip;
                }
                zip.Dispose();
                if (fs.CanSeek) fs.Position = startPos;
            }
            catch
            {
                try { zip?.Dispose(); } catch { }
                if (fs.CanSeek) fs.Position = startPos;
            }

            // 2. 针对日文 BOOTH ZIP 压缩包，尝试 Shift-JIS (CP932 / Windows-31J)
            try
            {
                Encoding sjis = Encoding.GetEncoding(932);
                zip = new ZipArchive(fs, ZipArchiveMode.Read, true, sjis);
                bool sjisHasMojibake = false;
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.Contains("\uFFFD"))
                    {
                        sjisHasMojibake = true;
                        break;
                    }
                }
                if (!sjisHasMojibake)
                {
                    return zip;
                }
                zip.Dispose();
                if (fs.CanSeek) fs.Position = startPos;
            }
            catch
            {
                try { zip?.Dispose(); } catch { }
                if (fs.CanSeek) fs.Position = startPos;
            }

            // 3. 尝试系统默认编码 (GBK / ANSI)
            try
            {
                zip = new ZipArchive(fs, ZipArchiveMode.Read, true, Encoding.Default);
                return zip;
            }
            catch
            {
                if (fs.CanSeek) fs.Position = startPos;
                return new ZipArchive(fs, ZipArchiveMode.Read, true, Encoding.UTF8);
            }
        }

        private void ScanZipArchive(string zipPath, List<DiscoveredPackageItem> list)
        {
            string cleanZipPath = NormalizePath(zipPath);
            bool success = false;

            try
            {
                using (FileStream fs = File.OpenRead(cleanZipPath))
                using (ZipArchive zip = OpenZipWithAutoEncoding(fs))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(new DiscoveredPackageItem
                            {
                                PackageName = Path.GetFileName(entry.FullName),
                                ContainerArchivePath = cleanZipPath,
                                InternalRelativePath = entry.FullName,
                                SourceType = PackageSourceType.InsideZip,
                                EstimatedSizeBytes = entry.Length
                            });
                        }
                    }
                    success = true;
                }
            }
            catch
            {
                success = false;
            }

            if (!success)
            {
                ScanRarOr7zArchive(cleanZipPath, list);
            }
        }

        private void ScanRarOr7zArchive(string archivePath, List<DiscoveredPackageItem> list)
        {
            string cleanPath = NormalizePath(archivePath);
            string sevenZipPath = FindSevenZipExecutable();
            if (string.IsNullOrEmpty(sevenZipPath))
            {
                ScanRarHeaderFallback(cleanPath, list);
                return;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = sevenZipPath,
                    Arguments = $"l -sccUTF-8 \"{cleanPath}\"",
                    StandardOutputEncoding = Encoding.UTF8,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var proc = Process.Start(psi))
                {
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(3000);

                    using (var reader = new StringReader(output))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                            {
                                string relativeName = line.Trim();
                                int lastSpace = relativeName.LastIndexOf(' ');
                                if (lastSpace >= 0)
                                {
                                    relativeName = relativeName.Substring(lastSpace).Trim();
                                }

                                string ext = Path.GetExtension(cleanPath).ToLower();
                                PackageSourceType srcType = ext == ".zip" ? PackageSourceType.InsideZip : PackageSourceType.InsideRar;

                                list.Add(new DiscoveredPackageItem
                                {
                                    PackageName = Path.GetFileName(relativeName),
                                    ContainerArchivePath = cleanPath,
                                    InternalRelativePath = relativeName,
                                    SourceType = srcType,
                                    EstimatedSizeBytes = 0
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PackageInspector] 扫描归档 {cleanPath} 失败: {ex.Message}");
            }
        }

        private void ScanRarHeaderFallback(string rarPath, List<DiscoveredPackageItem> list)
        {
            try
            {
                using (var fs = File.OpenRead(rarPath))
                {
                    byte[] buffer = new byte[8];
                    fs.Read(buffer, 0, 8);
                    string sig = Encoding.ASCII.GetString(buffer);
                    if (sig.StartsWith("Rar!"))
                    {
                        list.Add(new DiscoveredPackageItem
                        {
                            PackageName = Path.GetFileName(rarPath),
                            ContainerArchivePath = rarPath,
                            InternalRelativePath = "",
                            SourceType = PackageSourceType.InsideRar,
                            EstimatedSizeBytes = fs.Length
                        });
                    }
                }
            }
            catch { }
        }

        private void SelectItemAsync(DiscoveredPackageItem item)
        {
            selectedItem = item;

            var duplicates = FindDuplicateGroup(item);

            // 1. 如果组内任意一个副本已经解析过，直接秒级共享复用
            foreach (var dup in duplicates)
            {
                if (dup.Summary != null && string.IsNullOrEmpty(dup.Summary.ParseError))
                {
                    item.Summary = dup.Summary;
                    item.EstimatedSizeBytes = dup.EstimatedSizeBytes;
                    activeSummary = dup.Summary;
                    return;
                }
            }

            if (item.Summary != null)
            {
                activeSummary = item.Summary;
                return;
            }

            // 2. 选取优先级最高的项进行解压分析 (Direct 本地包 > InsideZip > InsideRar)
            DiscoveredPackageItem primaryItem = GetPrimaryItemForAnalysis(duplicates);

            activeSummary = null;
            isAsyncBusy = true;
            isBatchRunning = false;
            currentAnalyzingFileName = primaryItem.PackageName;
            currentAnalyzingFileSize = primaryItem.EstimatedSizeBytes;
            currentItemStopwatch.Restart();
            asyncProgress = 0.5f;

            Task.Run(() =>
            {
                PackageSummary sum = null;
                string err = null;
                try
                {
                    sum = AnalyzeItemFast(primaryItem);
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }

                PackageSummary finalSum = (err != null) ? new PackageSummary
                {
                    PackagePath = primaryItem.PackageName,
                    TotalPackageBytes = primaryItem.EstimatedSizeBytes,
                    ParseError = err
                } : sum;

                EnqueueMainThreadAction(() =>
                {
                    foreach (var dup in duplicates)
                    {
                        dup.Summary = finalSum;
                        if (finalSum != null) dup.EstimatedSizeBytes = finalSum.TotalPackageBytes;
                    }

                    if (selectedItem == item || duplicates.Contains(selectedItem))
                    {
                        activeSummary = finalSum;
                    }

                    isAsyncBusy = false;
                    currentItemStopwatch.Stop();
                });
            });
        }

        private void BatchAnalyzeAllAsync()
        {
            if (isAsyncBusy) return;

            isAsyncBusy = true;
            isBatchRunning = true;
            isBatchPaused = false;
            isBatchCancelled = false;

            Task.Run(() =>
            {
                try
                {
                    // 先对已发现包体进行同名分组去重
                    Dictionary<string, List<DiscoveredPackageItem>> groups = new Dictionary<string, List<DiscoveredPackageItem>>(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < discoveredPackages.Count; k++)
                    {
                        var p = discoveredPackages[k];
                        if (!groups.TryGetValue(p.PackageName, out var gList))
                        {
                            gList = new List<DiscoveredPackageItem>();
                            groups[p.PackageName] = gList;
                        }
                        gList.Add(p);
                    }

                    // 统计去重后需要实际分析的主包体列表
                    List<DiscoveredPackageItem> primaryItemsToAnalyze = new List<DiscoveredPackageItem>();
                    long totalBatchBytes = 0;
                    long processedBatchBytes = 0;

                    foreach (var kvp in groups)
                    {
                        var group = kvp.Value;
                        var primary = GetPrimaryItemForAnalysis(group);
                        if (primary.Summary == null)
                        {
                            primaryItemsToAnalyze.Add(primary);
                            totalBatchBytes += Math.Max(512 * 1024, primary.EstimatedSizeBytes);
                        }
                        else
                        {
                            processedBatchBytes += Math.Max(512 * 1024, primary.EstimatedSizeBytes);
                        }
                    }

                    int totalCount = primaryItemsToAnalyze.Count;

                    for (int i = 0; i < primaryItemsToAnalyze.Count; i++)
                    {
                        if (isBatchCancelled) break;

                        // 暂停循环等待
                        while (isBatchPaused && !isBatchCancelled)
                        {
                            System.Threading.Thread.Sleep(80);
                        }

                        if (isBatchCancelled) break;

                        var primaryItem = primaryItemsToAnalyze[i];
                        var duplicates = groups[primaryItem.PackageName];

                        int batchIdx = i + 1;
                        long itemBytes = Math.Max(512 * 1024, primaryItem.EstimatedSizeBytes);
                        float startProgress = totalBatchBytes > 0 ? (float)processedBatchBytes / totalBatchBytes : (float)batchIdx / totalCount;

                        // 立即在工作线程直接更新状态
                        currentAnalyzingFileName = primaryItem.PackageName;
                        currentAnalyzingFileSize = primaryItem.EstimatedSizeBytes;
                        currentBatchIndex = batchIdx;
                        asyncProgress = startProgress;
                        currentItemStopwatch.Restart();

                        PackageSummary sum = null;
                        string err = null;
                        try
                        {
                            sum = AnalyzeItemFast(primaryItem);
                        }
                        catch (Exception ex)
                        {
                            err = ex.Message;
                        }

                        if (isBatchCancelled) break;

                        PackageSummary finalSum = (err != null) ? new PackageSummary
                        {
                            PackagePath = primaryItem.PackageName,
                            TotalPackageBytes = primaryItem.EstimatedSizeBytes,
                            ParseError = err
                        } : sum;

                        processedBatchBytes += itemBytes;
                        float endProgress = totalBatchBytes > 0 ? (float)processedBatchBytes / totalBatchBytes : (float)(i + 1) / totalCount;
                        asyncProgress = endProgress;

                        // 通过主线程安全队列更新，确保 Layout 与 Repaint 永远严格一致
                        EnqueueMainThreadAction(() =>
                        {
                            foreach (var dup in duplicates)
                            {
                                dup.Summary = finalSum;
                                if (finalSum != null) dup.EstimatedSizeBytes = finalSum.TotalPackageBytes;
                            }

                            if (selectedItem != null && duplicates.Contains(selectedItem))
                            {
                                activeSummary = finalSum;
                            }
                        });
                    }
                }
                finally
                {
                    EnqueueMainThreadAction(() =>
                    {
                        isAsyncBusy = false;
                        isBatchRunning = false;
                        isBatchPaused = false;
                        isBatchCancelled = false;
                        asyncProgress = 1f;
                        currentItemStopwatch.Stop();
                        if (selectedItem != null) activeSummary = selectedItem.Summary;
                    });
                }
            });
        }

        private PackageSummary AnalyzeItemFast(DiscoveredPackageItem item)
        {
            var sum = new PackageSummary
            {
                PackagePath = item.PackageName,
                TotalPackageBytes = item.EstimatedSizeBytes
            };

            if (item.SourceType == PackageSourceType.Direct)
            {
                using (FileStream fs = File.OpenRead(item.ContainerArchivePath))
                {
                    sum.TotalPackageBytes = fs.Length;
                    FastStreamExtractAndParse(fs, sum);
                }
            }
            else if (item.SourceType == PackageSourceType.InsideZip)
            {
                bool extracted = false;
                try
                {
                    using (FileStream fs = File.OpenRead(item.ContainerArchivePath))
                    using (ZipArchive zip = OpenZipWithAutoEncoding(fs))
                    {
                        var entry = zip.GetEntry(item.InternalRelativePath);
                        if (entry == null)
                        {
                            foreach (var e in zip.Entries)
                            {
                                if (string.Equals(e.FullName, item.InternalRelativePath, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(e.FullName.Replace('\\', '/'), item.InternalRelativePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                                {
                                    entry = e;
                                    break;
                                }
                            }
                        }

                        if (entry != null)
                        {
                            sum.TotalPackageBytes = entry.Length;
                            using (var entryStream = entry.Open())
                            {
                                FastStreamExtractAndParse(entryStream, sum);
                                extracted = true;
                            }
                        }
                    }
                }
                catch
                {
                    extracted = false;
                }

                if (!extracted)
                {
                    // 回退至 7-Zip 内存管道流提取
                    ExtractVia7ZipPipe(item, sum);
                }
            }
            else if (item.SourceType == PackageSourceType.InsideRar)
            {
                // 🌟 纯内存管道流提取 (-so)，0 磁盘 I/O 写入！
                ExtractVia7ZipPipe(item, sum);
            }

            return sum;
        }

        /// <summary>
        /// 7-Zip 纯内存标准输出管道流 (Stdout Pipe)，彻底免除磁盘临时文件与解压耗时！
        /// </summary>
        private void ExtractVia7ZipPipe(DiscoveredPackageItem item, PackageSummary sum)
        {
            string sevenZip = FindSevenZipExecutable();
            if (string.IsNullOrEmpty(sevenZip)) return;

            var psi = new ProcessStartInfo
            {
                FileName = sevenZip,
                Arguments = $"e \"{item.ContainerArchivePath}\" \"{item.InternalRelativePath}\" -so",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (var proc = Process.Start(psi))
            {
                FastStreamExtractAndParse(proc.StandardOutput.BaseStream, sum);
                proc.WaitForExit(10000);
            }
        }

        private void FastStreamExtractAndParse(Stream inputStream, PackageSummary sum)
        {
            byte[] magic = new byte[2];
            int magicRead = inputStream.Read(magic, 0, 2);
            if (magicRead < 2) return;

            bool isGzip = (magic[0] == 0x1F && magic[1] == 0x8B);
            Stream parseStream = null;

            if (inputStream.CanSeek)
            {
                inputStream.Position = 0;
                parseStream = isGzip ? (Stream)new GZipStream(inputStream, CompressionMode.Decompress) : inputStream;
            }
            else
            {
                // 使用零分配 PrefixedStream 封装前导魔数字节，避免将几百兆管道全量缓冲到内存！
                Stream combinedStream = new PrefixedStream(magic, inputStream);
                parseStream = isGzip ? (Stream)new GZipStream(combinedStream, CompressionMode.Decompress) : combinedStream;
            }

            using (parseStream)
            {
                Dictionary<string, string> pathNames = new Dictionary<string, string>();
                Dictionary<string, long> assetSizes = new Dictionary<string, long>();
                Dictionary<string, string> prefabYamls = new Dictionary<string, string>();

                byte[] headerBuffer = new byte[512];

                try
                {
                    while (ReadExactBytes(parseStream, headerBuffer, 512))
                    {
                        string tarName = Encoding.ASCII.GetString(headerBuffer, 0, 100).Trim('\0', ' ');
                        if (string.IsNullOrEmpty(tarName)) break;

                        string sizeString = Encoding.ASCII.GetString(headerBuffer, 124, 12).Trim('\0', ' ');
                        long fileSize = 0;
                        if (!string.IsNullOrEmpty(sizeString))
                        {
                            try { fileSize = Convert.ToInt64(sizeString, 8); } catch { }
                        }

                        long padding = (512 - (fileSize % 512)) % 512;

                        string[] parts = tarName.Split(new char[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2)
                        {
                            string guid = parts[0];
                            string type = parts[1];

                            if (type == "pathname")
                            {
                                byte[] content = new byte[fileSize];
                                if (ReadExactBytes(parseStream, content, (int)fileSize))
                                {
                                    string pathStr = Encoding.UTF8.GetString(content).Trim('\0', '\r', '\n');
                                    pathNames[guid] = pathStr;
                                }
                                SkipBytes(parseStream, padding);
                                continue;
                            }
                            else if (type == "asset")
                            {
                                assetSizes[guid] = fileSize;

                                if (fileSize > 0 && fileSize < 15 * 1024 * 1024)
                                {
                                    byte[] content = new byte[fileSize];
                                    if (ReadExactBytes(parseStream, content, (int)fileSize))
                                    {
                                        if (fileSize >= 5 && content[0] == '-' && content[1] == '-' && content[2] == '-')
                                        {
                                            prefabYamls[guid] = Encoding.UTF8.GetString(content);
                                        }
                                        else if (fileSize >= 5 && content[0] == '%' && content[1] == 'Y' && content[2] == 'A')
                                        {
                                            prefabYamls[guid] = Encoding.UTF8.GetString(content);
                                        }
                                    }
                                    SkipBytes(parseStream, padding);
                                    continue;
                                }
                                else
                                {
                                    SkipBytes(parseStream, fileSize + padding);
                                    continue;
                                }
                            }
                        }

                        SkipBytes(parseStream, fileSize + padding);
                    }
                }
                catch (Exception ex)
                {
                    if (pathNames.Count == 0 && prefabYamls.Count == 0)
                    {
                        throw new Exception($"GZip/Tar 解构异常: {ex.Message}");
                    }
                }

                long totalAssetBytes = 0;
                foreach (var kvp in pathNames)
                {
                    string guid = kvp.Key;
                    string assetPath = kvp.Value;
                    long assetSize = assetSizes.TryGetValue(guid, out long sz) ? sz : 0;
                    totalAssetBytes += assetSize;

                    sum.Files.Add(new PackageFileInfo { Path = assetPath, SizeBytes = assetSize });

                    string ext = Path.GetExtension(assetPath).ToLower();
                    if (string.IsNullOrEmpty(ext)) ext = "(无后缀)";
                    if (!sum.FileTypeCounts.ContainsKey(ext)) sum.FileTypeCounts[ext] = 0;
                    sum.FileTypeCounts[ext]++;

                    if (ext == ".prefab" && prefabYamls.ContainsKey(guid))
                    {
                        string yamlContent = prefabYamls[guid];
                        PrefabStat stat = ParsePrefabYaml(assetPath, yamlContent);
                        sum.PrefabStats.Add(stat);

                        sum.TotalPhysBones += stat.PhysBoneCount;
                        sum.TotalPhysBoneColliders += stat.PhysBoneColliderCount;
                        sum.TotalDynamicBones += stat.DynamicBoneCount;
                        sum.TotalDynamicBoneColliders += stat.DynamicBoneColliderCount;
                        sum.TotalSkinnedMeshes += stat.SkinnedMeshCount;
                        sum.TotalMeshRenderers += stat.MeshRendererCount;
                        sum.TotalParticleSystems += stat.ParticleSystemCount;
                        sum.TotalAnimators += stat.AnimatorCount;
                        sum.TotalAudioSources += stat.AudioSourceCount;
                        sum.TotalLights += stat.LightCount;
                        sum.TotalTransforms += stat.TransformCount;
                    }
                }

                if (sum.TotalPackageBytes <= 0)
                {
                    sum.TotalPackageBytes = totalAssetBytes;
                }

                sum.BuildTree();
            }
        }

        private static bool ReadExactBytes(Stream stream, byte[] buffer, int count)
        {
            int totalRead = 0;
            try
            {
                while (totalRead < count)
                {
                    int read = stream.Read(buffer, totalRead, count - totalRead);
                    if (read <= 0) return false;
                    totalRead += read;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void SkipBytes(Stream stream, long count)
        {
            if (count <= 0) return;
            byte[] skipBuffer = new byte[Math.Min(count, 16384)];
            long remaining = count;
            try
            {
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(remaining, skipBuffer.Length);
                    int read = stream.Read(skipBuffer, 0, toRead);
                    if (read <= 0) break;
                    remaining -= read;
                }
            }
            catch { }
        }

        private PrefabStat ParsePrefabYaml(string path, string yaml)
        {
            PrefabStat stat = new PrefabStat
            {
                Path = path,
                Name = Path.GetFileNameWithoutExtension(path)
            };

            stat.TransformCount = Regex.Matches(yaml, @"--- !u!4 &").Count;
            stat.SkinnedMeshCount = Regex.Matches(yaml, @"--- !u!137 &").Count;
            stat.MeshRendererCount = Regex.Matches(yaml, @"--- !u!23 &").Count;
            stat.ParticleSystemCount = Regex.Matches(yaml, @"--- !u!198 &").Count;
            stat.AnimatorCount = Regex.Matches(yaml, @"--- !u!95 &").Count;
            stat.AudioSourceCount = Regex.Matches(yaml, @"--- !u!82 &").Count;
            stat.LightCount = Regex.Matches(yaml, @"--- !u!108 &").Count;

            stat.HasVRCDescriptor = yaml.Contains("VRCAvatarDescriptor") || yaml.Contains("VRC_AvatarDescriptor");

            stat.PhysBoneCount = Regex.Matches(yaml, @"VRCPhysBone\b|m_Script: \{fileID: .*?\}\s+m_Name: .*?PhysBone").Count;
            if (stat.PhysBoneCount == 0)
            {
                stat.PhysBoneCount = Regex.Matches(yaml, @"m_isAnimatedRoot:\s|multiChildType:\s|immobile:\s").Count;
            }

            stat.PhysBoneColliderCount = Regex.Matches(yaml, @"VRCPhysBoneCollider\b|m_Script: \{fileID: .*?\}\s+m_Name: .*?PhysBoneCollider").Count;
            if (stat.PhysBoneColliderCount == 0)
            {
                stat.PhysBoneColliderCount = Regex.Matches(yaml, @"shapeType:\s|insideBounds:\s|bones:\s+-\s+transform:").Count;
            }

            stat.DynamicBoneCount = Regex.Matches(yaml, @"DynamicBone\b|m_Script: \{fileID: .*?\}\s+m_Name: .*?DynamicBone\b").Count;
            if (stat.DynamicBoneCount == 0)
            {
                stat.DynamicBoneCount = Regex.Matches(yaml, @"m_Damping:\s|m_Elasticity:\s|m_Stiffness:\s|m_Inert:\s").Count;
            }

            stat.DynamicBoneColliderCount = Regex.Matches(yaml, @"DynamicBoneCollider\b|m_DampingDistrib:\s|m_RadiusDistrib:\s").Count;

            return stat;
        }

        private static string FindSevenZipExecutable()
        {
            string[] possiblePaths = new string[]
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe",
                @"C:\Program Files\WinRAR\WinRAR.exe"
            };

            foreach (var p in possiblePaths)
            {
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] suffix = { "B", "KB", "MB", "GB" };
            int i = 0;
            double dblSByte = bytes;
            while (dblSByte >= 1024 && i < suffix.Length - 1)
            {
                dblSByte /= 1024;
                i++;
            }
            return $"{dblSByte:0.##} {suffix[i]}";
        }

        #endregion

        #region Data Models & Streaming Helper

        /// <summary>
        /// 零内存拷贝的前缀流，用于无需缓冲即可直接串联魔数探测与后续管道流
        /// </summary>
        private class PrefixedStream : Stream
        {
            private readonly byte[] prefix;
            private readonly Stream baseStream;
            private int prefixOffset = 0;

            public PrefixedStream(byte[] prefix, Stream baseStream)
            {
                this.prefix = prefix;
                this.baseStream = baseStream;
            }

            public override bool CanRead => baseStream.CanRead;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => baseStream.Flush();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count)
            {
                int totalRead = 0;
                if (prefixOffset < prefix.Length)
                {
                    int toCopy = Math.Min(count, prefix.Length - prefixOffset);
                    Array.Copy(prefix, prefixOffset, buffer, offset, toCopy);
                    prefixOffset += toCopy;
                    totalRead += toCopy;
                    offset += toCopy;
                    count -= toCopy;
                }

                if (count > 0)
                {
                    totalRead += baseStream.Read(buffer, offset, count);
                }

                return totalRead;
            }
        }

        private enum PackageSourceType
        {
            Direct,
            InsideZip,
            InsideRar
        }

        private class DiscoveredPackageItem
        {
            public string PackageName;
            public string ContainerArchivePath;
            public string InternalRelativePath;
            public PackageSourceType SourceType;
            public long EstimatedSizeBytes;
            public PackageSummary Summary;
        }

        private class PackageSummary
        {
            public string PackagePath;
            public long TotalPackageBytes;
            public string ParseError = null;
            public List<PackageFileInfo> Files = new List<PackageFileInfo>();
            public Dictionary<string, int> FileTypeCounts = new Dictionary<string, int>();
            public List<PrefabStat> PrefabStats = new List<PrefabStat>();
            public FileTreeNode RootNode;

            public int TotalPhysBones;
            public int TotalPhysBoneColliders;
            public int TotalDynamicBones;
            public int TotalDynamicBoneColliders;
            public int TotalSkinnedMeshes;
            public int TotalMeshRenderers;
            public int TotalParticleSystems;
            public int TotalAnimators;
            public int TotalAudioSources;
            public int TotalLights;
            public int TotalTransforms;

            public void BuildTree()
            {
                RootNode = new FileTreeNode { Name = "Assets", FullPath = "Assets", IsDirectory = true, IsExpanded = true };

                for (int idx = 0; idx < Files.Count; idx++)
                {
                    var file = Files[idx];
                    string normalized = file.Path.Replace('\\', '/').Trim('/');
                    string[] rawParts = normalized.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (rawParts.Length == 0) continue;

                    int startIdx = (rawParts.Length > 0 && rawParts[0].Equals("Assets", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
                    FileTreeNode current = RootNode;
                    string currentPath = "Assets";

                    for (int i = startIdx; i < rawParts.Length; i++)
                    {
                        string part = rawParts[i];
                        if (string.IsNullOrEmpty(part)) continue;

                        currentPath += "/" + part;
                        bool isLast = (i == rawParts.Length - 1);
                        bool hasExt = Path.HasExtension(part);

                        if (isLast && (hasExt || file.SizeBytes > 0))
                        {
                            current.Children[part] = new FileTreeNode
                            {
                                Name = part,
                                FullPath = file.Path,
                                IsDirectory = false,
                                SizeBytes = file.SizeBytes
                            };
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
                                    IsExpanded = true
                                };
                                current.Children[part] = childNode;
                            }
                            else if (!isLast)
                            {
                                childNode.IsDirectory = true;
                            }
                            current = childNode;
                        }
                    }
                }

                CalculateDirSizes(RootNode);
            }

            private long CalculateDirSizes(FileTreeNode node)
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

        private class FileTreeNode
        {
            public string Name;
            public string FullPath;
            public bool IsDirectory;
            public long SizeBytes;
            public bool IsExpanded = true;
            public SortedDictionary<string, FileTreeNode> Children = new SortedDictionary<string, FileTreeNode>(StringComparer.OrdinalIgnoreCase);
        }

        private class PackageFileInfo
        {
            public string Path;
            public long SizeBytes;
        }

        private class PrefabStat
        {
            public string Name;
            public string Path;
            public int PhysBoneCount;
            public int PhysBoneColliderCount;
            public int DynamicBoneCount;
            public int DynamicBoneColliderCount;
            public int SkinnedMeshCount;
            public int MeshRendererCount;
            public int ParticleSystemCount;
            public int AnimatorCount;
            public int AudioSourceCount;
            public int LightCount;
            public int TransformCount;
            public bool HasVRCDescriptor;
        }

        #endregion
    }
}
#endif

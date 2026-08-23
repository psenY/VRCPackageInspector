# 📦 VRCPackageInspector

**UnityPackage 极速免导入资源与动骨分析器 (Zero Import & Fast Stream Engine)**

[![Unity](https://img.shields.io/badge/Unity-2019.4+-black.svg?style=flat&logo=unity)](https://unity.com/)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar%203.0-blue.svg?style=flat&logo=vrchat)](https://vrchat.com)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![VPM Listing](https://img.shields.io/badge/VPM-Repository-2ea44f?style=flat&logo=github)](https://pseny.github.io/vpm-repository/)
[![Release](https://img.shields.io/github/v/release/psenY/VRCPackageInspector?color=orange&logo=github)](https://github.com/psenY/VRCPackageInspector/releases)

---

## 📖 项目简介 (Introduction)

**VRCPackageInspector** 是一款专为 Unity 与 VRChat 创作者打造的**极速免导入资源探查与动骨分析插件**。  
无需将庞大的 `.unitypackage` 导入工程，也无需解压到临时磁盘，即可在 Unity 编辑器内像压缩软件一样秒速读取 `.unitypackage`、`.zip`、`.rar` 以及文件夹内的所有模型、预制件、VRChat PhysBone、旧版 Dynamic Bone、材质及层级文件树。

---

## 🌟 核心特性 (Key Features)

- ⚡ **零磁盘纯内存管道流解析 (Zero-Disk Streaming Engine)**：
  - 基于流式内存管道技术，无需解压即可秒速探查包内资产，不产生任何临时垃圾文件，不占用磁盘空间。
- 🦴 **VRChat 动骨与模型深度分析 (PhysBone & Performance Inspector)**：
  - 精准统计包内 Prefab 的 **VRC PhysBone** 与旧版 **Dynamic Bone** 数量及骨骼组件分布。
  - 统计 **SkinnedMeshRenderer**（蒙皮网格）、**MeshRenderer**（静态网格）、**ParticleSystem**（粒子系统）与 Transform 骨骼总数。
  - 自动识别并高亮纯材质/贴图扩展包（`[🎨 纯材质包]` 智能标识）。
- 🗂️ **交互式可折叠资产层级树 (Interactive Directory Tree)**：
  - 自动递归计算文件夹体积大小（如 `Assets (34.2 MB)`）。
  - 文件专有图标与色彩高亮（`.prefab`, `.mat`, `.png`, `.fbx`, `.shader`, `.anim` 等）。
  - 支持一键展开/折叠全部层级与双击平滑定位。
- 🇯🇵 **BOOTH / 日文压缩包智能多编码自适应 (Smart Multi-Encoding)**：
  - 自动检测并切换 UTF-8、Shift-JIS (CP932) 与 ANSI 编码，彻底解决日本创作者压缩包解压文件名乱码（``）问题。
- 🔗 **同名副本智能去重与优先级解包 (Duplicate Deduplication & Priority)**：
  - 自动识别直接包与嵌套在 ZIP/RAR 中的同名副本，相邻排列并标记 `[🔗 镜像]`。
  - 优先选择最优解压源（Direct 本地包 > ZIP > RAR），解析完成后 0 延迟秒级共享数据，大幅避免重复解包。
- ⏳ **后台实时心跳与进度控制 (Realtime Heartbeat & Flow Control)**：
  - 即使切换窗口或失去焦点，全局心跳仍然保持毫秒级实时秒表与字节流进度条刷新。
  - 支持随时 `[⏸️ 暂停解析]`、`[▶️ 继续解析]` 与 `[⏹️ 终止解析]` 完整控制。
- ⌨️ **键盘快捷导航 (Keyboard Navigation)**：
  - 支持在左侧列表中使用键盘 `↑` / `↓` 快速上下切换预览，右侧详情秒级联动并自动居中视口。

---

## 🚀 安装方式 (Installation)

### 方式 1：通过 VCC / ALCOM 一键安装 (推荐 ⭐)
1. 打开 **[psenY7's VPM Listing](https://pseny.github.io/vpm-repository/)** 仓库主页。
2. 点击 **Add to VCC** 按钮一键导入，或在 VCC / ALCOM 设置中添加 VPM 仓库源：
   ```text
   https://pseny.github.io/vpm-repository/index.json
   ```
3. 在工程管理页面搜索 **VRC Package Inspector**，点击安装即可。

### 方式 2：通过 Unity Package Manager (UPM Git URL)
1. 打开 Unity，在顶部菜单栏选择 **Window** -> **Package Manager**。
2. 点击左上角的 **`+`** 按钮，选择 **`Add package from git URL...`**。
3. 粘贴仓库地址：
   ```text
   https://github.com/psenY/VRCPackageInspector.git
   ```
4. 点击 **Add** 即可完成自动安装与后续一键更新。

### 方式 3：从本地磁盘安装 (UPM Disk / 源码复制)
- **UPM 本地包**：下载仓库后在 Package Manager 中选择 `Add package from disk...` 并指向 `package.json`。
- **源码导入**：将仓库中的 `Editor` 文件夹直接复制到 Unity 项目的 `Assets/` 目录下。

---

## 📖 使用指南 (Usage)

1. **打开窗口**：在 Unity 顶部菜单栏点击：
   `Tools` -> `📦 UnityPackage 包信息预览器 (无需导入)`
2. **扫描包体**：
   - 将任意 `.unitypackage`、`.zip`、`.rar` 文件或文件夹**直接拖入窗口顶部的虚线区域**。
   - 或者点击【选择文件...】/【选择文件夹...】快速选择路径。
3. **查看详情**：
   - **🎭 预制件详细列表**：查看包内所有 Prefab 的 PhysBone / Dynamic Bone 数量、网格与粒子统计。
   - **📊 包体总览统计**：查看体积分布、文件类型占比饼状总览。
   - **📁 资产文件树**：交互式折叠/展开查看包内文件的完整相对路径与体积。
4. **一键批量分析**：
   - 点击右上角【一键分析所有包数据】，支持随时【⏸️ 暂停】或【⏹️ 终止】。

---

## 🔗 系列插件 (Related Tools)

- 🦴 **[VRCPhysBoneMerger](https://github.com/psenY/VRCPhysBoneMerger)**：专为 VRChat 设计的非破坏性动骨自动合并与优化组件。
- 📦 **[VRCPackageInspector](https://github.com/psenY/VRCPackageInspector)**：UnityPackage 极速免导入资源与动骨分析器。
- 👗 **[VRCFuryBlendShapeLinkHelper](https://github.com/psenY/VRCFuryBlendShapeLinkHelper)**：智能 VRCFury 形态键连线与绑定工具。
- 🗂️ **[VRCNDMenuManager](https://github.com/psenY/VRCNDMenuManager)**：基于 NDMF 的 VRChat 非破坏性菜单与改模向导管理器。
- 🌐 **[psenY7's VPM Listing](https://pseny.github.io/vpm-repository/)**：VRChat 创作者插件与工具统一订阅源。

---

## 📄 开源许可 (License)

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源。欢迎提交 Issue 或 Pull Request！

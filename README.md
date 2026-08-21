# 📦 VRCPackageInspector (Zero Import & Fast Stream Engine)

[![Unity](https://img.shields.io/badge/Unity-2019.4+-black.svg?style=flat&logo=unity)](https://unity.com/)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey.svg)]()

**UnityPackage 极速免导入资源与动骨分析器**。无需导入 Unity 工程，也无需解压到临时磁盘，即可在 Unity 编辑器内秒速读取 `.unitypackage`、`.zip`、`.rar` 以及文件夹内的所有模型、预制件、VRChat PhysBone、Dynamic Bone、材质与层级文件树。

---

## ✨ 核心特性

- ⚡ **零磁盘纯内存管道流解析**：利用流式内存管道技术，像压缩软件一样无需解压即可秒速探查包内资产，不产生任何临时垃圾文件。
- 🦴 **VRChat 动骨与性能深度分析**：
  - 精准统计包内 Prefab 的 **VRC PhysBone** 与旧版 **Dynamic Bone** 数量及骨骼组件。
  - 统计 **SkinnedMeshRenderer**（蒙皮网格）、**MeshRenderer**（静态网格）、**ParticleSystem**（粒子）与 Transform 骨骼总数。
  - 自动识别并过滤纯材质/贴图扩展包（`[🎨 纯材质包]` 智能标识）。
- 🗂️ **可折叠资产层级目录树**：
  - 自动计算并显示文件夹递归体积大小（如 `Assets (34.2 MB)`）。
  - 各类文件专有图标与颜色高亮（`.prefab`, `.mat`, `.png`, `.fbx`, `.shader`, `.anim` 等）。
  - 支持一键展开/折叠全部层级与双击跳转。
- 🇯🇵 **BOOTH / 日文压缩包智能编码自适应**：
  - 自动检测并切换 UTF-8、Shift-JIS (CP932) 与 ANSI 编码，彻底解决日本创作者压缩包解压乱码（``）问题。
- 🔗 **同名副本智能去重与优先级解包**：
  - 自动识别直接包与嵌套在 ZIP/RAR 中的同名副本，相邻排列并标记 `[🔗 镜像]`。
  - 自动选择最优解压源（Direct 本地包 > ZIP > RAR），解析完成后 0 延迟秒级共享数据，大幅减少多余计算。
- ⏳ **后台实时心跳与进度控制**：
  - 即使切换窗口或失去焦点，全局心跳仍然保持毫秒级实时秒表与字节流进度条刷新。
  - 提供 `[⏸️ 暂停解析]`、`[▶️ 继续解析]` 与 `[⏹️ 终止解析]` 完整控制。
- ⌨️ **键盘上下键快速导航**：
  - 支持在左侧包体列表中使用键盘 `↑` / `↓` 快速上下切换预览，右侧详情秒级联动并自动居中视口。

---

## 🚀 安装方法

### 方式 1：通过 Unity Package Manager (Git URL 推荐)
1. 打开 Unity，在顶部菜单栏选择 **Window** -> **Package Manager**。
2. 点击左上角的 **`+`** 按钮，选择 **`Add package from git URL...`**。
3. 粘贴仓库地址：
   ```text
   https://github.com/psenY7/VRCPackageInspector.git
   ```
4. 点击 **Add** 即可自动完成安装。

### 方式 2：从本地磁盘安装 (UPM Disk)
1. 下载或克隆本仓库到本地。
2. 在 Unity **Package Manager** 中点击 **`+`** -> **`Add package from disk...`**。
3. 选择本仓库根目录下的 `package.json` 文件。

### 方式 3：直接复制源码
将仓库中的 `Editor` 文件夹直接复制到任意 Unity 项目的 `Assets/` 目录下即可使用。

---

## 📖 使用指南

1. **打开窗口**：在 Unity 顶部菜单栏点击：
   `Tools` -> `📦 UnityPackage 包信息预览器 (无需导入)`
2. **扫描包体**：
   - 将任意 `.unitypackage`、`.zip`、`.rar` 文件或文件夹**直接拖入窗口顶部的虚线区域**。
   - 或者点击【选择文件...】/【选择文件夹...】选择路径。
3. **查看详情**：
   - **🎭 预制件详细列表**：查看包内所有 Prefab 的 PhysBone / Dynamic Bone 数量、网格与粒子统计。
   - **📊 包体总览统计**：查看体积分布、文件类型占比饼状总览。
   - **📁 资产文件树**：交互式折叠/展开查看包内文件的完整相对路径与体积。
4. **一键批量分析**：
   - 点击右上角【一键分析所有包数据】，支持随时【⏸️ 暂停】或【⏹️ 终止】。

---

## 📄 开源许可

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源。欢迎提交 Issue 或 Pull Request！

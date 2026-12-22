# 🎮 EasyFramework

<div align="center">

![EasyFramework](https://img.shields.io/badge/EasyFramework-Unity%20Framework-blue?style=for-the-badge&logo=unity)
![Version](https://img.shields.io/badge/Version-1.0.0-blue?style=for-the-badge)
![Unity](https://img.shields.io/badge/Unity-2022.3%2B-black?style=for-the-badge&logo=unity&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green?style=for-the-badge)
![Status](https://img.shields.io/badge/Status-Active-yellow?style=for-the-badge)
![GitHub Stars](https://img.shields.io/github/stars/HiWenHao/EFramework?style=social)

<br>

**一套模块化、可扩展的 Unity 游戏开发框架，帮助研发团队快速部署和交付游戏**

[English](README.en.md) · [快速开始](#-快速开始) · [文档](https://github.com/HiWenHao/EFramework/wiki) · [QQ群](https://jq.qq.com/?_wv=1027&k=4GvMJd6w) · [问题反馈](https://github.com/HiWenHao/EFramework/issues)

</div>

---

## 📋 目录

- [简介](#-简介)
- [核心特性](#-核心特性)
- [包一览](#-包一览)
- [快速开始](#-快速开始)
- [目录结构](#-目录结构)
- [开发与 CI](#-开发与-ci)
- [路线图](#-路线图)
- [推荐仓库](#-推荐仓库)
- [贡献指南](#-贡献指南)
- [联系方式](#-联系方式)
- [使用声明](#-使用声明)
- [许可证](#-许可证)

---

## 💡 简介

**EasyFramework (EF)** 是一套模块化、可扩展的 Unity 开发框架。框架按包拆分功能，开发者按项目需要引入对应包，避免代码冗余；需要替换实现时通过接口与委托注入，不改门面代码。

| 理念 | 说明 |
|------|------|
| **模块化** | 每个功能独立成包，按需引入 |
| **可扩展** | 基于接口与委托的设计，方便自定义实现 |
| **高性能** | 集成 UniTask，异步流程统一 |
| **易用性** | 配套编辑器面板与示例工程 |

---

## ✨ 核心特性

- **包化架构**：15 个独立 UPM 包；除 `cn.efefef.analyzers`（Roslyn 分析器）外均自带 README。
- **事件驱动**：`EventManager` 提供零装箱的 struct 事件总线，支持同步 / 异步发布与分组退订。
- **可替换服务**：HTTP / 音频 / 存档 / 偏好等门面背后都是可注入的接口。
- **资源门面统一**：`AssetsManager` 用句柄管理引用计数，可切 Resources 与 YooAsset。
- **热更友好**：`EF.Launcher` 负责 AOT 启动，内置边界校验；Core 常驻 AOT。
- **编辑器支持**：配置中心、导表面板、语言词条、包管理、GM 总控台等。

---

## 📦 包一览

| 包 | 版本 | Unity | 功能 |
|---|---|---|---|
| [cn.efefef.core](Packages/cn.efefef.core/README.md) | 1.0.0 | 2022.3+ | 核心底座：单例、事件、对象池、流程、资源门面 |
| [cn.efefef.archive](Packages/cn.efefef.archive/README.md) | 1.0.0 | 2022.3+ | 多槽位存档、AES 加密、完整性校验、自动保存 |
| [cn.efefef.audio](Packages/cn.efefef.audio/README.md) | 1.0.0 | 2022.3+ | BGM / 音效、混音器、音量持久化 |
| [cn.efefef.datable](Packages/cn.efefef.datable/README.md) | 1.0.0 | 2022.3+ | Luban 导表：全量 / 单表生成 |
| [cn.efefef.gamemaster](Packages/cn.efefef.gamemaster/README.md) | 1.0.0 | 2022.3+ | GM 命令总线 + Editor 面板 |
| [cn.efefef.http](Packages/cn.efefef.http/README.md) | 1.0.0 | 2022.3+ | HTTP 门面：发送 / 缓存 / 重试可替换 |
| [cn.efefef.launcher](Packages/cn.efefef.launcher/README.md) | 1.0.0 | 2022.3+ | AOT 启动内核：YooAsset → AOT 元数据 → 热更入口 |
| [cn.efefef.localization](Packages/cn.efefef.localization/README.md) | 1.0.0 | 2022.3+ | 多语言词条、按需加载与切换回落 |
| [cn.efefef.net](Packages/cn.efefef.net/README.md) | 1.0.0 | 2022.3+ | UDP + KCP 长连接、会话、RPC、重连 |
| [cn.efefef.packages](Packages/cn.efefef.packages/README.md) | 1.0.0 | 2022.3+ | 包管理配置中心（仅 Editor） |
| [cn.efefef.preference](Packages/cn.efefef.preference/README.md) | 1.0.0 | 2022.3+ | 玩家偏好：类型化读写、键级通知、自动落盘 |
| [cn.efefef.reddot](Packages/cn.efefef.reddot/README.md) | 1.0.0 | 2022.3+ | 树形红点、脏标记批处理、可替换渲染器 |
| [cn.efefef.ui](Packages/cn.efefef.ui/README.md) | 1.0.0 | 2022.3+ | View 栈、子面板、UGUI 增强控件 |
| [cn.efefef.yooasset](Packages/cn.efefef.yooasset/README.md) | 1.0.0 | 2022.3+ | YooAsset 版本更新、分包下载与资源加载 |
| [cn.efefef.analyzers](Packages/cn.efefef.analyzers/package.json) | 1.0.0 | 2022.3+ | Roslyn 分析器（编译期规则） |

> 各包 README 含准确安装地址、依赖、最小示例与关键边界；`cn.efefef.analyzers` 暂无 README（规则说明见包内源码）。全部包的 `package.json` 均声明 `unity: 2022.3`。

---

## 🚀 快速开始

### 环境要求

- Unity 2022.3+（全部包的 `package.json` 均声明 `unity: 2022.3`；本仓库工程使用 2022.3.62f2）
- 建议使用 Visual Studio 2022 或 Rider

### 安装

> **先决条件**：Unity 的 git 包不会继承本仓库根目录 `Packages/manifest.json` 中的依赖声明。各包的 `package.json` 写的是纯版本号（如 `8.11.0`），UPM 只会去 registry 查；HybridCLR / Luban / UniTask 都不在 Unity 官方 registry，直接通过 git URL 安装 EF 包会报 `Package ... has invalid dependencies ... cannot be found`。因此**必须先在新项目里显式声明这三个前置依赖**。

请直接编辑新项目的 `Packages/manifest.json`，一次性写入下面的完整配置（不要用 Package Manager 的 "Add package from git URL" 逐个添加，依赖解析是整体进行的）：

```json
{
  "dependencies": {
    "com.code-philosophy.hybridclr": "https://github.com/focus-creative-games/hybridclr_unity.git#v8.11.0",
    "com.code-philosophy.luban": "https://github.com/focus-creative-games/luban_unity.git#v1.0.0",
    "com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.10",
    "cn.efefef.core": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.core",
    "cn.efefef.ui": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.ui"
  }
}
```

**Gitee 是镜像（国内快，跟随 master），GitHub 是源库（CD 在此发布 tag）**——按需求选一种：

- **日常开发**：用上面的 Gitee 地址，始终跟随最新。
- **锁定版本**：把 `cn.efefef.*` 两行换成 GitHub 源库 + `&ref=` 指定 tag（Gitee 镜像没有 tag）：

```json
    "cn.efefef.core": "https://github.com/HiWenHao/EFramework.git?path=Packages/cn.efefef.core&ref=v1.0.0",
    "cn.efefef.ui": "https://github.com/HiWenHao/EFramework.git?path=Packages/cn.efefef.ui&ref=v1.0.0"
```

`v1.0.0` 是仓库级封板 tag（对应 `release/1.0.0` 的 1.0.0 快照）；CD Release 发布后也可改用包级 tag `cn.efefef.core-v1.0.0` / `cn.efefef.ui-v1.0.0`。

**按需添加 YooAsset**：安装 `cn.efefef.yooasset` 或 `cn.efefef.launcher` 时，还需在 `dependencies` 中加入 `"com.tuyoogame.yooasset": "2.3.19"`，并在 manifest 根对象加入：

```json
  "scopedRegistries": [
    {
      "name": "package.openupm.com",
      "url": "https://package.openupm.com",
      "scopes": ["com.tuyoogame.yooasset"]
    }
  ]
```

**注意事项**

- `#tag` 锁定了与 EF 包声明一致的版本；不写 `#tag` 会拉默认分支最新版本，可能发生版本漂移。
- 所有 EF 包都依赖 `cn.efefef.core: 1.0.0`，而 `cn.efefef.*` 同样不在 registry——无论安装哪个 EF 包，manifest 中都要先有 core 的 git URL 条目（示例中已包含）。
- `com.unity.nuget.newtonsoft-json`、`com.unity.ugui` 等在 Unity 官方 registry 中，无需手动声明。

**本地引用**：克隆仓库后在 `manifest.json` 中写本地路径（前置依赖仍需声明）：

```bash
git clone https://github.com/HiWenHao/EFramework.git
```

```json
{
  "dependencies": {
    "cn.efefef.core": "file:../../EFramework/Packages/cn.efefef.core"
  }
}
```

### 基础使用

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Http;
using EasyFramework.Managers.Assets;
using EasyFramework.Ui;

// UI：栈式打开视图
await UiManager.Instance.OpenView<MainMenuView>();

// HTTP：门面请求
string json = await HttpManager.Instance.GetStringAsync("https://api.example.com/data");

// 资源：句柄必须释放
AssetHandle<GameObject> handle = await AssetsManager.Instance.LoadAsync<GameObject>("prefab");
GameObject prefab = handle.Asset;
handle.Dispose();
```

---

## 🗂 目录结构

```
EFramework/
├── Assets/             # 示例工程、配置与资源
├── Packages/           # 15 个 EF 包（analyzers 除外均带独立 README.md）
├── ProjectSettings/    # Unity 工程设置
├── tools/              # L1 静态门禁与 CD 发版脚本
└── .github/workflows/  # CI 工作流
```

---

## 🔧 开发与 CI

- **L1 静态门禁**：push / PR 到 `master` 时运行 `python tools/l1_static_gate.py`，检查 JSON 合法性、core 依赖版本一致、`[Manager]` 命名、Runtime 禁用 Linq。
- **CD 发版**：手动触发 `cd-release.yml`。仅当某包 `package.json` 版本相对它自己的上次 release tag 变化时，才打 `{包名}-v{版本}` tag 并生成 GitHub Release。
- **历史兼容**：旧 tag 的包路径是 `EF_Unity/Packages/...`，新布局是 `Packages/...`；发版脚本会回退读取旧路径，保证 Release Notes 不丢历史。
- **本地验证**：在仓库根目录执行 `python tools/l1_static_gate.py` 与 `python tools/cd_release.py detect`。

---

## 🗺️ 路线图

- [x] 核心系统架构搭建
- [x] UI 系统基础功能
- [x] HTTP 系统异步请求
- [x] 资源管理系统集成
- [x] 完善 14 个包 README
- [ ] 添加更多单元测试
- [ ] 性能优化和基准测试
- [ ] 提供更多示例项目

---

## 🌟 推荐仓库

### [YooAsset](https://github.com/tuyoogame/YooAsset)
> YooAsset 是一套用于 Unity3D 的资源管理系统，满足商业化游戏的各类需求，并经历多款百万 DAU 游戏产品的验证。

### [代码哲学](https://code-philosophy.com)
> 让开发者专注于创造更有乐趣的游戏。下面两个项目均出自该公司。

#### [HybridCLR](https://github.com/focus-creative-games/hybridclr)
> 一个特性完整、零成本、高性能、低内存的近乎完美的 Unity 全平台原生 C# 热更方案。

#### [Luban](https://luban.doc.code-philosophy.com)
> 一个强大、易用、优雅、稳定的游戏配置解决方案。

---

## 🤝 贡献指南

1. Fork 本仓库
2. 创建特性分支 `git checkout -b feature/AmazingFeature`
3. 提交更改 `git commit -m 'Add some AmazingFeature'`
4. 推送分支 `git push origin feature/AmazingFeature`
5. 打开 Pull Request

---

## 📞 联系方式

- **QQ 群**：[点击加入【EF】](https://jq.qq.com/?_wv=1027&k=4GvMJd6w)
- **GitHub Issues**：[问题反馈](https://github.com/HiWenHao/EFramework/issues)

---

## 🏷️ 使用声明

EasyFramework 采用 MIT 许可证，分发时请保留 `LICENSE.md` 中的版权声明。

若你的产品使用了本框架，欢迎在致谢页或文档中标注 `Powered by EasyFramework`，也欢迎通过 [GitHub Issues](https://github.com/HiWenHao/EFramework/issues) 或 [QQ 群](https://jq.qq.com/?_wv=1027&k=4GvMJd6w) 告知我们。**这是倡议，不是 MIT 许可证的附加条件**，不影响 MIT 授予的任何权利。详见 [NOTICE.md](NOTICE.md)。

---

## 📄 许可证

本项目采用 **MIT 许可证** — 查看 [LICENSE.md](LICENSE.md) 了解详情。

---

<div align="center">

**⭐ 如果这个项目对你有帮助，请给我们一个 Star！⭐**

Made with ❤️ by [HiWenHao](https://github.com/HiWenHao)

</div>

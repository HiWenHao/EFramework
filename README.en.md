# 🎮 EasyFramework

<div align="center">

![EasyFramework](https://img.shields.io/badge/EasyFramework-Unity%20Framework-blue?style=for-the-badge&logo=unity)
![Version](https://img.shields.io/badge/Version-1.0.0-blue?style=for-the-badge)
![Unity](https://img.shields.io/badge/Unity-2022.3%2B-black?style=for-the-badge&logo=unity&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green?style=for-the-badge)
![Status](https://img.shields.io/badge/Status-Active-yellow?style=for-the-badge)
![GitHub Stars](https://img.shields.io/github/stars/HiWenHao/EFramework?style=social)

<br>

**A modular, extensible Unity game framework that helps teams deploy and ship games faster**

[中文](README.md) · [Quick Start](#-quick-start) · [Docs](https://github.com/HiWenHao/EFramework/wiki) · [QQ Group](https://jq.qq.com/?_wv=1027&k=4GvMJd6w) · [Issues](https://github.com/HiWenHao/EFramework/issues)

</div>

---

## 📋 Table of Contents

- [Introduction](#-introduction)
- [Core Features](#-core-features)
- [Packages](#-packages)
- [Quick Start](#-quick-start)
- [Directory Structure](#-directory-structure)
- [Development & CI](#-development--ci)
- [Roadmap](#-roadmap)
- [Recommended Repositories](#-recommended-repositories)
- [Contributing](#-contributing)
- [Contact](#-contact)
- [Usage Statement](#-usage-statement)
- [License](#-license)

---

## 💡 Introduction

**EasyFramework (EF)** is a modular, extensible Unity framework. Features are split into packages so a project only pulls in what it needs; implementations are replaced through interfaces and delegates without touching the facade code.

| Principle | Description |
|------|------|
| **Modular** | Every feature is an independent package, added on demand |
| **Extensible** | Interface- and delegate-based design makes custom implementations easy |
| **High performance** | UniTask is integrated so async flows are unified |
| **Easy to use** | Ships with editor panels and a sample project |

---

## ✨ Core Features

- **Package architecture**: 15 independent UPM packages; all of them ship a README except `cn.efefef.analyzers` (Roslyn analyzers).
- **Event-driven**: `EventManager` provides a zero-boxing struct event bus with sync / async publishing and group unsubscribe.
- **Replaceable services**: the HTTP / audio / archive / preference facades all sit on injectable interfaces.
- **Unified asset facade**: `AssetsManager` manages reference counting with handles and can switch between Resources and YooAsset.
- **Hot-update friendly**: `EF.Launcher` handles the AOT bootstrap with built-in boundary checks; Core stays in AOT.
- **Editor support**: config center, export panels, localization entries, package management, GM console and more.

---

## 📦 Packages

| Package | Version | Unity | Description |
|---|---|---|---|
| [cn.efefef.core](Packages/cn.efefef.core/README.en.md) | 1.0.0 | 2022.3+ | Core base: singletons, events, object pools, procedures, asset facade |
| [cn.efefef.archive](Packages/cn.efefef.archive/README.en.md) | 1.0.0 | 2022.3+ | Multi-slot archives, AES encryption, integrity check, auto save |
| [cn.efefef.audio](Packages/cn.efefef.audio/README.en.md) | 1.0.0 | 2022.3+ | BGM / effects, mixer, volume persistence |
| [cn.efefef.datable](Packages/cn.efefef.datable/README.en.md) | 1.0.0 | 2022.3+ | Luban export: full / single-table generation |
| [cn.efefef.gamemaster](Packages/cn.efefef.gamemaster/README.en.md) | 1.0.0 | 2022.3+ | GM command bus + Editor panel |
| [cn.efefef.http](Packages/cn.efefef.http/README.en.md) | 1.0.0 | 2022.3+ | HTTP facade: replaceable send / cache / retry |
| [cn.efefef.launcher](Packages/cn.efefef.launcher/README.en.md) | 1.0.0 | 2022.3+ | AOT bootstrap kernel: YooAsset → AOT metadata → hot-update entry |
| [cn.efefef.localization](Packages/cn.efefef.localization/README.en.md) | 1.0.0 | 2022.3+ | Localization entries, on-demand loading and fallback |
| [cn.efefef.net](Packages/cn.efefef.net/README.en.md) | 1.0.0 | 2022.3+ | UDP + KCP long connection, sessions, RPC, reconnect |
| [cn.efefef.packages](Packages/cn.efefef.packages/README.en.md) | 1.0.0 | 2022.3+ | Package management config center (Editor only) |
| [cn.efefef.preference](Packages/cn.efefef.preference/README.en.md) | 1.0.0 | 2022.3+ | Player preferences: typed read/write, per-key notification, auto flush |
| [cn.efefef.reddot](Packages/cn.efefef.reddot/README.en.md) | 1.0.0 | 2022.3+ | Tree red dots, dirty-flag batching, replaceable renderer |
| [cn.efefef.ui](Packages/cn.efefef.ui/README.en.md) | 1.0.0 | 2022.3+ | View stack, sub-panels, enhanced UGUI controls |
| [cn.efefef.yooasset](Packages/cn.efefef.yooasset/README.en.md) | 1.0.0 | 2022.3+ | YooAsset version updates, sub-package download and asset loading |
| [cn.efefef.analyzers](Packages/cn.efefef.analyzers/package.json) | 1.0.0 | 2022.3+ | Roslyn analyzers (compile-time rules) |

> Each package README documents the exact install URL, dependencies, a minimal example and the key boundaries; `cn.efefef.analyzers` has no README yet (see the sources inside the package for rule details). Every package declares `unity: 2022.3` in its `package.json`.

---

## 🚀 Quick Start

### Requirements

- Unity 2022.3+ (every package declares `unity: 2022.3` in its `package.json`; this repository's project uses 2022.3.62f2)
- Visual Studio 2022 or Rider is recommended

### Installation

> **Prerequisite**: Unity git packages do not inherit the dependency declarations from this repository's root `Packages/manifest.json`. Each package's `package.json` declares plain version numbers (e.g. `8.11.0`), which UPM only resolves against a registry; HybridCLR / Luban / UniTask are not on the Unity registry, so installing EF packages straight from a git URL fails with `Package ... has invalid dependencies ... cannot be found`. Therefore **these three prerequisites must be declared explicitly in the new project first**.

Edit the new project's `Packages/manifest.json` and write the full configuration below in one go (do not add packages one by one through Package Manager's "Add package from git URL" — dependency resolution happens as a whole):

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

**Gitee is a mirror (fast in China, follows master); GitHub is the source repository (CD publishes tags there)** — pick whichever fits:

- **Daily development**: use the Gitee URLs above to always follow the latest.
- **Pinned version**: replace the two `cn.efefef.*` lines with the GitHub source plus `&ref=` (the Gitee mirror has no tags):

```json
    "cn.efefef.core": "https://github.com/HiWenHao/EFramework.git?path=Packages/cn.efefef.core&ref=v1.0.0",
    "cn.efefef.ui": "https://github.com/HiWenHao/EFramework.git?path=Packages/cn.efefef.ui&ref=v1.0.0"
```

`v1.0.0` is the repository-level freeze tag (the 1.0.0 snapshot on `release/1.0.0`); once CD Release publishes them you can also use the package-level tags `cn.efefef.core-v1.0.0` / `cn.efefef.ui-v1.0.0`.

**Add YooAsset on demand**: when installing `cn.efefef.yooasset` or `cn.efefef.launcher`, also add `"com.tuyoogame.yooasset": "2.3.19"` to `dependencies` and add this to the manifest root:

```json
  "scopedRegistries": [
    {
      "name": "package.openupm.com",
      "url": "https://package.openupm.com",
      "scopes": ["com.tuyoogame.yooasset"]
    }
  ]
```

**Notes**

- `#tag` pins the version that matches the EF package declarations; without `#tag` you get the default branch's latest, which may drift.
- Every EF package depends on `cn.efefef.core: 1.0.0`, and `cn.efefef.*` is not on a registry either — whichever EF package you install, the manifest must contain core's git URL entry first (already included in the example).
- `com.unity.nuget.newtonsoft-json`, `com.unity.ugui` and friends live on the Unity registry and need no manual declaration.

**Local reference**: clone the repository and use a local path in `manifest.json` (the prerequisites still must be declared):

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

### Basic Usage

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Http;
using EasyFramework.Managers.Assets;
using EasyFramework.Ui;

// UI: open a view on the stack
await UiManager.Instance.OpenView<MainMenuView>();

// HTTP: request through the facade
string json = await HttpManager.Instance.GetStringAsync("https://api.example.com/data");

// Assets: handles must be disposed
AssetHandle<GameObject> handle = await AssetsManager.Instance.LoadAsync<GameObject>("prefab");
GameObject prefab = handle.Asset;
handle.Dispose();
```

---

## 🗂 Directory Structure

```
EFramework/
├── Assets/             # Sample project, configs and assets
├── Packages/           # 15 EF packages (all with their own README.md except analyzers)
├── ProjectSettings/    # Unity project settings
├── tools/              # L1 static gate and CD release scripts
└── .github/workflows/  # CI workflows
```

---

## 🔧 Development & CI

- **L1 static gate**: runs `python tools/l1_static_gate.py` on push / PR to `master`, checking JSON validity, consistent core dependency versions, `[Manager]` naming and no Linq in Runtime.
- **CD release**: `cd-release.yml` is triggered manually. Only when a package's `package.json` version changes relative to its own previous release tag does it create a `{package}-v{version}` tag and a GitHub Release.
- **Legacy compatibility**: old tags use the `EF_Unity/Packages/...` path while the new layout is `Packages/...`; the release script falls back to the old path so release notes keep their history.
- **Local verification**: run `python tools/l1_static_gate.py` and `python tools/cd_release.py detect` at the repository root.

---

## 🗺️ Roadmap

- [x] Core system architecture
- [x] UI system basics
- [x] Async HTTP requests
- [x] Asset management integration
- [x] READMEs for 14 packages
- [ ] More unit tests
- [ ] Performance tuning and benchmarks
- [ ] More sample projects

---

## 🌟 Recommended Repositories

### [YooAsset](https://github.com/tuyoogame/YooAsset)
> YooAsset is an asset management system for Unity3D that covers the needs of commercial games and has been validated by several products with millions of DAU.

### [Code Philosophy](https://code-philosophy.com)
> Let developers focus on creating more fun games. Both projects below come from this company.

#### [HybridCLR](https://github.com/focus-creative-games/hybridclr)
> A feature-complete, zero-cost, high-performance, low-memory and nearly perfect all-platform native C# hot-update solution for Unity.

#### [Luban](https://luban.doc.code-philosophy.com)
> A powerful, easy-to-use, elegant and stable game configuration solution.

---

## 🤝 Contributing

1. Fork this repository
2. Create a feature branch `git checkout -b feature/AmazingFeature`
3. Commit your changes `git commit -m 'Add some AmazingFeature'`
4. Push the branch `git push origin feature/AmazingFeature`
5. Open a Pull Request

---

## 📞 Contact

- **QQ Group**: [Join 【EF】](https://jq.qq.com/?_wv=1027&k=4GvMJd6w)
- **GitHub Issues**: [Report an issue](https://github.com/HiWenHao/EFramework/issues)

---

## 🏷️ Usage Statement

EasyFramework is MIT licensed; keep the copyright notice in `LICENSE.md` when redistributing.

If your product uses this framework, a `Powered by EasyFramework` credit on your acknowledgements page or in your docs is welcome, and so is telling us via [GitHub Issues](https://github.com/HiWenHao/EFramework/issues) or the [QQ group](https://jq.qq.com/?_wv=1027&k=4GvMJd6w). **This is a request, not an additional condition of the MIT license**, and it does not affect any rights granted by MIT. See [NOTICE.md](NOTICE.md).

---

## 📄 License

This project is licensed under the **MIT License** — see [LICENSE.md](LICENSE.md) for details.

---

<div align="center">

**⭐ If this project helps you, please give us a Star! ⭐**

Made with ❤️ by [HiWenHao](https://github.com/HiWenHao)

</div>

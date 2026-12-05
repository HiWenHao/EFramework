# EF.Packages

EF package management and configuration center, Editor-only, no runtime assembly.

---

## Core Concepts

Package version 0.1.1, Editor assembly `EF.PackageManager.Editor` (namespace `EasyFramework.Packages`). Centrally manages local / Git package manifests, version status and update checks.

- **Panel** `EFPackageConfigPanel`: manages package manifests, version status and update checks.
- **Toolkit** `ServerToolkit`: config read/write, catalog generation, SemVer bump, remote URL assembly and token storage.
- **Models** `EFPackageCatalog` / `EFPackageInfo` / `PackageConfig` / `GitPackageInfo`, JSON-serializable.
- **Platform** `ServerType`: `Gitee` / `GitHub`, defaults to `Gitee`; raw URLs and tokens are configured per platform.

> Version bumps only produce candidate strings — no automatic tagging or commits; never commit config files with real credentials.

## Features

- **Config I/O**: `GetPackageConfig` / `SavePackageConfig` read / write local package config, `FromJson` / `ToJson` for serialization.
- **Catalog management**: `LoadCatalog` / `SaveCatalog` / `GenerateCatalogFromLocalPackages` scan local EF packages into an official catalog.
- **Version tools**: `TryReadPackageJsonVersion` reads `package.json` directly (bypasses Unity cache); `TryBumpSemVer` / `TryBumpVersion` preview bumps.
- **Remote URLs**: `GetFrameworkPath` / `GetFrameworkOwner` / `GetRawUrl` assemble raw download URLs.
- **Credentials**: `GetToken` / `SetToken` read / write request tokens per `ServerType`.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`):

```json
"cn.efefef.packages": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.packages"
```

## Quick Start

```csharp
using EasyFramework.Packages;

PackageConfig config = ServerToolkit.GetPackageConfig();
ServerToolkit.SavePackageConfig(config);

EFPackageCatalog catalog = ServerToolkit.GenerateCatalogFromLocalPackages();
ServerToolkit.SaveCatalog(catalog);
```

---

## API Reference

### Toolkit `ServerToolkit`

```csharp
/// <summary>Get the package configuration data.</summary>
/// <returns>The package configuration, or null if the file does not exist.</returns>
PackageConfig GetPackageConfig();

/// <summary>Save the package configuration data.</summary>
/// <param name="packageConfig">The package configuration data.</param>
void SavePackageConfig(PackageConfig packageConfig);

/// <summary>Save the raw package configuration JSON text.</summary>
/// <param name="packageConfig">The package configuration JSON text.</param>
void SavePackageConfig(string packageConfig);

/// <summary>Load the local official package catalog.</summary>
/// <returns>The local official catalog, or null if none exists.</returns>
EFPackageCatalog LoadCatalog();

/// <summary>Save the official package catalog.</summary>
/// <param name="catalog">The official package catalog.</param>
void SaveCatalog(EFPackageCatalog catalog);

/// <summary>Scan all local EF packages and generate the official catalog.</summary>
/// <returns>The generated official package catalog.</returns>
EFPackageCatalog GenerateCatalogFromLocalPackages();

/// <summary>Read a package version straight from its package.json, bypassing Unity's package-info cache.</summary>
/// <param name="packageName">Package name.</param>
/// <param name="version">The version read.</param>
/// <returns>True when the file exists and parses.</returns>
bool TryReadPackageJsonVersion(string packageName, out string version);

/// <summary>Bump a specific SemVer segment (MAJOR/MINOR/PATCH); incrementing a higher segment resets all lower segments to zero.</summary>
/// <param name="version">Source version; empty counts as 0.0.0.</param>
/// <param name="segment">Segment to bump (0=MAJOR, 1=MINOR, 2=PATCH).</param>
/// <param name="bumped">The bumped version.</param>
/// <returns>True when parsed; false on invalid segment, non-numeric part or overflow.</returns>
bool TryBumpSemVer(string version, int segment, out string bumped);

/// <summary>Increment the last version segment by one with decimal carrying (0.0.9 to 0.1.0, 0.9.9 to 1.0.0, 9.9.9 to 10.0.0).</summary>
/// <param name="version">Source version; empty counts as 0.0.0.</param>
/// <param name="bumped">The bumped version.</param>
/// <returns>True when parsed; false on a non-numeric segment or overflow.</returns>
bool TryBumpVersion(string version, out string bumped);

/// <summary>Get the framework repository URL.</summary>
/// <param name="platform">Remote platform type.</param>
/// <returns>The framework repository URL.</returns>
string GetFrameworkPath(ServerType platform);

/// <summary>Get the framework author name.</summary>
/// <param name="platform">Remote platform type.</param>
/// <returns>The framework author name.</returns>
string GetFrameworkOwner(ServerType platform);

/// <summary>Get the raw file URL.</summary>
/// <param name="platform">Remote platform type.</param>
/// <param name="owner">Repository owner name.</param>
/// <param name="repo">Repository name.</param>
/// <param name="branch">Branch name.</param>
/// <param name="filePath">Path of the file within the project.</param>
/// <returns>The raw file URL.</returns>
string GetRawUrl(ServerType platform, string owner, string repo, string branch, string filePath);

/// <summary>Get the request token for a platform.</summary>
/// <param name="platform">Remote platform type.</param>
/// <returns>The request token.</returns>
string GetToken(ServerType platform);

/// <summary>Set the request token for a platform.</summary>
/// <param name="platform">Remote platform type.</param>
/// <param name="token">The request token.</param>
void SetToken(ServerType platform, string token);
```

### Data Models

```csharp
/// <summary>Deserialize the official package catalog from JSON.</summary>
/// <param name="json">JSON text.</param>
/// <returns>The official package catalog.</returns>
EFPackageCatalog FromJson(string json);

/// <summary>Serialize the official package catalog to JSON.</summary>
/// <returns>JSON text.</returns>
string EFPackageCatalog.ToJson();

/// <summary>Refresh the summary statistics</summary>
void PackageConfig.RefreshSummary();

/// <summary>Deserialize the package configuration from JSON and refresh the summary.</summary>
/// <param name="json">JSON text.</param>
/// <returns>The package configuration, or null when deserialization fails.</returns>
PackageConfig FromJson(string json);

/// <summary>Refresh the summary and serialize the package configuration to JSON.</summary>
/// <returns>JSON text.</returns>
string PackageConfig.ToJson();
```

### Enum `ServerType`

```csharp
/// <summary>Gitee platform</summary>
Gitee,

/// <summary>GitHub platform</summary>
GitHub
```

---

## Version Semantics

- `TryBumpSemVer` bumps a MAJOR/MINOR/PATCH segment; incrementing a higher segment resets lower ones to zero.
- `TryBumpVersion` increments the last segment with decimal carrying: `0.0.9 to 0.1.0`, `0.9.9 to 1.0.0`, `9.9.9 to 10.0.0`.
- Version bumps only produce candidate strings — no automatic tagging or commits.
- `TryReadPackageJsonVersion` reads `package.json` directly, bypassing Unity's package-info cache.

## Boundaries and Notes

> Unity Editor only, cannot be referenced in player builds.

- `GetRawUrl` throws `NotSupportedException` for an unsupported `ServerType`.
- Default `serverType = Gitee`; never commit config files with real credentials.

# EF.Launcher

AOT boot kernel for Unity hot update: YooAsset init → version check → download → AOT metadata supplement → load hot update assemblies → invoke the hotfix entry.

---

## Core Concepts

`Launcher` is a `MonoBehaviour` placed on a scene object. It runs an 8-stage pipeline driven by a state machine. Runtime references only `EF.Core` and third-party AOT assemblies; the hot update layer is injected through interfaces such as `ILauncherView`, so the AOT side never knows hot update types.

- **State machine**: `LauncherState` has 12 states. Main chain: `Idle → Booting → Initializing → CheckingVersion → Downloading → LoadingMetadata → LoadingHotfix → Invoking → Completed`. Failures go to `Failed → Retrying → Idle`; an optional `WaitingForConfirm` gate can be inserted.
- **Injection interfaces**: `ILauncherView` (UI feedback), `ILauncherHook` (project hook before the resource system initializes) and `ILauncherEnterConfirm` (confirmation gate before entering hotfix). All are optional; attach the implementing `MonoBehaviour` and `Launcher` resolves it automatically.
- **Integrity manifest**: hot update DLLs are verified against a SHA-256 manifest before loading. A missing or malformed manifest, or an address / hash mismatch, fails with `HotfixIntegrityFailed`.
- **Remote URLs**: a standalone `IRemoteServices` implementation. The single source of truth is `ProjectConfig.ResourcesArea` (`InnerUrl` / `StandbyUrl`); the hot update layer's `EF.YooAsset` is not reused.

> The whole flow is `async UniTask`; the cancellation token comes from `GetCancellationTokenOnDestroy()`, so destroying the host silently cancels it.

## Features

- **8-stage pipeline**: Boot → resource init → version check → download → AOT metadata → hot update assemblies → entry → complete.
- **View contract**: `ILauncherView` only receives state / progress / error codes; the implementor resolves display text. Implementations must live in an AOT assembly using UGUI / TMP and must not use `EF.UI`.
- **Boundary gate**: `LauncherBoundaryValidator` checks the AOT boundary on script reload, before build and in CI. `HybridCLRSettings` is read via `SerializedObject`; a parse failure blocks the build.
- **Integrity check**: manifest entries record `name` / `location` / `sha256`. `location` must resolve to an actual asset through the YooAsset collector; errors include the assembly name, entry address, actual address and expected / actual hashes.
- **Retry and progress**: failures retry with backoff bounded by `MaxRetryCount`; progress is broadcast at 10 Hz to avoid per-frame string assembly in the UI.

## Installation

Add to `Packages/manifest.json`:

```json
"cn.efefef.launcher": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.launcher"
```

Dependencies `cn.efefef.core`, YooAsset, HybridCLR and UniTask are resolved automatically by the package manager.

## Quick Start

1. Create an empty scene object → Add Component → search for `Launcher` (class `EasyFramework.Launcher.Launcher`).
2. Create a `LauncherConfig` via `Assets/Create/EF/Launcher Config` and drag it onto the `Launcher` config field.
3. Attach an `ILauncherView` implementation on the same object (see `SampleLauncherView` in `Samples~/BootScene`).
4. Fill in `PlayMode` (`EditorSimulateMode` in the editor, `HostPlayMode` in builds), `PackageName`, `AotMetadataDlls`, topologically ordered `HotfixDlls`, and `EntryType` / `EntryMethod`.
5. Run `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries` (or `🧾 Generate Hotfix Dll Manifest`): the manifest is generated next to the hotfix `.dll.bytes` files and `HotfixManifestFallback` is bound automatically.
6. The manifest asset must be inside the YooAsset collector and have a resolvable address. Configure CDN addresses only in `ProjectConfig.ResourcesArea`, and make sure `EF.Launcher` is not in the HybridCLR hot update list.

```csharp
using EasyFramework.Launcher;

// When adding the component at runtime, inject the config immediately
var launcher = gameObject.AddComponent<Launcher>();
launcher.Configure(config);

// Retry after a failure; attempt count and backoff are set in LauncherConfig
launcher.Retry();
```

---

## API Reference

Public members are grouped by boot control, injection interfaces, configuration types, enums and editor tools; signatures come from the source, with comments combining source text and behavior notes.

### Boot Control

```csharp
/// <summary>Start the pipeline. Repeated calls are ignored.</summary>
/// <remarks>ContextMenu: Run Launcher</remarks>
void Run();

/// <summary>Injects the config at runtime, for launchers created via AddComponent.</summary>
/// <param name="config">Launcher configuration; null keeps the value configured in the Inspector</param>
/// <remarks>Ignored with a warning while boot is running; inject config before boot only.</remarks>
void Configure(LauncherConfig config);

/// <summary>Retry after a failure with backoff, bounded by LauncherConfig.MaxRetryCount.</summary>
/// <remarks>Broadcasts RetryExhausted when attempts run out; the first retry has no delay.</remarks>
void Retry();
```

### Injection Interfaces

```csharp
/// <summary>Launcher view contract. Implementations must live in an AOT assembly and must not use EF.UI.</summary>
public interface ILauncherView
{
    /// <summary>Called when the pipeline enters a new state. The implementor resolves display text from the state.</summary>
    /// <param name="state">Current state.</param>
    void OnStateChanged(LauncherState state);

    /// <summary>Download progress. totalCount is 0 when there is nothing to download.</summary>
    /// <param name="currentCount">Completed count.</param>
    /// <param name="totalCount">Total count; 0 when there is nothing to download.</param>
    /// <param name="currentBytes">Completed bytes.</param>
    /// <param name="totalBytes">Total bytes.</param>
    void OnProgress(long currentCount, long totalCount, long currentBytes, long totalBytes);

    /// <summary>Boot failure. Invoke retry to run the pipeline again. The implementor resolves display text from the code.</summary>
    /// <param name="code">Failure reason.</param>
    /// <param name="retry">Retry callback, may be null (null when attempts are exhausted).</param>
    void OnError(LauncherErrorCode code, Action retry);
}

/// <summary>Project hook for privacy dialog, channel SDK init, login — anything that must run before the resource system.</summary>
public interface ILauncherHook
{
    /// <summary>Runs before YooAsset initializes. onComplete MUST be invoked, otherwise the boot fails on TimeoutSeconds.</summary>
    /// <param name="onComplete">Completion callback.</param>
    void OnBoot(Action onComplete);
}

/// <summary>The confirmation process before entering the hot update logic.</summary>
public interface ILauncherEnterConfirm
{
    /// <summary>Called when everything is loaded. onComplete MUST be invoked on user confirmation, otherwise the boot fails on TimeoutSeconds.</summary>
    /// <param name="onComplete">Confirmation completion callback.</param>
    void OnReadyToEnter(Action onComplete);
}
```

### Configuration Types

```csharp
/// <summary>Source of a single hot update assembly.</summary>
public sealed class HotUpdateDllEntry
{
    public string Name = string.Empty;          // Name (match the dll name); used for retry dedup and topological sort
    public string Location = string.Empty;      // Location; empty uses the bundled fallback
    public TextAsset FallbackAsset;             // Bundled fallback (editor simulate / offline)
    public bool Enabled = true;                 // Enabled
}

/// <summary>Launcher configuration (CreateAssetMenu: EF/Launcher Config).</summary>
public sealed class LauncherConfig : ScriptableObject
{
    // Package
    public EPlayMode PlayMode = EPlayMode.HostPlayMode;  // Play mode: simulate / host
    public string PackageName = "DefaultPackage";        // Package name (match build config)
    public int TimeoutSeconds = 60;                      // Request timeout (s), also the hook timeout fallback
    public int DownloadingMaxNumber = 10;                // Max concurrent downloads
    public int FailedTryAgain = 3;                       // Per-file retry count

    // Retry
    public int MaxRetryCount = 0;                        // Max retry count, 0 = default 3
    public float RetryDelaySeconds = 0f;                 // Retry delay (s), 0 = default 2; no wait on first retry
    public bool AutoRetryOnFailure = false;              // Auto retry with backoff; off by default, UI-triggered

    // Assemblies
    public TextAsset[] AotMetadataDlls;                  // AOT metadata (match HybridCLR patchAOTAssemblies)
    public HotUpdateDllEntry[] HotfixDlls;               // Hotfix assemblies (topological load order)

    // Integrity
    public string HotfixManifestLocation = string.Empty; // Manifest YooAsset location, shipped with hot update resources
    public TextAsset HotfixManifestFallback;             // Bundled manifest fallback (offline / editor simulate)

    // Entry
    public string EntryType = string.Empty;              // Entry type full name (e.g. EFExample.HotfixTest)
    public string EntryMethod = "Init";                  // Entry method (public/private static, no args); void / IEnumerator / Task / UniTask / UniTask<T> are awaited
}

/// <summary>SHA-256 manifest of hot update DLLs, distributed together with hot update resources.</summary>
public sealed class HotfixDllManifest
{
    public const int CurrentVersion = 2;                 // Current manifest format version
    public int version = 0;                              // Runtime requires it to equal CurrentVersion; a manifest without the field parses as 0 and is rejected
    public HotfixDllHashEntry[] assemblies;              // Assembly name and SHA-256 of every hot update assembly
}

/// <summary>A single hot update assembly hash entry.</summary>
public sealed class HotfixDllHashEntry
{
    public string name;      // Assembly name without path or .dll / .bytes suffix
    public string location;  // The YooAsset address this hash belongs to; must equal the runtime Location
    public string sha256;    // Lowercase hexadecimal SHA-256
}

/// <summary>Single source of truth for an entry's load address, shared by the generator and the runtime.</summary>
/// <param name="entry">Hot update assembly entry.</param>
/// <returns>The address passed to LoadAssetAsync; empty means the FallbackAsset is read directly.</returns>
string HotfixDllLocation.Resolve(HotUpdateDllEntry entry);
```

### Enums

```csharp
/// <summary>Launcher pipeline state (12 states).</summary>
public enum LauncherState
{
    Idle = 0,              // Not started.
    Booting = 1,           // Project hook: privacy consent, channel SDK, login.
    Initializing = 2,      // Initializing the YooAsset resource package.
    CheckingVersion = 3,   // Requesting the remote version and updating the manifest.
    Downloading = 4,       // Downloading resources.
    LoadingMetadata = 5,   // Loading AOT supplement metadata.
    LoadingHotfix = 6,     // Loading hot update assemblies.
    Invoking = 7,          // Invoking the hot update entry point.
    Completed = 8,         // Boot completed; control has been handed to the hot update layer.
    Failed = 9,            // Boot failed; retry via Launcher.Retry().
    Retrying = 10,         // Waiting for backoff before the next retry.
    WaitingForConfirm = 11 // Resources and assemblies ready; waiting for user confirmation (optional gate).
}

/// <summary>Launcher failure reason (14 values).</summary>
public enum LauncherErrorCode
{
    ConfigInvalid = 0,         // Configuration is missing or invalid.
    PackageInitFailed = 1,     // Failed to create or initialize the YooAsset package.
    VersionRequestFailed = 2,  // Failed to request the resource version.
    ManifestUpdateFailed = 3,  // Failed to update the resource manifest.
    DownloadFailed = 4,        // Failed to download resources.
    MetadataLoadFailed = 5,    // Failed to load AOT supplement metadata.
    AssemblyLoadFailed = 6,    // Failed to load hot update assemblies.
    EntryNotFound = 7,         // Hot update entry type or method was not found.
    EntryThrew = 8,            // The hot update entry threw an exception.
    HookFailed = 9,            // The project boot hook threw or timed out.
    RetryExhausted = 10,       // Retry attempts exhausted.
    Unexpected = 11,           // An unexpected exception escaped the boot pipeline.
    ConfirmFailed = 12,        // The pre-entry confirmation hook threw or timed out.
    HotfixIntegrityFailed = 13 // Hotfix DLL integrity check failed.
}
```

### Editor Tools

```csharp
/// <summary>CI entry point. Exits with code 1 when the boundary is broken.</summary>
/// <remarks>Unity -batchmode -quit -projectPath &lt;proj&gt; -executeMethod EasyFramework.Launcher.Editor.LauncherBoundaryValidator.ValidateFromCommandLine</remarks>
void LauncherBoundaryValidator.ValidateFromCommandLine();

// EFTools/🚀 Launcher/ menu items:
// 🔄 Sync Hotfix Dll Entries              sync entries + AOT metadata + generate manifest
// 🧾 Generate Hotfix Dll Manifest         generate the SHA-256 manifest only
// 🔍 Validate AOT Boundary                validate the AOT boundary manually
// ➕ Add All EF Assemblies To Hot Update   add EF assemblies to the hot update list
// 🗑️ Remove All EF Assemblies From Hot Update  remove EF assemblies from the hot update list
// Play Launcher Scene                     open the boot scene
```

---

## Pipeline and Manifest

- Main chain: `Booting → Initializing → CheckingVersion → Downloading → LoadingMetadata → LoadingHotfix → Invoking → Completed`. `WaitingForConfirm` is an optional gate between `LoadingHotfix` and `Invoking`.
- The hot update entry must be a parameterless `static` method (public or private): returning `void` completes immediately with **no warning**; returning `IEnumerator` / `Task` / `UniTask` / `UniTask<T>` defers the `Completed` state until it finishes (`UniTask<T>` goes through reflection on `AsUniTask()`); any other return type only logs a warning and completes immediately. The entry must be re-entrant: a retry invokes `ILauncherHook.OnBoot` and the hot update entry again, and the launcher keeps no "already invoked" flag.
- The manifest is checked before loading: missing, malformed or unsupported version, entry missing `name` / `sha256`, address mismatch or hash mismatch all fail.
- If `HotfixManifestLocation` is configured but fails to load, the runtime does **not** fall back to `HotfixManifestFallback`, so a missing remote manifest is never silently downgraded to success. Fallback is used only when no Location is configured (offline / editor simulate).
- AOT metadata is outside the SHA-256 manifest: `AotMetadataDlls` is a directly referenced `TextAsset` loaded through `RuntimeApi.LoadMetadataForAOTAssembly`; it neither goes through the Location CDN path nor `Assembly.Load(byte[])`. A second load returning non-OK is skipped rather than reported as a failure. **This is a security boundary, not an implementation detail: `AotMetadataDlls` currently takes part in no integrity check at all**, so if it is packed into the same bundle as the hot update DLLs and shipped with them, its verification strength is not on par with the hot update DLLs.

## Caveats

- Runtime references only `EF.Core` and third-party AOT assemblies; referencing a hot update assembly is blocked by the build gate.
- AOT metadata must load before hot update assemblies; `HotfixDlls` is in topological order and **must not contain `EF.Core`**.
- The single source of truth for CDN addresses is `ProjectConfig.ResourcesArea` (`InnerUrl` / `StandbyUrl`); it may be null when assets are missing, so null-check before reading.
- The boundary is determined by "hot update list + assembly name", not package path; `EF.Editor` lives on the editor side and is not packed.
- The SHA-256 manifest is **integrity checking, not code signing**: it detects corrupted downloads, accidental replacement and wrong CDN responses, but cannot stop an attacker who can rewrite both manifest and DLL. Use public-key signatures for that threat model.
- Resource addresses are not scheme/host validated: a non-https main/fallback host only logs a `D.Warning` when `LauncherRemoteServices` is constructed and is **never rejected** (intranet http debugging needs it); one warning per host is logged when main and fallback differ and both are non-https, and none when a host is empty. Enforcing https, adding a host allowlist and signing the manifest are all pending security decisions.
- A configured `HotfixManifestLocation` that fails to load never silently falls back; `HotfixManifestFallback` is only used when no Location is configured.
- Before build, `LauncherHotfixManifestBuildGate` regenerates the manifest. Any of the following aborts the build: an entry Location unresolvable in the collector, multiple entries sharing one Location, the manifest asset outside the collector, or the manifest asset mapped to multiple addresses. A stale `HotfixManifestLocation` is updated to the collector's unique actual address with a warning.
- You must run `EFTools/🚀 Launcher/🔄 Sync Hotfix Dll Entries` once manually before building: it adds missing hotfix entries, **fills blank fields only** by default (an already filled Location / FallbackAsset is kept and only reported as "⚠ kept (rule mismatch)" unless the binding option "Overwrite existing Location / FallbackAsset" is enabled), binds AOT metadata (`AotMetadataDlls`; if any asset is missing nothing is written and only the missing names are listed), and regenerates the manifest. **No build-time gate validates that AOT metadata is in sync with the hot update assemblies in this version** — `LauncherBoundaryBuildGate` only validates the hot update boundary and `LauncherHotfixManifestBuildGate` only regenerates the manifest; neither inspects `AotMetadataDlls`, so a stale binding is not caught while building. The build-time gate is planned for 1.0.1.
- The generator resolves Location the same way as the runtime and accepts three forms: asset path, extensionless path when `SupportExtensionless` is on, and a collector Address. One Location matching multiple distinct assets fails immediately.
- After changing the YooAsset address rule, the generator re-resolves and updates `HotfixManifestLocation`; a stale manifest `location` that disagrees with the new address produces an explicit runtime error.
- `ILauncherView` implementations must live in an AOT assembly and use only UGUI / TMP; `EF.UI` is in the hot update layer and unavailable at boot.
- `ILauncherHook.OnBoot` / `ILauncherEnterConfirm.OnReadyToEnter` fail on `TimeoutSeconds` if the callback is never invoked (`HookFailed` / `ConfirmFailed`). With `TimeoutSeconds == 0`, no timeout is applied and the pipeline waits forever (negative values are rejected before boot as `ConfigInvalid`).
- Configurations with out-of-range values are rejected before boot (`ConfigInvalid`): `TimeoutSeconds < 0`, `DownloadingMaxNumber < 1`, `FailedTryAgain < 0`. `TimeoutSeconds == 0` is still accepted as "no timeout" and only produces an Inspector warning.
- The `Samples~/BootScene` sample needs its own asmdef: otherwise the script lands in `Assembly-CSharp` and auto-references `autoReferenced` assemblies (including `EF.Core`), breaking the AOT boundary.

# EF.GameMaster

Game master console (GM): runtime command bus + Editor visual panel. The package provides the mechanism only; business code registers commands.

---

## Core Concepts

`GameMasterManager` is the static facade, `GmSession` the command execution session. In release builds the facade is a no-op, so business code needs no `#if`.

- **Command**: `Register` adds or replaces a command; ID must match `^[A-Za-z_][A-Za-z0-9_.]*$`; calls before Init are queued and replayed at Init.
- **Execution**: `Run` executes one command, `RunAll` strictly serial batch, `CancelAll` unified cancel; exceptions are isolated so one failure does not affect later commands.
- **Context**: `GmCommandContext` provides `Args` raw argument text and `Cancellation` token.
- **Result**: `GmResult` holds `Id` / `Success` / `Message` / `TimestampUtc` / `Args`, with a UTC timestamp.
- **Risk**: four `GmRisk` levels; the Editor panel requires confirmation for `Dangerous` and above.

> In non-Editor / non-Development builds the facade is a no-op: `Run` returns `DisabledInRelease`, `RunAll` an empty list, `IsReady` always false.

## Features

- **Idempotent registration**: same ID replaces, supports re-registration after domain reload; invalid IDs, empty display names or empty delegates are rejected.
- **Busy guard**: while `_running`, `Run` / `RunAll` return `Busy`, no concurrent execution.
- **Snapshot API**: `GetInfos()` / `GetHistory()` return metadata / result snapshots without delegates, ready for the Editor panel.
- **Panel menu**: `EFTools/🎮 Game Master/Open Panel`, Play mode only; see `Samples~/GmPanelExample`.
- **Non-generic delegate**: `GmCommandDelegate(GmCommandContext)` returns `UniTask`, safe across HybridCLR assembly boundaries.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core` and `com.cysharp.unitask`):

```json
"cn.efefef.gamemaster": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.gamemaster"
```

## Quick Start

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.GameMaster;

GameMasterManager.Register(
    "flow.scene", "Switch Scene", GmRisk.Dangerous,
    ctx => UniTask.CompletedTask,
    "Scene name to switch to", "Scene");

GmResult result = await GameMasterManager.Run("flow.scene", "MainScene");
```

---

## API Reference

### Static Facade `GameMasterManager`

```csharp
/// <summary>Registers or replaces a GM command. Calls before Init are queued and applied at Init.</summary>
/// <param name="id">Command ID matching [A-Za-z_][A-Za-z0-9_.]*</param>
/// <param name="display">Literal display name.</param>
/// <param name="risk">Risk level GmRisk.</param>
/// <param name="execute">Execution delegate.</param>
/// <param name="paramHint">Argument hint text (optional).</param>
/// <param name="section">Panel section name; defaults to Common.</param>
void Register(string id, string display, GmRisk risk, GmCommandDelegate execute, string paramHint = null, string section = "Common");

/// <summary>Removes a command.</summary>
/// <param name="id">Command ID.</param>
/// <returns>Whether removal succeeded.</returns>
bool Remove(string id);

/// <summary>Executes a command serially with unified cancellation and exception isolation.</summary>
/// <param name="id">Command ID.</param>
/// <param name="args">Raw argument text (optional).</param>
/// <returns>Execution result; a failed result when not ready.</returns>
UniTask<GmResult> Run(string id, string args = null);

/// <summary>Executes all commands in registration order, strictly serially.</summary>
/// <returns>Result list.</returns>
UniTask<List<GmResult>> RunAll();

/// <summary>Cancels all commands in the current session.</summary>
void CancelAll();

/// <summary>Gets a metadata snapshot for the Editor panel, without delegates.</summary>
/// <returns>Metadata list; empty when not ready.</returns>
List<GmCommandInfo> GetInfos();

/// <summary>Gets a snapshot of the execution history.</summary>
/// <returns>Result list.</returns>
List<GmResult> GetHistory();

/// <summary>Compatibility shim for the development-build Instance. Returns a dummy object in release; static APIs remain no-ops.</summary>
GameMasterManager Instance { get; }

/// <summary>Whether the manager is ready; always not ready in release builds.</summary>
bool IsReady { get; }
```

### Delegate and Context

```csharp
/// <summary>GM command delegate (non-generic, safe across HybridCLR assembly boundaries).</summary>
/// <param name="context">Context of this execution.</param>
/// <returns>The command's asynchronous operation.</returns>
delegate UniTask GmCommandDelegate(GmCommandContext context);

/// <summary>Raw argument text entered by the user</summary>
string GmCommandContext.Args { get; }

/// <summary>Cancellation token of this execution.</summary>
CancellationToken GmCommandContext.Cancellation { get; }
```

### Result `GmResult`

```csharp
/// <summary>Command ID.</summary>
string Id { get; }

/// <summary>Whether it succeeded.</summary>
bool Success { get; }

/// <summary>Failure or cancellation reason; null on success.</summary>
string Message { get; }

/// <summary>Execution timestamp in UTC.</summary>
System.DateTime TimestampUtc { get; }

/// <summary>Raw argument text used at execution.</summary>
string Args { get; }
```

### Metadata `GmCommandInfo`

```csharp
/// <summary>Default panel section name.</summary>
const string DefaultSection = "Common";

/// <summary>Stable command identifier.</summary>
string Id { get; }

/// <summary>Display name: the literal text passed at registration, shown as-is without localization.</summary>
string DisplayName { get; }

/// <summary>Panel section name used for folding in the Editor; defaults to DefaultSection.</summary>
string Section { get; }

/// <summary>Risk level.</summary>
GmRisk Risk { get; }

/// <summary>Argument hint text (placeholder for the single input, also the default key for single-value input).</summary>
string ParamHint { get; }
```

---

## Risk and Execution Semantics

- `GmRisk`: `ReadOnly` / `Normal` / `Dangerous` / `Destructive`; the Editor panel requires confirmation for `Dangerous` and above.
- `Run` executes serially with exception isolation: one failure does not affect later commands; `CancelAll` cancels all commands in the current session.
- While `_running`, `Run` / `RunAll` return `Busy`, no concurrent execution.
- `RunAll()` uses empty argument text; for commands needing arguments use `Run(id, args)`.

## Boundaries and Notes

> In non-Editor / non-Development builds the facade is a no-op, so business code needs no `#if`.

- Command `display` is the literal text from registration, not localized; panel text goes through `LC.Combine("GameMaster.*")`.
- Invalid IDs, empty display names or empty delegates are rejected; pre-Init registrations are queued and replayed at Init, supporting re-registration after domain reload.
- The package provides the mechanism only; register commands in business code. The panel is Play mode only.

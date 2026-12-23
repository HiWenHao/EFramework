---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中理解或排查 EF 源码分析器时使用，覆盖 EF0001~EF0004 / EF0100~EF0101 六条编译期规则、DiagnosticIds 与 CodeFix 的分发方式。输入是 analyzer 报错或 DotNet~/Sources 下的 C# 代码，输出符合规则的修复方案。不用于运行时代码逻辑或第三方 Roslyn 分析器任务。"
applyTo: "Packages/cn.efefef.analyzers/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-analyzers/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.SourceAnalyzer 使用技能

面向任何 AI 编码工具的可执行指南。目标：理解编译期规则、按报错定位修复，不臆造规则、不绕过门禁。

权威来源：`Packages/cn.efefef.analyzers/DotNet~/Sources/`（**无 README**）；本包是 Roslyn 分析器 DLL，不参与运行时。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.analyzers`，**仅 `DotNet~/` 目录**，无 Editor/Runtime/Samples
- 无 asmdef；程序集 `EF.SourceAnalyzer`（`DotNet~/EF.SourceAnalyzer.csproj`），`netstandard2.0` / LangVersion 9.0 / `IsRoslynComponent=true`
- 命名空间：`EasyFramework`（`Sources/Config/DiagnosticIds.cs`）
- 依赖：无 `dependencies` 字段（`package.json`）；构建依赖 `Microsoft.CodeAnalysis.CSharp` / `.Workspaces` 3.9.0，`PrivateAssets="all"`（`csproj` 中版本对齐注释）
- 分发：`dotnet build -c Release` 后 DLL 复制到包根 `EF.SourceAnalyzer.dll`，靠 `.meta` 的 `labels: RoslynAnalyzer` 被 Unity 识别（`csproj`、`EF.SourceAnalyzer.dll.meta`）；各平台 `enabled: 0`（分析器专用非运行时插件）
- 被 `cn.efefef.core` 与 `cn.efefef.ui` 的 `package.json` 依赖，但 **asmdef 的 `precompiledReferences` 为空**——只在编译期生效，业务代码不能引用分析器类型

## 2. 六条规则（全部 `DiagnosticSeverity.Error`、`isEnabledByDefault: true`）

| ID | 常量 | 归属类 | category | 含义 |
|---|---|---|---|---|
| EF0001 | `UseGetTypeInsteadId`（`DiagnosticIds.cs`） | `DependencyRules.UseGetTypeInstead`（`DiagnosticRules.cs`，注意虽在 DependencyRules 但 category 是 Usage） | Usage | 不用 `EF.Get()`，改 `EF.GetType()` |
| EF0002 | `SelfDependencyId` | `DependencyRules.SelfDependency` | Dependency | 类型不能依赖自身 |
| EF0003 | `CyclicDependencyId` | `DependencyRules.CyclicDependency` | Dependency | 循环依赖 |
| EF0004 | `IgnoreAutoRegisterManagerConflictId` | `EfcRules.IgnoreAutoRegisterManagerConflict`（`EfcRules.cs`） | Usage | `[IgnoreAutoRegister]` 类型不能标 `[Manager]` |
| EF0100 | `MultipleUiEnableVariantsId`（UI 段 [100,200)） | `UiRules.MultipleUiEnableVariants`（`UiRules.cs`） | Usage | UI 面板只能实现一种 `IUiEnable` 传参类型 |
| EF0101 | `MultipleUiDisableVariantsId` | `UiRules.MultipleUiDisableVariants` | Usage | UI 面板只能实现一种 `IUiDisable` 传参类型 |

ID 分段：Core `[0,100)`、UI `[100,200)`。

## 3. 硬性规则（不可违反）

- **不要合并 `IUiEnable` / `IUiDisable` 的参数变体**——EF0100 / EF0101 刻意强制的契约（`UiRules.cs`）。
- EF0001 只匹配成员访问 `X.Get()` 且 **0 参数**、语义模型类型名恰为 `EF`（忽略命名空间），报错位置是整个调用表达式（`Analyzer/EFGetAnalyzer.cs`）。
- EF0002 报在 `[Dependency]` 特性位置；EF0003 用 `ConcurrentDictionary` 收集非自依赖边，`CompilationEndAction` 调 `DependencyGraph.FindAllCycles()`，形成 `[A,B,C,A]` 路径（`EFDependencyAnalyzer.cs`、`DependencyGraph.cs`）。
- `[Manager]` 只认**直接标注**（`GetAttributes()`）；`[IgnoreAutoRegister]` 沿基类链查（等价 `inherit: true`）；仅 `TypeKind.Class` 触发（`EFIgnoreAutoRegisterAnalyzer.cs`）。
- EF0100/EF0101 只对 class/struct 且实现 `IUiView` 生效，`enableVariants.Count > 1` / `disableVariants.Count > 1` 分别报错、**可同时报两条**（`EFUiArgsAnalyzer.cs`）。
- 分析**不引用业务程序集**，按名字匹配：依赖 / IgnoreAutoRegister 规则按**字符串全名**（`EasyFramework.DependencyAttribute` 等，`EFDependencyAnalyzer.cs`）；**UI 规则是「命名空间 + 短名」两段匹配**（`EasyFramework.Ui` + `IUiView` / `IUiEnable` / `IUiDisable`，`EFUiArgsAnalyzer.cs`），不是全名串；但 **EF0001 只比短名 `EF`**（忽略命名空间，`EFGetAnalyzer.cs`）。
- 文案语言由 `LC.UseChinese` 判定：`CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "zh"`，**进程内只判一次**——切系统语言需重启 Unity/IDE（`Config/LC.cs`）。
- 诊断均 `ConfigureGeneratedCodeAnalysis(None)` + `EnableConcurrentExecution()`。
- **不要修改 DLL 或绕过报错**：分析器是编译门禁，报错即代码不符合框架契约；修源码，别改规则或屏蔽。

## 4. CodeFix

- `EFGetCodeFixProvider`（`CodeFixer/EFGetCodeFixProvider.cs`）：`[ExportCodeFixProvider(...), Shared]`，`FixableDiagnosticIds` 仅 **EF0001**，`GetFixAllProvider()` 返回 `WellKnownFixAllProviders.BatchFixer`。
- `ReplaceWithGetType`（注册动作在）把 `Get` 改成 `GetType` 并保留空参数列表。**EF0002~EF0101 无自动修复**，必须手动改代码。

## 5. 归属与可见性（易错）

- **公开**：`DiagnosticIds`（`public record`）及 6 个 `public const string`（`DiagnosticIds.cs`）；4 个 Analyzer 类均 `public` + `[DiagnosticAnalyzer(LanguageNames.CSharp)]`；`EFGetCodeFixProvider` 为 `public class`。
- **internal（业务不可调用）**：规则类 `DependencyRules` / `EfcRules` / `UiRules` / `LC`（`internal static`）与 `DependencyGraph`（`internal`）（`DiagnosticRules.cs`、`EfcRules.cs`、`UiRules.cs`、`LC.cs`、`DependencyGraph.cs`）。
- **归属坑**：EF0001 描述符在 `DependencyRules` 而非 Efc/UiRules；EF0004 在 `EfcRules`；`EFDependencyAnalyzer` 只管 EF0002/EF0003。类名 `EfGetAnalyzer` 的首字母是小写的 f（`EFGetAnalyzer.cs`，`[DiagnosticAnalyzer]` 特性行）。

## 6. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| 合并 `IUiEnable<string>` 与 `IUiEnable<int>` | 只实现一种参数变体（EF0100） |
| 合并 `IUiDisable` 多个变体 | 只实现一种（EF0101） |
| 类型 `[Dependency(typeof(自身))]` | 删除自依赖（EF0002） |
| 依赖图成环 | 打破环（EF0003） |
| `[IgnoreAutoRegister]` 类又标 `[Manager]` | 二选一（EF0004） |
| `EF.Get()` | `EF.GetType()`（EF0001，有 CodeFix） |
| 以为改 DLL 能绕过规则 | 报错是编译门禁，改源码 |
| 以为切系统语言立刻改文案 | 语言进程内只判一次，需重启 |

## 7. 自检清单

- [ ] 未合并 `IUiEnable` / `IUiDisable` 参数变体
- [ ] 无自依赖、无循环依赖
- [ ] `[IgnoreAutoRegister]` 类未标 `[Manager]`（直接标注）
- [ ] 未使用 `EF.Get()` 零参调用
- [ ] 修的是业务源码，不是分析器 DLL 或规则
- [ ] EF0001 以外报错手动修（无 CodeFix）

## 8. 参考

- 诊断 ID：`DotNet~/Sources/Config/DiagnosticIds.cs`
- 规则描述：`DotNet~/Sources/Config/DiagnosticRules.cs`、`EfcRules.cs`、`UiRules.cs`
- 分析器：`DotNet~/Sources/Analyzer/`（EFGetAnalyzer / EFDependencyAnalyzer / EFIgnoreAutoRegisterAnalyzer / EFUiArgsAnalyzer）
- CodeFix：`DotNet~/Sources/CodeFixer/EFGetCodeFixProvider.cs`
- 工程：`DotNet~/EF.SourceAnalyzer.csproj`；产物 `EF.SourceAnalyzer.dll`（`labels: RoslynAnalyzer`）

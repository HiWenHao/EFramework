# EF.UI

UI 管理器资产包：View 栈式打开 / 关闭、动画、子面板，以及一组 UGUI 增强控件与 Strong-typed View 代码生成。

## 包信息

| 项 | 值 |
|---|---|
| 包名 / 显示名 | `cn.efefef.ui` / EF.UI |
| 版本 / Unity | 0.0.1 / 2021.3.10f1+ |
| 依赖 | `cn.efefef.core`、`com.unity.ugui`、`com.unity.render-pipelines.universal` |
| 程序集 | `EF.UI`（Runtime）、`EF.UI.Editor`（Editor） |
| 门面 / 命名空间 | `EasyFramework.Ui.UiManager`（`[Manager]`，`MonoSingleton<UiManager>`） |

## 核心能力

- 栈式视图：`OpenView<TView>()` / `CloseView<TView>()` 与带 1-5 个参数的重载；`OpenViewOverlay<TView>()` 打开覆盖层。
- 关闭回传：`CloseViewAndNotify<TCloseView, TEnableView, TArgs>(args)` 关闭当前视图并把参数交给上一个视图的 `IUiEnable<TArgs>`。
- 子面板：`AddChild<TParent, TChild>()` / `GetChild<TParent, TChild>()` / `RemoveChild<TParent, TChild>()`，配合 `IUiChildView` 与 `UiBinding.IsChild`；子面板不能独立 `OpenView`。
- 动画：`UiAnimationConfig` + `UiViewAnimationType` + `UIViewType`，按视图类型配置时长与曲线。
- 增强控件：`ImagePro` / `ButtonPro` / `RadarMap` / `Slideshow` / `SafeAreaFitter` / `CircularScrollList` / `ScrollListPro`。
- 绑定：`UiBinding` + `UiBindingEditor` 自动生成强类型 View 代码。

## 快速开始

```csharp
using Cysharp.Threading.Tasks;
using EasyFramework.Ui;

MyView view = await UiManager.Instance.OpenView<MyView>();
await UiManager.Instance.OpenView<DetailView, string>("item_001");

// 关闭 DetailView，并把结果传回 MyView 的 IUiEnable<string>
await UiManager.Instance.CloseViewAndNotify<DetailView, MyView, string>("saved");

// 子面板跟随父视图生命周期
SubView sub = await UiManager.Instance.AddChild<MyView, SubView>();
List<SubView> all = UiManager.Instance.GetChildren<MyView, SubView>();
```

## API 速查

| 成员 | 作用 |
|---|---|
| `OpenView<TView>()` / `OpenView<TView, TArgs1..5>(...)` | 打开视图（需 `new()`），返回视图实例 |
| `OpenViewOverlay<TView>(...)` | 打开覆盖层视图 |
| `CloseView<TView>()` / `CloseView<TView, TArgs1..5>(...)` / `CloseView(IUiView)` | 关闭并回传参数 |
| `CloseViewAndNotify<TCloseView, TEnableView, TArgs1..5>(...)` | 关闭当前并通知上一个视图 |
| `CloseAllView(bool immediateDestroy = false)` / `BackToFirstViewWithType(UIViewType)` | 批量关闭 / 回退 |
| `AddChild<TParent, TChild>(...)` / `GetChild<TParent, TChild>()` / `GetChildren<TParent, TChild>()` | 子面板管理 |
| `RemoveChild<TParent, TChild>(child)` / `RemoveAllChild<TParent>()` / `RefreshChild<...>(...)` | 子面板移除与刷新 |
| `GetView<T>()` / `SetUiAnimationConfig(UiAnimationConfig)` | 视图查询 / 动画配置 |
| `IUiView` / `IUiEnable<TArgs...>` / `IUiDisable<TArgs...>` / `IUiChildView` | 视图生命周期契约 |

## 配置与扩展点

- `UiAnimationConfig` 是按 `UIViewType` 索引的 ScriptableObject，`GetDurationAndCurve(viewType, out duration, out curve)` 返回动画参数。
- `UiBindingEditor` 读取 `UiBinding` 组件配置，生成强类型 View 代码，减少字符串键与反射。
- `ScrollListPro` 提供 `IScrollProItem` / `ScrollProItemBase` 与 `ISnapStrategy`（`TopSnapStrategy` / `CenterSnapStrategy` / `BottomSnapStrategy`）。
- `CircularScrollList` 使用 `ICircularScrollItem` / `CircularScrollItem` 实现循环滚动。
- `Samples~/ScrollProListExample` 与 `Samples~/CircularScrollListExample` 提供可导入示例。
- `OpenDebug` 控制诊断日志；错误日志始终输出。

## 边界与注意

- 方法名是 `CloseViewAndNotify`，不存在 `CloseAndNotify`；参数顺序为「关闭的视图, 接收的视图, 参数」。
- 子面板由父视图持有，禁止用 `OpenView` 独立打开，否则栈语义会错乱。
- `OpenView<T>` 的泛型视图需要 `new()`；实例入口 `OpenView(IUiView)` 无此约束。
- `ScrollListPro` 的 item 复用依赖对象池与布局重建时机，修改数据源后按示例提供的刷新 API 操作；不要在 `LateUpdate` 里手动重建整表。
- URP 依赖来自 `ImagePro` 等控件的材质处理；换渲染管线时需检查材质配置。

## 目录结构

```
cn.efefef.ui/
├── Runtime/System/               # UiManager 分部类、IUiView/IUiEnable/IUiDisable、动画配置
├── Runtime/UI/                   # ImagePro / ButtonPro / RadarMap / Slideshow / SafeAreaFitter
├── Runtime/UI/ScrollListPro/     # 无限不规则列表与吸附策略
├── Runtime/UI/CircularScroll/    # 循环列表
├── Editor/Windows/UiBindingConfig/
└── Samples~/                     # ScrollProListExample / CircularScrollListExample
```

## 安装

在 `Packages/manifest.json` 添加依赖。日常开发用 Gitee 镜像：

```json
"cn.efefef.ui": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.ui"
```

锁定版本时用 GitHub 源库 + tag：

```json
"cn.efefef.ui": "https://github.com/HiWenHao/EFramework.git?path=EF_Unity/Packages/cn.efefef.ui&ref=cn.efefef.ui-v0.0.1"
```

## 资料来源

- `package.json`：版本、依赖、samples
- `Runtime/System/UiManager_Open.cs:23,97`：`OpenView` / `OpenViewOverlay`
- `Runtime/System/UiManager_Close.cs:22,118,131`：`CloseView` / `CloseAllView` / `BackToFirstViewWithType`
- `Runtime/System/UiManager_CloseAndNotify.cs:24`：`CloseViewAndNotify` 签名
- `Runtime/System/UiManager_Child.cs:33,180,205,257`：`AddChild` / `GetChild` / `GetChildren` / `RemoveChild`
- `Runtime/UI/ScrollListPro/`、`Runtime/UI/CircularScroll/`：增强控件实现

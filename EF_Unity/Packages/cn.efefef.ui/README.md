# EF.UI

UI 管理器资产包：View 栈式打开 / 关闭、动画、子面板与 UGUI 增强控件。

**依赖**：`cn.efefef.core`、`com.unity.ugui`、`com.unity.render-pipelines.universal` ｜ **程序集**：`EF.UI` / `EF.UI.Editor` ｜ **命名空间**：`EasyFramework.Ui`

## 特性

- 栈式视图：`OpenView<T>` / `CloseView<T>` 及 1-5 参数重载，`OpenViewOverlay<T>` 打开覆盖层。
- 关闭回传：`CloseViewAndNotify<TCloseView, TEnableView, TArgs>(args)` 关闭当前并通知上一个视图。
- 子面板：`AddChild<TParent, TChild>` / `GetChild` / `RemoveChild`，配合 `IUiChildView` 与 `UiBinding.IsChild`。
- 动画：`UiAnimationConfig` + `UIViewType`，按视图类型配置时长与曲线。
- 控件：`ImagePro` / `ButtonPro` / `RadarMap` / `Slideshow` / `SafeAreaFitter` / `CircularScrollList` / `ScrollListPro`。
- `UiBindingEditor` 从 `UiBinding` 生成强类型 View 代码。

## 安装

```json
"cn.efefef.ui": "https://gitee.com/AlvinCN/EFramework.git?path=EF_Unity/Packages/cn.efefef.ui"
```

## 使用

```csharp
using EasyFramework.Ui;

MyView view = await UiManager.Instance.OpenView<MyView>();
await UiManager.Instance.OpenView<DetailView, string>("item_001");

await UiManager.Instance.CloseViewAndNotify<DetailView, MyView, string>("saved");

SubView sub = await UiManager.Instance.AddChild<MyView, SubView>();
```

## 常用 API

| API | 说明 |
|---|---|
| `OpenView<TView>()` / `OpenView<TView, TArgs1..5>(...)` | 打开视图（需 `new()`） |
| `OpenViewOverlay<TView>(...)` | 打开覆盖层 |
| `CloseView<TView>()` / `CloseView(IUiView)` / `CloseAllView(bool)` | 关闭视图 |
| `CloseViewAndNotify<TCloseView, TEnableView, TArgs1..5>(...)` | 关闭并回传参数 |
| `AddChild<TParent,TChild>(...)` / `GetChild<TParent,TChild>()` / `GetChildren<TParent,TChild>()` | 子面板管理 |
| `RemoveChild<TParent,TChild>(child)` / `RemoveAllChild<TParent>()` | 子面板移除 |
| `GetView<T>()` / `SetUiAnimationConfig(UiAnimationConfig)` | 视图查询 / 动画配置 |

## 注意

- 方法名是 `CloseViewAndNotify`，不存在 `CloseAndNotify`；参数顺序为「关闭的视图, 接收的视图, 参数」。
- 子面板由父视图持有，禁止用 `OpenView` 独立打开（`UiBinding.IsChild` 会被拦下）。
- `ScrollListPro` 请按示例的刷新 API 改数据，不要在 `LateUpdate` 里手动重建整表。
- 示例：`Samples~/ScrollProListExample`、`Samples~/CircularScrollListExample`。

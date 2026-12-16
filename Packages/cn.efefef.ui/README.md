# EF.UI

UI 管理器资产包：View 栈式打开 / 关闭、动画、子面板与 UGUI 增强控件。

---

## 核心概念

`UiManager` 是视图门面，视图按 `UIViewType` 决定展示逻辑（缓存 / 常驻 / 单页 / 叠加提示）。`IUiView` 是所有视图的契约，`UiBinding` 提供运行时强类型组件绑定。

- **视图类型** `UIViewType`：`Cache`（倒计时销毁）/ `BottomPermanent` / `Page` / `TopPermanent` / `Tips`（同类型叠加）/ `Popup`（同类型叠加）。
- **参数传递** `OpenView<T, TArgs1..5>` 与 `CloseView` / `CloseViewAndNotify` 均支持 1~5 参数；参数刷新在视图启用后、入场动画开始前执行。
- **子面板** `AddChild<TParent, TChild>` / `GetChild` / `RemoveChild`，由父视图持有，禁止用 `OpenView` 独立打开（`UiBinding.IsChild` 会拦下）。
- **动画** `UiAnimationConfig` + `UiViewAnimationType`，按视图类型配置时长与曲线。
- **控件** `ImagePro` / `ButtonPro` / `RadarMap` / `Slideshow` / `SafeAreaFitter` / `CircularScrollList` / `ScrollListPro`。
- **代码生成** `UiBindingEditor` 从 `UiBinding` 生成强类型 View 代码。

> 方法名是 `CloseViewAndNotify`，不存在 `CloseAndNotify`；参数顺序为「关闭的视图, 接收的视图, 参数」。
>
> 动画时间基准有意不统一（各自语义成立）：`Slideshow` 的缓动与自动轮播用 `Time.deltaTime`，随 `Time.timeScale` 暂停；`CircularScrollList` 的吸附动画用 `Time.unscaledTime`，暂停时仍会播完。

## 特性

- **栈式视图**：`OpenView<T>` / `CloseView<T>` 及 1-5 参数重载，`OpenViewOverlay<T>` 打开覆盖层（不关闭同类、支持多实例）。
- **关闭回传**：`CloseViewAndNotify<TCloseView, TEnableView, TArgs1..5>` 仅在 `TCloseView` 处于 Page 栈顶时向实现 `IUiEnable` 的 `TEnableView` 传参。
- **子面板管理**：`GetChildren` / `GetAllChildren` / `GetChildrenByType` / `GetParentOf` / `RemoveSelf` / `RefreshChild`。
- **虚拟滚动**：`ScrollListPro` 支持变高 item、批量更新、吸附策略注入、增量追加 / 插入 / 删除与平滑滚动；`CircularScrollList` 提供环形滚动。
- **UGUI 增强**：`ImagePro`（圆角 / 灰度 / URL 与图集加载）、`ButtonPro`（多状态 / 双击 / 拖拽方向检测）、`RadarMap`、`Slideshow`、`SafeAreaFitter`。

## 安装

在 `Packages/manifest.json` 添加依赖（包管理器会解析 `cn.efefef.core`、`com.unity.ugui`、`com.unity.render-pipelines.universal`）：

```json
"cn.efefef.ui": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.ui"
```

## 快速开始

```csharp
using EasyFramework.Ui;

MyView view = await UiManager.Instance.OpenView<MyView>();
await UiManager.Instance.OpenView<DetailView, string>("item_001");

await UiManager.Instance.CloseViewAndNotify<DetailView, MyView, string>("saved");

SubView sub = await UiManager.Instance.AddChild<MyView, SubView>();
```

---

## API 参考

### 视图门面 `UiManager` — 打开

```csharp
/// <summary>UI 相机</summary>
Camera UICamera { get; }

/// <summary>是否开启调试日志</summary>
bool OpenDebug { get; set; }

/// <summary>打开视窗，通过 UIViewType 区分展示逻辑</summary>
UniTask<TView> OpenView<TView>();

/// <summary>打开视窗并传递参数；参数刷新在视窗启用后、入场动画开始前执行，首帧即为最新数据</summary>
UniTask<TView> OpenView<TView, Targs1>(Targs1 args1);

/// <summary>打开视窗并传递 2~5 个参数（同 1 参重载语义）</summary>
UniTask<TView> OpenView<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4, Targs5 args5);

/// <summary>打开已有视窗实例</summary>
UniTask<bool> OpenView(IUiView uiView);

/// <summary>视窗叠加显示，不关闭同类视窗，支持多实例叠加</summary>
UniTask<TView> OpenViewOverlay<TView>();

/// <summary>视窗叠加显示并传递 1~5 个参数</summary>
UniTask<TView> OpenViewOverlay<TView, Targs1>(Targs1 args1);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4, Targs5 args5);
```

### 视图门面 — 关闭与查询

```csharp
/// <summary>关闭 UI 视窗</summary>
UniTask<bool> CloseView<T>();

/// <summary>关闭视窗并传递 1~5 个参数</summary>
UniTask<bool> CloseView<T, TArgs1>(TArgs1 args1);
UniTask<bool> CloseView<T, TArgs1, TArgs2>(TArgs1 args1, TArgs2 args2);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3>(TArgs1 args1, TArgs2 args2, TArgs3 args3);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 args1, TArgs2 args2, TArgs3 args3, TArgs4 args4);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 args1, TArgs2 args2, TArgs3 args3, TArgs4 args4, TArgs5 args5);

/// <summary>关闭视窗实例；关闭动画被重新打开取消时返回 false</summary>
/// <param name="uiView">要被关闭的视窗</param>
/// <returns>是否真的执行了关闭</returns>
UniTask<bool> CloseView(IUiView uiView);

/// <summary>关闭当前视窗并把参数传给接收视图；仅当关闭视图处于 Page 栈顶时生效</summary>
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs>(TArgs args);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4, TArgs5 a5);

/// <summary>关闭全部视窗</summary>
/// <param name="immediateDestroy">立即销毁被关闭的视窗</param>
UniTask CloseAllView(bool immediateDestroy = false);

/// <summary>某一类型视窗返回到首页</summary>
/// <param name="uiViewType">视窗类型</param>
UniTask BackToFirstViewWithType(UIViewType uiViewType);

/// <summary>获取已打开的视窗</summary>
T GetView<T>();

/// <summary>设置 UI 动画配置</summary>
/// <param name="config">动画配置</param>
void SetUiAnimationConfig(UiAnimationConfig config);
```

### 子面板管理 `UiManager`

```csharp
/// <summary>在父面板下添加子面板</summary>
UniTask<TChild> AddChild<TParent, TChild>();

/// <summary>在父面板下添加子面板并传递 1~5 个参数</summary>
UniTask<TChild> AddChild<TParent, TChild, TArgs1>(TArgs1 a1);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4, TArgs5 a5);

/// <summary>按类型取父面板下第一个 / 指定索引的子面板</summary>
TChild GetChild<TParent, TChild>();
TChild GetChild<TParent, TChild>(int index);

/// <summary>按类型取全部子面板（返回副本）</summary>
List<TChild> GetChildren<TParent, TChild>();

/// <summary>取父面板下全部子面板（按添加顺序，返回副本）</summary>
List<IUiView> GetAllChildren<TParent>();

/// <summary>按类型分组取全部子面板（返回只读视图）</summary>
IReadOnlyDictionary<Type, List<IUiView>> GetChildrenByType<TParent>();

/// <summary>取子面板的父 View</summary>
TParent GetParentOf<TParent>(IUiView child);

/// <summary>移除指定子面板（按 AutoDestroy 决定回缓存倒计时或立即销毁）；按子面板自身动画设置播放退场动画，动画期间被重新打开取消时返回 false</summary>
UniTask<bool> RemoveChild<TParent, TChild>(TChild child);

/// <summary>移除父面板下某类型 / 全部子面板；逐个播放退场动画后关闭，动画期间被重新打开的子面板会放弃关闭并保留</summary>
UniTask RemoveChildren<TParent, TChild>();
UniTask RemoveAllChild<TParent>();

/// <summary>子面板自行关闭（子面板 Logic 中调用）；按子面板自身动画设置播放退场动画</summary>
UniTask<bool> RemoveSelf(IUiView child);

/// <summary>主动刷新子面板数据（复用 IUiEnable 契约）</summary>
void RefreshChild<TParent, TChild, TArgs1>(TChild child, TArgs1 a1);
```

### 虚拟滚动 `ScrollListPro`

```csharp
/// <summary>当前数据总量</summary>
int TotalCount { get; }

/// <summary>当前可视区第一个 / 最后一个 item 索引（-1 = 无）</summary>
int FirstVisibleIndex { get; }
int LastVisibleIndex { get; }

/// <summary>是否已初始化</summary>
bool IsInitialized { get; }

/// <summary>设置自定义吸附策略；注入后优先于 Inspector 的 Snap Alignment，传 null 恢复内置策略</summary>
/// <param name="strategy">自定义策略或 null</param>
void SetSnapStrategy(ISnapStrategy strategy);

/// <summary>初始化列表，首次设置数据后调用</summary>
/// <param name="totalCount">数据总量</param>
void Initialize(int totalCount);

/// <summary>清空所有数据和对象池，再次使用需重新初始化</summary>
void Clear();

/// <summary>刷新可视区 item；force=true 跳过范围比较强制全部重建</summary>
void RefreshVisibleItems(bool force = false);

/// <summary>重新计算所有尺寸并刷新</summary>
void RefreshList();

/// <summary>设置总量（会清空旧数据重新初始化）</summary>
void SetTotalCount(int count);

/// <summary>头部插入数据，自动保持滚动位置</summary>
void PrependData(int count);

/// <summary>追加数据到末尾，不触发 FullRebuild，只更新累积位置</summary>
void AppendData(int count);

/// <summary>按索引 / 末尾移除 item</summary>
void RemoveAt(int index);
void RemoveLast();

/// <summary>更新单个 item 的尺寸（手动覆盖，触发重构）</summary>
void UpdateItemSize(int index, float newSize);

/// <summary>更新 item 尺寸并平滑过渡，仅对当前可视 item 生效</summary>
void AnimateItemSize(int index, float newSize);

/// <summary>刷新指定索引 / 范围的内容并重新测量</summary>
void RefreshItem(int index);
void RefreshRange(int fromIndex, int toIndex);

/// <summary>全量重建并刷新可视区 item</summary>
void ScheduleComputeVisibilityTwinPass();

/// <summary>更改指定索引元素大小并更新布局，layoutAnimationDuration 大于 0 时动画过渡</summary>
void RequestChangeItemSizeAndUpdateLayout(int index);

/// <summary>在指定位置插入一项 / 批量插入</summary>
void InsertAt(int index);
void InsertRange(int index, int count);

/// <summary>强制刷新所有活跃 item 内容（尺寸不变时用）</summary>
void RefreshContent();

/// <summary>开始 / 结束批量更新，EndUpdate 时一次性重建</summary>
void BeginUpdate();
void EndUpdate();

/// <summary>滚动到指定索引；alignment 0=top, 0.5=center, 1=bottom</summary>
/// <param name="index">目标索引</param>
/// <param name="alignment">对齐位置</param>
void ScrollToIndex(int index, float alignment = 0f);

/// <summary>平滑滚动到指定索引</summary>
/// <param name="index">目标索引</param>
/// <param name="alignment">对齐位置</param>
/// <param name="duration">动画时长</param>
/// <param name="easeCurve">缓动曲线，null = 线性</param>
void ScrollToIndexAnimated(int index, float alignment = 0f, float duration = DefaultScrollDuration, AnimationCurve easeCurve = null);

/// <summary>滚动到底部 / 顶部</summary>
void ScrollToBottom();
void ScrollToTop();

/// <summary>获取归一化滚动位置 [0,1]；是否已滚动到顶 / 底（0.001 容差）</summary>
float GetNormalizedPosition();
bool IsAtTop();
bool IsAtBottom();
```

### 环形滚动 `CircularScrollList`

```csharp
/// <summary>当前选中的数据索引 / 数据总量 / 活跃 Item 数量</summary>
int SelectedIndex { get; }
int TotalCount { get; }
int ActiveItemCount { get; }

/// <summary>是否正在吸附动画 / 滚动动画中</summary>
bool IsSnapping { get; }
bool IsScrollingToTarget { get; }

/// <summary>滚动开始 / 结束 / Item 创建 / Item 回收事件</summary>
UnityEvent OnScrollStarted { get; }
UnityEvent<int> OnScrollEnded { get; }
UnityEvent<GameObject, int> OnItemCreated { get; }
UnityEvent<GameObject, int> OnItemRecycled { get; }

/// <summary>初始化 / 重新初始化列表</summary>
void Initialize(int totalCount);
void Reinitialize(int totalCount);

/// <summary>瞬间跳转到指定索引（无动画）</summary>
void JumpToIndex(int index);

/// <summary>动画滚动到指定索引</summary>
/// <param name="index">目标数据索引</param>
/// <param name="duration">动画时长（秒），-1 使用默认值</param>
/// <param name="curve">缓动曲线，null 使用默认</param>
void ScrollToIndex(int index, float duration = -1f, AnimationCurve curve = null);

/// <summary>获取指定数据索引的 Item（不在可见范围时为 null）</summary>
CircularScrollItem GetItemAtDataIndex(int dataIndex);

/// <summary>刷新全部 / 指定索引的可见 Item</summary>
void RefreshAllItems();
void RefreshItem(int dataIndex);

/// <summary>滚动到目标位置（像素），可用于微调</summary>
void ScrollToPosition(float position);
```

### 增强控件

```csharp
/// <summary>启动画布着色器通道；uv1/uv2/uv3 需 Canvas 保留到顶点缓冲，否则圆角失效</summary>
void ImagePro.EnableCanvasShaderChannels();

/// <summary>设置灰度，需先将材质类型设为 Gray</summary>
/// <param name="isGray">是否置灰</param>
void ImagePro.SetGray(bool isGray);

/// <summary>替换默认纹理下载器，传 null 恢复默认</summary>
/// <param name="downloader">自定义下载器</param>
void ImagePro.SetTextureDownloader(Func<string, CancellationToken, UniTask<Texture2D>> downloader);

/// <summary>通过链接地址设置精灵图，支持 HTTP 地址和资源路径</summary>
/// <param name="url">图片地址 / 资源路径</param>
UniTask<Sprite> ImagePro.SetSpriteByUrl(string url);

/// <summary>通过图集名和精灵名设置精灵图</summary>
/// <param name="uiAtlasName">图集名</param>
/// <param name="spriteName">精灵名称</param>
UniTask<Sprite> ImagePro.SetSpriteByAtlas(string uiAtlasName, string spriteName);

/// <summary>雷达图最大半径，取 RectTransform 较短边一半，随尺寸实时变化</summary>
float RadarMap.MaxDistance { get; }

/// <summary>设置指定顶点占比（0=内圈，1=外圈），越界索引忽略</summary>
/// <param name="index">顶点索引</param>
/// <param name="value">占比，钳制到 [0,1]</param>
/// <param name="forceUpdate">是否立即重建网格</param>
void RadarMap.ChangedInfoByIndex(int index, float value, bool forceUpdate = false);

/// <summary>标记网格为脏以触发重建</summary>
void RadarMap.ChangedAndUpdate();

/// <summary>轮播图索引变化事件 / 当前居中元素 / 元素总数</summary>
UnityEvent<int> Slideshow.OnIndexChanged { get; }
int Slideshow.CurrentIndex { get; }
int Slideshow.ElementCount { get; }

/// <summary>移动到指定索引（相对当前滚动位置的增量目标）</summary>
/// <param name="ind">目标索引</param>
bool Slideshow.MoveToIndex(int ind);

/// <summary>立即按当前安全区刷新锚点 / 恢复启用前全屏锚点与偏移</summary>
void SafeAreaFitter.Apply();
void SafeAreaFitter.Restore();

/// <summary>按 ScriptName 从 BindDatas 取出已序列化的组件引用；key 用 ScriptName 而非 RealName，运行时改名不影响绑定</summary>
/// <param name="scriptName">绑定的脚本字段名（如 "Img_Head"）</param>
T UiBinding.Resolve<T>(string scriptName);
```

### 契约与枚举

```csharp
/// <summary>所有 UI 视窗接口：View / Binding / 序列号 / Awake / Update / Quit / Bind / Dispose 等生命周期</summary>
interface IUiView { RectTransform View { get; } }

/// <summary>UI 视窗类型：Cache / BottomPermanent / Page / TopPermanent / Tips / Popup</summary>
enum UIViewType { Cache, BottomPermanent, Page, TopPermanent, Tips, Popup }

/// <summary>滚动列表 item 完整契约：缓存尺寸 + OnCreate / OnShow / OnHide / OnDestroyed 生命周期</summary>
interface IScrollProItem { }

/// <summary>吸附策略，SetSnapStrategy 注入</summary>
interface ISnapStrategy { }
```

---

## 视图与滚动语义

- `OpenView` / `OpenViewOverlay` 均支持 1~5 参数；参数刷新在视图启用后、入场动画开始前执行，面板首帧即最新数据。
- `CloseViewAndNotify` 仅在被关闭视图处于 Page 栈顶时向 `TEnableView` 传参，且目标须实现 `IUiEnable`。
- `ScrollListPro` 的 `AppendData` 不触发 FullRebuild，只更新累积位置；`BeginUpdate` / `EndUpdate` 批量更新一次性重建。
- `ScrollListPro` 自定义吸附策略注入后优先于 Inspector 的 Snap Alignment；传 null 恢复内置策略。

## 边界与注意

> 子面板由父视图持有，禁止用 `OpenView` 独立打开（`UiBinding.IsChild` 会拦下）。

- `ScrollListPro` 请按示例的刷新 API 改数据，不要在 `LateUpdate` 里手动重建整表。
- `ImagePro` 灰度需先设材质类型为 Gray；`uv1/uv2/uv3` 需 Canvas 保留到顶点缓冲，否则圆角失效。
- `ButtonPro.OnPointerClick` 刻意空实现以阻断点击向父级 Selectable 冒泡，实际逻辑在 `OnPointerUp`。
- 示例：`Samples~/ScrollProListExample`、`Samples~/CircularScrollListExample`。

---
description: "在 Unity 框架工程 EFOrigin_EasyFramework 中开发或排查 EF.UI 界面时使用，覆盖 UiManager 视图栈、UiBinding 代码生成、子面板、ScrollListPro、CircularScrollList 与 ImagePro/ButtonPro 等增强控件。输入是 Packages/cn.efefef.ui 下的 C# 代码或界面需求，输出符合框架约定的 View/Logic 代码与修复方案。不用于非 EF 的普通 UGUI 或 UI Toolkit 任务。"
applyTo: "Packages/cn.efefef.ui/**/*.cs"
---

<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/ef-ui/SKILL.md；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EF.UI 使用技能

面向任何 AI 编码工具的可执行指南。目标：在本仓库中用 EF.UI 正确新建、修改、排查 UI 功能，不调用不存在的方法，不绕过框架机制。

所有路径均为仓库根目录相对路径。权威文档：`Packages/cn.efefef.ui/README.md`。本技能给出心智模型、硬性规则和落地流程；API 细节以 README 和源码为准，拿不准时先读源码再写代码。

## 1. 适用范围

- 包路径：`Packages/cn.efefef.ui`
- 运行时命名空间：`EasyFramework.Ui`
- 编辑器命名空间：`EasyFramework.Edit`、`EasyFramework.Edit.Windows.ConfigPanel`
- 异步模型：`Cysharp.Threading.Tasks.UniTask`，所有打开/关闭/子面板 API 都要 `await`
- 依赖程序集：业务代码的 asmdef 需引用 `EF.UI`；编辑器代码引用 `EF.UI.Editor`

## 2. 心智模型

1. `UiManager.Instance` 是唯一视图门面，负责打开、关闭、缓存、动画、子面板。
2. 每个界面由三部分组成：
   - `UiBinding` 组件：序列化组件引用（`BindDatas`），运行期用 `Resolve<T>(ScriptName)` 取组件。
   - 自动生成的 View 分部类：实现 `IUiView`，在 `Bind` 中把引用解析成强类型字段。
   - 手写 Logic 分部类：实现 `IUiView.Awake/Update/Quit` 与 `IUiEnable`，写业务逻辑。
3. `UIViewType` 决定展示语义：`Cache`（倒计时销毁）、`BottomPermanent`（底层常驻单例）、`Page`（页面栈单页）、`TopPermanent`（顶层常驻单例）、`Tips` / `Popup`（同类叠加）。
4. 子面板由父视图持有，生命周期由父视图托管，不是独立 View。

## 3. 硬性规则（不可违反）

- 方法名是 `CloseViewAndNotify`，不存在 `CloseAndNotify`；参数顺序是「要关闭的视图, 接收参数的视图, 参数」。
- 子面板只能用 `UiManager.AddChild<TParent, TChild>()` 创建，禁止用 `OpenView` 独立打开；`UiBinding.IsChild` 会拦截。
- 子面板类型必须实现 `IUiChildView`（生成代码会自动实现）；`ChildViews` 容器由菜单 `GameObject/UI/EF/New Ui View` 预建，运行时只查找不创建——父视图下缺失时会警告并回退到父根节点。
- 只改手写 Logic 文件，不改自动生成的 View 文件（文件头含 “The script is auto generated”）。
- 接收打开参数的视图，在 Logic 分部类实现对应 `IUiEnable<TArgs...>`；`OpenView<TView, TArgs>` 的泛型约束要求这一点。
- 组件引用一律通过生成的字段或 `Binding.Resolve<T>(nameof(字段名))` 获取，不要用 `GameObject.Find` 或 `transform.Find` 硬查找。
- `ScrollListPro` 不要每帧手动重建整表；改数据走 `AppendData` / `InsertAt` / `RemoveAt` / `RefreshItem` 等 API。
- `ButtonPro.OnPointerClick` 是刻意空实现（阻断向父级 Selectable 冒泡），点击逻辑在 `OnPointerUp`，不要依赖 `OnPointerClick`。

## 4. 标准流程：新建一个界面

### 4.1 编辑器操作

1. 菜单 `GameObject/UI/EF/New Ui View` 创建根节点（自动挂 `UiBinding` 与 `ChildViews` 容器）。
2. 子节点命名必须为「前缀_语义名」，前缀来自 EF UI 配置面板（菜单 `GameObject/UI/EF/About Bind`）。当前 `UiBindingConfig.RulePrefixes` 的全部映射：

| 前缀 | 组件 | 前缀 | 组件 |
|---|---|---|---|
| Btn | Button | BtnP | ButtonPro |
| Tog | Toggle | TGrp | ToggleGroup |
| Sld | Slider | SclBar | Scrollbar |
| SclRect | ScrollRect | Drop | Dropdown |
| DropTmp | TMP_Dropdown | Ipt | InputField |
| IptTmp | TMP_InputField | Img | Image |
| ImgP | ImagePro | RImg | RawImage |
| Map | RadarMap | Txt | Text |
| Tmp | TextMeshProUGUI | Tmp3D | TextMeshPro |
| L10n | LocalizedText | Cvs | Canvas |
| CvsGrp | CanvasGroup | GridGrp | GridLayoutGroup |
| HGrp | HorizontalLayoutGroup | VGrp | VerticalLayoutGroup |
| LElem | LayoutElement | Csf | ContentSizeFitter |
| Arf | AspectRatioFitter | Mask | Mask |
| Mask2D | RectMask2D | Csc | CanvasScaler |
| Ray | GraphicRaycaster | Evt | EventTrigger |
| Shadow | Shadow | Outline | Outline |
| UV1 | PositionAsUV1 | Rect | RectTransform |
| Tran | Transform | NAnim | Animator |
| OAnim | Animation | Show | Slideshow |
| Csl | CircularScrollList | Csi | CircularScrollItem |
| SclList | ScrollListPro | SclItem | ScrollProItemBase |
| Saf | SafeAreaFitter | Rdv | RedDotView |
| Rdr | RedDotRendererBase | | |

示例：`Btn_Confirm`、`Tmp_Title`、`Img_Bg`、`SclList_Rank`、`Tog_AutoLogin`。映射以配置面板为准，被改过就先读 `Editor/Config/UiBindingConfig.cs`。

3. 选中根节点，在 `UiBinding` Inspector 中设置命名空间、描述、`UIViewType`、缓存倒计时、是否子面板，然后点 `Auto Bind Component` 自动收集绑定。
4. 检查每个绑定行的 `ScriptName`（即生成字段名，须为合法 C# 标识符），再点 `Bind & Create` 产出 View + Logic。
5. 预制件默认不生成：`New Ui View` 只建根节点（`UiBinding` + `ChildViews`），要产出 / 更新预制件需在 `UiBinding` Inspector 勾选 `Create Prefab / 创建预制件`（勾选后显示预制件保存路径），再点 `Bind & Create`；不勾选时 `Bind & Create` 只生成代码。

### 4.2 生成文件位置

- View（自动生成，勿改）：`<ScriptPath>/UiView/<类名>/<类名>.cs`
- Logic（手写业务）：`<ScriptPath>/UiViewLogic/<类名>/<类名>Logic.cs`
- View 文件结构：实现 `IUiView`，字段为私有，`Bind` 内通过 `Binding.Resolve<T>(nameof(字段))` 赋值。
- Logic 文件结构：`void IUiView.Awake()`、`void IUiView.Quit()`，以及按钮点击回调 `OnClick<字段名>()`；回调位于标记区域

```csharp
#region Button invoke event. Do not change here.不要更改这行 -- Auto
#endregion button invoke event. Do not change here.不要更改这行 -- Auto
```

不要删除或改写这两行标记，否则后续重新生成无法正确插入回调。

## 5. 运行时用法模板

```csharp
using EasyFramework.Ui;
using Cysharp.Threading.Tasks;

// 打开（无参 / 1~5 参，参数在启用后、入场动画前刷新）
MyView view = await UiManager.Instance.OpenView<MyView>();
DetailView detail = await UiManager.Instance.OpenView<DetailView, string>("item_001");

// 打开已有实例 / 叠加层（不关闭同类，支持多实例）
await UiManager.Instance.OpenView(existingView);
await UiManager.Instance.OpenViewOverlay<MyTipView>();

// 关闭（1~5 参）/ 关闭全部 / 回到某类型首页
await UiManager.Instance.CloseView<DetailView>();
await UiManager.Instance.CloseAllView();
await UiManager.Instance.BackToFirstViewWithType(UIViewType.Page);

// 关闭并回传参数：仅当 TCloseView 处于 Page 栈顶时生效，TEnableView 需实现 IUiEnable<TArgs>
await UiManager.Instance.CloseViewAndNotify<DetailView, MyView, string>("saved");

// 查询
MyView opened = UiManager.Instance.GetView<MyView>();

// 子面板
SubView sub = await UiManager.Instance.AddChild<MyView, SubView>();
List<SubView> subs = UiManager.Instance.GetChildren<MyView, SubView>();
await UiManager.Instance.RemoveChild<MyView, SubView>(sub);
bool removed = await UiManager.Instance.RemoveSelf(sub); // 子面板 Logic 内自关（按子面板自身动画设置播放退场动画）
```

参数接收（写在 Logic 分部类）：

```csharp
public partial class DetailView : IUiEnable<string>
{
    public void Enable(string args1) { /* 刷新界面 */ }
}
```

典型生命周期写法（Logic；生成器只产出 `Awake` 与 `Quit`，`Update` 需要自己补）：

```csharp
void IUiView.Awake()   { /* 初始化，字段已由 Bind 赋值 */ }
void IUiView.Update(float elapse, float realElapse) { /* 可选 */ }
void IUiView.Quit()    { /* 释放订阅、清理状态 */ }
```

## 6. 滚动列表要点

### ScrollListPro（虚拟滚动，支持变高 item）

- Item 组件必须实现 `IScrollProItem`：`MeasuredSize`、`OnCreate(RectTransform rt)`、`OnShow(int dataIndex, bool measure)`（返回实测尺寸）、`OnHide()`、`OnDestroyed()`。
- 继承 `ScrollProItemBase` 更省事：它已显式实现接口，子类只重写 `protected virtual OnCreate()` / `OnShowContent(int dataIndex)` / `OnHide()` / `OnDestroyed()`。子类里不要写 `OnShow`，那会编译不过。
- 首次数据设置后调用 `Initialize(totalCount)`；改总量用 `SetTotalCount`。
- 批量改动：`BeginUpdate()` → 多次增删改 → `EndUpdate()`，只重建一次。
- `AppendData` 不触发全量重建；头部插入用 `PrependData`（保持滚动位置）。
- 定位：`ScrollToIndex(index, alignment)`，`alignment` 0=顶部、0.5=居中、1=底部；平滑滚动 `ScrollToIndexAnimated`。
- 自定义吸附：`SetSnapStrategy(strategy)`，注入后优先于 Inspector 的 Snap Alignment。

### CircularScrollList（环形滚动）

- 事件：`OnScrollStarted` / `OnScrollEnded` / `OnItemCreated` / `OnItemRecycled`。
- 常用：`Initialize(totalCount)`、`JumpToIndex(index)`、`ScrollToIndex(index, duration, curve)`、`GetItemAtDataIndex(index)`、`RefreshAllItems()`。

## 7. 增强控件要点

- `ImagePro`：
  - 圆角依赖 `uv1/uv2/uv3`，先调用 `EnableCanvasShaderChannels()`，并确保 Canvas 保留对应顶点通道。
  - 灰度：先把材质类型设为 Gray，再 `SetGray(bool)`。
  - 异步取图：`await SetSpriteByUrl(url)` / `await SetSpriteByAtlas(atlasName, spriteName)`。
- `ButtonPro`：单击逻辑看 `OnPointerUp`；支持多状态、双击、拖拽方向检测。
- `RadarMap`：`MaxDistance` 为 RectTransform 短边一半；`ChangedInfoByIndex(index, value, forceUpdate)` 中 value 会被钳制到 [0,1]。
- `Slideshow`：`OnIndexChanged`、`CurrentIndex`、`ElementCount`、`MoveToIndex(ind)`。
- `SafeAreaFitter`：`Apply()` 按当前安全区刷新锚点，`Restore()` 恢复全屏。

## 8. 常见错误对照

| 错误写法 | 正确做法 |
|---|---|
| `CloseAndNotify(...)` | `CloseViewAndNotify<TClose, TEnable, TArgs>(...)` |
| 用 `OpenView` 打开子面板 | `AddChild<TParent, TChild>()` |
| 直接改生成的 View 文件 | 改同名 Logic 文件 |
| `transform.Find("Btn_OK")` | 用生成字段或 `Binding.Resolve<T>(nameof(...))` |
| `ScrollListPro` 在 `LateUpdate` 重建 | 用 `RefreshVisibleItems` / `RefreshList` / 数据 API |
| 手写 UI 引用绑定 | 用 `UiBinding` Inspector 的自动绑定与代码生成 |
| 把参数直接塞给 View 字段 | 实现 `IUiEnable<TArgs>`，由 `OpenView<T, TArgs>` 调 `Enable` |

## 9. 自检清单

完成一次 EF.UI 改动前逐项确认：

- [ ] 新增界面走 `UiBinding` 生成，未手写 View 绑定模板
- [ ] 只编辑 Logic；View 文件头仍为自动生成说明
- [ ] 子面板实现 `IUiChildView`，且未用 `OpenView` 打开
- [ ] 需要参数的视图实现了对应 `IUiEnable<TArgs...>`
- [ ] 滚动列表数据变更走框架 API，没有逐帧重建
- [ ] `ImagePro` 圆角/灰度按前置条件配置
- [ ] 所有 `UniTask` API 已 `await`，未阻塞主线程

## 10. 参考

- 完整 API 与语义：`Packages/cn.efefef.ui/README.md`、`Packages/cn.efefef.ui/README.en.md`
- 示例工程：`Packages/cn.efefef.ui/Samples~/ScrollProListExample`、`Samples~/CircularScrollListExample`
- 代码生成器：`Packages/cn.efefef.ui/Editor/Windows/UiBindingConfig/UiBindingEditor.cs`
- 默认路径、命名前缀与默认字体：EF UI 配置面板（`GameObject/UI/EF/About Bind`）

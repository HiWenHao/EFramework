# EF.UI

UI manager asset package: stack-based view open / close, animation, child panels and enhanced UGUI controls.

---

## Core Concepts

`UiManager` is the view facade; a view's `UIViewType` decides its display logic (cache / permanent / single page / overlay tips). `IUiView` is the contract for all views, `UiBinding` provides runtime strongly-typed component binding.

- **View types** `UIViewType`: `Cache` (countdown destroy) / `BottomPermanent` / `Page` / `TopPermanent` / `Tips` (same-type overlay) / `Popup` (same-type overlay).
- **Arguments** `OpenView<T, TArgs1..5>` and `CloseView` / `CloseViewAndNotify` support 1~5 arguments; argument refresh runs after the view is enabled and before the entrance animation, so the first frame shows the latest data.
- **Child panels** `AddChild<TParent, TChild>` / `GetChild` / `RemoveChild`, held by the parent view; opening independently via `OpenView` is blocked by `UiBinding.IsChild`.
- **Animation** `UiAnimationConfig` + `UiViewAnimationType`, duration and curve per view type.
- **Controls** `ImagePro` / `ButtonPro` / `RadarMap` / `Slideshow` / `SafeAreaFitter` / `CircularScrollList` / `ScrollListPro`.
- **Code generation** `UiBindingEditor` generates strongly-typed View code from `UiBinding`.

> The method is `CloseViewAndNotify`, there is no `CloseAndNotify`; argument order is "view to close, view to receive, args".
>
> Animation time bases are intentionally not unified (each semantics stands on its own): `Slideshow` easing and auto-play use `Time.deltaTime` and pause with `Time.timeScale`, while `CircularScrollList` snapping uses `Time.unscaledTime` and keeps playing while paused.

## Features

- **Stacked views**: `OpenView<T>` / `CloseView<T>` with 1-5 argument overloads, `OpenViewOverlay<T>` opens overlays (does not close same-type views, supports multiple instances).
- **Close callback**: `CloseViewAndNotify<TCloseView, TEnableView, TArgs1..5>` passes args to `TEnableView` implementing `IUiEnable`, only when `TCloseView` is at the top of the Page stack.
- **Child management**: `GetChildren` / `GetAllChildren` / `GetChildrenByType` / `GetParentOf` / `RemoveSelf` / `RefreshChild`.
- **Virtual scrolling**: `ScrollListPro` supports variable-height items, batch updates, snap strategy injection, incremental append / insert / remove and smooth scrolling; `CircularScrollList` provides circular scrolling.
- **UGUI enhancements**: `ImagePro` (rounded corners / grayscale / URL and atlas loading), `ButtonPro` (multi-state / double-click / drag direction detection), `RadarMap`, `Slideshow`, `SafeAreaFitter`.

## Installation

Add the dependency in `Packages/manifest.json` (the package manager resolves `cn.efefef.core`, `com.unity.ugui` and `com.unity.render-pipelines.universal`):

```json
"cn.efefef.ui": "https://gitee.com/AlvinCN/EFramework.git?path=Packages/cn.efefef.ui"
```

## Quick Start

```csharp
using EasyFramework.Ui;

MyView view = await UiManager.Instance.OpenView<MyView>();
await UiManager.Instance.OpenView<DetailView, string>("item_001");

await UiManager.Instance.CloseViewAndNotify<DetailView, MyView, string>("saved");

SubView sub = await UiManager.Instance.AddChild<MyView, SubView>();
```

---

## API Reference

### View Facade `UiManager` — Open

```csharp
/// <summary>UI camera</summary>
Camera UICamera { get; }

/// <summary>Whether to enable debug logs</summary>
bool OpenDebug { get; set; }

/// <summary>Open the view and distinguish the display logic through UIViewType.</summary>
UniTask<TView> OpenView<TView>();

/// <summary>Open the view with parameters; refresh after enabling and before the entrance animation, so the first frame shows the latest data.</summary>
UniTask<TView> OpenView<TView, Targs1>(Targs1 args1);

/// <summary>Open the view with 2~5 arguments (same semantics as the 1-arg overload).</summary>
UniTask<TView> OpenView<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4);
UniTask<TView> OpenView<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4, Targs5 args5);

/// <summary>Open an existing view instance</summary>
UniTask<bool> OpenView(IUiView uiView);

/// <summary>Overlay display, does not close similar windows, supports multiple instances.</summary>
UniTask<TView> OpenViewOverlay<TView>();

/// <summary>Overlay display with 1~5 arguments.</summary>
UniTask<TView> OpenViewOverlay<TView, Targs1>(Targs1 args1);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2>(Targs1 args1, Targs2 args2);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3>(Targs1 args1, Targs2 args2, Targs3 args3);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4);
UniTask<TView> OpenViewOverlay<TView, Targs1, Targs2, Targs3, Targs4, Targs5>(Targs1 args1, Targs2 args2, Targs3 args3, Targs4 args4, Targs5 args5);
```

### View Facade — Close and Query

```csharp
/// <summary>Close the view.</summary>
UniTask<bool> CloseView<T>();

/// <summary>Close the view with 1~5 arguments.</summary>
UniTask<bool> CloseView<T, TArgs1>(TArgs1 args1);
UniTask<bool> CloseView<T, TArgs1, TArgs2>(TArgs1 args1, TArgs2 args2);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3>(TArgs1 args1, TArgs2 args2, TArgs3 args3);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 args1, TArgs2 args2, TArgs3 args3, TArgs4 args4);
UniTask<bool> CloseView<T, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 args1, TArgs2 args2, TArgs3 args3, TArgs4 args4, TArgs5 args5);

/// <summary>Close the view instance; returns false when the close animation is cancelled by a reopen.</summary>
/// <param name="uiView">View to close</param>
/// <returns>Whether the close actually executed</returns>
UniTask<bool> CloseView(IUiView uiView);

/// <summary>Close a view and pass args to the receiver; effective only when the closed view is at the top of the Page stack.</summary>
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs>(TArgs args);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4);
UniTask CloseViewAndNotify<TCloseView, TEnableView, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4, TArgs5 a5);

/// <summary>Close all views.</summary>
/// <param name="immediateDestroy">Destroy closed views immediately</param>
UniTask CloseAllView(bool immediateDestroy = false);

/// <summary>Returns the first view of the specified type.</summary>
/// <param name="uiViewType">View type</param>
UniTask BackToFirstViewWithType(UIViewType uiViewType);

/// <summary>Get an opened view</summary>
T GetView<T>();

/// <summary>Set UI animation config</summary>
/// <param name="config">Animation config</param>
void SetUiAnimationConfig(UiAnimationConfig config);
```

### Child Panel Management `UiManager`

```csharp
/// <summary>Add a child view under the parent.</summary>
UniTask<TChild> AddChild<TParent, TChild>();

/// <summary>Add a child view under the parent with 1~5 arguments.</summary>
UniTask<TChild> AddChild<TParent, TChild, TArgs1>(TArgs1 a1);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2>(TArgs1 a1, TArgs2 a2);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3>(TArgs1 a1, TArgs2 a2, TArgs3 a3);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4);
UniTask<TChild> AddChild<TParent, TChild, TArgs1, TArgs2, TArgs3, TArgs4, TArgs5>(TArgs1 a1, TArgs2 a2, TArgs3 a3, TArgs4 a4, TArgs5 a5);

/// <summary>Get the first / indexed child of a given type under the parent.</summary>
TChild GetChild<TParent, TChild>();
TChild GetChild<TParent, TChild>(int index);

/// <summary>Get all children of a given type (returns a copy).</summary>
List<TChild> GetChildren<TParent, TChild>();

/// <summary>Get all children under the parent in add order (returns a copy).</summary>
List<IUiView> GetAllChildren<TParent>();

/// <summary>Get all children grouped by type (returns a read-only view).</summary>
IReadOnlyDictionary<Type, List<IUiView>> GetChildrenByType<TParent>();

/// <summary>Get the parent view of a child.</summary>
TParent GetParentOf<TParent>(IUiView child);

/// <summary>Remove a child view (destroy countdown in cache or immediate destroy based on AutoDestroy); plays the child's own exit animation, returns false when cancelled by a reopen.</summary>
UniTask<bool> RemoveChild<TParent, TChild>(TChild child);

/// <summary>Remove all children of a type / under the parent; each plays its exit animation before closing, a child reopened during its animation is kept open.</summary>
UniTask RemoveChildren<TParent, TChild>();
UniTask RemoveAllChild<TParent>();

/// <summary>Let a child view close itself (call from child Logic); plays the child's own exit animation.</summary>
UniTask<bool> RemoveSelf(IUiView child);

/// <summary>Refresh child view data (reuses the IUiEnable contract).</summary>
void RefreshChild<TParent, TChild, TArgs1>(TChild child, TArgs1 a1);
```

### Virtual Scrolling `ScrollListPro`

```csharp
/// <summary>Total item count</summary>
int TotalCount { get; }

/// <summary>First / last visible item index (-1 = none)</summary>
int FirstVisibleIndex { get; }
int LastVisibleIndex { get; }

/// <summary>Whether initialized</summary>
bool IsInitialized { get; }

/// <summary>Set a custom snap strategy; takes precedence over the Inspector Snap Alignment, null restores built-in.</summary>
/// <param name="strategy">Custom strategy or null</param>
void SetSnapStrategy(ISnapStrategy strategy);

/// <summary>Initialize the list, call after first setting data.</summary>
/// <param name="totalCount">Total data count</param>
void Initialize(int totalCount);

/// <summary>Clear all data and pool, requires re-initialization before reuse.</summary>
void Clear();

/// <summary>Refresh visible items; force=true skips range comparison and forces a full rebuild.</summary>
void RefreshVisibleItems(bool force = false);

/// <summary>Refresh all sizes and rebuild layout</summary>
void RefreshList();

/// <summary>Set total count, clears old data and reinitializes.</summary>
void SetTotalCount(int count);

/// <summary>Prepend data at top, maintaining scroll position.</summary>
void PrependData(int count);

/// <summary>Append data at end; does not trigger FullRebuild, only updates cumulative positions.</summary>
void AppendData(int count);

/// <summary>Remove item at index / at the end.</summary>
void RemoveAt(int index);
void RemoveLast();

/// <summary>Update a single item size (manual override, triggers reconstruction).</summary>
void UpdateItemSize(int index, float newSize);

/// <summary>Animate item size change, only affects currently visible items.</summary>
void AnimateItemSize(int index, float newSize);

/// <summary>Refresh content and re-measure at index / in range.</summary>
void RefreshItem(int index);
void RefreshRange(int fromIndex, int toIndex);

/// <summary>Perform a full reconstruction and refresh visible items.</summary>
void ScheduleComputeVisibilityTwinPass();

/// <summary>Change the size of an item and update layout, animated when layoutAnimationDuration > 0.</summary>
void RequestChangeItemSizeAndUpdateLayout(int index);

/// <summary>Insert one / a range of items at index.</summary>
void InsertAt(int index);
void InsertRange(int index, int count);

/// <summary>Force-refresh all active item content (when sizes are unchanged).</summary>
void RefreshContent();

/// <summary>Begin / end batch update, rebuild once in EndUpdate.</summary>
void BeginUpdate();
void EndUpdate();

/// <summary>Scroll to index; alignment 0=top, 0.5=center, 1=bottom.</summary>
/// <param name="index">Target index</param>
/// <param name="alignment">Alignment</param>
void ScrollToIndex(int index, float alignment = 0f);

/// <summary>Smooth animated scroll to index.</summary>
/// <param name="index">Target index</param>
/// <param name="alignment">Alignment</param>
/// <param name="duration">Animation duration</param>
/// <param name="easeCurve">Ease curve, null = linear</param>
void ScrollToIndexAnimated(int index, float alignment = 0f, float duration = DefaultScrollDuration, AnimationCurve easeCurve = null);

/// <summary>Scroll to bottom / top.</summary>
void ScrollToBottom();
void ScrollToTop();

/// <summary>Normalized scroll position [0,1]; whether at top / bottom (0.001 tolerance).</summary>
float GetNormalizedPosition();
bool IsAtTop();
bool IsAtBottom();
```

### Circular Scrolling `CircularScrollList`

```csharp
/// <summary>Currently selected index / total data count / active item count</summary>
int SelectedIndex { get; }
int TotalCount { get; }
int ActiveItemCount { get; }

/// <summary>Whether a snap / scroll-to-target animation is in progress</summary>
bool IsSnapping { get; }
bool IsScrollingToTarget { get; }

/// <summary>Scroll started / ended / item created / item recycled events</summary>
UnityEvent OnScrollStarted { get; }
UnityEvent<int> OnScrollEnded { get; }
UnityEvent<GameObject, int> OnItemCreated { get; }
UnityEvent<GameObject, int> OnItemRecycled { get; }

/// <summary>Initialize / reinitialize the list</summary>
void Initialize(int totalCount);
void Reinitialize(int totalCount);

/// <summary>Instantly jump to index (no animation).</summary>
void JumpToIndex(int index);

/// <summary>Animate scrolling to index.</summary>
/// <param name="index">Target data index</param>
/// <param name="duration">Duration in seconds; -1 uses the default</param>
/// <param name="curve">Easing curve; null uses the default</param>
void ScrollToIndex(int index, float duration = -1f, AnimationCurve curve = null);

/// <summary>Get the item at a data index (null when not visible).</summary>
CircularScrollItem GetItemAtDataIndex(int dataIndex);

/// <summary>Refresh all / one visible item.</summary>
void RefreshAllItems();
void RefreshItem(int dataIndex);

/// <summary>Scroll to a target position in pixels, useful for fine-tuning.</summary>
void ScrollToPosition(float position);
```

### Enhanced Controls

```csharp
/// <summary>Activate canvas shading channels; uv1/uv2/uv3 need Canvas retention or rounded corners fail.</summary>
void ImagePro.EnableCanvasShaderChannels();

/// <summary>Sets grayscale; set the material type to Gray first.</summary>
/// <param name="isGray">Whether to apply grayscale</param>
void ImagePro.SetGray(bool isGray);

/// <summary>Replaces the default texture downloader, null restores the default.</summary>
/// <param name="downloader">Custom downloader</param>
void ImagePro.SetTextureDownloader(Func<string, CancellationToken, UniTask<Texture2D>> downloader);

/// <summary>Sets sprite by URL, accepts HTTP addresses and resource paths.</summary>
/// <param name="url">Image URL or resource path</param>
UniTask<Sprite> ImagePro.SetSpriteByUrl(string url);

/// <summary>Sets sprite via atlas name and sprite name.</summary>
/// <param name="uiAtlasName">Atlas name</param>
/// <param name="spriteName">Sprite name</param>
UniTask<Sprite> ImagePro.SetSpriteByAtlas(string uiAtlasName, string spriteName);

/// <summary>Maximum radius, half of the shorter RectTransform side, updated with size.</summary>
float RadarMap.MaxDistance { get; }

/// <summary>Set one vertex percentage (0=inner, 1=outer); out-of-range index is ignored.</summary>
/// <param name="index">Vertex index</param>
/// <param name="value">Percentage, clamped to [0,1]</param>
/// <param name="forceUpdate">Whether to rebuild the mesh immediately</param>
void RadarMap.ChangedInfoByIndex(int index, float value, bool forceUpdate = false);

/// <summary>Mark the mesh dirty to trigger a rebuild.</summary>
void RadarMap.ChangedAndUpdate();

/// <summary>Index changed event / centered element / total element count</summary>
UnityEvent<int> Slideshow.OnIndexChanged { get; }
int Slideshow.CurrentIndex { get; }
int Slideshow.ElementCount { get; }

/// <summary>Moves to the target index relative to the current scroll position.</summary>
/// <param name="ind">Target index</param>
bool Slideshow.MoveToIndex(int ind);

/// <summary>Immediately refresh anchors by current safe area / restore full-screen anchors and offsets.</summary>
void SafeAreaFitter.Apply();
void SafeAreaFitter.Restore();

/// <summary>Resolve a serialized component reference by ScriptName; renaming the GameObject at runtime does not affect binding.</summary>
/// <param name="scriptName">Bound script field name (e.g. "Img_Head")</param>
T UiBinding.Resolve<T>(string scriptName);
```

### Contracts and Enums

```csharp
/// <summary>Contract for all UI views: View / Binding / serial number / Awake / Update / Quit / Bind / Dispose lifecycle</summary>
interface IUiView { RectTransform View { get; } }

/// <summary>UI view type: Cache / BottomPermanent / Page / TopPermanent / Tips / Popup</summary>
enum UIViewType { Cache, BottomPermanent, Page, TopPermanent, Tips, Popup }

/// <summary>Full scroll item contract: cached size + OnCreate / OnShow / OnHide / OnDestroyed lifecycle</summary>
interface IScrollProItem { }

/// <summary>Snap strategy, injected via SetSnapStrategy</summary>
interface ISnapStrategy { }
```

---

## View and Scrolling Semantics

- `OpenView` / `OpenViewOverlay` support 1~5 arguments; refresh runs after enabling and before the entrance animation, so the first frame shows the latest data.
- `CloseViewAndNotify` passes args only when the closed view is at the top of the Page stack, and the target implements `IUiEnable`.
- `ScrollListPro`'s `AppendData` does not trigger FullRebuild, it only updates cumulative positions; `BeginUpdate` / `EndUpdate` rebuild once for batch changes.
- A custom snap strategy injected into `ScrollListPro` takes precedence over the Inspector Snap Alignment; null restores built-in.

## Boundaries and Notes

> Child panels are held by the parent view; opening them independently via `OpenView` is blocked by `UiBinding.IsChild`.

- For `ScrollListPro`, change data via the documented refresh APIs, do not manually rebuild the entire list in `LateUpdate`.
- `ImagePro` grayscale needs the material type set to Gray; uv1/uv2/uv3 need Canvas retention or rounded corners fail.
- `ButtonPro.OnPointerClick` is intentionally empty to stop click bubbling to the parent Selectable; actual logic is in `OnPointerUp`.
- Samples: `Samples~/ScrollProListExample`, `Samples~/CircularScrollListExample`.

[← Wiki 首页](Home.md)

# 输入与事件

Trellis 的输入模型是**事件队列 + 帧首统一路由**：宿主只负责把原始输入塞进队列，不直接改控件状态；
`RunFrame` 开头按到达顺序派发，命中测试、冒泡、焦点、捕获、浮层拦截、快捷键全部由运行时统一处理。
自动化脚本与真实窗口事件走的是**完全相同**的入口。

## 1. 输入 API（宿主 → `UiRuntime`）

| 方法 | 对应原始事件 |
| --- | --- |
| `SetViewport(float logicalW, float logicalH, float pixelRatio = 1f)` | 窗口/视口尺寸（每帧 `RunFrame` 前调用；变化会标脏布局） |
| `SetPointerPosition(float x, float y)` | 鼠标移动（逻辑像素，左上角原点） |
| `SetPointerButton(UiMouseButton button, bool down)` | 左/右/中键按下或抬起（`UiMouseButton.Left/Right/Middle`） |
| `SetPointerWheel(float deltaY, float deltaX = 0f)` | 滚轮（`deltaY > 0` 为向上滚/内容上滚） |
| `SetKey(UiKey key, bool down)` | 按键按下/抬起（`UiKey` 枚举） |
| `AddInputCharacter(string text)` | 文本输入（WM_CHAR；通常一个字符，可多个字符一次粘贴输入） |
| `SetModifiers(bool shift, bool ctrl, bool alt)` | 修饰键当前状态（从窗口事件同步） |
| `ClearInput()` | 清空待派发队列与按键状态（切换场景/关闭窗口时用） |
| `SetClipboard(Func<string> get, Action<string> set)` | 注入剪贴板（`TextField`/`NumericField` 的 Ctrl+C/V/X 使用） |

读状态（回调中与帧结束后都可读）：

```csharp
ui.PointerPosition / PointerDelta / Modifiers
ui.LeftDown / RightDown / MiddleDown
ui.LeftPressed / LeftReleased / RightPressed / ... / MiddlePressed / MiddleReleased   // 本帧边沿
ui.DoubleClick / WheelDelta / LastKey
ui.ShiftDown / CtrlDown / AltDown
ui.Hovered / Focused / Captured / PressedWidget
ui.Cursor / TooltipText / TooltipAnchor
ui.IsEditing / HasBlockingOverlay / HasModal
ui.IsDragging / DragPayload / DragPosition / DropHint
ui.IsKeyDown(UiKey) / WasKeyPressed(UiKey) / IsPointerOver(Widget)
ui.GetClipboard() / SetClipboardText(string)
```

**边沿标志的生命周期**：`RunFrame` 开头清零并按本帧事件置位，**保持到下一帧开始**；`WasKeyPressed` 集合也是如此。
因此在帧结束后（例如自动化脚本或 `RunFrame` 返回后）仍可读取本帧的按压/双击/按键边沿；回调内部读取同样有效。

## 2. 事件对象

```csharp
public sealed class PointerEvent
{
    public UiMouseButton Button;
    public Vector2 Position;        // 抬起时=当前位置；按下时=按下位置；移动时=当前坐标
    public Vector2 PressPosition;   // 按下时的坐标（释放/点击事件里可用于计算位移）
    public Vector2 Delta;           // 移动/释放时的位移
    public UiModifiers Modifiers;   // 本帧修饰键（HasShift / HasCtrl / HasAlt）
    public int ClickCount = 1;      // 左键点击计数（1 单击，2 双击）
    public bool Handled;
    public void Handle() => Handled = true;
}
public sealed class WheelEvent { public Vector2 Position; public float DeltaX, DeltaY; public UiModifiers Modifiers; public bool Handled; }
public sealed class KeyEvent { public UiKey Key; public UiModifiers Modifiers; public bool IsRepeat; public bool Handled; }
public sealed class TextInputEvent { public string Text = ""; public bool Handled; }
```

坐标始终是**逻辑像素的世界坐标**（与 `Widget.Bounds` 同一坐标系）。

## 3. 路由流程（按下 → 释放 → 点击）

### 3.1 命中测试

`Widget.HitTest(point, clip, out hit)` 顺序：

1. 子控件**逆序**（后添加的在最上层）递归命中测试，命中即返回该子控件（会先裁剪到本控件 `ClipChildren` 的 `ContentRect`）。
2. 子控件都未命中时检查自身：`IsVisible && IsHitTestVisible && Bounds.Contains(point) && clip.Contains(point) && HitTestCore(point)`。
3. 命中失败返回 false（继续交给父级的其他分支）。

如果指针有捕获（`Captured != null`），`HitTestAt` 直接返回捕获者（悬停、滚轮、移动都只看捕获者）。

### 3.2 按压目标解析 `ResolvePressTarget`

1. 存在捕获 → 目标 = 捕获控件（无论指针在哪）。
2. 从最顶层 Overlay 向下扫描（跳过 `Passive`）：
   - 指针在浮层内容 `Bounds` 内 → 目标 = 内容树中的命中控件（没有则内容本身）。
   - `Dismissable`：若 `CloseOnOutsidePress`，关闭浮层并**继续向下穿透**（以最新 Overlay 栈重新扫描）；否则丢弃这次按压。
   - `Modal`：若 `CloseOnOutsidePress` 关闭它；**消费**这次按压（不穿透）。
   - `Window`：指针在窗口外 → 继续向下穿透（浮动窗口不阻挡编辑器其它区域）。
3. 都没有则命中根树 `Root`。

### 3.3 左键按下（按下阶段）

- 触发边沿：`LeftPressed = true; LeftDown = true`。
- **焦点迁移**：沿按压目标的父链找第一个 `Focusable && IsEffectivelyEnabled` 的控件，设为 `Focused`（触发旧/新 `OnFocusChanged`）；找不到时若目标为空或不属于任何 Overlay，则清空焦点。在已打开的 `Modal` 浮层内点击不会把焦点移出浮层之外。
- **点击计数**：目标非空、与上一次左键目标相同、距上次不超过 `0.32 s`、且与上次点击位置距离 ≤ 6 px → `ClickCount++`，否则重置为 1。
- 记录 `_pressTarget / _pressButton / _pressPosition / _pressClickCount`。
- 冒泡派发 `OnPointerPressed(e)`（`ClickCount` 为本次计数）。
- 右键按下：先冒泡 `OnPointerPressed(e)`；若未被 `Handle()`，再冒泡 `OnRightClick(e)`（右键菜单通常在这里打开）。

### 3.4 左键释放（抬起阶段）

- 触发边沿：`LeftReleased = true; LeftDown = false`。
- 目标仍然是按下时的 `_pressTarget`（若仍附加在树中）：先冒泡 `OnPointerReleased(e)`。
- 若本次按压与释放都是左键，且指针仍在目标内（有捕获时要求捕获者就是目标且指针在其内）→ 冒泡 `OnClick(e)`。
- 若 `ClickCount == 2` → 设置 `DoubleClick = true`，冒泡 `OnDoubleClick(e)`，并复位 `_clickCount = 0; _lastClickTarget = null`（下一次点击重新从 1 计）。
- 自动解除左键捕获（`if (Captured != null && button == pressButton) Captured = null`），清空按压目标，重新计算悬停。
- 右键释放：冒泡 `OnPointerReleased(e)`；不产生 `OnClick`。

> 双击的"同目标 + 0.32s + 6px"规则可以避免快速点击两个不同的行/按钮被误判为双击；同时由于 `OnClick` 在第二次抬起时也会先触发一次，双击控件通常需要在第一次 `OnClick` 时容忍一次中间状态（参考 `InspectorPanel` 的 `_lastClickId` 模式）。

### 3.5 移动与悬停

- 指针位置更新后先 `UpdateHover`：命中目标变化时触发旧目标 `OnPointerLeave()`、新目标 `OnPointerEnter()`，并重置悬停计时与 Tooltip。
- 有捕获时，移动事件冒泡派发给捕获者（不更新其它控件的悬停）；否则派发给 `Hovered`。
- `PointerEvent.Position` 是当前世界坐标，`Delta` 为相对上次移动的增量；按住拖动时 `Button` 为当前按住的按钮。

### 3.6 滚轮

- `WheelDelta += dy`（本帧累计）。
- 目标 = 捕获者，或指针所在的最顶层非 Passive 浮层内容内的命中控件；若指针在 `Dismissable`/`Modal` 内容之外，滚轮被拦截（不穿透）；否则命中根树。
- 从目标向上冒泡 `OnPointerWheel(e)`；`ScrollView` 在冒泡路径上消费并 `ScrollBy(-DeltaY * LineSize)`。

## 4. 键盘、文本与焦点

### 4.1 按键派发

`KeyDown` 派发顺序：

1. 更新 `_keysDown`、`WasKeyPressed`、`LastKey`；如果是修饰键，自动重算 `Modifiers`。
2. 若正在拖放（`BeginDrag`）且按 `Escape` → `CancelDrag()` 并返回。
3. **Escape 优先关闭浮层**：若存在顶层阻塞浮层或顶层浮层，且其 `CloseOnEscape` 为 true → 关闭它并返回（不会传给焦点控件）。
4. 从 `Focused` 沿父链冒泡 `OnKeyDown(e)`，直到 `e.Handle()`。
5. 否则按注册顺序尝试**快捷键**（见 §4.4）。
6. 否则若是 `Tab`（不带 Ctrl/Alt）→ 移动焦点到下一个（`Shift+Tab` 上一个）可聚焦控件。

`KeyUp` 从 `Focused` 冒泡 `OnKeyUp(e)`；修饰键在释放时更新 `Modifiers`。

### 4.2 文本输入

`AddInputCharacter` 产生的文本事件只派发给 `Focused` 链：`OnTextInput(e)`。`TextField` / `NumericField` 只在聚焦且处于编辑态时处理。

### 4.3 焦点与 Tab 循环

```csharp
ui.Focused;                 // 当前焦点控件
ui.FocusWidget(widget);     // 代码设焦点（widget 必须已附加；null 清空焦点）
ui.FocusFirstIn(root);      // 聚焦 root 子树中第一个可聚焦控件（OverlayOptions.AutoFocus 使用）
widget.Focus(); widget.Blur();
```

- `Focusable = true` 的控件才能获得焦点：内置的 `Checkbox`、`TextField`、`NumericField`、`MenuList`（菜单内部）默认开启；`Button`、`Dropdown` 默认关闭，可按需打开。
- `Tab` 循环范围：存在顶层阻塞浮层时只在其内容内循环，否则在整棵根树内循环；顺序为深度优先（`Children` 顺序）。
- 失焦立即触发 `OnFocusChanged(false)`——`TextField`/`NumericField` 借此提交编辑内容；获得焦点触发 `OnFocusChanged(true)`（文本框进入编辑并重置撤销历史）。
- `Ui.IsEditing` = 焦点链上任意控件 `IsEditing == true`。`TextField` 聚焦时即编辑；`NumericField` 只在键盘输入态为 true。宿主快捷键应检查 `ui.IsEditing` 避免与输入冲突。

### 4.4 快捷键 `AddShortcut`

```csharp
public sealed class ShortcutBinding
{
    public UiKey Key; public UiModifiers Modifiers;
    public Action Handler; public Func<bool> When; public Widget Scope;
}
ShortcutBinding AddShortcut(UiKey key, UiModifiers modifiers, Action handler, Func<bool> when = null, Widget scope = null);
void ClearShortcuts();
```

匹配规则（全部满足才触发）：

1. 焦点控件链没有 `Handle()` 该按键（`TextField` 会处理字符/编辑键，但不会处理 F5 等）。
2. `key` 相同，且当前修饰键（`Shift|Ctrl|Alt`）**精确等于** `modifiers`。
3. 若 `scope != null`，`Focused` 必须是 `scope` 或其子孙（仅在某个面板聚焦时生效）。
4. `when` 为 null 或返回 true。
5. 命中后调用 `handler` 并停止查找（同键后者不会触发）。

示例（编辑器常见写法）：

```csharp
bool Free() => !ui.IsEditing && !ui.HasBlockingOverlay;
bool InScene() => Free() && pointerOverScene;    // pointerOverScene 由你自己的上一帧区域计算

ui.AddShortcut(UiKey.S, UiModifiers.Ctrl, () => Save(ui.ShiftDown), () => !ui.IsEditing && !ui.HasBlockingOverlay);
ui.AddShortcut(UiKey.F5, UiModifiers.None, TogglePlay, Free);
ui.AddShortcut(UiKey.D, UiModifiers.Ctrl, Duplicate, InScene);
ui.AddShortcut(UiKey.Delete, UiModifiers.None, DeleteSelection, InScene);
ui.AddShortcut(UiKey.W, UiModifiers.None, () => Tool = Tool.Move, InScene);
```

> 快捷键在输入阶段触发，此时本帧的绘制（区域表）还没更新。若 `when` 依赖"指针是否在某区域上方"，请使用**上一帧**的矩形/标记（编辑器把渲染帧末得到的矩形存成 `_renderSceneRect/_renderSceneVisible` 就是为此）。

## 5. Tooltip 与光标

- 任意 `Widget` 设置 `Tooltip = "..."`；悬停计时达到 **0.35 s** 后在指针右下显示（自动夹取在视口内），支持多行（`\n`）。沿 `Hovered` 父链取第一个非空 Tooltip。
- 以下情况不显示并重置计时：有指针捕获、任意鼠标键按下、存在阻塞浮层、扩展等待（`Ui.HasBlockingOverlay`）。
- Tooltip 绘制在世界层最上方，并发布区域 `"tooltip"`；文本可通过 `Ui.TooltipText` 读取。
- 光标形状取 `Hovered.Cursor`（`UiCursor`）；例如自定义可点击控件设 `Cursor = UiCursor.Hand`，数值拖拽控件设 `UiCursor.SizeWE`。

## 6. 拖放（Drag & Drop）

```csharp
public interface IDropTarget
{
    bool CanDrop(object payload);
    void DragOver(object payload, Vector2 position, out string hint);
    void DragLeave(object payload);
    void Drop(object payload, Vector2 position);
}
```

运行时 API：

```csharp
ui.BeginDrag(object payload, Widget source = null, Action<UiPainter, Vector2> ghost = null);
ui.CancelDrag();
ui.IsDragging / DragPayload / DragPosition / DropHint
```

工作流程：

1. 在拖拽源（例如列表行）的 `OnPointerMove` 中，按住左键移动超过阈值后调用 `ui.BeginDrag(item, this, (p, pos) => DrawGhost(p, pos))` 并 `CapturePointer()`。
2. 之后移动事件仍派发给捕获者，但运行时**不再派发悬停**；`UpdateDragTarget` 用 `HitTestAt(DragPosition)` 沿父链寻找第一个实现 `IDropTarget` 且 `CanDrop(payload)` 为 true 的控件，并调用其 `DragOver`，把 `hint` 存到 `ui.DropHint`（供 ghost 或状态栏显示）。
3. 左键释放时：若存在放置目标且 `CanDrop` → 调用 `Drop(payload, position)`（**不会**触发 `OnClick`）；否则丢弃。右键释放或按 `Escape` 取消。
4. 拖拽期间 `ui.IsDragging == true`，可在 `OnPaint` 里绘制插入指示线/高亮；`ghost` 回调在 `PaintAll` 最后（浮层之上、Tooltip 之下）以 0.85 透明度绘制。

```csharp
// 放置目标
public sealed class DropZone : Widget, IDropTarget
{
    public bool CanDrop(object payload) => payload is AssetItem;
    public void DragOver(object payload, Vector2 pos, out string hint) { hint = $"Drop {((AssetItem)payload).Name} here"; }
    public void DragLeave(object payload) { }
    public void Drop(object payload, Vector2 pos) { AddAsset((AssetItem)payload, pos); }
}
```

## 7. 事件冒泡模式速记

```csharp
public override void OnPointerPressed(PointerEvent e)
{
    if (e.Button != UiMouseButton.Left) return;    // 只处理关心的按钮（不 Handle 会继续冒泡）
    if (!IsEnabled) return;
    // ... 开始交互，必要时 CapturePointer()
    e.Handle();                                    // 已处理：不再向上冒泡
}
```

- 不想让父面板也响应时，一定要 `e.Handle()`；否则父面板的 `OnClick`（如"点空白清除选择"）也会被触发。
- 对右击：如果你在 `OnPointerPressed` 中已经处理右键并 `Handle()`，`OnRightClick` 不会再触发；否则运行时会在未处理时派发 `OnRightClick`。
- 浮层内容中的事件只在其子树内冒泡，不会冒到根树。

---

[← 样式与主题](Styling-and-Theming.md) · [Wiki 首页](Home.md) · [浮层与对话框 →](Overlays-and-Dialogs.md)

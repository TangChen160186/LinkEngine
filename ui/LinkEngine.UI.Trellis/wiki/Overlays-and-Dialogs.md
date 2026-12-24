[← Wiki 首页](Home.md)

# 浮层与对话框

Trellis 没有"每帧声明 Backdrop"的即时模式弹层。所有浮层——菜单、下拉列表、右键菜单、对话框、浮动窗口、提示条、拖拽引导——
都由 `OverlayService` 统一管理：打开即进入持久栈，关闭即从栈移除；定位、翻转、夹取、遮罩、焦点恢复、Esc 关闭都在这里统一处理。

```csharp
ui.Overlay.Show(content, options);      // 返回 OverlayHandle
```

## 1. 浮层的四种语义（`OverlayKind`）

| 类型 | 指针阻挡 | 外部按压 | 典型用途 |
| --- | --- | --- | --- |
| `Dismissable` | 是（`HasBlocking` 为 true；绘制在最上层） | 若 `CloseOnOutsidePress`：关闭该浮层并**穿透**到下层控件/浮层；否则丢弃按压 | 下拉列表、菜单、右键菜单、选择器、输入弹窗 |
| `Modal` | 是（消费外部按压，禁止点击下层） | 若 `CloseOnOutsidePress` 关闭；无论是否关闭都**消费**这次按压；`CloseOnEscape` 可关 | 确认/警告对话框、需要阻断交互的弹窗 |
| `Passive` | 否（跳过命中测试） | 不影响 | 拖拽 ghost、停靠引导、提示横幅等纯装饰层 |
| `Window` | 仅在自身 `Bounds` 内阻挡 | 外部按压**直接穿透**下层（保持窗口打开） | 浮动面板窗口、工具面板 |

`HasBlocking` = 栈中存在任意 `Dismissable` 或 `Modal`；`HasModal` = 存在 `Modal`；`TopBlocking` = 最顶层阻塞浮层；`Top` = 栈顶浮层（含 `Passive`/`Window`）。
绘制顺序按入栈顺序（后打开的在上层）；`PaintAll` 顺序：根树 → 每个浮层（可选 `Dim` 遮罩然后内容）→ 拖拽 ghost → Tooltip。

## 2. `OverlayOptions` 全字段

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `Kind` | `Dismissable` | 见上表 |
| `Anchor` | `null` | 跟随某个控件：使用其 `Bounds` 作为锚点；控件脱离树时若 `CloseOnAnchorDetached` 则自动关闭 |
| `AnchorRect` | `null` | 直接指定锚点矩形（世界坐标）；与 `Anchor` 同时存在时优先 `AnchorRect` |
| `AtPointer` | `false` | 以当前 `ui.PointerPosition` 为零尺寸锚点（右键菜单） |
| `Gap` | `4` | 内容与锚点之间的间距 |
| `Flip` | `true` | 下方放不下时翻到锚点上方 |
| `ClampToViewport` | `true` | 水平/垂直夹取到视口内（留 4px 边距） |
| `MatchAnchorWidth` | `false` | 内容宽度至少与锚点宽度一致（下拉列表对齐控件宽度） |
| `Centered` | `false`（无锚点时自动为 true） | 窗口中/内容居中（`Centered` 时忽略锚点；`Passive`/`Window` 不会自动居中） |
| `MaxHeight` | `0` | 与视口可用高度取小，限制内容最大高度；配合内部 `ScrollView` 做可滚动弹层 |
| `Dim` | `0` | 在浮层内容之下绘制全屏黑色遮罩的透明度（对话框常用 `0.35`） |
| `CloseOnOutsidePress` | `true` | 外部按压时是否关闭（`Modal` 仍会消费按压） |
| `CloseOnEscape` | `true` | `Esc` 是否关闭（`Esc` 先于焦点控件处理，见 [输入与事件 §4.1](Input-and-Events.md)） |
| `CloseOnAnchorDetached` | `true` | `Anchor` 控件脱离树时自动关闭 |
| `AutoFocus` | `false` | 打开后自动聚焦内容中第一个可聚焦控件（`FocusFirstIn`）；关闭时恢复打开前的焦点（若焦点仍在浮层内或为空） |
| `ExplicitRect` | `null` | 直接指定世界坐标矩形（**完全绕过锚点/翻转/夹取**；浮动窗口、引导层、文件对话框式卡片用） |
| `Closed` | `null` | 关闭后回调（无论由谁关闭）；异常被吞掉，不会破坏关闭流程 |

### 2.1 定位公式（无 `ExplicitRect` 时）

```text
anchored = !Centered && (AnchorRect 有效 || Anchor != null)
锚点 = AnchorRect ?? (Anchor?.Bounds) ?? (AtPointer ? (pointer, 0×0) : 空)
内容先 Measure(Loose(Width - 8, MaxHeight>0 ? min(H - 8, MaxHeight) : H - 8)) 得 (w, h)
若 MatchAnchorWidth 且锚点宽 > 0：w = max(w, min(锚点宽, 可用宽))，再按紧约束重测
if Centered: x = round((W - w) / 2), y = round((H - h) / 2)
else:
    x = 锚点.X
    y = 锚点.Bottom + Gap
    if Flip && y + h > H - 4 && 锚点.Y - Gap - h >= 4: y = 锚点.Y - Gap - h
    if ClampToViewport: x = clamp(x, 4, W - w - 4); y = clamp(y, 4, H - h - 4)
```

快捷规则：

- `Show(content)` 不给任何锚点/位置时，非 `Passive`/`Window` 浮层自动**居中**。
- `AtPointer = true` 时自动把 `AnchorRect` 设为当前指针位置。
- 要让弹层"贴在某控件下方并与其等宽"：`Anchor = widget, Gap = 2, Flip = true, MatchAnchorWidth = true`（`Dropdown` 就是这么做的）。
- 想让弹层完全由自己控制位置（例如拖动中的浮动窗口）：用 `ExplicitRect`，更新时修改 `options.ExplicitRect` 并 `ui.InvalidateLayout()`。

## 3. `OverlayService` 与 `OverlayHandle`

```csharp
public sealed class OverlayHandle
{
    public Widget Content { get; }
    public OverlayOptions Options { get; }
    public bool IsOpen { get; }
    public void Close();
}

public sealed class OverlayService
{
    public IReadOnlyList<OverlayHandle> Entries { get; }
    public int Count { get; }
    public bool HasBlocking { get; }      // 存在 Dismissable 或 Modal
    public bool HasModal { get; }
    public OverlayHandle TopBlocking { get; }
    public OverlayHandle Top { get; }
    public OverlayHandle Show(Widget content, OverlayOptions options = null);
    public OverlayHandle HandleFor(Widget content);
    public void CloseTop();
    public void CloseAll();
    public void CloseAllOfKind(OverlayKind kind);
    public void CloseFor(Widget content); // 关闭内容为 content 或其祖先的浮层（含嵌套子浮层）
}
```

行为细节：

- 传入的 `content` 会从原父级移除并 `SetRuntime(ui)`；关闭时 `SetRuntime(null)`（触发内容的 `OnDetached`）并调用 `Closed`。
- `AutoFocus`：打开时聚焦内容中第一个可聚焦控件；关闭时若当前焦点在浮层内（或为空）则恢复到打开前的焦点控件。
- 关闭一个浮层会把它的**嵌套子浮层**留下——子浮层通常由父浮层自己的逻辑关闭（例如设置弹窗里打开下拉列表，选完后由回调 `Close()`），或在父浮层 `Closed` 里调用 `CloseFor`。
- `RemoveDetachedAnchored` 在每帧 Layout 之前清理锚点已脱离的浮层（`CloseOnAnchorDetached`）。
- 浮层**不会**被 `Root.Clear()` 影响；切换场景/页面时用 `CloseAll()` 清理。

## 4. 菜单 `MenuPopup`

### 4.1 数据模型

```csharp
public sealed class MenuItemModel
{
    public string Text = "";
    public string Icon;        // UiIconRegistry 图标名
    public string Shortcut;    // 右侧快捷键文本（仅展示）
    public Action Action;      // 点击（或 Enter）执行
    public bool Separator;     // 分隔线（不消耗编号）
    public bool Enabled = true;
    public Func<bool> Checked; // 返回 true 时左侧显示勾选标记
    public string Name;        // 显式自动化区域名（覆盖 prefix + index）
    public static MenuItemModel Sep();
    public MenuItemModel(string text, Action action = null);
}
```

### 4.2 打开方式

```csharp
public static class MenuPopup
{
    // 锚定矩形（下方/翻转），菜单项区域 "menuitem.0"、"menuitem.1"…（分隔线不编号）
    public static OverlayHandle Show(UiRuntime ui, UiRect anchorRect, IEnumerable<MenuItemModel> items,
        float width = 236f, string itemNamePrefix = "menuitem.", bool flip = false, float gap = 0f);

    // 当前指针位置（右键菜单），prefix 默认 "menuitem."
    public static OverlayHandle ShowAtPointer(UiRuntime ui, IEnumerable<MenuItemModel> items,
        float width = 220f, string itemNamePrefix = "menuitem.");
}
```

- 菜单内容 `MenuList : Widget`（`Focusable = true`，`Name = "popup.root"`），弹层为 `Dismissable` + `AutoFocus` + `ClampToViewport`；`Closed` 时若焦点在菜单上会清空焦点。
- 键盘：聚焦后 `Up/Down` 在可用项间移动、`Enter` 执行；`Esc` 关闭；鼠标悬停高亮。
- 点击可用项时菜单关闭并执行 `Action`；禁用项忽略点击。**区域发布**：`item.Name` 非空用它，否则 `prefix + 序号`（只对非分隔项递增）。
- 嵌套子菜单：在 `Action` 里再打开一个菜单（`Show`/`ShowAtPointer`）即可；父菜单会先关闭。

```csharp
// 右键上下文菜单
OpenRowMenu(Vector2 pointer, GameObject go)
{
    MenuPopup.ShowAtPointer(ui, new List<MenuItemModel>
    {
        new("Rename", () => BeginRename(go)) { Icon = "script", Shortcut = "F2" },
        new("Duplicate", () => Duplicate(go)) { Icon = "duplicate", Shortcut = "Ctrl+D" },
        MenuItemModel.Sep(),
        new("Delete", () => Delete(go)) { Icon = "trash", Shortcut = "Del" },
    }, 244f);
}

// 顶部菜单栏：锚定在标题下方
var handle = MenuPopup.Show(ui, new UiRect(titleRect.X, titleRect.Bottom, titleRect.W, 26f), items, 260f);
```

### 4.3 可勾选项 / 动态状态

`Checked = () => selection.Count > 0` 每次绘制时求值；`Enabled` 在构造菜单时一次性决定（需要动态启用请在每次打开时构建 items）。

## 5. 对话框 `Dialogs`

```csharp
// 确认框：Modal + Centered + Dim 0.35 + Esc/外部点击取消
public static OverlayHandle Confirm(UiRuntime ui, string title, string message,
    string confirmText, string cancelText, Action onConfirm, Action onCancel = null,
    float width = 400f, string confirmName = "dialog.confirm", string cancelName = "dialog.cancel");

// 提示框：单个 OK 按钮（区域 "dialog.ok"）
public static OverlayHandle Alert(UiRuntime ui, string title, string message,
    string okText = "OK", float width = 400f, Action onClose = null);
```

- `Confirm` 的按钮顺序：取消在左（`cancelName`），确认在右（`confirmName`，`ButtonVariant.Primary`）；点击确认后先关闭浮层再调用 `onConfirm`；按 `Esc`/点击外部/点击取消不会二次触发 `onConfirm`，只触发 `onCancel`（通过 `Closed` 回调保证取消路径只触发一次）。
- `Alert` 点击 OK 或关闭后调用 `onClose`。
- 按钮自动 `Focusable = true` 并随所属对话框的自定义 Tab 顺序排列（`DialogPanel` 负责布局与初始焦点）。
- 需要自定义按钮/表单的模态对话框时，直接用 `DialogPanel` + `AddButton` 再 `Overlay.Show(panel, new OverlayOptions { Kind = Modal, Centered = true, Dim = 0.35f, CloseOnEscape = true, AutoFocus = true })`。
- **自动化**：对话框内容 `Name = "dialog.panel"`；按钮区域由 `confirmName`/`cancelName`/`ok` 指定；三个断言状态：`ui.HasModal`、`ui.HasBlockingOverlay`、`TryGetRect("dialog.confirm")`。

```csharp
Dialogs.Confirm(ui, "Delete asset?",
    $"“{name}” will be removed. This cannot be undone.",
    "Delete", "Cancel",
    onConfirm: () => DeleteAsset(item),
    onCancel: () => { /* 可选 */ });
```

## 6. 常见弹层模式

### 6.1 自定义弹出卡片（重命名 / 选择器 / 设置浮窗）

```csharp
public sealed class RenamePopup : FreePanel
{
    public const float W = 320f, H = 112f;
    private readonly TextField _field;
    private readonly Button _ok;

    public RenamePopup(string initial, Action<string> commit)
    {
        Name = "rename.popup";
        _field = new TextField { Name = "rename.field", Text = initial };
        _ok = new Button("Rename", () =>
        {
            Ui.Overlay.HandleFor(this)?.Close();   // 关闭自己所在的浮层
            commit(_field.Text);
        }, ButtonVariant.Primary) { Name = "rename.ok" };
        AddRange(_field, _ok);
        Place(_field, 12f, 14f, W - 24f, 28f);      // 槽位（局部坐标）
        Place(_ok, W - 100f, H - 40f, 88f, 28f);
    }

    protected override Vector2 MeasureCore(BoxConstraints c) => new(W, H);

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui?.Theme ?? UiTheme.Graphite();
        p.Shadow(new UiRect(Bounds.X, Bounds.Y + 3f, Bounds.W, Bounds.H), t.CornerRadius + 1f, 16f, 0.5f);
        p.FillRect(Bounds, t.PopupBg, t.CornerRadius + 1f);
        p.StrokeRect(Bounds, t.BorderStrong, 1f, t.CornerRadius + 1f);
    }
}

// 打开：锚定到字段下方，自动聚焦第一个可聚焦控件（这里是 TextField）
var handle = ui.Overlay.Show(new RenamePopup(currentName, CommitRename), new OverlayOptions
{
    Kind = OverlayKind.Dismissable, AnchorRect = fieldRect, Gap = 4f, AutoFocus = true,
});
```

要点：

- 继承 `FreePanel`：重写 `MeasureCore` 返回固定尺寸，构造时用 `Place` 设置子控件槽位，`FreePanel.ArrangeCore` 会自动测量/排列它们；`OnPaint` 自绘卡片背景与阴影（不要调用 `base.OnPaint` 以免重复填充）。
- `AutoFocus = true` 时第一个可聚焦控件（`TextField`）自动获得焦点，可直接输入。
- 在内容里调用 `Ui.Overlay.HandleFor(this)?.Close()` 关闭自身（`MenuList` 的内部做法），或把 `handle` 存到字段里调用 `Close()`。

### 6.2 可滚动长列表弹层

```csharp
var list = new StackPanel { Spacing = 2f };
foreach (var a in assets) list.Add(new Button(a.Name, () => Pick(a)) { Variant = ButtonVariant.Flat, HAlign = UiAlign.Stretch });
var scroll = new ScrollView(list) { Name = "picker.list" };
ui.Overlay.Show(scroll, new OverlayOptions
{
    Kind = OverlayKind.Dismissable, Anchor = targetWidget, Gap = 2f, Flip = true,
    MatchAnchorWidth = true, MaxHeight = 280f, AutoFocus = true,
});
```

`MaxHeight` 会限制 `ScrollView` 的整体高度（`ScrollView` 测量时取 `min(内容高, 可用 MaxHeight)`），超出部分由滚轮滚动。

### 6.3 浮动窗口（非阻塞）

```csharp
var win = new MyToolWindow();  // 任何 Widget：自设 Background/Border
var handle = ui.Overlay.Show(win, new OverlayOptions
{
    Kind = OverlayKind.Window,
    ExplicitRect = new UiRect(300, 160, 420, 300),
    CloseOnAnchorDetached = false, Flip = false, ClampToViewport = false,
});
```

`Window` 浮层在自身范围内接收输入，外部点击直接落到下层编辑器；窗口内的控件负责拖动/关闭（见 [Dock 工作区](Dock-Workspace.md) 的 `DockFloatingWidget`）。

### 6.4 被动提示条（不拦截输入）

```csharp
var toast = new Label("Saved") { Background = theme.Success, TextColor = theme.InkOn(theme.Success), Padding = new UiEdges(12, 6, 12, 6) };
ui.Overlay.Show(toast, new OverlayOptions
{
    Kind = OverlayKind.Passive,
    AnchorRect = new UiRect((ui.Width - 120) / 2f, 18, 0, 0),   // 手工定位
    CloseOnOutsidePress = false, CloseOnEscape = false,
});
```

### 6.5 嵌套弹层：设置弹窗里的 Dropdown

`Dropdown` 在设置弹窗内部打开时，下拉弹层是叠在设置弹窗之上的另一个 `Dismissable` 浮层。选择某个选项后 `Dropdown` 会先回调 `Changed`/绑定 set，再关闭自己的弹层——你可以在回调里关闭父弹窗：

```csharp
targetDrop.Changed = i => { _target = names[i]; _settingsHandle?.Close(); };
```

关闭父弹窗时建议同时关闭它的子弹层：`ui.Overlay.CloseFor(parentContent)`（关闭以 parentContent 为内容或其祖先的浮层）。

## 7. 自动化相关

| 区域 / 状态 | 说明 |
| --- | --- |
| `popup.root` | `MenuPopup` 的 `MenuList` 层级根（`Name = "popup.root"`）；测试可点击其内部的某行位置或直接用 `menuitem.N` |
| `menuitem.N` | 菜单第 N 个非分隔项（或 `MenuItemModel.Name`） |
| `<Dropdown Name>.item.N` | 下拉选项第 N 行（`Dropdown` 自动发布） |
| `dialog.confirm` / `dialog.cancel` / `dialog.ok` | `Dialogs.Confirm/Alert` 的按钮 |
| `ui.HasBlockingOverlay` / `ui.HasModal` / `ui.Overlay.Count` | 浮层状态断言 |
| `ui.Overlay.Top` / `TopBlocking` / `HandleFor(content)` | 浮层栈查询 |
| `ui.Overlay.CloseAll()` | 测试夹具清理 |

## 8. 注意事项

1. **输入早于绘制**：在按钮事件里打开的浮层会在同一帧完成布局与绘制；不存在"打开后立刻被本帧按压关闭"的问题，无需延迟一帧。
2. **不要让浮层内容成为其他父级的子控件**：`Show` 会把它从原父级移除；关闭后需要自行重新挂载（如果还想复用它）。
3. **`Dismissable` 外部按压会穿透**：点击菜单外的一个按钮会"先关菜单再点到按钮"。若不希望穿透（例如模态/选择器），使用 `Modal`；`Window` 本身就是设计为可穿透。
4. **`Modal` 会消费外部按压**：点击遮罩不会触发下层，只会按 `CloseOnOutsidePress` 关闭弹窗（`Dialogs` 默认关闭并视为取消）。
5. **`ExplicitRect` 不做夹取/翻转**：窗口大小或位置变化时需要自己更新 `options.ExplicitRect` 并 `ui.InvalidateLayout()`（浮动窗口拖动就是这样做的）。
6. **焦点恢复**：`AutoFocus` 浮层关闭时会尽量把焦点还给打开前的控件；如果该控件已经脱离树则清空焦点。
7. **`Closed` 回调里不要抛出异常**：运行时捕获并吞掉，但会掩盖你的 bug。

---

[← 输入与事件](Input-and-Events.md) · [Wiki 首页](Home.md) · [文本、字体与图标 →](Text-Fonts-Icons.md)

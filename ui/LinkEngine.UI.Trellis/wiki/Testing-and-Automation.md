[← Wiki 首页](Home.md)

# 测试与自动化

Trellis 从设计起就把**可自动化**当作一等需求：所有交互控件与自绘区域都有稳定的查询方式，输入走统一事件队列，
因此可以完全无窗口、确定性地驱动整棵 UI 树做回归测试。框架自带 134 项断言（`ui/LinkEngine.UI.Trellis.Tests`），
使用它的编辑器另有 259 项交互回归（`--ui-test`）。

## 1. 定位目标：`Name` 与 `PublishRegion`

```csharp
public FoundElement Find(string name);
public bool TryGetRect(string name, out UiRect rect);
public void PublishRegion(string name, UiRect rect);   // UiRuntime / Widget 上都有
```

`UiRuntime.Find(name)` 解析顺序：

1. 从**最顶层 Overlay 到最底层 Overlay**，在各自内容树中按 `Widget.Name` 深度优先查找（跳过 `IsVisible == false` 的控件，以及不可见父级的子树）；找到返回该控件 `Bounds`（`FoundElement.Widget` 非空）。
2. 在根树 `Root` 中按 `Name` 查找。
3. 在**本帧发布的区域表**中查找 `PublishRegion` 记录的矩形（`FoundElement.Widget` 为 null）。
4. 都没有 → `Found = false`。

```csharp
public sealed class FoundElement
{
    public bool Found;
    public UiRect Bounds;
    public Vector2 Center => Bounds.Center;
    public Widget Widget;
    public bool Contains(Vector2 p);
}
```

区域表的生命周期：每帧 `RunFrame` 开头清空 `_frameRegions`，绘制阶段控件 `OnPaint` 里的 `PublishRegion` 写入其中，
帧末整体替换持久表 `_regions`。因此：

- **可见才可查**：隐藏的控件（`IsVisible = false`）、不在树中的标签页、关闭的浮层、滚动出裁剪区但控件仍在树中的 Named 控件（仍能查到，因为它在树里）——语义不同，写测试时注意。
- 自绘区域（列表行、关键帧、Gizmo 手柄、自定义画布）必须在 `OnPaint` 中每帧发布；不再绘制时自然消失。
- 同帧 `Find` 得到的是**上一帧**的布局结果（输入在布局前派发）；在帧末脚本/`RunFrame` 返回后查询最准确。

### 自动发布的区域名

| 区域 | 来源 | 说明 |
| --- | --- | --- |
| `<Widget.Name>` | 任意设置了 `Name` 的控件 | 例如 `TextField { Name = "search" }` |
| `<Dropdown Name>.item.<i>` | `Dropdown` 弹出的选项列表 | 行区域（逻辑坐标），`DropdownPopup` 的 `Name = "<Name>.popup"` |
| `popup.root` | `MenuPopup.Show/ShowAtPointer` 的 `MenuList` | 菜单弹层内容根 |
| `menuitem.<n>` / `MenuItemModel.Name` | `MenuList` 每行 | 序号只对非分隔项递增；显式 `Name` 优先 |
| `tooltip` | 运行时的 Tooltip 绘制 | 悬停提示矩形（文本见 `Ui.TooltipText`） |
| `dialog.panel` / `dialog.confirm` / `dialog.cancel` / `dialog.ok` | `Dialogs` | 对话框根与按钮（可传自定义名称） |
| `dock.<leaf>` / `dock.tabs.<leaf>` / `dock.<leaf>.content` | `DockWorkspace` | 停靠区、标签栏、内容区 |
| `tab.<panelId>` / `dock.splitter.<splitId>.<i>` | `DockWorkspace` | 标签页、分割条 |
| `window.<panelId>` / `.title` / `.dock` / `.close` / `.content` | 浮动窗口 | 根、标题拖动区、停靠/关闭按钮、内容区 |
| `dock.menu.float` / `dock.menu.close` | 标签右键菜单 | 浮动/关闭菜单项 |
| `dock.drop.center/left/right/top/bottom` / `dock.drop.outline` / `dock.guide` | 停靠引导浮层 | 拖动窗口/标签时出现，可据此定位投放点 |

## 2. 无窗口测试宿主

`UiRuntime` 不依赖任何图形设备。给一个确定性的 `IFontProvider`，就可以在控制台/单元测试里逐帧驱动：

```csharp
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

public sealed class Host
{
    public readonly UiRuntime Ui;
    public string Clipboard = "";

    public Host(UiTheme theme = null, float width = 800, float height = 600)
    {
        Ui = new UiRuntime(new StubFonts(), theme ?? UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
        Ui.SetViewport(width, height, 1f);
        Ui.SetClipboard(() => Clipboard, s => Clipboard = s);
    }

    public void Frame(float dt = 1f / 60f) => Ui.RunFrame(dt);
    public void Move(float x, float y) { Ui.SetPointerPosition(x, y); Frame(); }
    public void MoveTo(Widget w) { var c = w.Bounds.Center; Move(c.X, c.Y); }
    public void Press(float x, float y, UiMouseButton b = UiMouseButton.Left) { Ui.SetPointerPosition(x, y); Ui.SetPointerButton(b, true); Frame(); }
    public void Release(float x, float y, UiMouseButton b = UiMouseButton.Left) { Ui.SetPointerPosition(x, y); Ui.SetPointerButton(b, false); Frame(); }

    public void Click(float x, float y)
    {
        Ui.SetPointerPosition(x, y); Frame();
        Ui.SetPointerButton(UiMouseButton.Left, true); Frame();
        Ui.SetPointerButton(UiMouseButton.Left, false); Frame();
    }
    public void ClickWidget(Widget w) { var c = w.Bounds.Center; Click(c.X, c.Y); }
    public void RightClickWidget(Widget w)
    {
        var c = w.Bounds.Center;
        Ui.SetPointerPosition(c.X, c.Y); Frame();
        Ui.SetPointerButton(UiMouseButton.Right, true); Frame();
        Ui.SetPointerButton(UiMouseButton.Right, false); Frame();
    }
    public void Key(UiKey key, bool shift = false, bool ctrl = false, bool alt = false)
    {
        Ui.SetModifiers(shift, ctrl, alt);
        Ui.SetKey(key, true); Frame();
        Ui.SetKey(key, false); Frame();
        Ui.SetModifiers(false, false, false);
    }
    public void Type(string text) { Ui.AddInputCharacter(text); Frame(); }
    public void Wheel(float dy) { Ui.SetPointerWheel(dy); Frame(); }

    public bool Has(string name) => Ui.Find(name).Found;
    public UiRect Rect(string name) => Ui.Find(name).Bounds;
}
```

`StubFonts` / `StubFont` 的最小实现见 [`ui/LinkEngine.UI.Trellis.Tests/TestKit.cs`](../../LinkEngine.UI.Trellis.Tests/TestKit.cs)（每字符固定宽度 `size * 0.55`，行高 `ceil(size * 1.3)`，没有位图字形，`AtlasTexture = 0`）。这套 `Host` 与 `TestKit.cs` 完全一致，可直接复制到你的测试工程。

> **第一帧注意**：控件在第一次 `LayoutAll` 前 `Bounds` 为 0，因此注入点击前先 `Frame()` 一次完成布局（`Host` 的 `Click` 会先发一次指针移动帧，通常已足够；直接注入按键/按钮时注意顺序）。

## 3. 编写测试：推荐结构

```csharp
public static class MyTests
{
    public static void Run()
    {
        var h = new Host(width: 900, height: 600);

        // ---- 构建被测 UI
        int clicks = 0;
        var panel = new StackPanel { Padding = 16f, Spacing = 8f };
        var btn = new Button("Save", () => clicks++) { Name = "save", Width = 90, Height = 30 };
        var field = new TextField { Name = "name", Width = 200, Height = 30 };
        var result = new Label("") { Name = "result" };
        result.BindText(() => "Hello " + field.Text);
        panel.Add(btn); panel.Add(field); panel.Add(result);
        h.Ui.Root.Add(panel);
        h.Frame();

        // ---- 断言示例 1：区域定位 + 点击
        Test.Check("button.has-region", h.Has("save"));
        h.ClickWidget(btn);
        Test.Check("button.click-fires-once", clicks == 1);

        // ---- 断言示例 2：焦点、输入与绑定
        h.ClickWidget(field);
        Test.Check("field.focused-enters-edit", h.Ui.Focused == field && h.Ui.IsEditing);
        h.Type("Trellis");
        Test.Check("label.text-updates-through-binding", result.Text == "Hello Trellis");
        h.Key(UiKey.Enter);
        Test.Check("enter-commits-and-blurs", !h.Ui.IsEditing && field.Text == "Trellis");

        // ---- 断言示例 3：浮层
        MenuPopup.Show(h.Ui, h.Rect("save"), new[]
        {
            new MenuItemModel("Duplicate", () => clicks += 10) { Name = "menu.dup" },
            MenuItemModel.Sep(),
            new MenuItemModel("Delete", () => clicks += 100),
        }, 200f);
        h.Frame();
        Test.Check("menu.open", h.Ui.HasBlockingOverlay && h.Has("menu.dup") && h.Has("menuitem.1"));
        h.Click(h.Rect("menuitem.1").Center.X, h.Rect("menuitem.1").Center.Y);
        Test.Check("menu.item-click-closes-and-runs", !h.Ui.HasBlockingOverlay && clicks == 101);
    }
}
```

`LinkEngine.UI.Trellis.Tests/Program.cs` 只做分发与汇总：

```csharp
CoreTests.Run();
DockTests.Run();
Console.WriteLine($"RESULT: {(Test.Failed == 0 ? "PASS" : "FAIL")} ({Test.Passed} checks, {Test.Failed} failed)");
return Test.Failed == 0 ? 0 : 1;
```

`Test.Check(name, ok)` 是极简断言（失败打印 `XXX FAIL: name` 并计数）；`Test.Section(name)` 输出分组标题。你可以换成 xUnit/NUnit/MSTest，只需要保留 `Host` 即可。

## 4. 测试模式与技巧

### 4.1 每帧只做一件事

`Host` 的每个方法都会推进一帧；`Press` 与 `Release` 分属两帧，模拟真实鼠标路径并验证"同帧按下抬起（快速点击）"之外的常态。
如果要测试同帧按下+抬起：

```csharp
h.Ui.SetPointerPosition(x, y);
h.Ui.SetPointerButton(UiMouseButton.Left, true);
h.Ui.SetPointerButton(UiMouseButton.Left, false);
h.Frame();                       // 同一批次里 down 后 up：OnClick 应触发一次
```

### 4.2 双击

双击需要同一目标、0.32s 内且位移 ≤ 6px；`Host.Click` 三次帧间隔约 `3 × 1/60 = 0.05s`，因此连续两次 `ClickWidget` 会触发双击（第二次产生 `OnDoubleClick`）。想只触发两次单击请先推进足够帧数：

```csharp
h.ClickWidget(w);
for (int i = 0; i < 24; i++) h.Frame();   // 推进 > 0.4s，离开双击窗口
h.ClickWidget(w);                        // 两次独立单击
// 或
h.ClickWidget(w); h.ClickWidget(w);   // 第二次触发 OnDoubleClick（并复位计数）
```

### 4.3 拖动（CapturePointer）

```csharp
h.Press(x0, y0);
for (int i = 1; i <= 6; i++) { h.Ui.SetPointerPosition(x0 + 10 * i, y0); h.Frame(); }
h.Release(x0 + 60, y0);
```

拖动期间捕获者独占移动事件；检查最终值/回调次数/布局变化即可。

### 4.4 测试浮层与嵌套浮层

- 浮层内容打开后，用 `Find("popup.root")` 或显式 `Name` 定位；点击外部区域即 `Dismissable` 关闭并穿透（点击菜单栏关闭菜单、或第二次点击同一字段触发双击逻辑）。
- `Escape`：先关闭最顶层 `CloseOnEscape` 浮层（`Host.Key(UiKey.Escape)`）。
- 状态断言：`h.Ui.HasBlockingOverlay`、`h.Ui.HasModal`、`h.Ui.Overlay.Count`、`h.Ui.Overlay.Top`。
- 嵌套浮层（设置窗里的 Dropdown）：先点击 `anim_target` 打开下拉 → 断言 `HasBlockingOverlay && Has("anim_target.item.0")` → 点击选项 → 断言 `!HasBlockingOverlay` 且值已更新。

### 4.5 键盘与快捷键

```csharp
h.Ui.AddShortcut(UiKey.S, UiModifiers.Ctrl, () => saved = true, () => !h.Ui.IsEditing && !h.Ui.HasBlockingOverlay);
h.Key(UiKey.S, ctrl: true);
Test.Check("shortcut.ctrl-s", saved);
// 编辑中快捷键被跳过：
h.ClickWidget(field); h.Key(UiKey.S, ctrl: true);
Test.Check("shortcut.suppressed-while-editing", saved == true /* 未再次触发）*/);
```

### 4.6 绑定测试

绑定是拉取式的：改模型 → `Frame()` → 控件属性应更新；用户交互 → 回调/set 应立即更新模型：

```csharp
var model = new Model { Volume = 0.5f };
var slider = new Slider("Vol", model.Volume, 0f, 1f) { Name = "vol" };
slider.BindValue(() => model.Volume, v => model.Volume = v);
h.Frame();
model.Volume = 0.8f; h.Frame();
Test.Check("binding.pulls-model", MathF.Abs(slider.Value - 0.8f) < 1e-4f);
```

### 4.7 自绘控件的区域测试

自定义画布在 `OnPaint` 中 `PublishRegion("key.0.1", rect)` 后，测试即可用 `h.Rect("key.0.1")` 定位并拖动/双击；
区域在控件不再绘制该元素时自动消失（断言 `!h.Has("key.0.1")`）。

## 5. 编辑器层自动化（参考实践）

`LinkEngine.Editor` 在框架之上构建了更厚的自动化（见 [`docs/Automation.md`](../../../docs/Automation.md)）：

- **`EditorApplication.Options.FrameScript`**：按帧号调度动作（`script.At(frame, name, action)`），全部测试与演示状态（`--demo-ui N`）都是确定性的帧脚本，不 sleep、不读墙钟。
- **`UiRobot`**：在帧脚本之上封装 `Click(id)`、`DoubleClick`、`RightClick(id)`、`DragTo`、`Type`、`KeyTap`、`Chord`、`Scroll` 等，按 `TryGetRect(id)` 找中心点并注入 `InputRouter`（写入引擎 `InputState` + 转发 `UiRuntime` 事件队列）。
- **所有目标必须可 `TryGetRect`**：面板控件用 `Name`，自绘元素在 `OnPaint` 里 `PublishRegion`。编辑器回归 259 项就是按这一约定驱动的。
- **截图验证**：`--capture out.png --frames N` 以固定步长隐藏窗口渲染 N 帧并保存 PNG，`--demo-ui 1..29` 覆盖所有演示状态。

## 6. 调试技巧

| 场景 | 方法 |
| --- | --- |
| 控件点不到 | 先断言 `Has(name)`；若 `Found` 但 `Bounds` 为 0 → 父面板未 arrange（见 [布局系统 §5](Layout-System.md)）；若点在但没命中 → 检查上层是否有 `Label`（`IsHitTestVisible`）、是否有 `ClipChildren` 裁剪、或浮层遮挡 |
| 布局不对 | 打印 `Bounds/ContentRect/DesiredSize`；确认 `MeasureCore` 返回与约束；在 `Host` 里加 `Frame(0)` 观察是否因 `InvalidateLayout` 未触发导致未重排 |
| 事件没触发 | 确认目标 `IsEffectivelyEnabled`；事件是否被更上层 `e.Handle()`；双击是否被识别为两次单击；`Focusable` 是否设置 |
| 绑定不更新 | 绑定是否在构造期注册；控件是否处于"编辑/拖动中"（此时跳过拉取）；`Changed`/`BindXxx` 是否重复设置导致覆盖 |
| 文本不显示 | `IFontProvider` 返回的 `AtlasTexture` 是否为 0（StubFont 无位图，只测量）；`Label.Ellipsis` 截断；`width` 为 0 |
| 浮层状态异常 | 观察 `Ui.Overlay.Entries` 的类型/顺序；检查 `Closed` 回调中是否关闭了不该关闭的浮层；使用 `CloseFor(content)` 关闭嵌套浮层 |

---

[← Dock 工作区](Dock-Workspace.md) · [Wiki 首页](Home.md) · [最佳实践与 FAQ →](Best-Practices-and-FAQ.md)

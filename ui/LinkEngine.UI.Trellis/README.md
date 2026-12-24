# LinkEngine.UI.Trellis — 自研保留模式 UI 框架

Trellis 是 LinkEngine 的唯一 UI 框架：纯 C# 的**保留模式**控件树，配套零依赖契约层 `LinkEngine.UI.Foundation`、
独立 Dock 模块 `LinkEngine.UI.Trellis.Workspace`、OpenGL 4.5 后端 `LinkEngine.UI.OpenGL` 与 TrueType 文本提供器
`LinkEngine.UI.Text`。它完全重写，**不兼容任何旧版 Paper / Prowl UI 代码**。

> **完整使用文档（GitHub Wiki 风格，16 篇）**：从 [`wiki/Home.md`](wiki/Home.md) 开始阅读。
> 侧边栏导航见 [`wiki/_Sidebar.md`](wiki/_Sidebar.md)；本 README 是架构概览，Wiki 是面向使用者的教程 + 参考。

## 1. 帧管线

`UiRuntime.RunFrame(dt)` 每帧按固定顺序执行：

1. **ProcessInputQueue**：把 `SetPointerPosition / SetPointerButton / SetPointerWheel / SetKey / AddInputCharacter /
   SetModifiers` 排队的事件逐条派发。边沿标志（`LeftPressed/LeftReleased/.../DoubleClick`）在本阶段重置并置位，
   保持到下一帧开始，便于回调与无窗口测试读取。
2. **PullBindings**：每帧拉取所有 `BindXxx(...)` 绑定，值变化才赋值并标脏（布局/重绘）。
3. **Tick**：控件动画（`OnTick`）与悬停过渡（`Anim.Approach`）。
4. **LayoutAll**：仅在布局脏时重新测量/排列 Root 与全部 Overlay（`ExplicitRect` 优先，否则按锚点/翻转/夹取定位）。
5. **UpdateHover / UpdateTooltip**：命中测试、光标，悬停 0.35 s 后显示 `Tooltip`。
6. **PaintAll**：`Root → Overlays（遮罩 + 内容）→ 拖拽 ghost → tooltip`，全部写入 `UiFrameBuffer`。
7. 用本帧 `PublishRegion` 表替换持久区域表，并推进 `Time` / `FrameIndex`。

输入路由：按压目标从最顶层非 Passive Overlay 开始解析；`Dismissable` 外部按压会关闭浮层并**穿透**到下层控件；
`Modal` 消费外部按压；`Window` 允许点击穿透到编辑器。点击/双击/右键在释放时按 `ClickCount` 冒泡派发
（双击需同一目标、0.32 s 内且位移 ≤ 6 px，触发后计数复位）。键盘先给 `Focused` 链，再按注册顺序尝试
`AddShortcut(key, mods, handler, when, scope)`，最后处理 Tab 焦点循环；`Escape` 优先关闭最顶层可关闭 Overlay。

## 2. 布局

- `Length`：`Auto / Px / Percent / Fill(weight)` + `Offset`；`BoxConstraints.Loose/Tight/Infinite`。
- `Widget.Measure(constraints)` 先量内容再应用自身尺寸约束与父约束夹取；`Arrange(outerRect)` 计算 `Bounds/ContentRect`
  后调用 `ArrangeCore`。
- `Panel`：可作样式盒或自定义面板基类；`StackPanel`（水平/垂直、间距、对齐、Fill 权重）、`WrapPanel`（换行）、
  `GridPanel`（列/行/单元格）、`FreePanel`（槽位 `Place(child,x,y,w,h)`）、`ScrollView`（滚轮/滚动条/`EnsureVisible`）、
  `KeyedList<T>` / `KeyedWrap<T>`（按 key 复用视图实例）。
- 自定义控件：继承 `Widget` 重写 `MeasureCore / ArrangeCore / OnPaint / OnPointer* / OnClick / OnKeyDown` 等；
  滚动体内的自绘面板可继承 `SlotWidget`（或自行遍历 `Children` + `TryGetSlot`）来排列放在槽位里的子控件。

## 3. 控件与浮层

- 控件（`Widgets.cs`）：`Label`、`Button`（Default/Primary/Danger/Flat + Icon）、`IconButton`（Toggled/Enabled 绑定）、
  `Checkbox`、`Slider`、`ProgressBar`、`TextField`（选区/剪贴板/撤销/垂直滚动/Esc 还原）、`NumericField`
  （横向拖拽 scrub，Shift ×0.1 / Ctrl ×5，单击进入键盘编辑）、`Dropdown`（弹出选项列表，区域 `<Name>.item.N`）。
- 菜单（`Menu.cs`）：`MenuItemModel`（Text/Icon/Shortcut/Action/Separator/Enabled/Checked/Name）、`MenuList`、
  `MenuPopup.Show(anchor, items)` / `MenuPopup.ShowAtPointer(items)`（列表命名 `popup.root`，行区域 `menuitem.N` 或显式 `Name`）。
- 对话框（`Dialogs.cs`）：`DialogPanel`、`Dialogs.Confirm/Alert`（Modal + 居中 + 遮罩 + Esc 取消）。
- 浮层（`Overlay.cs`）：`OverlayKind = Dismissable | Modal | Passive | Window`；`OverlayOptions` 支持 `Anchor`、
  `AnchorRect`、`AtPointer`、`Gap`、`Flip`、`ClampToViewport`、`MatchAnchorWidth`、`MaxHeight`、`Centered`、`Dim`、
  `CloseOnOutsidePress/Escape/AnchorDetached`、`AutoFocus`、`ExplicitRect`、`Closed`。

## 4. 主题、动画、文本编辑

- `Theme.cs`：`UiTheme` 语义属性（`WindowBg/PanelBg/PanelAlt/ToolbarBg/PopupBg/Border/Text/TextDim/TextDisabled/Hover/
  Pressed/InputBg/InputBorder/InputFocus/ButtonBg/ButtonHover/Accent/AccentHover/AccentSoft/Selection/SelectionSoft/
  Success/Warning/Danger/ScrollTrack/ScrollThumb/...` 与编辑器/Dock 语义色）；预设 `Graphite/Midnight/HighContrast/Light`；
  `Preset(name)`、`WithAccent(color)`、`InkOn(fill)`。
- `Anim.cs`：`UiEasing`、`Anim.Ease`、`Anim.Approach`、`Tween`。
- `TextEdit.cs`：选区/caret/anchor、按词移动/删除、撤销栈，供 `TextField` 与 `NumericField` 使用。

## 5. Dock 模块（`LinkEngine.UI.Trellis.Workspace`）

`DockWorkspace : FreePanel`：分割树（`DockLeaf` / `DockSplit`）、标签井、4 px 分割条拖动、标签拖出为浮动窗口
（Overlay `Window` + 显式矩形）、五向停靠引导（Passive overlay，区域 `dock.drop.<zone>` / `dock.drop.outline`）、
布局序列化（`SerializeLayout/LoadLayout`）。面板内容 Widget 在停靠/浮动之间重新挂载但实例持久复用。
发布区域：`dock.<leaf>`、`dock.<leaf>.content`、`dock.tabs.<leaf>`、`dock.splitter.<id>.<i>`、`tab.<panelId>`、
`window.<panelId>[.title/.dock/.close/.content]`、`dock.menu.float/close`。

## 6. 自动化约定

- `UiRuntime.Find(name)` 先按 `Name` 搜索 Overlay 与 Root 控件树（隐藏控件跳过），再查 `PublishRegion` 区域表；
  编辑器 `EditorApplication.TryGetRect(name)` 直接委托给 `UiRuntime.TryGetRect`。
- 控件：`Label/Button/TextField/NumericField/Dropdown/Checkbox/...` 通过 `Name` 发布自身 `Bounds`；
  自绘区域（列表行、关键帧、Gizmo 手柄、标签页等）在 `OnPaint` 里调用 `PublishRegion`。
- 编辑器测试：`Automation/UiTestSuite.cs`（`--ui-test`，259 项）、`InputTestSuite`（24 项）、`PlayerTestSuite`（19 项）、
  `SelfTests`（72 项）；框架测试：`dotnet run --project ui/LinkEngine.UI.Trellis.Tests`（134 项）。

## 7. 独立示例工程

| 工程 | 状态（`--state`） | 说明 |
|---|---|---|
| `ui/LinkEngine.UI.Trellis.Gallery` | `default` `menu` `dialog` `light` | 保留式卡片：按钮/开关/滑块/输入框/进度/过渡/KeyedList 列表/菜单与模态对话框 |
| `ui/LinkEngine.UI.Trellis.Demo` | `default` `menu` `delete` `about` `light` | "Trellis Assets" 资产库：菜单栏、搜索、分类、卡片网格、Inspector、快捷键、删除确认 |

两者共用 `ui/Shared/UiAppHost.cs` 的最小宿主（`UiAppWindow`）：OpenGL 4.5 窗口、`UiBackend`、`FontManager`、
事件转发到 `UiRuntime` 队列；`--capture out.png --frames N` 以固定 1/60 s 步长隐藏窗口渲染并保存 PNG。

```bash
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state dialog --capture gallery.png --frames 40
dotnet run --project ui/LinkEngine.UI.Trellis.Demo    -- --state delete --capture demo.png --frames 40
```

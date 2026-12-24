# LinkEngine UI 套件（Trellis）

`ui/` 是解决方案文件夹 **UI** 下的通用界面套件：不引用引擎/渲染/窗口类型，OpenGL 后端只依赖 OpenTK、文本只依赖
StbTrueTypeSharp。当前唯一的 UI 框架是自研的 **Trellis**（保留模式 Widget 树 + 约束布局 + 显式输入路由 +
OverlayService + 主题/过渡 + 独立 Dock 模块），**不兼容任何旧版 Paper/Prowl 接口**。

> Trellis 概览见 [`LinkEngine.UI.Trellis/README.md`](LinkEngine.UI.Trellis/README.md)；
> **完整使用文档（GitHub Wiki 风格）从 [`LinkEngine.UI.Trellis/wiki/Home.md`](LinkEngine.UI.Trellis/wiki/Home.md) 开始**。

## 1. 项目结构

```
ui/
├─ LinkEngine.UI.Foundation     零依赖契约层（命名空间 LinkEngine.UI.Foundation）
│   ├─ Primitives   UiColor / UiRect / UiEdges / UiKey / UiMouseButton / UiModifiers / UiCursor
│   ├─ Graphics     UiFrameBuffer（帧命令缓冲：裁剪/平移/透明度/原语）、IUiBackend（单方法 Render）、IUiTextureService、UiSurface
│   ├─ UiPainter    高层绘制原语（填充/描边/圆/阴影/线/三角/旋转矩形/纹理/字形/标签/省略号/图标 + 状态栈）
│   ├─ Text         UiGlyph / IUiFont / IFontProvider
│   └─ Icons        UiIconRegistry + BuiltInIcons（LE Line 图标族，24-grid / 2px 圆头描边）
├─ LinkEngine.UI.Trellis       Trellis 框架（仅依赖 Foundation）：UiRuntime、Widget/Panel/布局协议、StackPanel/WrapPanel/
│                              GridPanel/FreePanel/ScrollView/KeyedList/KeyedWrap、OverlayService、Theme、Anim、TextEdit、
│                              控件（Button/IconButton/Checkbox/Slider/ProgressBar/TextField/NumericField/Dropdown/Label）、
│                              MenuPopup、Dialogs
├─ LinkEngine.UI.Trellis.Workspace  Dock 模块：DockWorkspace（分割树 + 标签井 + 4px 分割条 + 标签拖出浮动窗口 + 五向停靠引导 + 布局 JSON 序列化）
├─ LinkEngine.UI.Text          TrueType 字体提供器：FontFace / UiFont / FontManager（StbTrueTypeSharp，经 IUiTextureService 上传图集）
├─ LinkEngine.UI.OpenGL        OpenGL 4.5 后端 UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService（SDF 批渲染，仅 OpenTK）
├─ LinkEngine.UI.Trellis.Tests 无窗口测试（134 项断言：布局/控件/运行时/TextEdit/主题动画/Dock）
├─ LinkEngine.UI.Trellis.Gallery 独立可执行示例：Trellis 组件画廊（--state default|menu|dialog|light，支持 --capture）
├─ LinkEngine.UI.Trellis.Demo  独立可执行示例："Trellis Assets" 资产库小应用（--state default|menu|delete|about|light，支持 --capture）
└─ Shared/UiAppHost.cs         Gallery/Demo 共用最小 OpenGL 宿主（UiAppWindow：UiRuntime + UiBackend + FontManager + PNG 捕获）
```

依赖方向：`Foundation ← Trellis ← Workspace`；`Text → Foundation`；`OpenGL → Foundation`；
`Tests/Gallery/Demo → Trellis, Workspace, Foundation (+ Text/OpenGL/OpenTK)`。
**`ui/` 下任何项目都不引用 `LinkEngine.Core`、`LinkEngine.Rendering` 或 Editor。**

## 2. 核心概念

- **保留模式**：`Widget` 是持久对象；`UiRuntime.RunFrame(dt)` 的管线为 输入队列 → 拉取绑定 → Tick → 布局（仅脏时）→
  悬停/提示 → 绘制 → 发布区域。构造一次控件树，绑定用 `BindText/BindValue/BindChecked/BindSelected/BindToggled/BindEnabled`
  在构造期注册、每帧拉取值（值变化才标脏）。
- **显式输入路由**：输入事件在布局/绘制之前分发，按压/释放/点击/双击/右键/滚轮/键盘/文本/焦点/Capture 均经冒泡派发；
  浮层（Overlay）在输入阶段即开即关并同帧生效。边沿标志（`LeftPressed/LeftReleased/DoubleClick/...`）保持到下一帧开始。
- **布局协议**：`Measure(BoxConstraints)` / `Arrange(UiRect)`；自定义面板继承 `Panel`（或 `FreePanel`）重写
  `MeasureCore/ArrangeCore`；`Length = Auto | Pixels | Percent | Fill(weight)`（+Offset）。自定义控件直接从 `Widget` 派生，
  滚动体用 `SlotWidget`（把子控件放到槽位）或手动定位。
- **绘制契约**：`UiPainter` → `UiFrameBuffer` → `IUiBackend.Render(frame, surface)`；OpenGL 后端一批绘制完毕。
- **浮层 `OverlayService`**：`Dismissable / Modal / Passive / Window`；支持锚点、翻转、夹取、`ExplicitRect`、遮罩、焦点恢复；
  外部点击关闭 Dismissable 浮层后事件可穿透到下层控件（快速连点可编辑字段仍能触发双击处理）。
- **主题 `UiTheme`**：语义色（`PanelBg/Text/Accent/Success/Warning/Danger/...`）+ 预设 `Graphite/Midnight/HighContrast/Light` +
  `WithAccent` + `InkOn(fill)`；编辑器经 `EditorTheme.Create(EditorStyleConfig)` 映射。
- **Dock 模块 `DockWorkspace`**：分割树 + 标签井 + 分割条拖动 + 标签拖出为浮动窗口（Overlay Window）+ 五向停靠引导 +
  布局 JSON 序列化；面板内容 Widget 在停靠与浮动之间持久复用。

## 3. Trellis 最小示例

```csharp
// 宿主：字体提供器由宿主注入；每帧把窗口输入转发到 runtime 的事件队列
var ui = new UiRuntime(fonts, UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
int count = 0;
var label = new Label("Count: 0");
var root = new StackPanel { Padding = 16f, Spacing = 8f };
root.Add(label);
root.Add(new Button("Increment", () => count++));
label.BindText(() => $"Count: {count}");   // 绑定在构造期注册，每帧拉取
ui.Root.Add(root);
// 每帧：
ui.SetViewport(logicalW, logicalH, pixelRatio);
ui.RunFrame(dt);
backend.Render(ui.FrameBuffer, new UiSurface((int)logicalW, (int)logicalH, fbW, fbH));
```

绘制后端 `UiBackend` 同时实现 `IUiTextureService`，可直接传给 `LinkEngine.UI.Text.FontManager` 上传字形图集。

## 4. 编辑器与示例工程

- **编辑器**（`src/LinkEngine.Editor`）整窗运行在 Trellis 上：
  - `EditorApplication.Trellis.cs`：`UiRuntime` + `ShellRoot`（菜单栏 `MenuBarWidget`、播放组、状态托盘 `StatusBarWidget`）、
    `MenuPopup` 菜单、快捷键（`Ui.AddShortcut`）、图标总览 overlay、`DockWorkspace` 面板注册与默认布局；
  - `Trellis/*.cs`：全部面板继承 `EditorPanel : FreePanel`（Hierarchy、Scene/Game、Inspector、Project、Console、Rendering、
    Animator、Animation、Shader Graph、Preferences、Tags and Layers），自定义画布由持久 `Widget` 子类绘制并处理指针/键盘；
    弹窗使用 `OverlayOptions` + `PopupPanelBase`；共用件 `EditorWidgets.cs`（`PopupPanelBase`、`GraphViewport`、`EditorDraw`、`SlotWidget`）；
  - `InputRouter`：窗口事件与自动化脚本的统一入口，写入引擎 `InputState` 并转发到 `UiRuntime` 事件队列；
  - `EditorTheme`：把 `EditorStyleConfig` 映射为 `UiTheme`；`EditorState.Theme/Workspace`；
  - 控件用 `Name`（树查找）或 `PublishRegion`（自绘区域）发布矩形，自动化通过 `TryGetRect`（`UiRuntime.Find`）定位。
  - 回归：`--ui-test` 259 项、`--selftest` 72 项、`--input-test` 24 项、`--player-test` 19 项，Trellis 库测试 134 项，`--demo-ui 1..29` 截图验收。
- **Gallery / Demo** 是两个独立可执行示例工程（共用 `ui/Shared/UiAppHost.cs` 的 `UiAppWindow`）：
  转发鼠标/滚轮/键盘/文本事件到 `UiRuntime`，每帧 `SetViewport → RunFrame → UiBackend.Render`，`--capture` 固定 1/60s 步长隐藏窗口渲染并保存 PNG。

```bash
dotnet run --project ui/LinkEngine.UI.Trellis.Tests                              # 134 项断言
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state default         # 组件画廊交互窗口
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state dialog --capture gallery.png --frames 40
dotnet run --project ui/LinkEngine.UI.Trellis.Demo    -- --state delete --capture demo.png --frames 40
```

## 5. 约定（新增 UI 能力时）

1. 新叶子控件继承 `Widget`（重写 `MeasureCore/ArrangeCore/OnPaint` 与需要的 `OnPointer*/OnClick/OnKeyDown`）；复合控件只用现有控件组装；
   自定义布局继承 `Panel` 并重写 `MeasureCore/ArrangeCore`；样式优先用 `UiTheme` 语义色与实例属性。
2. 可交互控件设置稳定的 `Name`（或手工 `PublishRegion`），供自动化与 `Overlay` 锚点定位。
3. 浮层通过 `Ui.Overlay.Show(content, new OverlayOptions { ... })` 打开；不要保留旧的逐帧 popup 列表。
4. 框架级断言加在 `ui/LinkEngine.UI.Trellis.Tests`；编辑器面板/交互回归加在 `Automation/UiTestSuite.cs` 并补 `--demo-ui N`。
5. 新绘制能力扩展 `UiPainter`/`UiFrameBuffer` 与对应后端批次，不修改 `IUiBackend` 的单方法契约。

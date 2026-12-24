# Trellis UI 框架 Wiki

> 自研、纯 C#、跨平台的**保留模式（retained-mode）UI 框架**。它是 LinkEngine 的唯一 UI 框架，也是编辑器与示例应用的底层界面系统。

Trellis 不基于 XAML/WPF，也不使用即时模式（immediate-mode）的逐帧重建元素树。你构造一次**持久控件树**，之后每一帧由
`UiRuntime.RunFrame(dt)` 统一驱动：**输入路由 → 拉取绑定 → Tick 动画 → 布局（仅脏时）→ 悬停/提示 → 绘制 → 区域发布**。

![Trellis Gallery](../../../docs/images/paper-ui-gallery.png)

*独立示例工程 `LinkEngine.UI.Trellis.Gallery`：控件卡片、主题与菜单。*

| 指标 | 值 |
| --- | --- |
| 目标框架 | .NET 11（C# 13+），`AllowUnsafeBlocks` 仅用于 OpenGL 后端 |
| 依赖 | `LinkEngine.UI.Foundation` 零依赖；`LinkEngine.UI.OpenGL` 仅依赖 OpenTK；`LinkEngine.UI.Text` 仅依赖 StbTrueTypeSharp |
| 框架测试 | `dotnet run --project ui/LinkEngine.UI.Trellis.Tests` → **134 项断言 PASS** |
| 编辑器回归 | `--ui-test` 259 项、`--selftest` 72 项、`--input-test` 24 项、`--player-test` 19 项 |
| 渲染后端 | `UiBackend`（OpenGL 4.5，单批次 SDF：圆角矩形/软阴影/描边/纹理/字形/纯色三角） |

---

## 快速开始

```csharp
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

var ui = new UiRuntime(fonts, UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
int count = 0;
var root = new StackPanel { Padding = 16f, Spacing = 8f };
var title = new Label("Trellis") { FontSize = 22f, Bold = true };
var status = new Label("Count: 0");
root.Add(title);
root.Add(new Button("Increment", () => count++) { Name = "inc" });
root.Add(new Button("Reset", () => count = 0));
root.Add(status);
status.BindText(() => $"Count: {count}");   // 绑定在构造期注册，每帧拉取
ui.Root.Add(root);

// 每帧：
ui.SetViewport(logicalWidth, logicalHeight, pixelRatio);
ui.RunFrame(dt);
backend.Render(ui.FrameBuffer, new UiSurface((int)logicalWidth, (int)logicalHeight, fbWidth, fbHeight));
```

完整宿主代码、输入转发、窗口缩放与截图见 [快速开始](Getting-Started.md)。

---

## Wiki 目录

### 入门
| 页面 | 内容 |
| --- | --- |
| [快速开始](Getting-Started.md) | 工程引用、宿主窗口、`UiRuntime`/`UiBackend`/`FontManager` 接线、输入转发、第一个应用、示例工程运行 |
| [核心概念](Core-Concepts.md) | 保留模式心智模型、对象模型、帧管线、布局脏标记、绑定、事件路由、焦点/捕获、绘制与区域发布 |
| [架构总览](#架构总览) | 程序集分层与每个项目的职责 |

### 布局与控件
| 页面 | 内容 |
| --- | --- |
| [布局系统](Layout-System.md) | `Length`、`BoxConstraints`、`Measure/Arrange` 算法、`StackPanel`/`WrapPanel`/`GridPanel`/`FreePanel`/`ScrollView`/`KeyedList`、自定义布局 |
| [内置控件](Widgets.md) | `Label`/`Button`/`IconButton`/`Checkbox`/`Slider`/`ProgressBar`/`TextField`/`NumericField`/`Dropdown`/`Panel` 全参数、事件与键盘行为 |
| [自定义控件](Custom-Controls.md) | 继承 `Widget` 的完整流程、自绘原语、状态过渡、事件与拖拽捕获、区域发布、`SlotWidget` 滚动体 |

### 样式、输入与浮层
| 页面 | 内容 |
| --- | --- |
| [样式与主题](Styling-and-Theming.md) | `UiColor`、`UiTheme` 全部语义令牌、预设、`WithAccent`/`InkOn`、控件样式覆盖、`Anim` 缓动/趋近/`Tween` |
| [输入与事件](Input-and-Events.md) | 指针/键盘/文本/滚轮、冒泡、双击规则、焦点与 Tab、`AddShortcut` 快捷键、Tooltip/光标、拖放 `IDropTarget` |
| [浮层与对话框](Overlays-and-Dialogs.md) | `OverlayService`、四种 Overlay 语义、锚点/翻转/夹取、`MenuPopup`、`Dialogs.Confirm/Alert`、常见弹层模式 |
| [文本、字体与图标](Text-Fonts-Icons.md) | `IFontProvider`/`FontManager`、文本测量与省略号、`TextEdit` 编辑模型、LE Line 图标注册与自定义图标 |

### 渲染、Dock 与自动化
| 页面 | 内容 |
| --- | --- |
| [渲染与后端](Rendering-and-Backends.md) | `UiPainter` → `UiFrameBuffer` → `IUiBackend` 契约、命令模型、纹理服务、OpenGL 后端内部、自写后端 |
| [Dock 工作区](Dock-Workspace.md) | `DockWorkspace`：面板注册、布局树、标签/分割条/浮动窗口/停靠引导、布局序列化、自动化区域 |
| [测试与自动化](Testing-and-Automation.md) | `Find`/`TryGetRect`/`PublishRegion`、无窗口帧驱动测试、`UiRobot` 模式、测试样例 |
| [最佳实践与 FAQ](Best-Practices-and-FAQ.md) | 高频坑（零尺寸子控件、绑定时机、重复建树、焦点、双击冲突…）与性能建议 |
| [API 速查](API-Reference.md) | 按命名空间列出的类、枚举、方法速查表 |

---

## 架构总览

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│                           你的应用 / 编辑器                                   │
│   控件树（Widget / Panel） + 绑定 + 事件回调 + Overlay 内容                   │
└──────────────────────────────────────────────────────────────────────────────┘
                 │ 添加控件、调用 BindXxx、处理事件
                 ▼
┌──────────────────────────────────────────────────────────────────────────────┐
│ LinkEngine.UI.Trellis.Workspace    DockWorkspace（面板停靠/浮动/引导/序列化）    │
├──────────────────────────────────────────────────────────────────────────────┤
│ LinkEngine.UI.Trellis              UiRuntime · Widget/Panel · 布局面板 · 控件   │
│                                    OverlayService · UiTheme · Menu · Dialogs   │
├──────────────────────────────────────────────────────────────────────────────┤
│ LinkEngine.UI.Foundation           UiPainter · UiFrameBuffer · IUiBackend 契约  │
│                                    Primitives · IUiFont/IFontProvider · Icons  │
└──────────────────────────────────────────────────────────────────────────────┘
                 ▲ IUiBackend.Render(frame, surface)        ▲ IFontProvider / IUiTextureService
┌────────────────┴───────────────┐              ┌────────────┴─────────────────┐
│ LinkEngine.UI.OpenGL  UiBackend │              │ LinkEngine.UI.Text FontManager│
│ OpenGL 4.5 SDF 批渲染           │              │ StbTrueTypeSharp 字形图集     │
└─────────────────────────────────┘              └───────────────────────────────┘
```

| 程序集 | 依赖 | 职责 |
| --- | --- | --- |
| `LinkEngine.UI.Foundation` | 无 | 值类型（`UiColor`/`UiRect`/`UiEdges`/`UiKey`/…）、绘制契约（`UiPainter`/`UiFrameBuffer`/`IUiBackend`/`IUiTextureService`）、字体契约（`IUiFont`/`IFontProvider`）、图标（`UiIconRegistry` + `BuiltInIcons`） |
| `LinkEngine.UI.Trellis` | Foundation | `UiRuntime`、`Widget`/`Panel` 树、布局协议与面板、内置控件、`OverlayService`、`UiTheme`、`Anim`、`TextEdit`、`Menu`、`Dialogs` |
| `LinkEngine.UI.Trellis.Workspace` | Trellis, Foundation | `DockWorkspace`：分割树、标签井、浮动窗口（Overlay Window）、五向停靠引导、布局 JSON |
| `LinkEngine.UI.Text` | Foundation | `FontManager`/`FontFace`/`UiFont`：TTF 光栅化为图集纹理 |
| `LinkEngine.UI.OpenGL` | Foundation (+ OpenTK) | `UiBackend`：消费 `UiFrameBuffer` 的单批次 SDF OpenGL 后端，同时实现 `IUiTextureService` |
| `LinkEngine.UI.Trellis.Tests` | Trellis, Workspace, Foundation | 无窗口逻辑测试（134 项） |
| `LinkEngine.UI.Trellis.Gallery` / `.Demo` | 上述 + Text/OpenGL/OpenTK | 独立示例应用（共用 `ui/Shared/UiAppHost.cs`） |

> 设计取舍：Trellis 不依赖任何引擎类型（`LinkEngine.Core`/`Rendering`/Editor），可以整体抽取到任意 C# 桌面应用；OpenGL 后端与文本提供器通过 `IUiBackend`/`IFontProvider` 注入。

---

## 核心特性一览

- **保留模式控件树**：`Widget` 持久存在；布局只在脏时重算；绘制由每帧 `UiPainter` 原语从控件当前状态生成。
- **每帧拉取式绑定**：`BindText(() => ...)`、`BindValue(get, set)`、`BindChecked`、`BindSelected`、`BindToggled`、`BindEnabled`、`BindItems`——声明一次，值变才生效。
- **约束布局**：`Length = Auto / Px / Percent / Fill(weight)` + `Offset`，`Measure(BoxConstraints)` / `Arrange(UiRect)`；面板自带 `StackPanel`、`WrapPanel`、`GridPanel`、`FreePanel`、`ScrollView`、`KeyedList<T>`、`KeyedWrap<T>`。
- **输入早于布局/绘制**：输入事件在帧首路由，打开/关闭浮层、切换面板状态同帧生效，没有"延迟一帧"问题。
- **一等公民浮层**：`OverlayService` 统一管理菜单、下拉、右键菜单、对话框、浮动窗口、拖拽提示；支持锚点、翻转、夹取、遮罩、焦点恢复、Esc 关闭。
- **主题令牌**：`UiTheme` 语义色（背景/边框/文本/交互/强调/语义状态/滚动条/Dock/节点图/时间轴）+ 四种预设 + `WithAccent`。
- **自绘友好**：`UiPainter` 提供矩形/圆角/描边/阴影/圆/线/三角/旋转矩形/纹理/字形/文本/省略号/图标；自定义控件只重写 `OnPaint`。
- **自动化一等公民**：`Name` 控件与 `PublishRegion` 自绘区域让 `UiRuntime.Find(name)`/`TryGetRect(name)` 精确定位，无需像素坐标。

---

## 扩展阅读

- 源文档：[`ui/LinkEngine.UI.Trellis/README.md`](../README.md)（框架概览）、[`ui/README.md`](../../README.md)（UI 套件结构）
- 编辑器实践：[`docs/EditorGuide.md`](../../../docs/EditorGuide.md)、[`docs/Automation.md`](../../../docs/Automation.md)
- 示例代码：`ui/LinkEngine.UI.Trellis.Gallery/GalleryApp.cs`、`ui/LinkEngine.UI.Trellis.Demo/DemoApp.cs`、`ui/LinkEngine.UI.Trellis.Tests/CoreTests.cs`、`DockTests.cs`

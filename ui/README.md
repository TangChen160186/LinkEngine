# LinkEngine UI 套件

`ui/` 是解决方案文件夹 **UI** 下的通用界面套件：不引用引擎/渲染/窗口类型，OpenGL 后端只依赖 OpenTK、文本只依赖
StbTrueTypeSharp。当前唯一的 UI 框架是 **`LinkEngine.UI.Paper`**（参考 Prowl PaperUI：即时元素树 + 复合单位布局 +
状态样式/过渡 + 控件 + 纯元素 overlay + Paper 原生 Dock）。

> Paper 框架完整文档见 [`LinkEngine.UI.Paper/README.md`](LinkEngine.UI.Paper/README.md)。

## 1. 项目结构

```
ui/
├─ LinkEngine.UI.Core          契约与基元（零项目依赖，命名空间 LinkEngine.UI.Core）
│   ├─ Primitives  UiColor / UiRect
│   ├─ Graphics    UiDrawList（后端无关帧显示列表：命令 + 裁剪 + 自定义载荷）、IUiRenderer（单方法 Render）、UiSdfBatcher（纯数据参考 SDF 批处理）
│   ├─ Text        IUiFont / IUiFontProvider / UiTextDrawing
│   ├─ Icons       UiIconRegistry + BuiltInIcons（LE Line 图标族数据，24-grid / 2px 圆头描边）
│   ├─ Input       UiKey / UiMouseButton（UI 层键值与鼠标按钮枚举）
│   └─ Animation   UiEasing / UiEasingFunctions（过渡缓动）
├─ LinkEngine.UI.Paper         Paper UI 框架（仅依赖 Core）：UI 的唯一运行时与控件库
│   └─ PaperUi*.cs（帧生命周期/布局/交互/渲染）、UiBuilder.cs、Layout.cs、UnitValue.cs、UiStyle.cs、UiTextLayout.cs、
│      PaperTheme.cs、PaperWidgets.cs、PaperOverlays.cs、PaperDock.cs（PaperDockWorkspace）
├─ LinkEngine.UI.Text          TrueType 字体提供器：FontFace / UiFont / FontManager（StbTrueTypeSharp，经 IUiTextureService 上传图集）
├─ LinkEngine.UI.OpenGL        OpenGL 4.5 后端：UiRenderer : IUiRenderer, IUiRendererDiagnostics, IUiTextureService（消费 UiDrawList + UiSdfBatcher，仅 OpenTK）
├─ LinkEngine.UI.Paper.Tests   无窗口测试（233 项断言：布局/样式过渡/事件/控件/overlay/文本/主题/Dock/编辑器语义色）
├─ LinkEngine.UI.Paper.Gallery 独立可执行示例：Paper 组件画廊（--state default|menu|dialog|light，支持 --capture）
├─ LinkEngine.UI.Paper.Demo    独立可执行示例：Paper Assets 资产库小应用（--state default|menu|delete|about|light，支持 --capture）
└─ Shared/PaperAppHost.cs      Gallery/Demo 共用最小 OpenGL 宿主（GameWindow + UiRenderer + FontManager + 直连 PaperUi 输入设备 + PNG 捕获）
```

依赖方向：`Paper → Core`；`Text → Core`；`OpenGL → Core`；`Paper.Tests/Gallery/Demo → Paper, Core (+ Text/OpenGL/OpenTK)`。
**`ui/` 下任何项目都不引用 `LinkEngine.Core`、`LinkEngine.Rendering` 或 Editor。**

## 2. Core 契约

- **绘制界面 `UiDrawList`**：后端无关的帧显示列表（纯数据绘制命令 + 生效裁剪 + 自定义载荷），由 `UiSdfBatcher`（Core，纯数据）
  展开为参考 SDF 着色器的顶点/批次；`IUiRenderer` 只有单方法 `Render(UiDrawList, UiSurfaceInfo)`。
- **后端服务**：`IUiTextureService`（字体图集/纹理上传）、`IUiFontProvider`（`IUiFont`：`Measure` / `LineHeight` / `LogicalSize`）由宿主注入。
- **基础类型**：`UiColor`（RGBA、`FromHex`/`WithAlpha`/`ToHex`）、`UiRect`（X/Y/W/H、`Center`/`Contains`/`Offset`）、`UiKey`/`UiMouseButton`。
- **图标**：`BuiltInIcons.EnsureDefault()` 返回默认 `UiIconRegistry`；图标全部数据化定义，可注册自定义图标。

## 3. Paper 框架最小示例

```csharp
// 宿主：字体、主题、图标注册表由宿主提供；输入直接写入框架自有输入设备
var ui = new PaperUi(fonts, PaperTheme.Graphite(), BuiltInIcons.EnsureDefault());
ui.SetClipboardHandler(() => "", _ => { });
// 每帧：
ui.SetResolution(logicalW, logicalH, pixelRatio);
ui.BeginFrame(dt);
float count = 0;
using (ui.Box("root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).Padding(16).Gap(8).Enter())
{
    ui.Label("title", "Hello Paper", 16f, bold: true);
    ui.Button("inc", "Increment", () => count++);
    ui.Label("value", $"Count: {count}");
}
ui.EndFrame();
renderer.Render(ui.DrawList, new UiSurfaceInfo((int)logicalW, (int)logicalH, fbW, fbH));
```

渲染后端 `UiRenderer` 同时实现 `IUiTextureService`，可直接传给 `LinkEngine.UI.Text.FontManager` 上传字形图集。

## 4. 编辑器与示例工程

- **编辑器**（`src/LinkEngine.Editor`）整窗运行在 Paper 上：
  - `EditorApplication.Paper.cs`：菜单栏 + 播放组、编辑器菜单 overlay（`EditorMenu`）、图标总览、快捷键、启动参数、`PaperDockWorkspace` 工作区与面板注册；
  - `Paper/*.cs`：全部面板（Hierarchy、Scene/Game、Inspector、Project、Console、Rendering、Animator、Animation、Shader Graph、Preferences、Tags and Layers）与共用件（`Eui`/`Canvas`/`CanvasInput`/`PaperGraphView`/`PaperInspectorWidgets`）；
  - `InputRouter`：窗口事件与自动化脚本统一入口，同时写入引擎 `InputState` 与 `PaperUi` 自有输入设备；
  - `EditorPaperTheme`：把 `EditorStyleConfig`（预设/强调色/字号/圆角/密度/字体路径）映射为 `PaperTheme`；
  - 所有面板元素以字符串 id 或 `.Name(...)` 发布，自动化通过 `TryGetRect`（`PaperUi.Find`）定位；画布动态目标用 `PublishNamedRect`。
  - 回归：`--ui-test` 259 项、`--selftest` 72 项、`--input-test` 24 项、`--player-test` 19 项，`--demo-ui 1..29` 截图验收。
- **Gallery / Demo** 是两个独立可执行示例工程（见各自目录与 `ui/LinkEngine.UI.Paper/README.md` §9），
  共用 `ui/Shared/PaperAppHost.cs` 的 `PaperAppWindow`：转发鼠标/滚轮/键盘/文本事件到 `PaperUi` 自有输入设备，
  每帧 `SetResolution → BeginFrame → 构建 → EndFrame → UiRenderer.Render(DrawList)`，`--capture` 模式固定 1/60s 步长隐藏窗口渲染并保存 PNG。

```bash
dotnet run --project ui/LinkEngine.UI.Paper.Tests                                  # 233 项断言
dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state default             # 组件画廊交互窗口
dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state dialog --capture gallery.png --frames 40
dotnet run --project ui/LinkEngine.UI.Paper.Demo    -- --state delete --capture demo.png --frames 40
```

## 5. 约定（新增 UI 能力时）

1. 新控件/overlay 优先组合 `PaperWidgets.cs` / `PaperOverlays.cs` 的现有构建器：元素内联声明样式 + getter/setter 委托 + 必要时 `Draw` 回调；overlay 用 `Backdrop` + `PopupPanel`，由调用方状态开关。
2. 元素使用稳定字符串 id 或 `.Name(...)`，供锚点与自动化查找；画布 `Draw` 回调里动态定位的目标调用 `ui.PublishNamedRect`。
3. 框架级断言加在 `ui/LinkEngine.UI.Paper.Tests`；编辑器面板/交互回归加在 `Automation/UiTestSuite.cs` 并补 `--demo-ui N`。
4. Core 不引用引擎类型；新绘制能力优先扩展 `UiDrawList`（或 `DrawCustom`），不要给 `IUiRenderer` 加方法。

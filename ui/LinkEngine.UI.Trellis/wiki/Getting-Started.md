[← Wiki 首页](Home.md)

# 快速开始

本页用一个完整可运行的最小应用，把 Trellis 接入 OpenGL 窗口：项目引用 → 宿主初始化 → 构建界面 → 输入转发 → 渲染循环。
如果你只想先看 API 结构，可以跳到文末的「接线清单」。

## 1. 引入工程

Trellis 由 5 个程序集组成，按需引用（`ui/` 目录下）：

| 程序集 | 何时需要 |
| --- | --- |
| `LinkEngine.UI.Foundation` | 总是需要（值类型、绘制契约、字体/图标契约） |
| `LinkEngine.UI.Trellis` | 总是需要（`UiRuntime`、控件、布局、浮层） |
| `LinkEngine.UI.Trellis.Workspace` | 需要 Dock 面板系统时 |
| `LinkEngine.UI.Text` | 需要 TrueType 字体（`FontManager`）时 |
| `LinkEngine.UI.OpenGL` | 需要内置 OpenGL 后端（`UiBackend`）时 |

```xml
<ItemGroup>
  <ProjectReference Include="..\..\ui\LinkEngine.UI.Foundation\LinkEngine.UI.Foundation.csproj" />
  <ProjectReference Include="..\..\ui\LinkEngine.UI.Trellis\LinkEngine.UI.Trellis.csproj" />
  <ProjectReference Include="..\..\ui\LinkEngine.UI.Trellis.Workspace\LinkEngine.UI.Trellis.Workspace.csproj" />
  <ProjectReference Include="..\..\ui\LinkEngine.UI.Text\LinkEngine.UI.Text.csproj" />
  <ProjectReference Include="..\..\ui\LinkEngine.UI.OpenGL\LinkEngine.UI.OpenGL.csproj" />
  <PackageReference Include="OpenTK" Version="4.9.4" />
</ItemGroup>
```

需要的命名空间：

```csharp
using System.Numerics;                 // Vector2（UiRect/UiPainter 使用）
using LinkEngine.UI.Foundation;        // UiColor、UiRect、UiRect、IUiFont、UiPainter、BuiltInIcons…
using LinkEngine.UI.Trellis;           // UiRuntime、Widget、控件、布局、Overlay、UiTheme…
using LinkEngine.UI.Text;              // FontManager
using LinkEngine.UI.OpenGL;            // UiBackend
using LinkEngine.UI.Trellis.Workspace; // DockWorkspace（可选）
```

> 如果你的工程同时启用了 WinForms（`UseWindowsForms=true`）或 WPF，`Button`/`Label`/`Checkbox`/`Panel` 会冲突。
> 在 `GlobalUsings.cs` 加别名即可：
> ```csharp
> global using Button   = LinkEngine.UI.Trellis.Button;
> global using Label    = LinkEngine.UI.Trellis.Label;
> global using Checkbox = LinkEngine.UI.Trellis.Checkbox;
> global using Panel    = LinkEngine.UI.Trellis.Panel;
> ```

## 2. 最小完整宿主

下面是一个最小但完整的 OpenTK 宿主（1280×800）。它完成了：创建运行时、构建控件树、转发窗口输入、每帧运行管线并渲染。

```csharp
using System.Diagnostics;
using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.OpenGL;
using LinkEngine.UI.Text;
using LinkEngine.UI.Trellis;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

public sealed class MyUiWindow : GameWindow
{
    private UiBackend? _backend;
    private FontManager? _fonts;
    private UiRuntime? _ui;
    private readonly Stopwatch _clock = new();
    private float _dt = 1f / 60f;

    public MyUiWindow() : base(
        new GameWindowSettings { UpdateFrequency = 0.0 },
        new NativeWindowSettings
        {
            ClientSize = new OpenTK.Mathematics.Vector2i(1280, 800),
            Title = "My Trellis App",
            API = ContextAPI.OpenGL, APIVersion = new Version(4, 5),
            Profile = ContextProfile.Core, Flags = ContextFlags.ForwardCompatible,
        })
    { }

    protected override void OnLoad()
    {
        base.OnLoad();
        _backend = new UiBackend();                       // OpenGL 4.5 后端（同时是 IUiTextureService）
        string regular = FontManager.FallbackFont(false);
        string bold = FontManager.FallbackFont(true);
        string mono = File.Exists(@"C:\Windows\Fonts\consola.ttf") ? @"C:\Windows\Fonts\consola.ttf" : regular;
        string monoBold = File.Exists(@"C:\Windows\Fonts\consolab.ttf") ? @"C:\Windows\Fonts\consolab.ttf" : bold;
        _fonts = new FontManager(_backend, regular, bold, mono, monoBold);
        _ui = new UiRuntime(_fonts, UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
        BuildUi(_ui);
        _clock.Start();
    }

    private static void BuildUi(UiRuntime ui)
    {
        int count = 0;
        var title = new Label("Hello Trellis") { FontSize = 24f, Bold = true };
        var counter = new Label("Count: 0");
        counter.BindText(() => $"Count: {count}");

        var buttons = new StackPanel { Orientation = UiOrientation.Horizontal, Spacing = 8f };
        buttons.Add(new Button("Increment", () => count++) { Name = "inc", Variant = ButtonVariant.Primary });
        buttons.Add(new Button("Reset", () => count = 0) { Name = "reset" });

        var root = new StackPanel { Padding = 20f, Spacing = 12f };
        root.Add(title);
        root.Add(counter);
        root.Add(buttons);
        ui.Root.Add(root);   // Root 会把直接子控件铺满整个视口
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        _dt = (float)Math.Min(0.1, Math.Max(0.0001, _clock.Elapsed.TotalSeconds));
        _clock.Restart();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        var fb = FramebufferSize; var client = ClientSize;
        if (_ui == null || _backend == null || _fonts == null) return;
        if (fb.X <= 0 || fb.Y <= 0 || client.X <= 0 || client.Y <= 0) return;

        float logicalW = client.X, logicalH = client.Y;
        float pixelRatio = fb.X / logicalW;

        _fonts.SetPixelRatio(pixelRatio);          // TTF 字形按物理像素光栅化，保持清晰
        _ui.SetViewport(logicalW, logicalH, pixelRatio);
        _ui.RunFrame(_dt);                         // 输入 → 绑定 → Tick → 布局 → 悬停/提示 → 绘制 → 区域发布

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, fb.X, fb.Y);
        var bg = _ui.Theme.WindowBg;
        GL.ClearColor(bg.R, bg.G, bg.B, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit);
        var surface = new UiSurface(client.X, client.Y, fb.X, fb.Y);
        _backend.Render(_ui.FrameBuffer, surface);  // 一次性消费帧命令缓冲

        SwapBuffers();
    }

    protected override void OnUnload()
    {
        _fonts?.Dispose();
        _backend?.Dispose();
        base.OnUnload();
    }

    // ---------------------------------------------------------------- raw window input → runtime 事件队列
    protected override void OnMouseMove(MouseMoveEventArgs e)
    { base.OnMouseMove(e); _ui?.SetPointerPosition(e.Position.X, e.Position.Y); }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    { base.OnMouseDown(e); _ui?.SetPointerButton(MapButton(e.Button), true); }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    { base.OnMouseUp(e); _ui?.SetPointerButton(MapButton(e.Button), false); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    { base.OnMouseWheel(e); _ui?.SetPointerWheel(e.Offset.Y, e.Offset.X); }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_ui == null) return;
        _ui.SetModifiers(e.Modifiers.HasFlag(KeyModifiers.Shift),
                         e.Modifiers.HasFlag(KeyModifiers.Control),
                         e.Modifiers.HasFlag(KeyModifiers.Alt));
        if (Enum.TryParse<UiKey>(e.Key.ToString(), out var key)) _ui.SetKey(key, true);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_ui != null && Enum.TryParse<UiKey>(e.Key.ToString(), out var key)) _ui.SetKey(key, false);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_ui == null || e.Unicode < 32 || e.Unicode == 127) return;
        try { _ui.AddInputCharacter(char.ConvertFromUtf32((int)e.Unicode)); } catch { }
    }

    private static UiMouseButton MapButton(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton b) => b switch
    {
        OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Right => UiMouseButton.Right,
        OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle => UiMouseButton.Middle,
        _ => UiMouseButton.Left,
    };
}
```

入口：

```csharp
using var window = new MyUiWindow();
window.Run();
```

要点说明：

| 步骤 | 说明 |
| --- | --- |
| `new FontManager(backend, regular, bold, mono, monoBold)` | 字体提供器需要 `IUiTextureService` 上传字形图集；`UiBackend` 直接实现了该接口。路径不存在时回退到系统字体（`FallbackFont`） |
| `new UiRuntime(fonts, theme, icons)` | 构造时立即 `Painter.Begin(FrameBuffer, fonts, icons)`，因此**布局阶段就能测量文本**；`icons` 建议使用 `BuiltInIcons.EnsureDefault()` |
| `_ui.SetViewport(w, h, ratio)` | 每个渲染帧在 `RunFrame` 前调用；逻辑尺寸与像素比变化后运行时会重建裁剪/布局 |
| `_ui.RunFrame(dt)` | 唯一驱动入口；注意输入事件是在 `RunFrame` 开头统一派发的 |
| `_backend.Render(_ui.FrameBuffer, surface)` | 绘制完后立即提交；`FrameBuffer` 内容会在下一帧 `RunFrame` 时重建 |
| 输入转发 | 窗口事件只调用 `SetPointer*/SetKey/AddInputCharacter/SetModifiers`，**不要直接改控件状态**；所有命中/焦点/捕获逻辑由运行时统一处理 |
| 剪贴板 | 如需 `Ctrl+C/V/X` 与文本框剪贴板，在初始化时调用 `_ui.SetClipboard(get, set)`（不设则剪贴板为空） |

## 3. 首帧之前注意

- 控件树在 `RunFrame` 之前构造，布局在第一次 `RunFrame` 的 Layout 阶段完成；**在第一帧之前不要依赖 `Bounds`**（此时还是 0）。
- 如果你在无窗口测试里注入点击，先调用一次 `RunFrame(0f)` 让布局与命中区域生效（原因同上）。
- 所有渲染状态（`_ui.Theme`、`_ui.Width/Height`）在 `RunFrame` 开始后即固定；修改 `Theme` 随时可在下一帧生效。

## 4. 添加交互：绑定、事件与浮层速览

```csharp
// 1) 值绑定：构造时注册一次；之后每帧自动拉取
var nameField = new TextField { Name = "name", Placeholder = "Name…" };
var greeting = new Label();
greeting.BindText(() => $"Hello, {(nameField.Text.Length > 0 ? nameField.Text : "world")}!");
nameField.Changed = v => { /* 每次输入都会回调 */ };
nameField.Submitted = v => { /* Enter 提交且失焦 */ };

// 2) 点击事件 + 原生命令
var del = new Button("Delete", () => { /* ... */ }) { Variant = ButtonVariant.Danger, Icon = "trash" };

// 3) 浮层：确认对话框（Modal + 居中 + 遮罩）
Dialogs.Confirm(ui, "Delete asset?", "This cannot be undone.", "Delete", "Cancel",
    onConfirm: () => DeleteItem(), onCancel: () => { });

// 4) 菜单：左键打开
MenuPopup.Show(ui, anchorRect, new List<MenuItemModel>
{
    new("Duplicate", () => Duplicate()) { Icon = "duplicate", Shortcut = "Ctrl+D" },
    MenuItemModel.Sep(),
    new("Delete", () => Delete()) { Icon = "trash", Shortcut = "Del" },
});
```

继续阅读：[核心概念](Core-Concepts.md) 理解运行时如何驱动这些控件。

## 5. 无窗口试跑（不需要 OGL 窗口）

`UiRuntime` 只依赖 `IFontProvider` 与 `UiIconRegistry`，可以在无窗口测试里驱动：

```csharp
var ui = new UiRuntime(new MyStubFontProvider(), UiTheme.Graphite(), new UiIconRegistry());
var btn = new Button("Click", () => clicks++);
ui.Root.Add(btn);
ui.SetViewport(400, 300, 1f);
ui.RunFrame(0f);                                  // 首帧完成布局
ui.SetPointerPosition(btn.Bounds.Center.X, btn.Bounds.Center.Y);
ui.SetPointerButton(UiMouseButton.Left, true);  ui.RunFrame(1/60f);
ui.SetPointerButton(UiMouseButton.Left, false); ui.RunFrame(1/60f);
// clicks == 1
```

完整测试工具（`StubFont`、`Host`、`Frame` 助手）见 [测试与自动化](Testing-and-Automation.md) 与 `ui/LinkEngine.UI.Trellis.Tests/TestKit.cs`。

## 6. 运行示例工程

仓库自带两个独立示例（共用 `ui/Shared/UiAppHost.cs` 的 `UiAppWindow`，支持 `--capture` 隐藏窗口截图）：

```bash
# 组件画廊：default / menu / dialog / light
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state default
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state dialog --capture gallery.png --frames 40

# Trellis Assets 资产库：default / menu / delete / about / light
dotnet run --project ui/LinkEngine.UI.Trellis.Demo -- --state default
dotnet run --project ui/LinkEngine.UI.Trellis.Demo -- --state delete --capture demo.png --frames 40

# 框架逻辑测试（134 项）
dotnet run --project ui/LinkEngine.UI.Trellis.Tests
```

| 文件 | 内容 |
| --- | --- |
| `ui/Shared/UiAppHost.cs` | 可直接复用的最小宿主：`UiAppWindow` + `HostOptions` + `HostArgs.Parse`（`--state/--capture/--frames/--width/--height`） |
| `ui/LinkEngine.UI.Trellis.Gallery/GalleryApp.cs` | 保留式卡片布局、输入控件、过渡、`KeyedList`、菜单与确认对话框 |
| `ui/LinkEngine.UI.Trellis.Demo/DemoApp.cs` | 三栏资产管理器：菜单栏、搜索、`KeyedList` 卡片网格、绑定式 Inspector、快捷键、删除确认 |
| `ui/LinkEngine.UI.Trellis.Tests/CoreTests.cs` | 布局/控件/运行时/`TextEdit`/主题/动画的断言示例 |
| `ui/LinkEngine.UI.Trellis.Tests/DockTests.cs` | `DockWorkspace` 的停靠、分割、浮动、序列化测试 |

---

[← Wiki 首页](Home.md) · [核心概念 →](Core-Concepts.md)

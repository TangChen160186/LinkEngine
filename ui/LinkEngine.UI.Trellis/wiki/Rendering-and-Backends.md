[← Wiki 首页](Home.md)

# 渲染与后端

Trellis 的绘制分为三层，职责清晰：

```text
控件 OnPaint(UiPainter)          高层原语：矩形/描边/阴影/圆/线/三角/旋转矩形/纹理/文本/图标
        │ 追加命令（带当前裁剪、平移、透明度）
        ▼
UiFrameBuffer                    后端无关的帧命令缓冲：UiCommand[] + payloads + 状态栈
        │ IUiBackend.Render(frame, surface)（每帧一次）
        ▼
UiBackend（OpenGL 4.5）          把命令展开为 SDF 批顶点，一次性提交 GPU
```

- **`UiPainter`**：面向控件的绘制 API，知道字体与图标；`OnPaint` 收到的就是它。
- **`UiFrameBuffer`**：纯数据命令列表（值类型 `UiCommand`），不依赖任何图形 API；可以在无窗口测试中检查。
- **`IUiBackend`**：只有单方法 `Render(UiFrameBuffer frame, in UiSurface surface)`；可以替换成任意渲染技术（OpenGL/Vulkan/软件/WebGL…）。

## 1. `UiPainter` API 速查

| 分类 | 方法 |
| --- | --- |
| 状态栈 | `PushClip(UiRect)` / `PopClip()`、`PushTranslate(dx, dy)` / `PopTranslate()`、`PushOpacity(multiplier)` / `PopOpacity()` |
| 形状 | `FillRect(UiRect, color, radius=0)`、`FillRect(x,y,w,h,color,radius=0)`、`StrokeRect(UiRect, color, thickness=1, radius=0)`、`Circle(cx,cy,r,color)`、`Line(x0,y0,x1,y1,color,thickness=1.5)`、`Triangle(a,b,c,color)`、`RotatedRect(cx,cy,length,thickness,angleRad,color)`、`Shadow(UiRect, radius, blur, opacity=1)` |
| 纹理 | `Texture(textureId, UiRect, tint=null, radius=0, flipY=false)` |
| 文本 | `Font(fs,bold,mono)`、`LineHeight(...)`、`TextWidth(...)`、`TextCenterY(cy,...)`、`Text(text,x,y,color,fs,bold,mono)`、`Label(text,x,y,width,color,fs,bold,mono,align,ellipsis)`、`Ellipsis(...)` |
| 图标 | `DrawIcon(name, x, y, size, color)` |
| 扩展 | `Custom(customId, UiRect bounds, payload = null)` |
| 访问 | `Frame`（`UiFrameBuffer`）、`Fonts`（`IFontProvider`）、`Icons`（`UiIconRegistry`）、`Begin(frame, fonts, icons)` |

坐标全部是**逻辑像素的世界坐标**。`PushTranslate` 之后追加的原语坐标会自动加上平移量，`PushClip` 会把裁剪与当前裁剪求交。
`Shadow(r, radius, blur, opacity)` 以 `r` 为形状矩形在下方绘制柔和阴影（先调 Shadow 再画本体）。

## 2. `UiFrameBuffer` 与命令模型

```csharp
public sealed class UiFrameBuffer
{
    public IReadOnlyList<UiCommand> Commands { get; }
    public IReadOnlyList<object> Payloads { get; }
    public int Count { get; }
    public UiRect CurrentClip { get; }
    public Vector2 Translation { get; }
    public float Opacity { get; }
    public UiSurface Surface { get; }

    public void Begin(in UiSurface surface);          // 清空本帧命令与状态栈
    public void PushClip(UiRect) / PopClip();
    public void PushTranslate(dx, dy) / PopTranslate();
    public void PushOpacity(multiplier) / PopOpacity();

    public void FillRect(UiRect, color, radius=0);
    public void StrokeRect(UiRect, color, thickness, radius=0);
    public void Circle(cx, cy, r, color);
    public void Shadow(UiRect, radius, blur, opacity=1);
    public void Texture(int texture, x, y, w, h, tint?, radius=0, flipY=false, u0=0,v0=0,u1=1,v1=1);
    public void Glyph(atlasTexture, x, y, w, h, u0, v0, u1, v1, color);
    public void Line(x0,y0,x1,y1,color,thickness=1.5);
    public void Triangle(a, b, c, color);
    public void RotatedRect(cx, cy, length, thickness, angleRad, color);
    public void Custom(int customId, UiRect bounds, object payload=null);
    public int CountOf(UiCommandKind kind);
}
```

```csharp
public struct UiCommand
{
    public UiCommandKind Kind;   // Rect / Shadow / Stroke / Texture / Glyph / Line / Triangle / RotatedRect / Custom
    public UiRect Rect;          // 目标矩形（已应用平移；坐标 = 逻辑像素）
    public UiRect Clip;          // 记录命令时的生效裁剪（逻辑像素，与当前平移无关的绝对区域）
    public UiColor Color;        // 已乘以当前 Opacity 的最终颜色
    public float Radius;         // 圆角半径 / 阴影模糊半径（Shadow）
    public float Thickness;      // 描边宽度 / 线宽 / 旋转矩形厚度
    public float Opacity;        // 阴影强度
    public float Angle;          // 旋转矩形角度（弧度）
    public Vector2 P0, P1, P2;   // 线段端点 / 三角形顶点
    public float U0, V0, U1, V1; // 纹理/字形 UV
    public int Texture;          // 纹理 id（Texture/Glyph）
    public int Flags;            // bit0 = flipY（Texture）
    public int CustomId;         // Custom 命令 id
    public int DataIndex;        // Payloads 索引（Custom）
}
```

要点：

- **状态在记录期烘焙**：`PushTranslate` 修改后续命令的 `Rect`/`P` 坐标；`PushClip` 修改后续命令的 `Clip`；`PushOpacity` 乘以颜色 alpha；`UiPainter.Label/Text` 把字符拆成 `Glyph` 命令。
- 一个 `Label` 可能产生多个 `Glyph` 命令；`Shadow` 是单独一条命令（后端用软边 SDF 绘制）。
- `UiFrameBuffer` 在 `UiRuntime.RunFrame` 的 Paint 阶段被 `Begin(surface)` 重置，所以**后端只在 `Render` 调用期间读取它**，不要保留引用跨帧使用。
- `CountOf(kind)` 方便测试（例如验证一个控件确实绘制了文本字形）。

## 3. 后端契约

```csharp
public readonly struct UiSurface
{
    public int LogicalWidth { get; }     // 逻辑像素宽
    public int LogicalHeight { get; }
    public int FramebufferWidth { get; } // 帧缓冲物理像素宽
    public int FramebufferHeight { get; }
    public float PixelRatio => LogicalWidth > 0 ? FramebufferWidth / (float)LogicalWidth : 1f;
}

public interface IUiBackend
{
    void Render(UiFrameBuffer frame, in UiSurface surface);
}

public interface IUiBackendDiagnostics
{
    int DrawCallCount { get; }   // 上一次 Render 的绘制调用数
    int VertexCount { get; }     // 上一次 Render 生成的顶点数
}

public enum UiTextureFormat { R8, RGBA8 }

public interface IUiTextureService
{
    int CreateTexture(int width, int height, ReadOnlySpan<byte> pixels, UiTextureFormat format, bool linearFilter = true, bool clamp = true);
    void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels);
    void DestroyTexture(int texture);
}
```

后端约定：

1. `Render` 假定默认帧缓冲已经由宿主绑定并清屏；后端负责设置自己的 GL 状态（混合、剔除、深度关闭等）并在结束时恢复必要状态或留待下一帧重建（`UiBackend` 每帧显式设置全部状态）。
2. 逻辑像素 → 物理像素：`surface.PixelRatio`。所有坐标（包括 `Clip`）乘该比例；字体图集由 `FontManager` 按 DPR 单独光栅化。
3. `IUiTextureService` 的 `texture` 是后端自定的正整数句柄（0 保留为"无效"）。`R8` 用于字形图集（单通道 alpha），`RGBA8` 用于普通图像；`linearFilter`/`clamp` 控制采样方式。`DestroyTexture` 释放 GPU 资源。
4. `IUiBackendDiagnostics` 是可选的，用于状态栏/性能面板。"`IUiTextureService`"同样可选——不需要纹理/字体时可以只实现 `IUiBackend`，并把 `UiRuntime` 的字体图集 id 视为 0（文本不显示或由后端忽略 `Glyph`）。

## 4. OpenGL 后端 `UiBackend`（`LinkEngine.UI.OpenGL`）

```csharp
public sealed class UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService, IDisposable
{
    public string LastError { get; }
    public float PixelRatio { get; }
    public int LogicalWidth / LogicalHeight / FramebufferWidth / FramebufferHeight { get; }
    public int DrawCallCount { get; }
    public int VertexCount { get; }
    public UiBackend();                                      // 需在已有当前 OpenGL 4.5 上下文的线程调用
    public void Render(UiFrameBuffer frame, in UiSurface surface);
    // IUiTextureService 三个方法 + Dispose()
}
```

内部实现（`SdfBatcher`）：

- **统一 SDF 着色器**：每个顶点 16 个 float（逻辑/像素坐标、局部矩形、圆角半径、颜色、UV、纹理、软边/描边参数、模式），片段着色器用有向距离场绘制圆角矩形、软阴影、描边、纹理、字形与纯色三角形。
  - 模式 0：填充圆角矩形（含圆）；模式 1：纹理四边形；模式 2：R8 字形；模式 3：描边圆角矩形；模式 4：纯色三角形/线段/旋转矩形。
- **批次合并**：保持当前纹理与裁剪矩形，连续同状态命令合并到同一批顶点；`Clip` 变化或纹理切换时开新批。每条命令的 `Clip` 在顶点着色器/片段着色器里以 scissor 或 SDF 裁剪方式生效（后端按裁剪区域设置 scissor）。
- **单次提交**：一帧所有批放在一个 VBO 里，`Render` 内上传一次并逐批 `glDrawArrays`；结束后记录 `DrawCallCount`/`VertexCount`。
- **纹理**：`CreateTexture/UpdateTexture/DestroyTexture` 封装 `GL.GenTexture/TexImage2D/TexSubImage2D`，`R8` 用 `GL.Red` + `R8`，`RGBA8` 用 `GL.Rgba8`；采样参数按 `linearFilter/clamp` 设置。字形图集与 `Texture` 命令共享该服务。
- `LastError` 记录着色器编译/初始化错误（非空时宿主应提示）；`Custom` 命令默认被忽略（只处理内置 8 种命令）。
- 没有调用者提供的 shader 文件：GLSL 源码内嵌在 `UiBackend.cs`（VS 450 core / FS 450 core）。

性能提示：

- 一帧的绘制成本主要由**命令数量与批次切换**决定：同纹理、同裁剪的连续命令会合并。大量纯色矩形/文字通常只有个位数 draw call。
- 避免在 `OnPaint` 中为每个圆角矩形单独用很多不同半径/颜色打乱批次（不会崩，只是批次变多）；大列表使用 `ScrollView` + 裁剪（裁剪会自动把视口外命令在光栅化阶段裁掉，但命令仍会记录；超长列表建议配合 `KeyedList` 做虚拟化由业务层裁剪可见行）。
- 窗口尺寸变化时 `surface` 交给 `Render` 即可，无需手动重建后端。

## 5. 编写自己的后端（骨架）

适合接入非 OpenGL 渲染器（Vulkan、Direct3D、WebGPU、Skia、终端…）。你只需实现 `Render`：

```csharp
public sealed class MyBackend : IUiBackend, IUiTextureService, IUiBackendDiagnostics
{
    public int DrawCallCount { get; private set; }
    public int VertexCount { get; private set; }
    private readonly Dictionary<int, MyTexture> _textures = new();
    private int _nextId = 1;

    public void Render(UiFrameBuffer frame, in UiSurface surface)
    {
        float s = surface.PixelRatio;
        int calls = 0, verts = 0;

        foreach (var cmd in frame.Commands)       // frame.Commands 是值类型快照列表
        {
            // 先应用裁剪（逻辑坐标 → 物理像素）
            var clip = Scale(cmd.Clip, s);
            BeginClip(clip);
            switch (cmd.Kind)
            {
                case UiCommandKind.Rect:
                    DrawRoundedRect(Scale(cmd.Rect, s), cmd.Radius * s, cmd.Color); calls++; verts += 6; break;
                case UiCommandKind.Stroke:
                    DrawRoundedRectOutline(Scale(cmd.Rect, s), cmd.Radius * s, cmd.Thickness * s, cmd.Color); calls++; verts += 48; break;
                case UiCommandKind.Shadow:
                    DrawSoftShadow(Scale(cmd.Rect, s), cmd.Radius * s, cmd.Thickness * s, cmd.Opacity); calls++; verts += 6; break;
                case UiCommandKind.Line:
                    DrawLine(Scale(cmd.P0, s), Scale(cmd.P1, s), cmd.Thickness * s, cmd.Color); calls++; verts += 4; break;
                case UiCommandKind.Triangle:
                    DrawTriangle(Scale(cmd.P0, s), Scale(cmd.P1, s), Scale(cmd.P2, s), cmd.Color); calls++; verts += 3; break;
                case UiCommandKind.RotatedRect:
                    DrawRotatedRect(cmd.Rect.Center * s, cmd.Rect.W * s, cmd.Thickness * s, cmd.Angle, cmd.Color); calls++; verts += 4; break;
                case UiCommandKind.Texture:
                    DrawTexturedQuad(Scale(cmd.Rect, s), _textures[cmd.Texture], cmd.Color, cmd.U0, cmd.V0, cmd.U1, cmd.V1, (cmd.Flags & 1) != 0); calls++; verts += 4; break;
                case UiCommandKind.Glyph:
                    DrawGlyph(Scale(cmd.Rect, s), _textures[cmd.Texture], cmd.Color, cmd.U0, cmd.V0, cmd.U1, cmd.V1); calls++; verts += 4; break;
                case UiCommandKind.Custom:
                    // 自定义命令：cmd.CustomId / frame.Payloads[cmd.DataIndex]
                    break;
            }
            EndClip();
        }
        DrawCallCount = calls; VertexCount = verts;
    }

    private static UiRect Scale(UiRect r, float s) => new(r.X * s, r.Y * s, r.W * s, r.H * s);
    private static Vector2 Scale(Vector2 v, float s) => v * s;

    public int CreateTexture(int w, int h, ReadOnlySpan<byte> pixels, UiTextureFormat format, bool linear = true, bool clamp = true)
    {
        int id = _nextId++;
        _textures[id] = MyGraphics.CreateTexture(w, h, pixels, format == UiTextureFormat.R8, linear, clamp);
        return id;
    }
    public void UpdateTexture(int id, int x, int y, int w, int h, ReadOnlySpan<byte> pixels) => _textures[id].Update(x, y, w, h, pixels);
    public void DestroyTexture(int id) { _textures[id].Dispose(); _textures.Remove(id); }
}
```

接入方式与 `UiBackend` 完全相同：

```csharp
var backend = new MyBackend();
var fonts = new FontManager(backend, regular, bold, mono, monoBold);   // 需要后端实现 IUiTextureService
var ui = new UiRuntime(fonts, UiTheme.Graphite(), BuiltInIcons.EnsureDefault());
// 每帧： ui.SetViewport(w, h, ratio); ui.RunFrame(dt); backend.Render(ui.FrameBuffer, new UiSurface(w, h, fbW, fbH));
```

建议：

- 先实现 `Rect/Stroke/Line/Triangle` 就能看到界面骨架；`Shadow` 可用高斯模糊/多层半透明圆角矩形近似。
- `Glyph` 与 `Texture` 可以把 R8 图集在 CPU 侧展开为 RGBA 上传，或在着色器里采样单通道 alpha。
- 注意 `UiSurface.PixelRatio` 与 `FontManager.SetPixelRatio` 要与窗口 DPI 保持一致。
- 保留 `IUiBackendDiagnostics` 便于接入性能面板。

## 6. 无窗口检查绘制结果

`UiRuntime` 在 `RunFrame` 后 `FrameBuffer.Commands` 即为本帧命令：

```csharp
ui.RunFrame(1f / 60f);
int glyphs = ui.FrameBuffer.CountOf(UiCommandKind.Glyph);
int rects  = ui.FrameBuffer.CountOf(UiCommandKind.Rect);
// 例如断言一个 Label 在宽度为 0 时没有绘制任何字形
```

`UiSurface` 宽高为 0 时 `Begin` 会建立空裁剪（命令仍会记录，`Clip` 为空矩形）。测试里通常调用 `SetViewport(1280, 720)` 让布局与裁剪都有效。

---

[← 文本、字体与图标](Text-Fonts-Icons.md) · [Wiki 首页](Home.md) · [Dock 工作区 →](Dock-Workspace.md)

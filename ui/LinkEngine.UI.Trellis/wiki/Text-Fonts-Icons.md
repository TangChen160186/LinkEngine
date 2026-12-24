[← Wiki 首页](Home.md)

# 文本、字体与图标

文本度量与字形光栅化被抽成 `LinkEngine.UI.Foundation` 里的两个接口（`IUiFont`、`IFontProvider`），
`LinkEngine.UI.Text` 提供基于 StbTrueTypeSharp 的实现。`UiPainter` 只通过这两个接口工作，因此你可以替换成任意字体后端。

## 1. 字体契约

```csharp
public sealed class UiGlyph
{
    public int Codepoint;
    public bool HasBitmap;                 // 无字形的字符（如空格）只有 Advance
    public float X0, Y0, X1, Y1;           // 相对行左上角的逻辑像素偏移
    public float U0, V0, U1, V1;           // 图集 UV
    public float Advance;                  // 前进（逻辑像素）
}

public interface IUiFont
{
    float LogicalSize { get; }
    float Ascent { get; }
    float Descent { get; }
    float LineHeight { get; }              // 逻辑像素行高
    int AtlasTexture { get; }              // 后端纹理 id（0 = 无位图）
    UiGlyph GetGlyph(int codepoint);
    float GetKerning(int a, int b);
    float Measure(string text, int start = 0, int count = -1);
}

public interface IFontProvider
{
    void SetPixelRatio(float ratio);
    IUiFont Get(float logicalSize, bool bold = false, bool mono = false);
}
```

`IUiFont` 实例按 `(logicalSize, bold, mono)` 缓存；`UiPainter.Font(fs, bold, mono)` 取得当前字体用于测量与绘制。

## 2. `FontManager`（`LinkEngine.UI.Text`）

```csharp
public sealed class FontManager : IFontProvider, IDisposable
{
    public float PixelRatio { get; }
    public FontManager(IUiTextureService textures, string regularPath, string boldPath,
                       string monoPath = null, string monoBoldPath = null);
    public static string FallbackFont(bool bold);             // 探测系统字体路径
    public void SetPixelRatio(float ratio);                   // 重建字形缓存（窗口 DPI/像素比变化时调用）
    public void SetFontPaths(string regular, string bold, string mono, string monoBold);
    public IUiFont Get(float logicalSize, bool bold = false, bool mono = false);
    public UiFont GetFont(float logicalSize, bool bold = false, bool mono = false);
    public void Dispose();
}
```

- `regular/bold/mono/monoBold` 是 TTF 文件路径（如 `C:\Windows\Fonts\segoeui.ttf`）。构造与 `SetFontPaths` 时若路径不存在会自动回退：`bold → regular → FallbackFont(true)`，`mono → regular → FallbackFont(false)`。
- 每个字号/字重/等宽组合对应一个 `UiFont`，内部持有 1024×1024 的 R8 字形图集，按需光栅化并通过 `IUiTextureService.CreateTexture/UpdateTexture` 上传。**DPR 大于 1 时**（Retina/HiDPI）要调用 `SetPixelRatio(fbW / logicalW)`，字形按物理像素光栅化保持锐利；布局仍全部使用逻辑像素。
- `Dispose()` 释放纹理与字体缓存；在窗口 `OnUnload` 调用。
- `UiAppHost.cs` 里可以看到完整接线（选字体 → 构造 `FontManager(backend, …)` → 传给 `UiRuntime`）。

### 自定义 `IFontProvider`

测试里用 8px/字符的假字宽即可（`ui/LinkEngine.UI.Trellis.Tests/TestKit.cs`）：

```csharp
sealed class StubFont : IUiFont
{
    public float LogicalSize => 16f;
    public float Ascent => 12f;
    public float Descent => 4f;
    public float LineHeight => 20f;
    public int AtlasTexture => 0;
    public UiGlyph GetGlyph(int cp) => new() { Codepoint = cp, Advance = 8f };
    public float GetKerning(int a, int b) => 0f;
    public float Measure(string text, int start = 0, int count = -1) => (text?.Length ?? 0) * 8f;
}
sealed class StubFonts : IFontProvider
{
    public void SetPixelRatio(float ratio) { }
    public IUiFont Get(float size, bool bold = false, bool mono = false) => new StubFont();
}
```

## 3. 文本测量与排版

`UiPainter` 上的文本相关方法：

| 方法 | 说明 |
| --- | --- |
| `Font(fs, bold, mono)` | 取得 `IUiFont`（`LineHeight`、`Measure`、`Ascent`…） |
| `TextWidth(text, fs, bold=false, mono=false)` | 文本逻辑像素宽度 |
| `LineHeight(fs, bold=false, mono=false)` | 行高（逻辑像素） |
| `TextCenterY(cy, fs, bold=false, mono=false)` | 让文本视觉垂直居中于 `cy` 时对应的**行顶 y**（推荐用它定位文字） |
| `Text(text, x, y, color, fs, bold, mono)` | 单行绘制，`y` 为行顶；返回前进宽度 |
| `Label(text, x, y, width, color, fs, bold, mono, align=0, ellipsis=true)` | 在 `width` 内对齐（0 左 / 1 中 / 2 右）；`ellipsis` 时超出截断并加 `…`；返回绘制宽度 |
| `Ellipsis(text, maxWidth, fs, bold, mono)` | 直接返回省略后的字符串 |

约定：

- **不要硬编码字高**：用 `p.LineHeight(fs)` 或 `p.TextCenterY(cy, fs)` 做垂直居中；不同字体/字号的行高差异很大。
- 文本是单行的；多行段落需要自己按宽度折行（按词折行在编辑器 `AnimatorPanel.Paragraph` / `Dialogs` 中有参考实现）。
- 中文/CJK 字符的 `Measure` 基于实际字形 advance；测试用的 `StubFont` 不做字宽区分。
- `Label` 控件默认自动截断（`Ellipsis = true`）；需要完整显示请给足宽度或自行换行。

## 4. `TextEdit` 编辑模型

`TextField` 与 `NumericField` 共用 `TextEdit`（纯模型，无 UI 依赖），你也可以在自定义编辑控件里使用它。

```csharp
public sealed class TextEdit
{
    public string Text { get; }
    public int Caret { get; }                // 光标位置（0..Length）
    public int Anchor { get; }               // 选区锚点
    public bool HasSelection { get; }
    public int SelStart { get; }             // 选区左端 = min(Caret, Anchor)
    public int SelEnd { get; }
    public string SelectedText { get; }

    public void BeginEdit(string text);      // 重置文本/光标/选区/撤销栈
    public void SetText(string text);        // 只改文本并夹取光标
    public void SetSelection(int anchor, int caret);
    public void SelectAll();
    public void SetCaret(int index, bool extendSelection);
    public void Replace(int start, int length, string replacement);   // 替换并记录撤销快照，光标落在插入内容之后
    public void Insert(string text);         // 替换选区
    public bool Backspace();
    public bool Delete();
    public bool DeleteWordBackward();
    public void Move(int direction, bool extendSelection, bool byWord = false);
    public void MoveTo(int index, bool extendSelection);
    public int PreviousWord(int index);
    public int NextWord(int index);
    public bool Undo();
    public static bool IsWordChar(char c);   // 字母/数字/下划线
}
```

规则：

- 移动光标（`Move/MoveTo/Home/End`）不记录撤销；任何修改文本的操作（`Insert/Replace/Backspace/Delete/DeleteWordBackward/Undo`）会记录快照。
- `extendSelection = true` 移动 `Caret` 保持 `Anchor`；`false` 时同时移动两者。
- `PreviousWord/NextWord`：词内跳跃时先越过当前词，再跳过非词字符。
- 撤销栈为文本快照栈，可反复 `Undo()` 回到编辑开始后的任一状态。

### `TextField` / `NumericField` 的快捷键映射

| 按键 | 行为 |
| --- | --- |
| `Left/Right/Home/End` | 移动 caret（`Shift` 扩展选区；`Ctrl+Left/Right` 按词） |
| `Ctrl+A` / `C` / `X` / `V` / `Z` | 全选 / 复制 / 剪切 / 粘贴（单行：去掉换行）/ 撤销 |
| `Backspace` / `Delete` | 删除选区或字符；`Ctrl+Backspace` 删除前一个词 |
| `Enter` | `TextField`: 触发 `Submitted`、写回绑定并失焦；`NumericField`: 提交解析值并失焦 |
| `Esc` | `TextField`: 还原为聚焦前文本并失焦；`NumericField`: 取消编辑 |
| `Tab` | 不处理，交给运行时移动焦点（失焦会提交） |

剪贴板读写走 `UiRuntime.GetClipboard/SetClipboardText`；未注入（`SetClipboard`）时为空字符串。

## 5. 图标系统

### 5.1 `UiIconRegistry`

```csharp
var icons = new UiIconRegistry();
BuiltInIcons.Register(icons);                 // 注册内置 LE Line 图标族（幂等）
// 或一次到位：
var icons = BuiltInIcons.EnsureDefault();     // 全局共享的已注册实例

icons.Contains("save");
icons.Names.Count;
icons.Draw(p.FrameBuffer, "save", x, y, size, color);
```

| 方法 | 说明 |
| --- | --- |
| `Register(string name, Action<UiIconBuilder> build)` | 用构造器注册新图标 |
| `Register(string name, UiIconDefinition def)` / `Register(def)` | 直接注册定义 |
| `Remove(name)` / `Contains(name)` / `TryGet(name, out def)` / `Get(name)` | 查询 |
| `GetOrFallback(name)` | 未注册时返回默认回退图标（圆角方块+点），**不会抛异常** |
| `Draw(frameBuffer, name, x, y, size, color)` | 低层绘制（`UiPainter.DrawIcon` 是它的便捷封装） |
| `Clone()` | 复制注册表（制作变体主题/测试隔离） |

`UiPainter.DrawIcon(name, x, y, size, color)` / `p.Label(...)` 等都会使用 `UiRuntime.Icons`；未注册名称回退到默认图标而非崩溃。

### 5.2 内置 LE Line 图标族

`BuiltInIcons.Names` 共 78 个图标（24×24 网格、2 单位圆头描边、图形收在 3..21 保持视觉居中）：

- 变换/场景：`hand` `move` `rotate` `scale` `transform` `local` `snap` `grid` `stats` `camera` `light` `sun` `mesh` `cube` `sphere` `capsulecollider` `boxcollider` `spherecollider` `rigidbody` `physics` `gameplay`
- 面板/对象：`component` `gamepad` `game` `scene` `texture` `material` `shader` `shadergraph` `animator` `script` `settings` `inspector` `hierarchy` `console` `rendering` `info` `warning` `error` `success` `lock`
- 操作/文件：`folder` `folder-open` `folder-plus` `save` `copy` `cut` `paste` `trash` `duplicate` `refresh` `locate` `search` `plus` `minus` `close` `check` `eye` `eye-off` `dock` `float` `max`
- 播放/时间轴/标签：`play` `pause` `step` `stop` `record` `frame-first` `frame-prev` `frame-next` `frame-last` `key-add` `tag` `layers`
- 方向：`chevron-down` `chevron-up` `chevron-left` `chevron-right`

### 5.3 自定义图标（`UiIconBuilder`）

图标是**数据化的矢量形状列表**（`UiIconDefinition.Shapes`），与后端无关；`UiIconPainter.Draw` 把它们展开为 `UiFrameBuffer` 的线段/圆/圆弧/圆角矩形/三角形命令。
设计规范沿用 LE Line：24×24 设计网格，线宽 2，坐标留在 3..21 内。

```csharp
// 1) 用构造器组合基本形状（坐标在 24×24 网格内，图形留在 3..21）
icons.Register("badge", b => b
    .RoundRect(4f, 4f, 16f, 16f, radius: 4f)      // 描边圆角矩形（默认线宽）
    .Dot(12f, 12f, 2f));                          // 实心圆点

// 2) 折线：画一个对勾（Poly 接收成对的 x, y）
icons.Register("check-bold", b => b
    .Poly(5f, 12.5f, 10f, 17f, 19f, 7.5f));

// 使用：
p.DrawIcon("badge", x, y, 20f, theme.Accent);
new Button("Fav", ToggleFav, ButtonVariant.Flat, "badge");
```

`UiIconBuilder` 方法：

| 方法 | 说明 |
| --- | --- |
| `Line(x0, y0, x1, y1, width = 0, alpha = 1)` | 线段（圆头） |
| `Poly(params float[] pts)` | 折线（x0,y0,x1,y1,… 成对） |
| `Arc(cx, cy, r, a0, a1, width = 0)` | 圆弧（弧度） |
| `Circle(cx, cy, r, width = 0, alpha = 1)` | 描边圆 |
| `Dot(cx, cy, r, alpha = 1)` / `FillCircle(...)` | 实心圆 |
| `RoundRect(x, y, w, h, radius = 2, width = 0, alpha = 1)` | 圆角矩形（描边） |
| `FillRoundRect(x, y, w, h, radius, alpha = 1)` | 圆角矩形（填充） |
| `Triangle(ax, ay, bx, by, cx, cy, alpha = 1)` | 实心三角形 |

`width = 0` 表示使用默认线宽（按图标绘制尺寸缩放的基础宽度）；`alpha` 用于叠加层次（如阴影/次要部分半透明）。

### 5.4 在控件中使用图标

- 内置控件：`Button.Icon`、`IconButton.Icon`/`IconSize`。
- 自定义绘制：`p.DrawIcon(name, x, y, size, color)`（`color` 是当前图标颜色；`UiPainter` 里没有独立的 tint 状态）。
- 启动时通过 `new UiRuntime(fonts, theme, BuiltInIcons.EnsureDefault())` 传入注册表；未传入时 `UiRuntime` 使用空的 `new UiIconRegistry()`（图标全部回退为默认占位图标）。
- 预览整套内置图标：编辑器 `--demo-ui 20` 的图标总览；示例 Gallery 也使用这些图标。

---

[← 浮层与对话框](Overlays-and-Dialogs.md) · [Wiki 首页](Home.md) · [渲染与后端 →](Rendering-and-Backends.md)

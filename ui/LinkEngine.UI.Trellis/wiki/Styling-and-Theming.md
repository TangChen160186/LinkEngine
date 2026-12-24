[← Wiki 首页](Home.md)

# 样式与主题

Trellis 的样式系统刻意保持简单：**颜色与度量来自 `UiTheme` 语义令牌**，控件通过实例属性覆盖个别外观，
过渡动画由 `Anim` 工具驱动。没有 CSS、没有样式继承链、没有资源字典。

## 1. 颜色 `UiColor`

`UiColor` 是 `LinkEngine.UI.Foundation` 中的值类型（RGBA `float` 0..1）：

```csharp
public struct UiColor
{
    public float R, G, B, A;
    public UiColor(float r, float g, float b, float a = 1f);

    public static UiColor Transparent, White, Black;
    public static UiColor FromHex(string hex);       // "#RRGGBB" / "#RRGGBBAA" / "RGB"
    public string ToHex();                            // "RRGGBB"
    public string ToHexRgba();                        // "RRGGBBAA"
    public Vector3 RGB { get; }
    public Vector4 Vector4 { get; }
    public UiColor WithAlpha(float a);
    public UiColor Lighten(float amount);
    public UiColor Darken(float amount);
    public static UiColor Lerp(UiColor a, UiColor b, float t);
    public float Luminance { get; }                   // 0.2126R + 0.7152G + 0.0722B
    public static UiColor operator *(UiColor c, float s);
    public static UiColor operator *(UiColor a, UiColor b);  // 逐通道相乘（含 alpha）
}
```

```csharp
var bg = UiColor.FromHex("#1E242E");
var hover = bg.Lighten(0.06f);
var overlay = theme.Accent.WithAlpha(0.2f);
var disabled = theme.Text.WithAlpha(0.4f);
```

> 与引擎的 `LinkEngine.Core.Color4` 是两个独立类型（UI 套件不依赖引擎）；需要转换时手动 `new UiColor(c.R, c.G, c.B, c.A)`。

## 2. 主题 `UiTheme`

### 2.1 字号与度量

| 属性 | 默认 | 说明 |
| --- | --- | --- |
| `Name` / `IsLight` | `"Graphite"` / `false` | 名称与明暗标记（`WithAccent` 据此调整透明强调色浓度） |
| `BaseFontSize` | `16` | 基础字号；控件默认文字大小 = `max(11, BaseFontSize - 2)` |
| `SmallFontSize` | `13` | 次要文字（标签、提示、元信息） |
| `HeaderFontSize` | `19` | 标题文字 |
| `CornerRadius` | `6` | 控件圆角（按钮、输入、面板等各自在此基础 ±） |
| `Density` | `1` | 密度因子（供控件/自定义面板按需使用） |
| `FontSmall` / `FontHeader` | 计算值 | `max(10, BaseFontSize-3)` / `max(12, BaseFontSize+3)` |

### 2.2 语义颜色令牌

| 分组 | 令牌 | Graphite 默认 | 用途 |
| --- | --- | --- | --- |
| 表面 | `WindowBg` | `#10141A` | 窗口底色 |
| | `PanelBg` / `PanelAlt` | `#181D25` / `#1E242E` | 面板背景 / 面板内次级区域（工具栏、侧栏） |
| | `ToolbarBg` | `#1A2029` | 顶栏/状态栏 |
| | `PopupBg` | `#212834` | 浮层/弹出卡片 |
| 边框 | `Border` / `BorderSoft` / `BorderStrong` | `#2B3441` / `#222A35` / `#3D495B` | 常规 / 弱 / 强调边框 |
| | `Shadow` | 黑 38% | 阴影基色 |
| | `TooltipBg` | 深色 96% | Tooltip 背景 |
| 文本 | `Text` / `TextDim` / `TextDisabled` | `#E6EBF2` / `#96A3B5` / `#5B6779` | 主文字 / 次要文字 / 禁用文字 |
| 交互 | `Hover` / `Pressed` | `#252E3B` / `#2F3A4A` | 悬停/按压底色 |
| 输入 | `InputBg` / `InputBorder` / `InputFocus` | `#11161D` / `#303B4A` / `#4C9AFF` | 输入框背景 / 边框 / 聚焦边框 |
| 按钮 | `ButtonBg` / `ButtonHover` / `ButtonPressed` | `#252E3B` / `#2E3948` / `#1E2632` | 默认按钮三态 |
| 强调 | `Accent` / `AccentHover` / `AccentSoft` | `#4C9AFF` / `#5FA7FF` / 蓝 22% | 强调色三态 |
| 选区 | `Selection` / `SelectionSoft` | 蓝 30% / 蓝 14% | 选中行底色 / 轻选区 |
| 语义 | `Danger` / `DangerSoft` | `#E5534B` / 红 20% | 错误/危险/删除（`ButtonVariant.Danger`、录制态） |
| | `Warning` / `WarningSoft` | `#E3A341` / 橙 20% | 警告/修改未保存 |
| | `Success` / `SuccessSoft` | `#4CC38A` / 绿 20% | 成功/播放/默认状态 |
| 滚动条 | `ScrollTrack` / `ScrollThumb` / `ScrollThumbHover` | `#11161C` / `#3A4759` / `#4B5B72` | 滚动条 |
| Dock | `MenuBg` | `#1B212B` | 菜单弹层背景 |
| | `TabBarBg` / `TabActiveBg` / `TabHoverBg` | `#151A21` / `#1B222C` / `#1E2530` | 标签栏/活动标签/悬停标签 |
| | `FloatingBg` / `FloatingTitleBg` | `#1B212A` / `#232B36` | 浮动窗口背景/标题栏 |
| | `Splitter` / `SplitterHover` | `#0B0E13` / `#4C9AFF` | 分割条/悬停高亮 |
| 画布 | `NodeCanvasBg` / `NodeGrid` | `#11151B` / `#1C222B` | 节点图画布/网格点 |
| | `LinkColor` | `#8FA3BF` | 连线默认色 |
| | `TimelineBg` | `#141920` | 时间轴背景 |

### 2.3 预设与派生

```csharp
UiTheme.Dark();                        // 等价 Graphite
UiTheme.Graphite();                    // 默认深灰蓝
UiTheme.Midnight();                    // 深蓝紫
UiTheme.HighContrast();                // 高对比（近黑底 + 高亮文字）
UiTheme.Light();                       // 浅色（IsLight = true）
UiTheme.Preset("light");               // "light" / "midnight" / "highcontrast" / 其它 → Graphite
```

`WithAccent(UiColor accent)` 一次性派生以下字段并返回 `this`：`Accent`、`AccentHover`（提亮 0.10）、`AccentSoft`、`Selection`、`SelectionSoft`、`InputFocus`、`SplitterHover`。

`InkOn(UiColor fill)`：根据背景亮度（`Luminance > 0.62`）返回深色或白色前景——用于任意强调色/语义色填充上的对比文字（`Button` 已自动使用）。

```csharp
var theme = UiTheme.Graphite().WithAccent(UiColor.FromHex("#43C59E"));
var textOnAccent = theme.InkOn(theme.Accent);
```

### 2.4 自定义主题

直接修改从预设创建的实例即可（建议写成工厂方法）：

```csharp
public static UiTheme CreateEditorTheme(EditorStyleConfig cfg)
{
    var t = UiTheme.Preset(cfg.Preset);            // Graphite / Light / Midnight / HighContrast
    t.BaseFontSize = Math.Clamp(cfg.FontSize, 11f, 24f);
    t.SmallFontSize = MathF.Max(10f, t.BaseFontSize - 3f);
    t.HeaderFontSize = t.BaseFontSize + 3f;
    t.CornerRadius = Math.Clamp(cfg.CornerRadius, 0f, 14f);
    t.Density = Math.Clamp(cfg.Density, 0.8f, 1.3f);
    t.WithAccent(UiColor.FromHex(cfg.AccentHex));
    return t;
}
```

### 2.5 运行时切换主题

```csharp
ui.Theme = nextTheme;   // 下一帧生效；控件在 OnPaint 中每次都读取 Ui.Theme
```

- **不要在控件构造时缓存主题颜色到字段**（除非你希望它不随主题变化）；在 `OnPaint` / `MeasureCore` 里用 `Ui.Theme`（或 `ControlMetrics.ThemeOf(this)`）取值，主题切换会立即反映。
- 切换主题不需要重建控件树，也不需要手动标脏（颜色不参与布局）；字号变化影响测量时，切换后调用一次 `ui.InvalidateLayout()`。
- 编辑器的 `EditorStyleConfig`（`ProjectSettings/EditorStyle.json`）就是按这个模式映射成 `UiTheme` 的。

## 3. 控件级样式覆盖

每个 `Widget` 都带少量直接样式属性（绘制由控件自己完成）：

| 属性 | 说明 |
| --- | --- |
| `Background` / `BorderColor` / `BorderThickness` / `CornerRadius` | 通用面板/容器外观（`Panel`、自定义控件基类的 `base.OnPaint` 会绘制它们） |
| `Opacity` | `0..1`，整棵子树乘性淡入淡出（`PaintTree` 用 `PushOpacity`） |
| `IsEnabled` | 禁用态：内置控件半透明/忽略输入；自定义控件在 `OnClick` 中检查 |
| `Tooltip` | 悬停提示（沿父链查找第一个非空值） |
| `Cursor` | 悬停时的指针形状（`Arrow/Hand/IBeam/SizeWE/SizeNS/SizeNWSE/SizeNESW/Crosshair/Move`） |
| `Padding` / `Margin` | 布局用，同时影响背景绘制范围（`Bounds` 含 padding） |

内置控件的变体通过属性选择：

```csharp
new Button("Save", Save, ButtonVariant.Primary, "save");
new Button("Delete", Delete, ButtonVariant.Danger);
new Button("More", ShowMore, ButtonVariant.Flat);
new IconButton("record", ToggleRecord) { Toggled = true, Tint = theme.Danger };
new Label("Error") { TextColor = theme.Danger, Mono = true };
new Slider("Exposure", 1f, 0.3f, 2.5f) { Format = "0.00", LabelWidth = 70f };
new NumericField { Prefix = "X", PrefixColor = UiColor.FromHex("#F2645A"), Speed = 0.05f, Format = "0.##" };
```

> 想深度定制某个控件的外观（例如品牌化按钮）时，继承它并重写 `OnPaint`（调用 `base` 或完全自己画）；
> 这是普通继承，不需要任何样式引擎。

## 4. 状态与过渡

### 4.1 状态来源

| 状态 | API | 说明 |
| --- | --- | --- |
| 悬停 | `IsHovered` | `Ui.Hovered == this`（只在没有指针捕获、未被浮层阻挡时更新） |
| 按压 | `IsPressed` | `Ui.PressedWidget == this`（当前按压目标） |
| 焦点 | `IsFocused` | `Ui.Focused == this` |
| 启用 | `IsEnabled` / `IsEffectivelyEnabled` | 后者检查整条父链 |
| 编辑 | `IsEditing`（虚属性） | 编辑型控件重写；`Ui.IsEditing` 沿焦点链汇总 |

### 4.2 `Anim` 工具

```csharp
public enum UiEasing { Linear, QuadIn, QuadOut, QuadInOut, CubicIn, CubicOut, CubicInOut, BackOut, SineInOut, Spring }

Anim.Ease(UiEasing easing, float t);                                  // 缓动曲线 0..1
Anim.Approach(float current, float target, float dt, float speed);    // 指数趋近（帧率无关，差值 < 0.0015 吸附）
Anim.Approach(UiColor current, UiColor target, float dt, float speed); // 颜色趋近
```

- **趋近式（`Approach`）**是 Trellis 控件的默认过渡方式：不需要起止状态管理，每帧在 `OnTick` 里推进一步，天然可打断、可重入。内置 `Button`/`IconButton` 的悬停淡入就是 `_hoverT = Anim.Approach(_hoverT, hovered ? 1f : 0f, dt, 18f)`。
- **时长式（`Tween`）**适合需要精确时长/缓动的值（面板展开、指示条）：

```csharp
public sealed class Tween
{
    public float From { get; } public float To { get; }
    public float Duration { get; set; } = 0.15f;
    public UiEasing Easing { get; set; } = UiEasing.CubicOut;
    public float Elapsed { get; }
    public bool Active { get; }
    public float Value { get; }         // 首帧未初始化时直接返回 To
    public Tween(float duration = 0.15f, UiEasing easing = UiEasing.CubicOut);
    public void Set(float target);      // 首次调用直接吸附；后续从当前值动画到目标
    public bool Tick(float dt);         // 在 OnTick 中推进；返回是否仍在动画
}
```

```csharp
private readonly Tween _panelAnim = new(0.18f, UiEasing.CubicOut);
private bool _expanded;

public override void OnTick(float dt)
{
    _panelAnim.Set(_expanded ? 1f : 0f);
    _panelAnim.Tick(dt);
}

protected override void OnPaint(UiPainter p)
{
    float h = 200f * _panelAnim.Value;   // 用 Value 驱动绘制/布局
    p.FillRect(new UiRect(Bounds.X, Bounds.Y, Bounds.W, h), Ui.Theme.PanelAlt, 6f);
}
```

如果 `Tween.Value` 驱动**布局尺寸**，在 `OnTick` 中当 `Tick` 返回 true 时调用 `InvalidateLayout()`。

## 5. 主题化自定义控件

- 用 `UiTheme` 令牌而不是字面量颜色：`Ui.Theme.PanelAlt`、`Ui.Theme.Accent`、`Ui.Theme.TextDim`、`Ui.Theme.InkOn(theme.Accent)`……
- 主题可能为浅色（`IsLight`）：需要叠加透明色时用 `theme.AccentSoft`/`DangerSoft` 或 `color.WithAlpha(theme.IsLight ? 0.16f : 0.22f)`，避免在浅色背景上直接用深色低透明叠加。
- 字号的语义：主体文字用 `theme.BaseFontSize`，次要信息用 `theme.SmallFontSize`，标题用 `theme.HeaderFontSize`；控件默认字号由 `ControlMetrics.TextSize(widget, overrideSize)` 计算（`max(11, BaseFontSize - 2)`）。
- 圆角：`theme.CornerRadius`；小控件可 `- 2`，胶囊用高度一半。

---

[← 自定义控件](Custom-Controls.md) · [Wiki 首页](Home.md) · [输入与事件 →](Input-and-Events.md)

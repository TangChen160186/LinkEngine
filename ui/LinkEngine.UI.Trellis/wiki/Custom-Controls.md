[← Wiki 首页](Home.md)

# 自定义控件

Trellis 的所有内置控件都是普通 `Widget` 子类——没有隐藏的魔法。自定义控件只需要重写你需要的那几个虚方法。
先选择你的控件属于哪一类：

| 需求 | 做法 |
| --- | --- |
| 只用现有控件拼一个组合（表单行、工具栏按钮组） | 继承 `Panel` 或直接返回一个 `StackPanel` 工厂方法；**不需要**继承 `Widget` |
| 全新的可视化叶子控件（进度环、色板、数值拖拽器） | 继承 `Widget`，重写 `MeasureCore` + `OnPaint` + 需要的输入方法 |
| 自定义布局容器 | 继承 `Panel`，重写 `MeasureCore` + `ArrangeCore`（见 [布局系统](Layout-System.md)） |
| 滚动体/自绘列表里放真实控件 | 继承 `SlotWidget`（见 [布局系统 §5](Layout-System.md)）或自己在 `ArrangeCore` 中 `Measure/Arrange` 子控件 |

---

## 1. 生命周期与可重写成员

```csharp
public abstract class Widget
{
    // 布局
    protected virtual Vector2 MeasureCore(BoxConstraints constraints);
    protected virtual void ArrangeCore(UiRect rect);

    // 绘制
    protected virtual void OnPaint(UiPainter p);            // 先画自己，再画子控件
    protected virtual void OnPaintForeground(UiPainter p);  // 画在子控件之上

    // 命中测试（非矩形控件可重写）
    protected virtual bool HitTestCore(Vector2 point);

    // 帧回调
    public virtual void OnTick(float dt);
    public virtual void OnAttached();
    public virtual void OnDetached();

    // 指针（世界坐标；e.Position / e.PressPosition / e.Delta / e.Modifiers / e.ClickCount）
    public virtual void OnPointerEnter();
    public virtual void OnPointerLeave();
    public virtual void OnPointerMove(PointerEvent e);
    public virtual void OnPointerPressed(PointerEvent e);
    public virtual void OnPointerReleased(PointerEvent e);
    public virtual void OnPointerWheel(WheelEvent e);
    public virtual void OnClick(PointerEvent e);
    public virtual void OnDoubleClick(PointerEvent e);
    public virtual void OnRightClick(PointerEvent e);

    // 键盘 / 文本 / 焦点
    public virtual void OnKeyDown(KeyEvent e);
    public virtual void OnKeyUp(KeyEvent e);
    public virtual void OnTextInput(TextInputEvent e);
    public virtual void OnFocusChanged(bool focused);
}
```

辅助成员：

| 成员 | 用途 |
| --- | --- |
| `Ui` | 运行时（`Ui.Theme`、`Ui.Painter`、`Ui.Hovered`、`Ui.PointerPosition`、`Ui.IsEditing`、`Ui.Overlay`…） |
| `Bounds` / `ContentRect` | 世界坐标外框 / 去掉 `Padding` 后的内容框 |
| `IsHovered` / `IsFocused` / `IsPressed` / `IsEffectivelyEnabled` / `IsAttached` | 状态查询 |
| `CapturePointer()` / `ReleasePointer()` | 指针捕获（拖动期间独占移动事件） |
| `Focus()` / `Blur()` | 请求/释放键盘焦点（`Focusable` 需为 true） |
| `InvalidateLayout()` | 标脏布局（影响测量/排列的状态变化后调用） |
| `PublishRegion(name, rect)` | 在 `OnPaint` 中发布自动化区域 |
| `Ui.Painter`（或 `OnPaint` 的 `p`） | 测量文本/绘制 |

`e.Handle()` 表示事件已处理，停止冒泡并跳过快捷键。

---

## 2. 测量与尺寸约定

- `MeasureCore(BoxConstraints c)` 返回**内容区**期望尺寸（不含 `Padding`/`Margin`；`Widget.Measure` 会自动加上并应用显式 `Width/Height` 与父约束）。
- 想"铺满有界可用空间"时返回约束上限：

```csharp
protected override Vector2 MeasureCore(BoxConstraints c)
    => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
```

- 想"固定高度 + 占满宽度"（滚动体内容常用的写法）：

```csharp
protected override Vector2 MeasureCore(BoxConstraints c)
    => new(c.WidthBounded ? c.MaxWidth : 0f, _contentHeight);
```

- 测量期间可以用 `Ui?.Painter` 计算文本尺寸，但 `Ui` 在未附加时为 null：  
  `float w = (Ui?.Painter.TextWidth(Text, fs) ?? Text.Length * 8f) + 20f;`
- 文本测量应使用 `p.Font(fs, bold, mono)` 的 `LineHeight` / `Measure` 以及 `p.TextCenterY(cy, fs, bold, mono)` 做垂直居中，避免硬编码字高。

---

## 3. 绘制原语（`UiPainter`）

所有绘制坐标是**世界坐标（逻辑像素）**，需要把本地坐标加上 `Bounds.X/Y`。`OnPaint` 中 `Ui.Theme` 可用（也被 `ControlMetrics.ThemeOf(this)` 封装）。

| 方法 | 说明 |
| --- | --- |
| `FillRect(UiRect r, UiColor color, float radius = 0f)`（或 x,y,w,h 重载） | 实心圆角矩形；圆 = 半径取宽高一半或 `Circle` |
| `StrokeRect(UiRect r, UiColor color, float thickness = 1f, float radius = 0f)` | 圆角描边 |
| `Shadow(UiRect r, float radius, float blur, float opacity = 1f)` | 软阴影（画在当前内容下方，先画阴影再画本体） |
| `Circle(float cx, float cy, float radius, UiColor color)` | 实心圆 |
| `Line(float x0, float y0, float x1, float y1, UiColor color, float thickness = 1.5f)` | 线段 |
| `Triangle(Vector2 a, Vector2 b, Vector2 c, UiColor color)` | 实心三角形 |
| `RotatedRect(float cx, float cy, float length, float thickness, float angleRad, UiColor color)` | 旋转矩形（Gizmo 轴、指针） |
| `Texture(int texture, UiRect r, UiColor? tint = null, float radius = 0f, bool flipY = false)` | 后端纹理（`IUiTextureService.CreateTexture` 返回的 id） |
| `Text(string text, float x, float y, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false)` | 单行文本（y 为行顶） |
| `Label(string text, float x, float y, float width, UiColor color, float fontSize = 0f, bool bold = false, bool mono = false, int align = 0, bool ellipsis = true)` | 在宽度内对齐/截断；`align` 0 左 / 1 中 / 2 右 |
| `Ellipsis(string text, float maxWidth, float fontSize, bool bold = false, bool mono = false)` | 返回省略后的字符串 |
| `TextWidth(string, float fs, bool bold = false, bool mono = false)` / `LineHeight(...)` / `TextCenterY(cy, ...)` | 文本度量与居中 |
| `DrawIcon(string name, float x, float y, float size, UiColor color)` | 从 `Ui.Icons` 取图标绘制 |
| `PushClip(UiRect)` / `PopClip()` | 压入裁剪（之后命令都受裁剪；可嵌套） |
| `PushTranslate(float dx, float dy)` / `PopTranslate()` | 平移坐标系 |
| `PushOpacity(float multiplier)` / `PopOpacity()` | 乘性透明度 |
| `Custom(int customId, UiRect bounds, object payload = null)` | 后端特定命令（默认 OpenGL 后端忽略；供自定义后端扩展） |

> 绘制结果只进入 `UiFrameBuffer` 命令列表；不要在 `OnPaint` 里做布局计算或修改非绘制状态（保持绘制为只读视图）。

### 状态过渡

不要手动维护计时器做悬停动画——在 `OnTick` 里用 `Anim.Approach`：

```csharp
private float _hoverT;
public override void OnTick(float dt)
    => _hoverT = Anim.Approach(_hoverT, (IsHovered || IsFocused) && IsEnabled ? 1f : 0f, dt, 18f);
```

绘制时 `UiColor.Lerp(normal, hover, _hoverT)`。需要确定时长的过渡（展开/提示条）用 `Tween`（见 [样式与主题](Styling-and-Theming.md)）。

---

## 4. 交互与事件

### 点击处理模式

```csharp
public override void OnClick(PointerEvent e)
{
    if (!IsEnabled) return;      // 禁用的控件不响应
    Clicked?.Invoke();
    e.Handle();                  // 消费事件，阻止冒泡
}
```

### 捕获指针（拖动）

```csharp
private bool _dragging;

public override void OnPointerPressed(PointerEvent e)
{
    if (e.Button != UiMouseButton.Left || !IsEnabled) return;
    _dragging = true; _startValue = Value; _startX = e.Position.X;
    CapturePointer();
    e.Handle();
}

public override void OnPointerMove(PointerEvent e)
{
    if (!_dragging) return;
    Value = _startValue + (e.Position.X - _startX) * Speed;
    Changed?.Invoke(Value);
    OnPaintValueChanged();      // 若尺寸随值变化 → InvalidateLayout()
}

public override void OnPointerReleased(PointerEvent e)
{
    if (_dragging && e.Button == UiMouseButton.Left) { _dragging = false; ReleasePointer(); }
}
```

注意：

- 鼠标移动事件在捕获后**只**派发给捕获者（即使指针移出控件区域），所以不需要做"是否悬停"判断。
- 左键释放时运行时自动解除捕获；仍需在 `OnPointerReleased` 里复位自己的 `_dragging` 标志。
- 若你希望释放点在控件内时同时触发 `OnClick`，不要再捕获，或像 `NumericField` 那样用 `_suppressClick` 标志抑制拖动后的误点击。

### 键盘与焦点

```csharp
public MyInput() { Focusable = true; }

public override void OnKeyDown(KeyEvent e)
{
    if (!IsFocused || !IsEnabled) return;
    if (e.Key == UiKey.Enter) { Activate(); e.Handle(); }
}
```

- 只有获得焦点的控件（`Focused` 链）能收到按键/文本。左键点击会自动把焦点转给命中目标的最近可聚焦祖先。
- 若控件是**编辑型**并希望运行时把 `Ui.IsEditing` 置为 true（从而暂停宿主快捷键），重写 `public override bool IsEditing => _editing;`。

### 右键 / 滚轮 / 双击

```csharp
public override void OnRightClick(PointerEvent e) { MenuPopup.ShowAtPointer(Ui, BuildMenu(), 200f); e.Handle(); }
public override void OnPointerWheel(WheelEvent e) { _scroll -= e.DeltaY * 42f; InvalidateLayout(); e.Handle(); }
public override void OnDoubleClick(PointerEvent e) { Reset(); e.Handle(); }
```

双击只有在同一控件上 0.32 s 内、位移 ≤ 6 px 的第二次抬起时触发（`e.ClickCount == 2`）；第一次点击仍会产生一次 `OnClick`。
需要"单击延迟确认是否双击"的语义时，在 `OnClick` 里记录 `(Ui.Time, id)`，在 `OnPointerPressed`/`OnClick` 中检测第二次点击——参考编辑器 Inspector 的可双击资产字段实现。

### 命中测试

默认命中区域是 `Bounds` 矩形。圆形/异形控件可重写：

```csharp
protected override bool HitTestCore(Vector2 point)
{
    var c = Bounds.Center;
    return (point - c).LengthSquared() <= Bounds.W * Bounds.W * 0.25f;
}
```

`IsHitTestVisible = false` 让控件完全穿透（装饰层、覆盖文字、拖拽 ghost）。`ClipChildren = true` 会同时裁剪子控件的绘制与命中。

---

## 5. 完整示例 A：星级评分控件

```csharp
public sealed class StarRating : Widget
{
    private int _value;
    private float _hoverT;
    private int _hoverIndex = -1;

    public int Max { get; set; } = 5;
    public float StarSize { get; set; } = 22f;
    public float Gap { get; set; } = 4f;

    public int Value
    {
        get => _value;
        set { int v = Math.Clamp(value, 0, Max); if (v == _value) return; _value = v; Changed?.Invoke(v); }
    }
    public Action<int> Changed { get; set; }

    public StarRating() { Focusable = true; Cursor = UiCursor.Hand; }

    public override void OnTick(float dt) => _hoverT = Anim.Approach(_hoverT, IsHovered ? 1f : 0f, dt, 16f);

    protected override Vector2 MeasureCore(BoxConstraints c)
        => new(Max * StarSize + MathF.Max(0, Max - 1) * Gap, StarSize);

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui.Theme;
        for (int i = 0; i < Max; i++)
        {
            bool on = i < (_hoverIndex >= 0 ? _hoverIndex : Value);
            var col = UiColor.Lerp(t.TextDisabled, t.Warning, on ? 1f : 0f);
            p.DrawIcon(on ? "star" : "star-outline", Bounds.X + i * (StarSize + Gap), Bounds.Y, StarSize, col);
        }
    }

    public override void OnPointerMove(PointerEvent e)
    {
        int idx = (int)((e.Position.X - Bounds.X) / (StarSize + Gap)) + 1;
        _hoverIndex = Math.Clamp(idx, 0, Max);
    }
    public override void OnPointerLeave() => _hoverIndex = -1;
    public override void OnClick(PointerEvent e) { Value = _hoverIndex < 0 ? Value : _hoverIndex; e.Handle(); }
    public override void OnKeyDown(KeyEvent e)
    {
        if (!IsFocused) return;
        if (e.Key == UiKey.Left) { Value--; e.Handle(); }
        else if (e.Key == UiKey.Right) { Value++; e.Handle(); }
    }
}
```

> 内置图标表中没有 `star` 名称时，`DrawIcon` 会回退到默认图标；你可以注册自己的图标（见 [文本、字体与图标](Text-Fonts-Icons.md)）。

## 6. 完整示例 B：自绘列表（点击 / 双击 / 拖拽 + 区域发布）

```csharp
public sealed class ItemList : Widget
{
    private sealed class Item { public string Name = ""; public float Value; }
    private readonly List<Item> _items = new();
    private int _selected = -1, _dragIndex = -1;
    private float _dragStartY, _dragStartValue;
    public Action<int> SelectionChanged;

    protected override Vector2 MeasureCore(BoxConstraints c) => new(240f, _items.Count * 24f + 8f);

    protected override void OnPaint(UiPainter p)
    {
        var t = Ui.Theme; float y = Bounds.Y + 4f;
        for (int i = 0; i < _items.Count; i++)
        {
            var row = new UiRect(Bounds.X + 4f, y, Bounds.W - 8f, 24f);
            if (i == _selected) p.FillRect(row, t.Selection, 4f);
            else if (i == _hoverIndex) p.FillRect(row, t.Hover, 4f);
            p.Label(_items[i].Name, row.X + 8f, p.TextCenterY(row.Center.Y, 13f), row.W - 70f, t.Text, 13f);
            p.Label(_items[i].Value.ToString("0.00"), row.X, p.TextCenterY(row.Center.Y, 12f, false, true), row.W - 8f, t.TextDim, 12f, false, true, 2);
            PublishRegion("item.row." + i, row);        // 自动化区域
            y += 24f;
        }
    }

    private int _hoverIndex = -1;
    public override void OnPointerMove(PointerEvent e)
    {
        _hoverIndex = RowAt(e.Position);
        if (_dragIndex >= 0)
        {
            // 竖直拖动修改选中行的数值
            _items[_dragIndex].Value = MathF.Max(0f, _dragStartValue + (_dragStartY - e.Position.Y) * 0.05f);
        }
    }
    public override void OnPointerLeave() => _hoverIndex = -1;

    public override void OnPointerPressed(PointerEvent e)
    {
        if (e.Button != UiMouseButton.Left) return;
        int idx = RowAt(e.Position); if (idx < 0) return;
        _dragIndex = idx; _dragStartY = e.Position.Y; _dragStartValue = _items[idx].Value;
        CapturePointer(); e.Handle();
    }
    public override void OnPointerReleased(PointerEvent e)
    {
        if (e.Button == UiMouseButton.Left && _dragIndex >= 0) { _dragIndex = -1; ReleasePointer(); }
    }
    public override void OnClick(PointerEvent e)
    {
        int idx = RowAt(e.Position);
        if (idx >= 0) { _selected = idx; SelectionChanged?.Invoke(idx); e.Handle(); }
    }
    public override void OnDoubleClick(PointerEvent e) { /* 例如打开重命名 */ e.Handle(); }
    public override void OnRightClick(PointerEvent e) { /* 例如上下文菜单 */ e.Handle(); }

    private int RowAt(Vector2 p)
    {
        if (p.X < Bounds.X || p.X >= Bounds.Right) return -1;
        int i = (int)((p.Y - (Bounds.Y + 4f)) / 24f);
        return i >= 0 && i < _items.Count ? i : -1;
    }
}
```

要点：

- 自绘区域（列表行、关键帧、Gizmo 手柄）在 `OnPaint` 中调用 `PublishRegion` 后，宿主/测试即可用 `ui.TryGetRect("item.row.0")` 精确点击。
- 在 `OnPaint` 中读取 `Ui.PointerPosition` / `Ui.HasBlockingOverlay` 可绘制悬停高亮；但**事件处理仍由 `OnPointer*` 负责**，不要在绘制里修改状态。
- 拖动超过阈值再进入拖拽会体验更好：记录 `_pressPos`，在 `OnPointerMove` 中判断 `(e.Position - _pressPos).Length() > 6f` 后再 `CapturePointer()`。

## 7. 面板型控件（组合）与滚动体

```csharp
// 组合控件：不需要继承任何类 —— 用工厂把现成控件拼起来，并把需要访问的子控件暴露出去
public sealed class SearchBar
{
    public TextField Field { get; }
    public Button ClearButton { get; }
    public Panel Root { get; }

    public SearchBar(Action<string> onSearch)
    {
        Field = new TextField { Name = "search", Placeholder = "Search…", Height = 28 };
        Field.Submitted = s => onSearch(s);
        ClearButton = new Button("Clear", () => Field.Text = "") { Name = "clear" };
        var row = new StackPanel(UiOrientation.Horizontal, 6f) { Padding = 8f };
        row.Add(Field);
        row.Add(ClearButton);
        Root = row;
    }
}
// 使用：
var bar = new SearchBar(q => Filter(q));
root.Add(bar.Root);
```

> 组合控件最简单的方式是**提供一个静态工厂方法或只读属性返回根 `Widget`**（例如 `public Widget Build() => _root;`），不必为了"组合"而继承任何类。只有需要自定义测量/排列/绘制时才继承 `Panel` 或 `Widget`。

滚动体里混排真实控件请参考 [布局系统 §5 `SlotWidget`](Layout-System.md)。

---

## 8. 自定义控件检查清单

1. `MeasureCore` 尊重 `BoxConstraints`（有界时用 `MaxWidth/MaxHeight`，无界时返回自然尺寸）。
2. 影响测量/排列的状态变化后调用 `InvalidateLayout()`；仅影响绘制的状态不需要。
3. 禁用态（`IsEnabled == false`）在 `OnClick/OnKeyDown` 开头返回，并在绘制中用 `TextDisabled` 等弱化色。
4. 鼠标按下/拖动有明确 `e.Handle()` 与 `CapturePointer()/ReleasePointer()` 配对。
5. 需要键盘操作就设 `Focusable = true`；编辑型控件重写 `IsEditing`。
6. 交互元素设 `Name`（或 `PublishRegion`）便于自动化与浮层锚定。
7. 装饰元素设 `IsHitTestVisible = false`，避免挡住下层点击。
8. 通过 `Ui.Theme` 取色/字号/圆角，不写死颜色。

---

[← 内置控件](Widgets.md) · [Wiki 首页](Home.md) · [样式与主题 →](Styling-and-Theming.md)

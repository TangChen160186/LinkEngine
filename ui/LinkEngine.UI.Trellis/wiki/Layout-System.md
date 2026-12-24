[← Wiki 首页](Home.md)

# 布局系统

Trellis 使用**单遍约束布局**（约束下发测量 → 父级分配排列），概念上类似 Flutter 的 `BoxConstraints` + `Measure/Arrange`，但所有尺寸属性用同一套 `Length` 表达。

## 1. 尺寸类型 `Length`

```csharp
public readonly struct Length
{
    public static Length Auto { get; }                      // 由内容测量决定
    public static Length Px(float value);                   // 固定逻辑像素
    public static Length Percent(float percentOfAvailable); // 父约束的百分比
    public static Length Fill(float weight = 1f);           // 填充剩余空间（按权重分配）
    public static Length Stretch(float weight = 1f);        // Fill 的别名
    public static implicit operator Length(float pixels);   // 隐式 Px
    public static Length operator +(Length l, float offset); // 加偏移
    public static Length operator -(Length l, float offset);
}
```

用法：

```csharp
new Panel { Width = 200, Height = 120 };                       // 隐式 float → Px
new Panel { Width = Length.Percent(50), Height = Length.Fill() };
new Panel { Width = Length.Fill(2), Height = Length.Px(44) };  // Fill 权重 2；固定 44px
new Panel { Width = Length.Fill() + 12 };                      // Fill 结果再加 12px 偏移
```

| 属性 | 默认 | 说明 |
| --- | --- | --- |
| `Width` / `Height` | `Auto` | `Auto` 由 `MeasureCore` 的内容尺寸 + `Padding` 决定 |
| `MinWidth` / `MaxWidth` / `MinHeight` / `MaxHeight` | `0` / `∞` | 自身尺寸限制，在 `Measure` 末尾应用 |
| `Margin` | `0` | 外间距：`Measure` 时从可用空间扣除，`Arrange` 时从外框内缩得到 `Bounds` |
| `Padding` | `0` | 内间距：`Arrange` 时从 `Bounds` 内缩得到 `ContentRect`，传给 `ArrangeCore` |
| `HAlign` / `VAlign` | `Stretch` | 在父面板分配的区域内对齐；`Stretch` 仅在另一轴尺寸为 `Auto` 时拉满 |

`UiEdges` 支持隐式 `float`（四边相同）：`new Panel { Padding = 12 }`，或 `new UiEdges(8, 12, 8, 12)` / `Padding = new UiEdges(left: 8, top: 12, right: 8, bottom: 12)`。

## 2. `BoxConstraints`

```csharp
public readonly struct BoxConstraints
{
    public float MinWidth, MaxWidth, MinHeight, MaxHeight;
    public static BoxConstraints Loose(float maxW, float maxH);    // 0..max
    public static BoxConstraints Tight(float w, float h);          // ==w/h
    public static BoxConstraints Infinite;                         // 0..∞
    public bool WidthBounded / HeightBounded;
    public Vector2 Constrain(Vector2 size);
    public BoxConstraints Deflate(float width, float height);      // 减去 padding 等
    public BoxConstraints WithWidthMax(float maxW) / WithHeightMax(float maxH);
}
```

`MeasureCore` 收到的是**已经扣除自身 margin / padding 与显式尺寸**后的内部约束：
如果控件设置了显式 `Width = 100`，则 `MeasureCore` 收到的 `MinWidth == MaxWidth == 100 - padding.Horizontal`。

## 3. 测量与排列算法

### `Widget.Measure(BoxConstraints c)`

1. 扣除 `Margin` 得到 `maxW/maxH/minW/minH`。
2. 解析显式 `Width/Height`（Px / Percent / Fill；`Fill` 在测量期等价于"占满有界约束"）；得到内部约束。
3. 调用 `MeasureCore(internalConstraints)` 得到内容尺寸。
4. 加上 `Padding` 得自然尺寸；若设置了显式尺寸则用显式值。
5. 应用自身 `Min/MaxWidth/Height`。
6. **父约束最终优先**：`w = clamp(w, minW, maxW)`，`h = clamp(h, minH, maxH)`。
7. 结果写入 `DesiredSize`（含 margin 与 padding）。

### `Widget.Arrange(UiRect outerRect)`

```csharp
_bounds = outerRect.Inset(_margin);       // 世界坐标外框
_contentRect = _bounds.Inset(_padding);   // 内容区
ArrangeCore(_contentRect);                // 子类在这里排列子控件
```

- `ArrangeCore` 拿到的 `rect` 是 **ContentRect**（世界坐标）。
- 自定义 `MeasureCore` 必须尊重约束：通常 `new Vector2(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f)` 表示"铺满"；自定义高度则用 `c.WidthBounded ? c.MaxWidth : 0f` 作为宽度并返回自己的高度。

### 自定义布局面板模板

```csharp
public sealed class EvenRowPanel : Panel
{
    public float Gap { get; set; } = 8f;

    protected override Vector2 MeasureCore(BoxConstraints c)
    {
        float w = 0, h = 0; int n = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            var d = child.Measure(BoxConstraints.Loose(
                c.WidthBounded ? c.MaxWidth : float.PositiveInfinity,
                c.HeightBounded ? c.MaxHeight : float.PositiveInfinity));
            w = MathF.Max(w, d.X); h = MathF.Max(h, d.Y); n++;
        }
        return new Vector2(w * n + Gap * MathF.Max(0, n - 1), h);
    }

    protected override void ArrangeCore(UiRect rect)
    {
        var visible = Children.Where(ch => ch.IsVisible).ToList();
        if (visible.Count == 0) return;
        float w = (rect.W - Gap * (visible.Count - 1)) / visible.Count;
        for (int i = 0; i < visible.Count; i++)
            visible[i].Arrange(new UiRect(rect.X + i * (w + Gap), rect.Y, w, rect.H));
    }
}
```

## 4. 内置面板

### 4.1 `StackPanel`

```csharp
public class StackPanel : Panel
{
    public UiOrientation Orientation { get; set; } = UiOrientation.Vertical; // Vertical / Horizontal
    public float Spacing { get; set; }
    public StackPanel() { }
    public StackPanel(UiOrientation orientation, float spacing = 0f);
}
```

- **主轴**（垂直时的 Y / 水平时的 X）：非 `Fill` 子项先测量并累加；`Fill` 子项按权重瓜分剩余空间（`Fill(2)` 拿两倍）。`Fill` 子项测量时主轴约束为 0，但交叉轴的自然尺寸仍参与父级宽度/高度计算。
- **交叉轴**：`HAlign/VAlign == Stretch && 交叉轴 Length 为 Auto` 时拉满可用交叉轴；`Center/End` 时按测量尺寸对齐；显式宽度/百分比/Fill 时使用该尺寸。
- 子项默认 `HAlign = VAlign = Stretch`，所以垂直 StackPanel 里的控件默认撑满宽度（文本标签、文本框、按钮都一样）。**让按钮/标签保持内容宽度**时设置 `HAlign = UiAlign.Start`。

### 4.2 `WrapPanel`

```csharp
public class WrapPanel : Panel
{
    public float Spacing { get; set; } = 8f;      // 同一行内水平间距
    public float LineSpacing { get; set; } = 8f;  // 行间距
}
```

子项保持测量尺寸；按可用宽度从左到右排，放不下时换行。卡片网格、标签云、图标列表适用。

### 4.3 `GridPanel`

```csharp
public class GridPanel : Panel
{
    public readonly List<Length> Columns;   // 默认所有列 Length.Fill()
    public readonly List<Length> Rows;      // 默认所有行 Length.Auto
    public float ColumnSpacing, RowSpacing;
    public T Cell<T>(T child, int col, int row) where T : Widget;
    public void SetColumn(Widget child, int col);
    public void SetRow(Widget child, int row);
}
```

- 行列定义：`Columns.Add(Length.Px(120))`、`Columns.Add(Length.Fill())`、`Rows.Add(Length.Auto)`、`Rows.Add(Length.Px(40))`；`Auto` 列宽/行高取单元格子项的自然尺寸最大值。
- 单元格子项会被 `Tight` 排列到单元格矩形（子项内的 `HAlign/VAlign` 不再影响单元格，但子项自身尺寸约束仍生效）。
- 未显式设置 `Cell` 的子项不会参与排列，请始终用 `Cell(child, col, row)`。

```csharp
var grid = new GridPanel { ColumnSpacing = 8f, RowSpacing = 6f };
grid.Columns.Add(Length.Px(80)); grid.Columns.Add(Length.Fill());
grid.Rows.Add(Length.Auto); grid.Rows.Add(Length.Auto);
grid.Cell(new Label("Name"), 0, 0);
grid.Cell(new TextField { Name = "name" }, 1, 0);
grid.Cell(new Label("Notes"), 0, 1);
grid.Cell(new TextField { Name = "notes" }, 1, 1);
```

### 4.4 `FreePanel`（绝对定位 + 槽位）

```csharp
public class FreePanel : Panel
{
    // Measure：有界时填满可用空间
    // Arrange：对每个子控件，如果它有槽位（TryGetSlot），就 Tight 测量并 Arrange 到 rect + slot
}
```

子控件用 `Place` 设置槽位（相对父面板的 `ContentRect`）：

```csharp
var free = new FreePanel { Name = "canvas" };
var badge = free.Add(new Label("Badge") { Name = "badge" });
free.Place(badge, 12f, 8f, 80f, 24f);       // x, y, w, h（局部坐标）
free.Place(badge, new UiRect(12f, 8f, 80f, 24f));
```

要点：

- **`Place()` 只记录槽位并标脏布局，不会立刻 arrange**。在 `ArrangeCore`/`OnLayout` 中调用后，本帧的 `FreePanel.ArrangeCore`（或你的 arrange 代码）才负责真正测量与排列。
- 没有槽位的子控件不会被 `FreePanel` 排列（保持 0 尺寸），除非你在子类里自己处理。
- 重写 `ArrangeCore` 的常见模式：

```csharp
public abstract class EditorPanelBase : FreePanel
{
    protected override Vector2 MeasureCore(BoxConstraints c)
        => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);

    protected override void ArrangeCore(UiRect rect)
    {
        OnLayout(new UiRect(0, 0, rect.W, rect.H)); // 用局部坐标 Place 子控件
        base.ArrangeCore(rect);                     // 由 FreePanel 真正测量/排列子控件
    }
    protected abstract void OnLayout(UiRect size);
}
```

### 4.5 `ScrollView`

```csharp
public class ScrollView : Panel
{
    public Widget Content { get; set; }
    public float ScrollY { get; set; }            // 设为超范围会被夹取
    public float LineSize { get; set; } = 42f;    // 每格滚轮滚动距离
    public float MaxScroll { get; }
    public bool ShowScrollBar { get; set; } = true;
    public Action<float> ScrollChanged { get; set; }
    public ScrollView();
    public ScrollView(Widget content);

    public void ScrollToTop();
    public void ScrollToBottom() / ScrollToEnd();
    public void ScrollBy(float dy);
    public void EnsureVisible(float top, float height);
}
```

测量/排列规则：

1. 内容用 `BoxConstraints(0, 宽度, 0, ∞)` 测量——**内容的高度必须由 `MeasureCore` 的返回值决定**（例如自定义内容体重写 `MeasureCore` 返回 `(宽, 内容高度)`，或直接放一个 `StackPanel`）。
2. 内容高度 = `Content.DesiredSize.Y`；`MaxScroll = max(0, contentHeight - 视口高)`。
3. 内容被放在 `(rect.X, rect.Y - ScrollY, rect.W, max(contentHeight, rect.H))`，即**子控件全部用内容坐标**（不要自己减 `ScrollY`）。
4. 滚轮在内容上冒泡到 `ScrollView` 时调用 `ScrollBy(-DeltaY * LineSize)` 并 `e.Handle()`；`ShowScrollBar` 为 true 时绘制 5px 半透明滚动条，支持拖动滑块与点击轨道。
5. `ScrollChanged` 在滚动变化时回调（可用来持久化滚动位置）。

```csharp
var content = new StackPanel { Padding = 12, Spacing = 6 };
for (int i = 0; i < 100; i++) content.Add(new Label($"Row {i}"));
var scroll = new ScrollView(content) { Name = "list" };
scroll.ScrollChanged = y => _lastScroll = y;
```

### 4.6 `KeyedList<T>` 与 `KeyedWrap<T>`

用于**可变长列表/卡片网格**：按 key 复用控件实例，而不是每次重建整棵树。

```csharp
public class KeyedList<T> : StackPanel        // 垂直（可改 Orientation/Spacing）
{
    public KeyedList(Func<T, object> keySelector, Func<T, Widget> viewFactory);
    public void BindItems(Func<IReadOnlyList<T>> source); // 每帧拉取
    public void SetItems(IReadOnlyList<T> items);         // 手动设置
    public void Reconcile();
    public IReadOnlyList<Widget> Views { get; }
    public IReadOnlyList<T> Items { get; }
    public int Count { get; }
    protected virtual void OnReconciled();
}
public class KeyedWrap<T> : WrapPanel           // 卡片网格（Spacing/LineSpacing）
{
    // 同样的构造函数与 API
}
```

协调算法（`Reconcile`）：

- 每帧比较 `items` 与上次的项：**数量相同、每项 `ReferenceEquals` 相同且 key 相同** → 直接跳过（零开销）。
- 否则按 key 建索引：相同 key 且**项引用相同** → 复用旧视图；否则调用 `viewFactory(item)` 新建。
- 视图未命名时自动设为 `item.<key>`；`Clear()` 后按新顺序 `Add` 所有视图（`Views` 与 `Items` 一一对应）。
- 视图工厂里可以对项属性做一次性绑定，也可以直接读取 `item` 构造控件。

```csharp
var list = new KeyedList<AssetItem>(
    keySelector: a => a.Guid,
    viewFactory: a => BuildRow(a));            // 每行复用同一个 Widget 实例
list.BindItems(() => _visibleAssets);          // 模型变化后下一帧自动协调
```

> 提示：`viewFactory` 里如果为每个项建立了 `BindXxx(() => a.Name)` 之类绑定，项对象被回收后视图也被移除（`Clear` 会解除附件并 `OnDetached`），不会有泄漏。

## 5. 在滚动体里放真实控件：`SlotWidget` 模式

`ScrollView` 的内容经常同时包含"自绘背景/行"和"真实控件"。让内容体继承 `Widget` 自行安排槽位即可（`ui/LinkEngine.Editor/Trellis/EditorWidgets.cs` 的 `SlotWidget` 是现成基类）：

```csharp
public class SlotWidget : Widget
{
    protected void ArrangeSlotChildren(UiRect content)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.IsVisible || !TryGetSlot(child, out var slot)) continue;
            var r = new UiRect(content.X + slot.X, content.Y + slot.Y, slot.W, slot.H);
            child.Measure(BoxConstraints.Tight(slot.W, slot.H));
            child.Arrange(r);
        }
    }
}

private sealed class Body : SlotWidget
{
    private readonly MyPanel _p;
    public Body(MyPanel p) { _p = p; }

    protected override Vector2 MeasureCore(BoxConstraints c)
        => new(c.WidthBounded ? c.MaxWidth : 0f, _p.ContentHeight);   // 关键：返回内容总高

    protected override void ArrangeCore(UiRect rect)
    {
        _p.PlaceControls(this, rect.W);   // 内部调用 body.Place(child, x, y, w, h)
        ArrangeSlotChildren(rect);         // 同帧完成子控件排列
    }

    protected override void OnPaint(UiPainter p) => _p.PaintBody(this, p);
}
```

**必须**在 `ArrangeCore` 里调用 `ArrangeSlotChildren`（或手动 `Measure/Arrange`）：`Widget` 基类的 `ArrangeCore` 不会处理槽位，漏掉这一步子控件 `Bounds` 全为 0，点击/输入都不会生效。若 `ContentHeight` 变化，记得 `InvalidateLayout()` 让下一帧重新测量。

## 6. 布局调试清单

| 现象 | 原因 / 解决 |
| --- | --- |
| 子控件 `Bounds` 为 0、点击无反应 | 父控件是自定义 `Widget`/滚动体，只 `Place` 没 arrange → 继承 `SlotWidget` 或手动 `Measure/Arrange` |
| 子控件看不见 | 父控件 `ClipChildren=true` 且子控件超出 `ContentRect`；检查 `ScrollView` 内容高度是否足够 |
| `Fill` 子项高度为 0 | 父面板主轴空间无界（例如在 `ScrollView` 里放了垂直 `StackPanel` + `Fill`），或父级自身没有确定高度 |
| 宽度被拉满 | 子控件默认 `HAlign = Stretch`；改为 `Start`/`Center`/`End` 或给显式 `Width` |
| 布局改动后没刷新 | 自定义控件改了影响尺寸的字段后要 `InvalidateLayout()` |
| 控件重叠 | `FreePanel`/绝对定位坐标错误；或漏设 `GridPanel.Cell` |

---

[← 核心概念](Core-Concepts.md) · [Wiki 首页](Home.md) · [内置控件 →](Widgets.md)

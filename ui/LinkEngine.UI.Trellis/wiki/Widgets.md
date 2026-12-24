[← Wiki 首页](Home.md)

# 内置控件

所有控件位于命名空间 `LinkEngine.UI.Trellis`。它们都继承 `Widget`，因此具备统一的 `Name`、`Tooltip`、`Background/BorderColor/BorderThickness/CornerRadius`、
`IsEnabled/IsVisible`、`Margin/Padding`、`Width/Height`、`HAlign/VAlign` 与全部指针/键盘事件基类行为。
控件的外观全部来自 `Ui.Theme` 的语义令牌（见 [样式与主题](Styling-and-Theming.md)），并自带悬停/按压动画。

> 通用约定：控件的 `Name` 会作为自动化区域发布（`ui.TryGetRect(name)`）；设置 `Focusable = true` 后可获得焦点与键盘交互；
> `BindXxx(...)` 必须在**构造期**调用一次（不要每帧重复调用）。

---

## Label

静态/绑定文本。

| 成员 | 说明 |
| --- | --- |
| `Label(string text = "", float fontSize = 0f, UiColor? color = null, bool bold = false, bool mono = false)` | 构造；`fontSize <= 0` 用主题默认（`max(11, BaseFontSize - 2)`）；`color == null` 用 `theme.Text` |
| `Text` | 文本（setter 自动 `InvalidateLayout`） |
| `FontSize` / `TextColor` / `Bold` / `Mono` | 字体与颜色覆盖 |
| `Align` | `0` 左对齐，`1` 居中，`2` 右对齐 |
| `Ellipsis` | 是否在宽度不足时省略（默认 true） |
| `BindText(Func<string>)` | 每帧拉取文本 |

```csharp
var title = new Label("Inspector", 18f, bold: true) { Align = 0 };
var status = new Label("Ready") { TextColor = theme.TextDim, Mono = true };
status.BindText(() => $"{items.Count} items");
```

- 默认 `IsHitTestVisible = true`。**当 Label 只是装饰并覆盖在其他可交互区域上时，设置 `IsHitTestVisible = false`**，否则会挡住下层控件的点击。
- 默认 `HAlign = Stretch`，在 `StackPanel` 中会占满宽度并按 `Align` 对齐文字；要让它按内容宽度收缩（例如紧跟在按钮旁）设 `HAlign = UiAlign.Start` 并给显式宽度，或放进 `StackPanel(Orientation.Horizontal)`。

---

## Button

```csharp
public enum ButtonVariant { Default, Primary, Danger, Flat }
```

| 成员 | 说明 |
| --- | --- |
| `Button(string text = "", Action onClick = null, ButtonVariant variant = ButtonVariant.Default, string icon = null)` | 构造 |
| `Text` / `Icon` / `Variant` / `FontSize` | 内容与外观 |
| `Clicked` | 点击回调（左键 `OnClick`；若 `Focusable = true` 且获得焦点，Space/Enter 也会触发） |
| `BindEnabled(Func<bool>)` | 绑定启用状态（禁用时半透明且忽略输入） |

样式：`Default`（面板按钮底色 + 边框）、`Primary`（强调色填充，前景用 `InkOn` 自动对比）、`Danger`（危险色）、`Flat`（透明底，只有悬停/按压底色）。
默认测量尺寸：文本宽 + 图标 16(+5) + 左右 24，高度 `max(28, 行高 + 10)`。悬停过渡由 `OnTick` 中的 `Anim.Approach` 驱动。

```csharp
var save = new Button("Save", () => SaveScene(), ButtonVariant.Primary, "save") { Name = "save" };
save.BindEnabled(() => _dirty);
var del = new Button("Delete", DeleteSelected, ButtonVariant.Danger, "trash");
```

> `Button` 默认 **不可聚焦**（不抢焦点，避免工具栏按钮影响文本框焦点）。需要键盘操作时显式设 `Focusable = true`（`DialogPanel` 的按钮就是这样做的）。

---

## IconButton

工具栏/标题栏的小图标按钮。

| 成员 | 默认 | 说明 |
| --- | --- | --- |
| `IconButton(string icon, Action onClick = null, bool toggled = false)` | — | 图标名来自 `UiIconRegistry`（内置 LE Line 图标） |
| `Icon` / `IconSize` | `""` / `15` | 图标名与像素尺寸 |
| `Toggled` | `false` | 开启时画强调色胶囊底 + 强调色图标 |
| `Tint` | `null` | 指定图标颜色（如危险操作用 `theme.Danger`） |
| `Clicked` | `null` | 左键回调 |
| `BindToggled(Func<bool>)` | — | 绑定开关状态 |
| `BindEnabled(Func<bool>)` | — | 绑定启用状态 |

默认测量 `26 × 24`，悬停有淡入底色过渡。没有文字，没有键盘激活；请给它设置 `Tooltip` 与 `Name`。

```csharp
var play = new IconButton("play", TogglePlay) { Name = "tb_play", IconSize = 14f, Tooltip = "Play (F5)" };
play.BindToggled(() => State.Playing);
play.BindEnabled(() => State.Ready);
```

---

## Checkbox

| 成员 | 说明 |
| --- | --- |
| `Checkbox(string text = "", bool isChecked = false, Action<bool> changed = null)` | 构造（始终 `Focusable = true`） |
| `Checked` / `Text` / `FontSize` | 状态与标签 |
| `Changed` | `Action<bool>`，每次切换时回调 |
| `BindChecked(Func<bool> get, Action<bool> set)` | 双向绑定 |
| `Toggle()` | 代码切换并触发回调 |

- 触发方式：左键点击、获得焦点时按 **Space / Enter**。
- 测量：`18 + (文本 ? 6 + 文本宽 : 0)`，高度 `max(22, 行高 + 2)`。方框 15×15，选中时以 `Accent` 填充并画 `check` 图标。
- `Changed`/`BindChecked` 的 `set` 都会被调用（同一次切换中幂等赋值没有问题；不要在 `set` 里写"取反"逻辑）。

```csharp
var shadows = new Checkbox("Cast Shadows", settings.Shadows) { Name = "cast" };
shadows.BindChecked(() => settings.Shadows, v => { settings.Shadows = v; Save(); });
```

---

## Slider

| 成员 | 默认 | 说明 |
| --- | --- | --- |
| `Slider(string label = "", float value = 0, float min = 0, float max = 1, Action<float> changed = null, float labelWidth = 78f)` | — | 左侧可选标签 + 轨道 + 右侧数值文本 |
| `Value` / `Min` / `Max` | `0` / `0` / `1` | 当前值与范围 |
| `Format` | `"0.00"` | 右侧数值文本格式（InvariantCulture） |
| `Label` / `LabelWidth` | `""` / `78` | 标签文字与宽度；`LabelWidth = 0` 时隐藏标签区 |
| `Changed` | `null` | 拖动时持续回调 |
| `BindValue(Func<float> get, Action<float> set)` | — | 双向绑定（**拖动期间暂停拉取**，释放后恢复） |

交互：在轨道区域按下即跳到该位置并捕获指针，拖动持续更新；释放解除。轨道绘制为 4px 圆角条，旋钮半径 6（悬停 6.5，拖动 7）。

```csharp
var exposure = new Slider("Exposure", settings.Exposure, 0.3f, 2.5f, null, 70f) { Name = "exposure", Format = "0.00" };
exposure.BindValue(() => settings.Exposure, v => settings.Exposure = MathF.Round(v * 50f) / 50f);
```

---

## ProgressBar

| 成员 | 说明 |
| --- | --- |
| `Value01` | 进度 `0..1`（绘制时自动夹取） |
| `Color` | 可选填充色，默认 `theme.Accent` |

默认测量 `80 × 6`，圆角由高度一半决定。不做输入。

```csharp
var progress = new ProgressBar { Name = "progress", Value01 = 0.4f };
```

---

## TextField

单行文本输入：caret、选区、撤销、按词导航、剪贴板、Esc 还原、Enter 提交并失焦、水平滚动保持 caret 可见。

| 成员 | 默认 | 说明 |
| --- | --- | --- |
| `TextField(string text = "", Action<string> onSubmit = null)` | — | 构造（`Focusable = true`，`ClipChildren = true`） |
| `Text` | `""` | 当前文本；setter 更新编辑缓冲并标脏布局 |
| `Placeholder` | `""` | 空文本时的占位提示 |
| `Mono` / `FontSize` | `false` / 主题默认 | 字体样式 |
| `Changed` | `null` | 每次文本变化（输入、删除、粘贴、撤销、Esc 还原）回调最新文本 |
| `Submitted` | `null` | 按 Enter 提交时回调 |
| `EditingText` | — | 编辑缓冲中的文本（`TextEdit.Text`） |
| `BindText(Func<string> get, Action<string> set)` | — | 双向绑定（聚焦期间暂停拉取，失焦/提交/取消时写回） |
| `FocusAndSelectAll()` | — | 聚焦并全选（内联重命名常用） |
| `IsEditing` | — | 覆盖为 `IsFocused` |

交互细节：

| 操作 | 行为 |
| --- | --- |
| 单击/拖动 | 获得焦点进入编辑；按下定位 caret，拖动扩展选区（Shift 保持原 anchor） |
| 双击 | 全选 |
| 文本输入 | 替换选区并插入（过滤 `\r\n\t`，Tab 变空格） |
| `Left/Right/Home/End` | 移动 caret；`Shift` 扩展选区；`Ctrl+Left/Right` 按词移动 |
| `Backspace` / `Delete` | 删除选区或相邻字符；`Ctrl+Backspace` 按词删除 |
| `Ctrl+A` / `C` / `X` / `V` / `Z` | 全选 / 复制 / 剪切 / 粘贴 / 撤销（`Ui.SetClipboard` 未设置时剪贴板为空） |
| `Enter` | 调用 `Submitted` 与绑定 set，然后清空焦点（`Submit`） |
| `Esc` | 还原为聚焦前的文本（触发 `Changed` 与绑定 set）并清空焦点 |
| 失焦 | 提交当前文本并触发 `Changed`/绑定 set（点击外部或 Tab 移动焦点都会走到这里） |
| `Tab` | 不处理，交给运行时移动到下一个可聚焦控件 |

```csharp
var name = new TextField { Name = "name", Placeholder = "Object name" };
name.BindText(() => go.Name, v => { if (!string.IsNullOrWhiteSpace(v)) { go.Name = v.Trim(); } });
name.Submitted = v => Commit(v);
```

---

## NumericField

数值输入：**横向拖动擦除（scrub）** + **单击进入键盘编辑**。适合变换、参数、增量等场景。

| 成员 | 默认 | 说明 |
| --- | --- | --- |
| `NumericField(float value = 0, Action<float> changed = null, float speed = 1f, float min = -∞, float max = +∞, string format = "0.##")` | — | 构造（`Focusable = true`） |
| `Value` / `Min` / `Max` | — | 值范围（`SetValue` 自动夹取） |
| `Speed` | `1` | 每像素拖动的变化量；按住 `Shift` ×0.1，`Ctrl` ×5 |
| `Format` | `"0.##"` | 显示格式（InvariantCulture） |
| `Prefix` / `PrefixColor` | `""` / `TextDim` | 前缀标签（如 `X`/`Y`/`Z`） |
| `Mono` / `FontSize` | `true` / 主题默认 | 字体 |
| `Changed` | `null` | 拖动每步、键盘提交时回调 |
| `BindValue(Func<float> get, Action<float> set)` | — | 双向绑定（编辑/拖动期间暂停拉取） |
| `IsEditing` | — | 是否处于键盘文本编辑 |

交互：

| 操作 | 行为 |
| --- | --- |
| 按下并水平移动超过 3px | 进入拖动 scrub，捕获指针；值 = 按下值 + Δx × `Speed` × 修饰键倍率，逐步夹取并回调 |
| 单击（未拖动） | 进入文本编辑（内容为当前格式化值） |
| 编辑中 | 支持 `Ctrl+A` 全选、左右/Home/End 移动、选区替换；**Enter 提交**（解析失败保持原值）；**Esc 取消**；失焦自动提交 |
| 非法输入/空 | 提交时保留原值 |

```csharp
var posX = new NumericField { Name = "pos_X", Speed = 0.05f, Format = "0.##", Prefix = "X", PrefixColor = axisXColor };
posX.BindValue(() => tr.LocalPosition.X, v => { var p = tr.LocalPosition; p.X = v; tr.LocalPosition = p; });
```

---

## Dropdown

下拉选择框。点击展开选项浮层（`Dismissable` Overlay，自动翻转/夹取/可滚动），选中项写回并关闭。

| 成员 | 默认 | 说明 |
| --- | --- | --- |
| `Dropdown(IEnumerable<string> options, int selected = -1, Action<int> changed = null)` | — | 构造 |
| `Options` | `[]` | 只读选项列表 |
| `SelectedIndex` | `-1` | 当前索引（`-1` 显示 `Placeholder`），setter 自动夹取范围 |
| `Placeholder` | `"Select…"` | 未选中时显示文本 |
| `ItemHeight` / `PopupMaxHeight` | `26` / `240` | 列表行高与最大高度（超出可滚轮滚动） |
| `Changed` | `null` | 选中变化回调（键盘上下移动也会触发） |
| `BindSelected(Func<int> get, Action<int> set)` | — | 双向绑定 |
| `SetOptions(IEnumerable<string>)` | — | 替换选项（不改变 `SelectedIndex`） |
| `IsOpen` | — | 弹出列表当前是否打开 |

交互：左键点击展开/收起弹层；弹层为 `Dismissable` Overlay，点击外部或按 `Esc` 关闭（点击外部关闭后事件会穿透到下层控件）。
键盘：`Dropdown` 默认不抢焦点；设置 `Focusable = true` 并聚焦后，`Up/Down` 可移动选中项并触发回调，`Enter/Space` 打开/关闭弹层。
**自动化区域**：弹出时选项行为 `"<控件 Name>.item.<index>"`（例如 `rs_quality.item.0`）；弹层本身 `Name = "<Name>.popup"`。

```csharp
var quality = new Dropdown(new[] { "Low", "Medium", "High" }, 2) { Name = "quality" };
quality.BindSelected(() => (int)settings.Quality, i => settings.Quality = (QualityPreset)i);
```

---

## Panel（样式盒与容器）

`Panel` 是最简单的容器：可设置 `Background`/`BorderColor`/`BorderThickness`/`CornerRadius`/`Padding`，也可以作为自定义面板的基类。
它不排列子控件（子控件请用带布局的面板）。

```csharp
var card = new Panel { Background = theme.PanelBg, BorderColor = theme.Border, BorderThickness = 1f, CornerRadius = 8f, Padding = 12f };
```

---

## 控件速查

| 控件 | 可聚焦 | 关键回调 | 绑定方法 | 典型 Name |
| --- | --- | --- | --- | --- |
| `Label` | 否 | — | `BindText` | — |
| `Button` | 否（可设 `Focusable=true`） | `Clicked` | `BindEnabled` | `save` / `dialog.confirm` |
| `IconButton` | 否 | `Clicked` | `BindToggled` / `BindEnabled` | `tb_play` / `sc_tool_Move` |
| `Checkbox` | 是 | `Changed` | `BindChecked` | `rs_hdr` |
| `Slider` | 否 | `Changed` | `BindValue` | `rs_exposure` |
| `ProgressBar` | 否 | — | — | — |
| `TextField` | 是 | `Changed` / `Submitted` | `BindText` | `name` |
| `NumericField` | 是 | `Changed` | `BindValue` | `pos_X` |
| `Dropdown` | 否（可设 `Focusable=true`） | `Changed` | `BindSelected` | `rs_quality` |

---

[← 布局系统](Layout-System.md) · [Wiki 首页](Home.md) · [自定义控件 →](Custom-Controls.md)

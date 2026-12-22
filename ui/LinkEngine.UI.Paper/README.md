# LinkEngine.UI.Paper — Paper 风格即时 UI 框架

参考 Prowl 引擎 UI 栈（**Paper / PaperUI** 的即时元素树 + **Scaffold** 的复合单位布局 + **Origami** 的控件层设计）
实现的下一代 UI 框架：调用方每帧用流式构建器声明一棵元素树，框架在帧尾统一完成 **样式/过渡 → 布局 → 交互路由 → 绘制**，
只产出一份后端无关的 `UiDrawList`。不引用引擎/图形后端/窗口类型，仅依赖 `LinkEngine.UI.Core`。

```
Prowl                                     LinkEngine（本项目）
─────────────────────────────────────     ─────────────────────────────────────────────
Paper (PaperUI)   即时元素树 / 样式 / 事件  →  ui/LinkEngine.UI.Paper（PaperUi + UiBuilder + 控件 + overlay）
Scaffold          布局引擎（flex/grid）    →  UiLayoutTree + UnitValue（Layout.cs / UnitValue.cs）
Origami            控件库 + 主题          →  PaperTheme + PaperWidgets.cs / PaperOverlays.cs
Quill / Scribe    矢量画布 / 字体          →  UiDrawList + UiSdfBatcher + LinkEngine.UI.Text（复用 Core 后端契约）
```

![Paper UI gallery](../../docs/images/paper-ui-gallery.png)

> 状态：框架完整可用（无窗口测试 233 项断言），且**编辑器本体（全部面板、Paper 原生 Dock 工作区、菜单/弹窗 overlay、主题）已完全运行在 Paper 上**。仓库内另有两个独立可执行示例工程（解决方案文件夹 `UI`）：
> `ui/LinkEngine.UI.Paper.Gallery`（组件画廊）与 `ui/LinkEngine.UI.Paper.Demo`（Paper Assets 资产库小应用）。两者整窗只由 `PaperUi` 驱动，
> 共用 `ui/Shared/PaperAppHost.cs` 最小 OpenGL 宿主，只依赖 Core / Paper / Text / OpenGL / OpenTK，不依赖 `LinkEngine.Editor`。

![Paper UI demo — Paper Assets](../../docs/images/paper-ui-demo.png)

---

## 1. 宿主接入与帧生命周期

框架自己持有输入设备、视口、裁剪/绘制状态与元素树；宿主只负责把原始事件喂进来，并消费 `DrawList`：

```csharp
var ui = new PaperUi(fonts, PaperTheme.Dark(), icons);   // fonts: IUiFontProvider；theme/icons 可省略
ui.SetClipboardHandler(() => hostClipboard, s => hostClipboard = s);   // 文本框剪贴板（可选）

// 每帧（事件可在帧间任意时刻通过 Set* 方法送入，框架自己做边沿锁存）
ui.SetResolution(logicalWidth, logicalHeight, pixelRatio);   // 逻辑尺寸 + 显示缩放
ui.SetPointerPosition(x, y);
ui.SetPointerButton(UiMouseButton.Left, down);               // 按下/抬起边沿、双击检测由框架锁存
ui.SetPointerWheel(deltaY, deltaX);
ui.SetKey(UiKey.A, down);                                    // 按键按下/抬起（重复调用即按键重复）
ui.SetModifiers(shift, ctrl, alt);
ui.AddInputCharacter("text");  /  ui.PushInputText('c');     // 文本输入队列

ui.BeginFrame(deltaTime);          // 推进时间、提升本帧输入边沿、清空上一帧元素/命名表/文本测量缓存、重置 DrawList
   // ---- 本帧用构建器声明元素树（含按自身状态声明或不声明的 overlay 元素）
ui.EndFrame();                     // 样式过渡 → 布局 → 滚动偏移 → 裁剪/命名发布 → 交互 → 图层绘制 → 清理；清空一次性输入边沿
renderer.Render(ui.DrawList, surface);
```

`EndFrame` 内部顺序（对应 Paper 的 `UpdateStyles → ComputeLayout → HandleInteractions → Render`）：

1. **UpdateStyles**：把每个元素本帧声明的样式解析进持久 `UiElementStyle`，推进逐属性过渡。
2. **BuildLayout**：镜像元素树生成 `UiLayoutNode` 树，一次 `UiLayoutTree.Layout` 得到所有元素的世界矩形。
3. **ApplyScrollOffsets**：滚动容器夹取滚动值并把子树矩形上移（用于绘制与命中）。
4. **PublishRectsAndClips**：计算有效图层、裁剪矩形、文本最终排版；发布元素命名表；调用 `OnPostLayout`。
5. **HandleInteractions**：命中测试、hover 路径、按压/点击/拖拽/右键、滚轮、Tab/键盘/文本输入、焦点、Tooltip 计时。
6. **RenderFrame**：按有效图层升序、同层 DFS 顺序绘制（背景/边框/阴影 → 图标 → 文本 → 自定义 `Draw` → 子元素 → `DrawForeground`），最后画 Tooltip。
7. **CleanupFrame**：校验失效的 active/drag/focus 目标，裁剪本帧未重建的样式、存储、动画槽。

**回调时机**：所有 `OnClick` / `OnDragging` / `OnKeyPressed` 等回调都在 `EndFrame` 的交互阶段触发（构建已完成）。
回调里可以改外部状态、读写元素存储；但**不要**再创建元素或调用 `EndFrame`。因为绘制发生在交互之后，回调写入的自定义绘制闭包变量在同一帧就反映到画面上；
而 `Hovered/Active/Focused` 样式链和布局属性按「上一帧的交互结果」求值（下一帧生效）。

**输入设备（全部由框架持有）**：`SetResolution / SetPointerPosition / SetPointerButton / SetPointerWheel / SetKey / SetModifiers /
PushInputText / AddInputCharacter / ClearInput / SetClipboardHandler`；只读状态：`PointerPosition / PointerDelta / LeftDown / LeftPressed /
LeftReleased / RightPressed / DoubleClick / Wheel / ShiftDown / CtrlDown / AltDown / PressedKeys / IsKeyDown / IsKeyPressed`。
`BeginFrame` 把两帧之间锁存的按压/释放/双击边沿提升为本帧状态，`EndFrame` 结束时把指针移到上一帧位置、清空滚轮/按键边沿/文本队列。
独立示例工程里由 `ui/Shared/PaperAppHost.cs` 的 `PaperAppWindow`（OpenTK `GameWindow`）把真实鼠标/键盘/文本事件直接转成上面这些 `Set*` 调用，
并在每帧 `EndFrame()` 后把 `PaperUi.DrawList` 交给 `LinkEngine.UI.OpenGL.UiRenderer`。编辑器（`EditorApplication.Paper.cs`）走同一条路径：
`InputRouter` 把窗口/自动化事件转发给 `PaperUi` 自有输入设备，`RenderEditorFramePaper` 每帧把整窗元素树构建进 `PaperUi` 再交给 `UiRenderer`。

---

## 2. 元素、ID、命名与构建器

- `Box / Row / Column / Grid / Overlay(string id, int intId = 0, [CallerLineNumber] int line = 0)` 创建元素；
  默认 `Column`、宽高 `Auto`、`AlignItems = Stretch`。
- 元素 ID = `HashCode.Combine(父元素 ID, PushId 作用域, id, intId, 调用行号)`，同一父级下重复会抛出带说明的异常。
  循环里重复创建用 `intId`（如 `Row("row", i)`），或 `.Name("pd.row." + i)` 起唯一查找名；`PushId(...)` 提供额外作用域。
- 构建器 `UiBuilder` 流式链式：`using (ui.Row("x").Height(30).Enter()) { ... }`，**`.Enter()` 才把该元素压入父级栈**；
  没有 `Enter`/`using` 的调用是叶子声明（返回的构建器仍可继续链式设置）。
- `MoveToRoot()`：把自己重新挂到根节点（屏幕坐标），配合 `Layer(PaperUi.LayerOverlay)` 声明 overlay——弹窗、菜单、下拉都只是普通元素。
- 根元素（ID=1）默认铺满视口、`Column + Stretch`。
- **元素查找**：`ui.Find("name")` → `PaperElement { Found, Id, Name, Bounds, Center, Contains(point) }`；
  `ui.Find(elementId)` 按数字 ID 取当前/上一帧矩形（控件内锚点用）。字符串 id 自动成为名字（同帧先出现者优先），
  `.Name(...)` 显式覆盖（后声明者覆盖自动名）——同一元素可用作自动化/测试/锚点定位。命名表在布局发布后、交互前生成，因此回调里 `Find(builder.ElementId).Bounds` 就是当前帧矩形。
- 每帧重建元素，持久数据按元素 ID 保存：`UiElementStyle`（过渡值）、上次矩形、hover 计时、任意 `Get/SetElementStorage<T>(key)`（带元素 ID 重载）；
  元素不再出现时在帧尾裁剪。`GetRootStorage/SetRootStorage` 存全局状态。

---

## 3. 布局（Scaffold 语义）

`UnitValue` 把五种分量组合进一个长度：`Px + Pct% + Grow * 剩余份额 + AutoFactor * 内容尺寸 + Shrink 权重`。

```csharp
.Width(UnitValue.Stretch())            // 占满剩余主轴空间（Grow=1；可 Stretch(2) 按权重分）
.Width(UnitValue.Percentage(50) - 8)   // 50% 减 8px
.Width(UnitValue.Auto + 20)            // 内容宽 + 20px
.Size(120, 28) / .Width(120)           // 隐式 float/int → Pixels
.Height(UnitValue.Pixels(200).Shrinkable()) // 空间不足时按 Shrink*基准 比例让步
```

`UiLayoutStyle` 支持的布局属性：

| 类别 | 构建器方法 |
|---|---|
| 容器 | `Row(id)` / `Column(id)` / `Grid(id)` / `Overlay(id)` 创建对应布局的容器；`LayoutType(UiLayoutType)`、`Overlay()`（把当前元素改成叠放）、`Columns(n)`（网格列数）、`ReverseLayout()` |
| 对齐 | `AlignItems(UiAlign.Start|Center|End|Stretch)`、`AlignSelf(...)`、`JustifyContent(UiJustify.Start|Center|End|SpaceBetween|SpaceAround|SpaceEvenly)` |
| 尺寸 | `Width/Height/Size/MinWidth/MaxWidth/MinHeight/MaxHeight(UnitValue)`、`AspectRatio` |
| 间距 | `Padding`（1/2/4 参数：all / (水平,垂直) / (左,上,右,下)）、`PaddingLeft/Top/Right/Bottom`、`Margin*`、`Gap`、`LineGap`（隐含 `Wrap`） |
| 流式 | `Wrap(true)`（主轴换行，`LineGap` 为行距；行内 `Justify` 生效） |
| 绝对 | `PositionType(SelfDirected)` + `Position(x,y)` / `Left/Top/Right/Bottom`（相对父内容盒；`Left+Right` 同时给出时宽度自动拉伸，或 `Right/Bottom` 贴右/下） |
| 其他 | `Visible(false)`、`Clip()`、`Layer(n)`、`ContentSizer(Func<float,float,(float W,float H)?>)` / `ContentSizer(w,h)`、`Scrollable(...)` |

- 尺寸为 **border-box**（`Width` 含 `Padding`）。`Auto` 沿主轴取内容尺寸，交叉轴在 `AlignItems=Stretch` 且为 `Auto` 时撑满行/容器。
- Row/Column 分配：先取每个子元素基准主轴（固定值或自然内容），剩余空间按 `Grow` 权重迭代分配（超过 `Min/Max` 冻结后再分）；
  不足时仅 `Shrinkable` 子元素按 `Shrink * 基准` 让步；无人 `Grow` 时 `Justify` 分配剩余空间。
- 文本元素自动注册内容测量（`Text` + `TextWrap`）；`Icon` 元素为固定 `IconSize`；也可用 `ContentSizer` 自定义。
- 布局引擎 `UiLayoutTree` 是纯函数式一次遍历（每帧重建节点），可独立单测；`UiLayoutTree.Layout(root, w, h)` 把根固定为视口矩形并写入世界坐标 `Rect/ContentRect`。

---

## 4. 样式、状态与过渡

```csharp
using (ui.Box("row").Height(26).Rounded(5)
         .BackgroundColor(theme.ButtonBg).BorderColor(theme.Border).BorderWidth(1)
         .TextColor(theme.Text).Transition(UiProp.BackgroundColor, 0.09f)
         .Hovered.BackgroundColor(theme.ButtonHover).End()      // 上一帧 hover 时生效
         .Active.BackgroundColor(theme.ButtonPressed).End()
         .Focused.BorderColor(theme.Accent).End()
         .If(selected).BackgroundColor(theme.SelectionSoft).TextColor(theme.Accent).End()
         .Enter())
```

- **声明式样式**：`BackgroundColor / BorderColor / BorderWidth / Border / Rounded / BoxShadow(color, blur, dx, dy) / Opacity /
  Translate / Scale / TextColor / FontSize / Bold / Mono / Alignment(UiTextAlignment 九宫格) / TextWrap / TextTruncate / Icon(name,size,color)`。
  未声明的属性每帧回落到默认值（透明背景、主题文字色与字号）；因此 `.If(cond)` 修改的属性需要基础声明提供常态值。
- **状态链**：`Normal`（恒真）、`Hovered`、`Active`、`Focused`、`If(condition)` 返回 `UiStateStyle`；条件在调用瞬间求值
  （前三个查上一帧交互状态），条件为假时链上的 setter 全部为空操作，链尾 `.End()` 回到 `UiBuilder`。同一属性后声明者覆盖前者。
- **过渡**：`Transition(UiProp prop, duration, UiEasing | Func<float,float>)` 可按帧声明在基础链或状态链内。可动画属性：
  `BackgroundColor, BorderColor, BorderWidth, Rounded, ShadowOpacity, Opacity, TextColor, FontSize`；
  目标变化时从当前插值处重新起步，完成时精确吸附目标；首帧直接吸附。`UiElementStyle.IsTransitioning` 可查询。
- **主题 `PaperTheme`**：纯语义属性（`WindowBg / PanelBg / ToolbarBg / PopupBg / Border* / Text* / Hover / Pressed / Input* / Button* /
  Accent* / Selection* / Danger / Warning / Success / Scroll* / Shadow / TooltipBg` + `BaseFontSize / SmallFontSize / CornerRadius / Density`），无 Token 表；
  `PaperTheme.Preset("Graphite"|"Midnight"|"HighContrast"|"Light")`（`Dark()/Graphite()/Midnight()/HighContrast()/Light()` 等价），也可 `new PaperTheme { Accent = … }` 直接覆盖或 `.WithAccent(color)` 派生强调色；`InkOn(fill)` 给出填充上的对比墨色。除通用面外主题还带 Dock/编辑器语义色（`TabBarBg/TabActiveBg/TabHoverBg/FloatingBg/FloatingTitleBg/Splitter/SplitterHover/NodeCanvasBg/NodeGrid/LinkColor/TimelineBg`）。宿主自备主题与切换逻辑（示例工程里 `GalleryApp` / `DemoApp` 各自持有 `_dark/_light` 两套 `PaperTheme` 并按状态选择；编辑器由 `EditorPaperTheme.Create(EditorStyleConfig)` 生成）。
- **动画辅助**：在元素构建作用域内调用（状态存于当前元素 + 调用点/显式 key，元素消失自动清理）：
  `AnimateFloat(target, speed)` 指数追赶、`AnimateBool(target, duration, easing)` 0..1 状态渐变、`AnimateColor(target, speed)` 逐通道平滑。

---

## 5. 事件与交互

| 构建器方法 | 说明 |
|---|---|
| `OnPress / OnRelease / OnClick / OnDoubleClick / OnRightClick` | `Action` 或 `Action<UiClickEvent>`；`UiClickEvent` 含 `ElementId/Rect/PointerPos/Button/DoubleClick` |
| `OnDragStart / OnDragging / OnDragEnd` | 按下后移动超过 4px 进入拖拽：`UiDragEvent{StartPos, PointerPos, Delta(逐帧), TotalDelta(自按下), Phase}`；拖拽后释放不触发点击 |
| `OnHover / OnEnter / OnLeave` | 指针在元素上每帧 `Hover`；进入/离开 hover 路径各一次 |
| `OnScroll` | 滚轮冒泡到最近的处理者（或最近的 `Scrollable` 容器，内层消费） |
| `OnKeyPressed / OnTextInput` | 仅聚焦元素接收（`UiKeyEvent{Key}` / `UiTextInputEvent{Text}`） |
| `OnFocusChange` | `Action<bool>` 或 `Action<UiFocusEvent>` |
| `OnPostLayout` | 布局/滚动/命名发布后回调（`Action<UiRect>`），先于交互与绘制 |

- **命中测试**：按绘制顺序反向（高图层、后创建的兄弟、更深的子元素优先）；跳过 `Disabled` 与 `IsNotInteractable` 元素；
  元素必须同时位于自身矩形与祖先裁剪矩形（`Clip()/Scrollable`）内。装饰性子元素（按钮文字、图标、列表徽标）设为 `IsNotInteractable`，使命中落在可交互的控件盒上。
- **冒泡**：按压/释放/点击/双击/右键沿父链冒泡（`StopPropagation()` 阻止到父级；父级带 `StopPropagation` 时子事件不进入该父级）；拖拽沿父链冒泡但受 `StopDragPropagation()` 限制。滚轮由最近的处理者消费。
- **焦点**：按下 `Focusable()` 元素获得焦点（发 `OnFocusChange(true)`，原焦点元素 `false`）；按下非可聚焦元素或空白清除焦点；`Tab / Shift+Tab` 在可聚焦且启用的元素间循环。`FocusedElementId / ActiveElementId / HoveredElementId / CurrentElementId` 可读；`IsElementHovered/Active/Focused/Dragging/FocusWithin(id)` 与构建器的 `IsHovered/IsActive/IsFocused/LastBounds` 供状态判断。
- **点击模型**：左键在元素上按下 → `Active`；仍在元素（或其后代）上释放且未发生拖拽 → `OnRelease` → `OnClick`（双击时再 `OnDoubleClick`，`ClickEvent.DoubleClick=true`）。
- **禁用的元素**：`.Disabled()` 设置 `Disabled` 并阻挡交互（`Enabled(false)` 为别名）；控件层通常同时降低 `Opacity`。

---

## 6. 叠加层与滚动：全部是普通元素

新框架**没有弹窗管理器 / 菜单队列 / 隐藏的 auto-close 状态**。叠加层就是图层更高、挂在根节点上的普通元素，由调用方自己的状态决定这一帧声明不声明：

```csharp
if (_menuOpen)
{
    // 透明全屏护盾：盖住下层命中（阻止 hover/点击穿透）；按下时执行回调（关闭菜单），不会触发下层控件
    ui.Backdrop("menu.backdrop", () => _menuOpen = false);                    // 可选 dim: 0..1 黑色遮罩
    using (ui.PopupPanel("menu.panel", x, y, 220).Padding(4).Gap(1).Enter())   // 根坐标 + overlay 层 + 弹窗表面样式（底/边/圆角/阴影/裁剪）
    {
        ui.MenuItem("item", 0, "New Scene", () => { _menuOpen = false; NewScene(); }, "Ctrl+N", "scene").Name("menu.item.0");
        ui.MenuItem("item", 1, "Delete",     () => { _menuOpen = false; Delete();   }, "Del",    "trash").Name("menu.item.1");
    }
}
```

- `MoveToRoot()`：构建器/element 从当前父级重新挂到根，配合 `Layer(PaperUi.LayerOverlay)` 即成为屏幕坐标 overlay。
- `Backdrop(id, onPress = null, dim = 0f)`：全视口护盾元素（`LayerOverlay`、根级）。拦截其下所有命中；`onPress` 在左键按下时触发；`dim` 给黑色遮罩透明度。
- `PopupPanel(id, x, y, width, height = null)`：overlay 层的浮层盒（根坐标；宽度显式、高度默认随内容），套用 `Theme.PopupBg/BorderStrong/圆角+2/阴影/Clip`；继续链式加 `Padding/Gap` 与子元素即可。
- `MenuItem(id, intId, label, onInvoke, shortcut = null, icon = null, enabled = true, checkedFlag = false, height = 26f)`：菜单行控件（图标/文本/弹性空白/快捷键/勾选、hover/active 状态、禁用不可点）。
- 对话框 = `Backdrop(..., dim: 0.35f)` + 居中的 `PopupPanel` + 普通 `Button`；关闭逻辑就是改调用方自己的 bool。
- **Tooltip**：`.Tooltip("text")`；悬停同一元素累计 0.35s 后绘制在指针旁（夹取到视口）；`TooltipText` 可查询当前显示文本；离开清零；overlay 护盾会遮住下层元素的悬停因此不会误显示。
- **Dropdown**（`id` 触发器 / `id.popup` 列表 / `id.item.N` 选项 / `id.backdrop` 护盾）：打开时声明 `Backdrop` + `PopupPanel`（锚点取触发器上一帧矩形，底部空间不足时向上翻转，超过 `maxHeight` 可滚动），选择选项后写回索引并关闭；外部按下命中护盾关闭（不透传）。
- **Scroll**：`Column("list").Scrollable(() => scroll, v => scroll = v, line: 42f)`（或 `.Scrollable(line)` 用元素内部存储，`GetScrollOffset(id)` 读取）。
  内容超出时裁剪并按 `-scroll` 平移后代矩形（绘制、命中、`Find` 结果一致），右侧绘制细滚动条；滚轮在悬停于任意后代时由最近容器消费，按 `line` 像素滚动并夹取到 `[0, maxScroll]`。

### 6.1 Dock 工作区 `PaperDockWorkspace`（PaperDock.cs）

用 Paper 元素实现的停靠工作区（编辑器工作区与任意多面板应用可用）：

```csharp
var ws = new PaperDockWorkspace();
ws.RegisterPanel(new PaperDockPanel { Id = "console", Title = "Console", Icon = "console", Build = ui => { /* 用 Paper 构建器声明面板内容 */ } });
ws.SetLayout(PaperDockWorkspace.Split(true, (PaperDockWorkspace.Leaf("left", "hierarchy", "console"), 0.24f), (centerLeaf, 0.52f), (rightLeaf, 0.24f)));
// 每帧：在某容器元素作用域内调用（填满父容器）
ws.Build(ui);
```

- 数据结构：`PaperDockNode` / `PaperDockLeaf{Id,Tabs,ActiveTab}` / `PaperDockSplit{Horizontal,Children,Ratios}` / `PaperDockFloating`；API：`RegisterPanel/GetPanel/HasPanel/Panels`、`Leaf(id, tabs…)`、`Split(horizontal, (node, ratio)…)`、`SetLayout/ClearLayout`、`OpenPanel(id, targetLeafId, DockZone)`、`OpenPanelFloating(id, rect)`、`ClosePanel`、`ActivatePanel`、`IsPanelOpen`、`GetActiveTab`、`ResetInteraction`。
- 布局：横向/纵向分栏用 `Row/Column` + 子元素 `Grow = ratio`（权重自动归一），4px 分割条元素可拖拽（`OnPress` 开始拖拽，帧首轮询指针更新 Ratios）。
- 标签页：标签为 Paper 元素（图标/标题/关闭钮），点击激活；按住移动超过 5px 拆为浮动窗口并跟随指针；右键弹声明式上下文菜单（`Backdrop` + `PopupPanel` + `MenuItem`："Float in New Window" / "Close"）；拖出后释放离引导区即保持浮动。
- 浮动窗口：`MoveToRoot()` + `Layer(LayerOverlay)` 的 Paper 列（标题栏可拖动/双击停靠、`dock`/`close` 按钮、右下角缩放手柄、内容区执行面板 `Build`）。
- 五向停靠引导：拖动浮动窗口经过停靠叶子时，在该面板内容中心显示 上/左/中/右/下 五个按钮（`Draw` 自绘小图标），松开命中某一按钮即停靠到对应方向，否则保持浮动。
- 稳定命名（供自动化/截图）：`dock.<leafId>`、`dock.<leafId>.content`、`dock.tabs.<leafId>`、`tab.<panelId>`、`dock.splitter.<splitId>.<i>`、`window.<panelId>` / `.title` / `.dock` / `.close` / `.content`、`dock.drop.<center|left|right|top|bottom>`、`dock.menu.panel` / `.float` / `.close`、`dock.empty`。
- 面板内容在叶子内容元素的 builder 作用域内构建（`panel.Build(ui)`），所以面板内部就是普通 Paper 元素/布局/控件；面板构建异常被捕获记入 `LastError` 并在面板内显示错误文本，不会中断整帧。

---

## 7. 内置控件（PaperWidgets.cs）

所有控件由公开构建器 API 组合/自绘，状态存在元素存储、数值通过 getter/setter 委托读写，因此不绑定特定数据结构：

| 控件 | 签名（节选） | 行为 |
|---|---|---|
| `Button` | `Button(id, label, onClick, variant, icon: string, tooltip, enabled, height)` | 变体 `Default/Primary/Danger/Flat`；Hover/Active/Focused 状态链 + 颜色过渡；禁用时 0.5 不透明度且不接收交互 |
| `IconButton` | `IconButton(id, icon, onClick, toggled, enabled, tint, iconSize, tooltip, size)` | 方形图标按钮，`toggled` 显示强调色药丸 |
| `Checkbox` | `Checkbox(id, get, set, label, enabled, style = Checkbox|Switch)` | 点击或 `Space` 切换；可访问 |
| `Slider` | `Slider(id, get, set, min, max, format, label, enabled, labelWidth)` | 轨道名 `id.track`、数值名 `id.value`；按下、从轨道起拖、拖拽中更新数值 |
| `ProgressBar` | `ProgressBar(id, value01, color, height)` | 背景 + 进度填充 |
| `TextField` | `TextField(id, get, set, placeholder, enabled, mono, fontSize)` | 点击聚焦并进入编辑；实时写回 setter；`Enter` 提交、`Esc` 还原到编辑前文本、失焦提交；选区（`Shift+方向`、双击、`Ctrl+A`）、剪贴板（`Ctrl+C/X/V`，走 `GetClipboard/SetClipboard`）、按点击位置摆放光标、水平滚动保持光标可见；`PaperUi.IsEditing` 标记编辑中 |
| `NumericField` | `NumericField(id, get, set, speed, min, max, format, enabled, prefix, prefixColor, mono, fontSize)` | 水平拖动按 `speed`/像素调整（`Shift ×0.1`、`Ctrl ×5`，自按下点累计）；单击进入文本编辑（可带 `X/Y/Z` 类彩色前缀），实时解析预览，`Enter` 提交、`Esc` 还原、失焦提交 |
| `Dropdown` | `Dropdown(id, get, set, options, enabled, itemHeight, maxHeight)` | 见 §6 |
| `Label / Separator / Spacer` | `Label(id, text, fontSize, color, bold, mono, dim)` 等 | 便捷叶子元素（不可交互） |

文本输入型控件编辑时把 `IsEditing` 置位；编辑内容与光标在绘制阶段根据实时状态绘制（同一帧生效）。
自定义控件不需要继承任何基类：用构建器组合元素，或在一个元素上注册 `Draw / DrawForeground` 回调直接写 `UiDrawList`。

---

## 8. 绘制契约与后端

`PaperUi.DrawList` 仍是 `UiDrawList`（纯数据命令 + 有效裁剪）：背景圆角矩形、描边、阴影（`BoxShadow` 偏移通过平移矩形实现，颜色透明度作为阴影强度）、
文本字形（`UiTextDrawing` 逐字形 `DrawGlyph`，裁剪到元素矩形，溢出省略号/换行/九宫格对齐）、数据化 LE Line 图标（`UiIconRegistry` 绘制）、自定义绘制回调。
`IUiRenderer` 无需任何改动，`LinkEngine.UI.OpenGL.UiRenderer` 直接消费。`Opacity` 沿子树相乘（含自定义绘制的背景/边框/文本/图标；回调内自绘颜色由回调自行负责）。
图层：`Layer=0` 基础；`PaperUi.LayerOverlay=100`（overlay 元素）；`LayerTopmost=200`。子元素有效图层 = `max(父有效图层, 自身 Layer)`，高图层在低图层全部绘制完后按 DFS 顺序绘制，命中测试按相反顺序优先。
`PaperUi` 的输入、视口、绘制列表与裁剪状态完全由框架持有；查询 API 是 `Find(name)` / `Find(elementId)` / `TooltipText` / `GetElementStyle(id)` 等。

---

## 9. 测试与独立示例工程

```bash
dotnet run --project ui/LinkEngine.UI.Paper.Tests      # 233 项断言，无窗口、固定步进字体，RESULT: PASS (233 checks)

# 组件画廊（1360x860 默认窗口；--state default|menu|dialog|light）
dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state default
dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state menu --capture gallery.png --frames 40

# Paper Assets 资产库小应用（--state default|menu|delete|about|light）
dotnet run --project ui/LinkEngine.UI.Paper.Demo -- --state default
dotnet run --project ui/LinkEngine.UI.Paper.Demo -- --state delete --capture demo.png --frames 40
```

- `ui/LinkEngine.UI.Paper.Tests`：`UnitValue`；布局（grow/收缩/最大约束冻结/padding+gap/justify/align/wrap/grid/overlay/绝对锚定/宽高比/百分比/内容测量/隐藏/反向/嵌套）；
  运行时（元素注册与绘制、重复 ID 抛错、intId 与 `PushId` 作用域、存储裁剪、状态样式、过渡插值/完成/回退、图层优先级与绘制顺序、透明度相乘、`Animate*`、`Draw/DrawForeground` 顺序、隐藏）；
  事件（按压/释放/点击/hover 计数/焦点/冒泡/`StopPropagation`/右键/双击/拖拽状态机与累计量/Tab 与 Shift+Tab/键入与文本输入）；
  控件（按钮变体与禁用、复选/开关、滑块点击与拖拽、进度条、文本框编辑/选区/剪贴板/Esc 还原/回车提交/光标定位、数值框输入/拖动/还原、下拉打开/选择/外部关闭/吞点击、滚动夹取与裁剪命中、overlay 元素（Backdrop+PopupPanel+MenuItem）打开/锚点/外部关闭吞点击/调用方状态关闭、Tooltip 延迟与 `TooltipText`、文本对齐/截断/换行/省略号、主题预设与属性覆盖、命名查找与裁剪清理）；
  Dock 工作区（三栏加权布局与 4px 分割条、标签激活、分割条拖拽调整比例、标签右键菜单浮出/停回、关闭按钮、拖出标签变浮动窗口、悬停叶子显示五向引导、投放右引导拆分叶子、程序化开关面板与空布局占位）。
- `ui/LinkEngine.UI.Paper.Gallery`（`GalleryApp`）：整窗组件画廊——控件卡片（按钮/复选/开关/滑块/文本框/数值框/下拉/图标按钮）、业务与状态色板（Default/Primary/Danger/Flat/Disabled + Hover/Active/Focused 状态说明）、过渡与动画（`AnimateColor/Float/Bool` + 进度条）、可滚动列表（虚拟滚动 28 行、选中/悬停/徽标）、overlay 演示（Popup panel / Open a dialog）。
  `--state`：`default` 默认；`menu` 顶栏 Menu 按钮打开菜单 overlay（`Backdrop` + `PopupPanel` + `MenuItem`：图标、快捷键、禁用项）；`dialog` 居中确认对话框；`light` 浅色主题。
- `ui/LinkEngine.UI.Paper.Demo`（`DemoApp`，"Paper Assets"）：只用一个 `PaperUi` 搭出的完整小应用——标题菜单栏（File/Edit/View/Help，菜单项由调用方 `_menuKind` 状态声明 overlay）、搜索框、主题切换、新建/复制/删除、分类侧栏（All/Models/Textures/Audio/Scripts/收藏 + 容量条）、排序工具栏 + 自动换行卡片网格（`Row + Wrap + LineGap` + 滚动）、右侧 Inspector（名称/类型/大小/评分/收藏/标签/复制/删除）、状态栏（元素数/帧耗时/主题）、状态栏快捷键（`Ctrl+N` 新建、`Ctrl+D` 复制、`Delete` 删除、`Esc` 关闭 overlay）；删除确认与 About 对话框同样由自身状态声明 `Backdrop` + `PopupPanel`。
- 两个示例都由 `ui/Shared/PaperAppHost.cs` 驱动：`PaperAppWindow` 创建 `UiRenderer` + `FontManager` + `PaperUi`（主题工厂、`BuiltInIcons.EnsureDefault()`），把 OpenTK 的鼠标/滚轮/键盘/文本事件转发给 `PaperUi` 自有输入设备（`SetResolution/SetPointerPosition/SetPointerButton/SetPointerWheel/SetKey/SetModifiers/AddInputCharacter`），并在 `--capture` 模式下以固定 `1/60s` 步长隐藏窗口渲染 N 帧后自行编码 PNG 保存。`GalleryApp` / `DemoApp` 只写声明式 UI 代码，不接触窗口、GL 或字体细节。
- 公共参数：`--state <name>`、`--width N`、`--height N`、`--capture out.png --frames N`、`--help`。

![Paper UI gallery dialog](../../docs/images/paper-ui-dialog.png)

![Paper Assets delete dialog](../../docs/images/paper-ui-demo-dialog.png)

---

## 10. 扩展约定

- Core 不引用任何引擎/图形/窗口类型；新绘制能力先扩展 `UiDrawList`（或 `DrawCustom`），不要给 `IUiRenderer` 加方法。
- 新控件优先用 `PaperWidgets.cs` 的方式：构建器组合 + 元素存储 + getter/setter +（必要时）`Draw` 回调；overlay 用 `Backdrop`/`PopupPanel` 并在调用方状态里开关。
- 新控件/overlay 的元素用 `.Name(...)` 暴露稳定查找名，供自动化与锚点使用；断言加在 `ui/LinkEngine.UI.Paper.Tests`；需要在真实窗口/真实输入路径上演示的能力加在 `GalleryApp` 或 `DemoApp` 并补一个 `--state`（通过 `--capture` 出图核对）。
- 示例工程与框架代码只依赖 `LinkEngine.UI.Core`/`LinkEngine.UI.Paper`/`Text`/`OpenGL`/OpenTK；编辑器的输入枚举、主题、资产数据等引擎相关类型不进入 `ui/` 框架本体（`GalleryApp`/`DemoApp` 只使用框架自带数据模型，如 Demo 自己的 `Asset` 记录）。

[← Wiki 首页](Home.md)

# 核心概念

理解下面六件事，就能顺畅使用 Trellis：**保留模式对象树**、**帧管线**、**绑定**、**布局**、**输入路由**、**绘制与区域**。

## 1. 保留模式（Retained Mode）

你在启动时（或面板切换时）构造一次控件树：

```csharp
var panel = new StackPanel { Padding = 12f, Spacing = 6f };
panel.Add(new Label("Title").Named("title"));
panel.Add(new Button("Save", Save) { Name = "save" });
root.Add(panel);
```

之后的每一帧，框架都不会重新执行你的构建代码。控件以自己的字段/绑定值作为状态来源，通过 `OnPaint` 把当前状态
画出来；只有**布局参数变化**时才重新测量与排列；只有**绘制**每帧发生（命令缓冲每帧重建）。

与即时模式（如 Dear ImGui）的区别：

| 维度 | 即时模式 | Trellis 保留模式 |
| --- | --- | --- |
| 控件状态 | 每次重建时散落在局部变量/字段 | 存在 `Widget` 实例里（`Text`/`Value`/`Checked`…） |
| 焦点/捕获/滚动 | 靠 id + 每帧轮询 | 运行时持有 `Focused`/`Captured`，控件有稳定身份 |
| 布局 | 每帧声明布局树 | `Measure/Arrange` 只对脏子树重算 |
| 浮层 | 每帧声明 Backdrop（易延迟一帧） | `OverlayService` 持久栈，输入阶段同步开关 |
| 与 MVVM 的关系 | 不适用 | 介于 WinForms 与 WPF 之间：直接事件/属性 + 拉取式绑定，无需 XAML/INotifyPropertyChanged/依赖属性 |

## 2. 对象模型

```text
UiRuntime
├─ Root : Panel（RootWidget，把直接子控件铺满视口）
│   └─ Widget 树（Panel → 任意子控件）
├─ Overlay : OverlayService
│   └─ OverlayHandle[]（每个浮层一个子树 + 定位/关闭策略）
├─ FrameBuffer : UiFrameBuffer（本帧绘制命令）
├─ Painter : UiPainter（绘制原语 + 字体/图标访问）
└─ Theme / Fonts / Icons
```

### Widget 三要素

| 要素 | API | 说明 |
| --- | --- | --- |
| 布局输入 | `Width/Height`（`Length`）、`Min/MaxWidth`、`Min/MaxHeight`、`Margin`、`Padding`、`HAlign/VAlign` | 修改属性会自动标脏布局（`InvalidateLayout`） |
| 几何结果 | `Bounds`（含 margin 后的外框）、`ContentRect`（去掉 padding） | 布局阶段写入；绘制与事件中的世界坐标都以这两个矩形为准 |
| 行为 | `OnPaint`、`OnPointer*`、`OnClick/OnDoubleClick/OnRightClick`、`OnKeyDown/OnKeyUp/OnTextInput`、`OnPointerWheel`、`OnFocusChanged`、`OnTick` | 全部是虚方法，按需重写 |

常用状态查询：`IsHovered`、`IsFocused`、`IsPressed`、`IsEffectivelyEnabled`、`IsEditing`、`IsAttached`、`Ui`。

### 面板（Panel）与控件（Widget）

- `Widget`：一切控件基类，可以包含子控件（`Add/AddRange/Remove/Clear/BringToFront/Place`）。
- `Panel : Widget`：无额外逻辑的普通容器（可当样式盒/占位）。内置面板都继承它：`StackPanel`、`WrapPanel`、`GridPanel`、`FreePanel`、`ScrollView`、`KeyedList<T>`、`KeyedWrap<T>`。
- 布局协议：`Panel` 子类重写 `MeasureCore(BoxConstraints)` 与 `ArrangeCore(UiRect)`；叶子控件重写 `MeasureCore` 与 `OnPaint`。

## 3. 帧管线：`UiRuntime.RunFrame(dt)`

每一帧严格按以下顺序执行：

| 顺序 | 阶段 | 做了什么 | 关键点 |
| --- | --- | --- | --- |
| 0 | 清空状态 | 重置边沿标志（`LeftPressed/LeftReleased/.../DoubleClick/WheelDelta`、`WasKeyPressed` 集合）与 `_frameRegions` | 边沿保留到下一帧开头，回调与测试可在帧结束后读取 |
| 1 | **ProcessInputQueue** | 逐条派发排队的指针/按键/滚轮/文本事件，执行命中测试、焦点、捕获、浮层关闭、快捷派发 | 输入回调先于布局/绘制；打开浮层同帧生效 |
| 2 | **PullBindings** | 对树与所有 Overlay 内容调用所有绑定闭包 | 绑定内只在值变化时写属性（避免无意义标脏） |
| 3 | **Tick** | `OnTick(dt)`：动画、悬停过渡（`Anim.Approach`）、`Tween`、光标闪烁、自动保存计时等 | `dt` 被限制在 `[0, 0.25]` 秒 |
| 4 | **LayoutAll** | 仅当 `_layoutDirty` 时：布局 `Root` 与每个 Overlay（`ExplicitRect` 优先，否则锚点/翻转/夹取/居中） | 布局期间调用 `InvalidateLayout()` 会让下一帧再排一次（用于内容高度变化） |
| 5 | **UpdateHover / UpdateTooltip** | 命中测试更新 `Hovered`（触发 `OnPointerEnter/Leave`）与 `Cursor`；悬停 0.35 s 后显示沿父链找到的第一个 `Tooltip` | 有捕获、按住任何键或 `HasBlockingOverlay` 时不显示 Tooltip |
| 6 | **PaintAll** | `FrameBuffer.Begin(surface)` → 根树绘制 → 每个 Overlay（可选 `Dim` 遮罩 + 内容）→ 拖拽 ghost → Tooltip | 控件在 `OnPaint` 里调用 `PublishRegion` 发布区域 |
| 7 | 发布 | 用本帧区域表替换持久区域表，`Time += dt`，`FrameIndex++` | `Find/TryGetRect` 在下一帧读到新表 |

### 什么时候需要 `InvalidateLayout()`？

- 修改 `Width/Height/MinWidth/MaxWidth/Height/MinHeight/MaxHeight/Margin/Padding/Visible/ClipChildren`：**自动**标脏。
- `Add/Remove/Clear/Place`：**自动**标脏。
- 修改 `Text`、`Value` 等控件内容：控件内部按需自动标脏（如 `Label.Text` 会标脏）。
- **自定义控件**如果改变了影响测量/排列的内部状态（例如自绘列表数据源变化、`KeyedList.SetItems` 已自动处理），需要手动调用 `InvalidateLayout()`，或像 `ScrollView` 内容体那样在 `MeasureCore` 返回值变化时由内容自身通知。
- 只影响绘制、不影响尺寸的状态（悬停过渡、选中高亮、播放头）**不需要**标脏——`OnPaint` 每帧都会执行。

## 4. 绑定：每帧拉取

```csharp
label.BindText(() => _clip.Name);
slider.BindValue(() => settings.Exposure, v => settings.Exposure = v);
check.BindChecked(() => settings.Shadows, v => settings.Shadows = v);
dropdown.BindSelected(() => (int)settings.Quality, i => settings.Quality = (QualityPreset)i);
iconBtn.BindToggled(() => editing);
btn.BindEnabled(() => selection.Count > 0);
list.BindItems(() => _filteredItems);
```

| 规则 | 说明 |
| --- | --- |
| 构造期注册 | 绑定列表在 `AddBinding` 时追加；请在创建控件后立即绑定，不要在每帧回调里重复 `BindXxx`（会无限追加） |
| 拉取而非推送 | 模型改变后无需通知 UI；下一帧绑定自动读取最新值并更新控件 |
| 交互期间暂停回写 | 用户正在拖动/编辑时，绑定不会覆盖用户输入（例如 `Slider.BindValue` 在拖动期间跳过拉取；`TextField.BindText` 在聚焦时跳过） |
| 双向一致性 | `BindXxx(get, set)` 的 `set` 同时用于交互回写；`Changed`/`Submitted` 事件仍然可用，适合附加副作用（持久化、刷新预览） |
| 列表绑定 | `KeyedList<T>.BindItems(() => items)` 每帧比对；只有数量、顺序、项引用或 key 变化时才重建子控件 |

如果你偏好 MVVM：把 ViewModel 当普通 C# 对象，所有绑定用 Lambda 表达式写；没有 XAML、字符串路径、`DataContext` 或依赖属性。

## 5. 布局一瞥

```csharp
var root = new StackPanel { Orientation = UiOrientation.Vertical, Spacing = 8f, Padding = 12f };
root.Add(new Label("Header") { Height = 28 });
root.Add(new TextField { Height = 32 });            // 显式高度
root.Add(new TextField { Height = Length.Fill() }); // 吃掉剩余高度（Fill 权重）
root.Add(new Button("OK") { Width = Length.Percent(50), HAlign = UiAlign.End });
```

完整规则见 [布局系统](Layout-System.md)。

## 6. 输入路由（概览）

- 事件由宿主写入队列（`SetPointerPosition/SetPointerButton/SetKey/...`），**在下一帧 `RunFrame` 开头**按到达顺序派发。
- **按压目标**：从最顶层非 Passive 浮层开始解析：指针在浮层内容内 → 在内容树中命中；否则 `Dismissable` 关闭并穿透（继续找下层/根树），`Modal` 消费，`Window` 直接穿透到下层。根树命中按"子控件优先 → 自身 → 冒泡父链"进行（命中测试会遵守 `ClipChildren`、`IsVisible`、`IsHitTestVisible`、`HitTestCore`）。
- **冒泡**：`OnPointerPressed/Released/Click/DoubleClick/RightClick/Move/Wheel/KeyDown/KeyUp/TextInput` 都沿 `Parent` 链冒泡直到 `e.Handle()`。
- **点击**：只有按下与抬起发生在同一按压目标内（且未被捕获到别处）才在抬起时触发 `OnClick`；`ClickCount` 由"同一目标 + 0.32 s 内 + 位移 ≤ 6 px"累计，`ClickCount == 2` 时触发 `OnDoubleClick` 并复位计数。
- **焦点**：左键按下时取命中目标的**最近可聚焦祖先**（`Focusable && IsEffectivelyEnabled`），否则清空焦点；`OnFocusChanged` 立即触发；聚焦控件获得按键与文本，Tab/Shift+Tab 在顶层阻塞浮层或根树的可聚焦控件间循环。
- **指针捕获**：`CapturePointer()` 后，后续移动事件只派发给捕获者（绕过正常悬停）；左键抬起时自动解除。拖动滑块、文字选区、分割条、节点拖动都用它。
- **快捷键**：按键未被焦点控件处理后，按注册顺序尝试 `Ui.AddShortcut(key, mods, handler, when, scope)`；修饰键必须精确匹配，`when` 返回 false 时跳过。

详见 [输入与事件](Input-and-Events.md)。

## 7. 绘制与区域发布

```csharp
protected override void OnPaint(UiPainter p)
{
    var t = Ui.Theme;
    p.FillRect(Bounds, t.PanelBg, t.CornerRadius);
    p.Label("Hello", Bounds.X + 8f, Bounds.Y + 6f, Bounds.W - 16f, t.Text, 14f);
    PublishRegion("my.region", Bounds);
}
```

- 绘制坐标是**世界坐标（逻辑像素）**，原点在窗口左上角；`Bounds` 已是世界坐标。`p.PushClip(rect)`/`p.PushTranslate`/`p.PushOpacity` 都作用在调用之后的所有命令上。
- 每帧绘制只向 `UiFrameBuffer` 追加轻量命令（值类型 `UiCommand`）；OpenGL 后端在 `Render` 时按 SDF 批次一次性提交。
- **自动化区域**：控件设置 `Name` 即可被 `Find(name)` 在树中找到；自绘内容在 `OnPaint` 中 `PublishRegion(name, rect)`，`Find` 在树里找不到时才查区域表。区域表每帧整体替换，隐藏/消失的区域自动失效。

详见 [渲染与后端](Rendering-and-Backends.md) 与 [测试与自动化](Testing-and-Automation.md)。

## 8. 生命周期

| 事件 | 触发时机 | 典型用途 |
| --- | --- | --- |
| 构造 | 你 `new Widget(...)`、`Add` 子控件时 | 设置属性、注册绑定、挂事件 |
| `OnAttached` | 控件被加入一个**已附加**到运行时的树（或在构造后随树整体附加） | 启动动画、订阅模型、打开子浮层 |
| `OnTick(dt)` | 每帧 Tick 阶段 | 定时器、过渡值更新 |
| `OnDetached` | 从运行时的树移除（`Remove`/`Clear`/浮层关闭让其内容脱离） | 释放订阅、关闭关联浮层 |
| `OnFocusChanged(bool)` | 获得/失去焦点 | 开始/结束编辑、校验提交 |

> 浮层内容在 `OverlayService.Show` 时被 `SetRuntime(_ui)`，关闭时 `SetRuntime(null)` 触发 `OnDetached`——常用于自动关闭关联弹层。

---

[← 快速开始](Getting-Started.md) · [Wiki 首页](Home.md) · [布局系统 →](Layout-System.md)

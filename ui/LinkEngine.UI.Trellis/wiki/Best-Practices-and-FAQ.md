[← Wiki 首页](Home.md)

# 最佳实践与 FAQ

## 1. 心智模型对照（从即时模式 / WinForms / WPF 迁移）

| 你习惯的做法 | Trellis 的做法 |
| --- | --- |
| 每帧重新声明全部控件（即时模式） | 启动时构造一次持久控件树；用 `BindXxx` 或直接改控件属性更新状态 |
| WinForms：事件里手动同步控件文本 | `BindText/BindValue/...` 拉取式绑定，或直接设置属性（`label.Text = ...` 会自动标脏） |
| WPF：XAML + DataContext + INotifyPropertyChanged | 纯 C# Lambda 绑定：`BindText(() => vm.Name)`；模型无需实现任何接口 |
| WPF：`ItemsControl` + `DataTemplate` | `KeyedList<T>(key, viewFactory)` / `KeyedWrap<T>` |
| WinForms：`Controls.Add` + `DockStyle` | `Add()` + `StackPanel/GridPanel/DockWorkspace` 等布局面板 |
| WPF：`Window.ShowDialog()` | `ui.Overlay.Show(content, new OverlayOptions { Kind = Modal, ... })` 或 `Dialogs.Confirm` |
| 手动 `Invalidate()` + `OnPaint` | 布局属性变化自动标脏；仅绘制状态无需标脏（每帧都重绘命令） |
| `MessageBox` / 自定义窗体做右键菜单 | `MenuPopup.ShowAtPointer(...)` |
| 手写 X/Y 命中判断处理按钮 | 继承 `Widget`/使用 `Button`，由运行时冒泡派发 `OnClick` |

## 2. 高频坑（FAQ）

### Q1：控件已添加到树里，但 `Bounds` 为 0，点不到，也看不到？

**最常见原因**：父控件是自定义 `Widget`（或滚动体内容）且只调用了 `Place`/`Add`，没有在 `ArrangeCore` 里真正测量与排列子控件。
`Widget` 基类不处理槽位；继承 `FreePanel` 或 `SlotWidget`（`ui/LinkEngine.Editor/Trellis/EditorWidgets.cs` 有参考实现），或在 `ArrangeCore` 中遍历子控件 `Measure/Arrange`。

其他原因：父级 `IsVisible=false`；在 `StackPanel` 中 `Fill` 子项遇到无界主轴（高度为 0）；`ClipChildren=true` 把子项裁在外面（裁剪只影响绘制/命中，不影响布局尺寸）。

### Q2：点击按钮没有反应？

按顺序排查：

1. 是否有半透明 `Label`/装饰控件盖在上面（`Label.IsHitTestVisible` 默认 true）→ 给纯装饰控件设 `IsHitTestVisible = false`。
2. 控件或祖先 `IsEnabled == false`（`IsEffectivelyEnabled`）。
3. 是否有浮层（`Dismissable`/`Modal`）打开：点击会被浮层拦截（`Dismissable` 外部点击仅关闭并穿透，不会触发下层按钮的点击，穿透后的按压是**关闭浮层的那次按压**）。
4. 父控件在 `OnPointerPressed` 里 `e.Handle()` 拦截了事件。
5. 点击两次被识别为双击（0.32s 内、位置接近）——第二次仍会触发 `OnClick`，但如果你在 `OnClick` 中依赖 `ClickCount == 1` 请自行判断。
6. 点击目标被 `CapturePointer` 的其它控件占用（拖动未释放）。

### Q3：为什么我的 `OnClick` 里改了影响布局的东西但界面没更新？

修改 `Text`（`Label.Text`）、`Value` 等内置控件属性会自动标脏；**自定义字段**若影响 `MeasureCore`/`ArrangeCore`，需要手动 `InvalidateLayout()`。
在 `ArrangeCore` 内部修改影响测量的状态并调用 `InvalidateLayout()` 会让下一帧再排一次（用于内容高度变化，参见 `SlotWidget` 内容体模式），注意不要在值稳定后仍每帧调用，否则会陷入持续重排。

### Q4：绑定应该在什么时候注册？为什么我在点击回调里 `BindText` 后值不更新/越来越慢？

绑定列表是追加式的，必须**在构造控件后注册一次**。回调里追加会让绑定每帧重复执行并不断增长。
模型变化不需要通知 UI——在回调里直接改模型即可，下一帧绑定自动拉取。不要试图在回调里切换绑定目标：写成 `BindText(() => _useA ? a : b)` 这样的间接拉取形式，或者重建该控件。

### Q5：如何在控件销毁时清理资源/事件订阅？

重写 `OnDetached()`（从树移除时触发，包括浮层关闭与标签页切换）。浮层内容在 `Close()` 时 `OnDetached` 也会触发。
注意：`DockWorkspace` 切换标签时非活动面板会被移出树但**实例保留**，所以 `OnDetached` 不是"销毁"，再次激活会 `OnAttached`。

### Q6：`ComboBox/Dropdown` 选中项变化后为什么绑定没把模型写回来？

`Dropdown.BindSelected(get, set)` 在弹出列表打开期间暂停从 `get` 拉取（避免外部刷新打断选择）；选中时调用 `Changed` 与 `set`。
如果你同时手工设置了 `Changed` 与 `BindSelected` 的 `set`，它们都会执行——保持其中一个幂等赋值即可。

### Q7：为什么我按 `Esc` 时文本框没有还原而是浮层关闭了？

运行时的 Escape 处理顺序：先关闭顶层可关闭浮层（`CloseOnEscape`），再交给焦点控件。所以**在浮层内的文本框**按 Esc 会关闭浮层而不是取消编辑（这是有意设计：Esc 总是关闭弹层）。如果希望 Esc 先还原编辑，把该浮层的 `CloseOnEscape` 设为 `false` 并在文本框的 `OnKeyDown` 中自行处理。

### Q8：如何实现"点击外部关闭"的自定义弹层？

用 `Overlay.Show(content, new OverlayOptions { Kind = OverlayKind.Dismissable, Anchor = target, ... })`，不要自己画遮罩和轮询鼠标。
`AutoFocus = true` 会在打开时聚焦内容中第一个可聚焦控件并在关闭时恢复原焦点。

### Q9：两层浮层（设置弹窗 + 下拉列表）关闭时顺序不对？

`Dismissable` 外部按压会逐个关闭所有未命中的上层浮层（先关闭最顶层，再继续检查下层），直到命中某个浮层内容或根树。
如果你在回调里主动关闭父弹窗，请用 `handle.Close()` 或 `ui.Overlay.CloseFor(parentContent)`，确保父子一起关闭。

### Q10：如何获得与输入框一致的单行编辑行为？

直接复用 `TextField` / `NumericField`；如果是自绘控件需要文本输入，使用 `TextEdit` 模型 + `Focusable = true` + `OnTextInput/OnKeyDown` + 重写 `IsEditing`（参考 [文本、字体与图标 §4](Text-Fonts-Icons.md)）。

### Q11：为什么窗口在高 DPI 屏幕上文字很糊/很小？

- 确保每帧（或 DPI 变化时）调用 `fonts.SetPixelRatio(fbW / logicalW)`，并让 `UiRuntime.SetViewport(logicalW, logicalH, pixelRatio)` 拿到同样的像素比。
- 不要在 `SetPixelRatio` 后继续持有旧的 `UiFont` 引用（`FontManager` 会清空缓存重建；通过 `Ui.Theme` 与 `Painter` 重新获取）。

### Q12：大量数据列表卡顿？

- 用 `KeyedList<T>`/`KeyedWrap<T>` 复用视图，而不是每帧 `Clear()` + 重建。
- 每行视图尽量轻量（一个自绘 `Widget` 行比一行里嵌套 10 个控件便宜得多）。
- 不可见的行不要加入树（业务层裁剪可见窗口，或 `ScrollView` 内容只放当前可见区间）。
- 避免在 `OnTick`/`OnPaint` 中分配大对象/字符串拼接；标签文本用绑定缓存（绑定只在值变化时更新）。

### Q13：`Enter` 键在 `Button` 上不触发点击？

`Button` 默认 `Focusable = false`（不抢焦点）。需要键盘激活时设 `Focusable = true` 并在点击后 `Focus()`（`DialogPanel` 的按钮就是这样）；否则用户必须用鼠标或 Tab 先聚焦。

### Q14：同一个键既是文本框输入又是快捷键（例如 `Ctrl+S`/`Delete`/`W`）？

- 文字键：`TextField` 的 `OnTextInput` 在焦点链上消费字符；快捷键只在 `OnKeyDown` 且未被焦点控件 `Handle()` 后触发，并且应在 `When` 中检查 `!ui.IsEditing`。
- `Delete` 等编辑键在 `TextField.OnKeyDown` 中 `e.Handle()`，不会冒泡到快捷键。
- 全局工具键（如 W/E/R）请在 `When` 中同时检查"无阻塞浮层 + 指针位于目标区域"（示例见 [输入与事件 §4.4](Input-and-Events.md)）。

### Q15：`OnPaint` 中能改控件状态吗？

不建议。`OnPaint` 应只读状态生成绘制命令；修改状态（尤其影响布局的状态）会标脏布局，可能造成同一帧内的不一致或重排循环。
但 `PublishRegion` 是专门允许在 `OnPaint` 中调用的（它只写本帧区域表）。唯一常见的"在绘制中同步布局缓存"模式是用绘制时计算出的矩形更新字段（如滚动条命中区、自绘行矩形），随后在事件处理里使用——这不会修改布局尺寸，是安全的。

### Q16：`ScrollView` 里的自绘内容如何让滚动条正确出现？

自定义内容体必须在 `MeasureCore` 返回**完整内容高度**（不是视口高度）；`ScrollView` 会用 `Content.DesiredSize.Y` 计算 `MaxScroll`。内容高度变化时调用 `InvalidateLayout()`。

### Q17：想要 WinForms/WPF 式的消息框/文件对话框？

`Dialogs.Confirm/Alert` 提供应用内风格一致的模态框。原生文件选择（如 `SaveFileDialog`）属于宿主职责，在回调里调用即可——只是不要在 UI 事件回调里阻塞太久（可先关闭浮层再打开系统对话框）。

### Q18：浮层里的 `Dropdown` 或 `MenuPopup` 选项区域找不到？

- 选项区域名为 `"<Dropdown.Name>.item.<index>"`，前提是 `Dropdown` 设置了 `Name`（未设置时前缀是 `"dropdown.popup.item."` 之类，建议总是命名）。
- 菜单默认 `menuitem.N`；给菜单项设置 `Name` 可覆盖（如 `dock.menu.float`）。

### Q19：如何让某个面板/控件不参与命中但照常绘制？

`IsHitTestVisible = false`（控件及其子控件都不会被命中，但照常绘制）。只想裁掉子控件超出部分用 `ClipChildren = true`。

### Q20：怎样把 Trellis 接入已有的 OpenGL 渲染循环（不替换整个 UI）？

每帧在渲染完 3D 场景后调用 `ui.RunFrame(dt)` + `backend.Render(ui.FrameBuffer, surface)`；`UiBackend` 会在 GL 状态机上做完整设置与清理，你只需保证默认帧缓冲已绑定、视口正确、清屏已完成（或由 `UiBackend` 之前的你的清屏逻辑负责）。注意保存/恢复你自己的 GL 状态（混合、深度等）——`UiBackend` 每帧显式设定自己需要的状态。

## 3. 性能与结构建议

- **树要浅、控件要少**：每个 `Widget` 每帧都会 `PullBindings`（仅当有绑定）与 `PaintTree`（调用虚方法）。复杂行的整体绘制用一个自绘 `Widget` 往往比十几个子控件更高效。
- **绑定里只做读取**：`BindText(() => model.Name)` 每帧执行，保持轻量；不要在里面做 IO 或复杂计算。列表用 `KeyedList.BindItems`，内容未变时索引比较很快。
- **缓存文本测量结果？** `UiPainter` 的文本测量已按字体缓存字形；同一字符串多次测量仍会逐字符累加，必要时可在控件中缓存宽度并在文本/字号变化时失效（内置控件在 `MeasureCore` 中直接测量，通常足够快）。
- **避免在 `OnPaint` 中 `new List`/拼接大字符串**：绘制每帧发生。
- **裁剪与虚拟化**：`ClipChildren` 只省光栅化，不省命令记录与布局；超长列表应在数据层面只保留可见项（或用 `ScrollView.EnsureVisible` 配合分页）。
- **浮层数量保持少**：关闭不再需要的浮层；`Passive` 装饰层也应在完成后 `Close()`。
- **主题对象可缓存复用**：`UiTheme` 是可变类；如果多个窗口共享同一主题，切主题时同步更新共享实例或为每个窗口创建独立副本（`WithAccent` 会修改自身）。
- **事件里不要阻塞**：保存文件、加载工程等耗时操作会阻塞整个 UI 线程。

## 4. 代码风格约定（推荐）

1. 控件创建后立即设置 `Name`、`Tooltip`，然后注册 `BindXxx` 与事件。
2. 一个面板一个类：继承 `FreePanel` 或 `EditorPanel`，在 `ArrangeCore`/`OnLayout` 中 `Place` 子控件，在 `OnPaint` 中自绘背景与画布。
3. 弹窗内容继承 `FreePanel`（或编辑器的 `PopupPanelBase`），固定尺寸并自绘卡片背景；用 `Overlay.Show` 打开。
4. 颜色只来自 `Ui.Theme`，不写死深色/浅色假设；需要对比前景时用 `InkOn(fill)`。
5. 让自绘区域可定位：`PublishRegion("area.role.N", rect)`，命名稳定（前缀分组）。
6. 公开给测试/自动化的插件点（例如"当前选中项"）通过只读属性暴露，而不是让测试解析像素。

---

[← 测试与自动化](Testing-and-Automation.md) · [Wiki 首页](Home.md) · [API 速查 →](API-Reference.md)

# Trellis UI 框架与编辑器面板（2026-12-24 迁移完成）

## 工程
- `ui/LinkEngine.UI.Foundation`：Primitives（UiColor/UiRect/UiEdges/UiKey/UiMouseButton/UiModifiers/UiCursor）、Graphics（UiFrameBuffer、IUiBackend.Render(frame, in UiSurface)、IUiTextureService、UiSurface）、UiPainter、Text（UiGlyph/IUiFont/IFontProvider）、UiIcons + BuiltInIcons。
- `ui/LinkEngine.UI.Trellis`：Theme、Layout、Widget/Panel、Panels（Stack/Wrap/Grid/Free/ScrollView/KeyedList/KeyedWrap）、Overlay、UiRuntime、TextEdit、Anim、Widgets（Button/IconButton/Checkbox/Slider/ProgressBar/TextField/NumericField/Dropdown/Label）、Menu、Dialogs。
- `ui/LinkEngine.UI.Trellis.Workspace`：DockWorkspace（Leaf/Split/Floating、OpenPanel/OpenPanelFloating/ClosePanel/ActivatePanel/SerializeLayout/LoadLayout、区域 dock.*/tab.*/window.*/dock.drop.*）。
- `ui/LinkEngine.UI.Text`（FontManager(IUiTextureService, 4 字体路径)）、`ui/LinkEngine.UI.OpenGL`（UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService）。
- `ui/Shared/UiAppHost.cs`（UiAppWindow/HostOptions/HostArgs），`Trellis.Gallery`、`Trellis.Demo`、`Trellis.Tests`（134 项）。
- 编辑器：`EditorApplication.Trellis.cs`、`Trellis/*.cs`（12 面板 + `EditorWidgets.cs`）、`EditorTheme.cs`、`InputRouter.cs`、`Player/FpsHudRenderer.cs`/`PlayerHost.cs`。旧 `ui/LinkEngine.UI.Core`、`LinkEngine.UI.Paper*`、`src/LinkEngine.Editor/Paper`、`Ui/` 已删除，sln 仅含 Foundation/Trellis/Trellis.Workspace/Tests/Gallery/Demo。

## 运行时语义
- `RunFrame`: 清空帧区域并重置边沿 → ProcessInputQueue → PullBindings → Tick → LayoutAll(脏时) → UpdateHover/UpdateTooltip → PaintAll → 替换 `_regions` → Time/FrameIndex++。
- 键盘：Escape 先关顶层可关闭 Overlay → Focused 链 OnKeyDown → 快捷键（Key+Modifiers 精确匹配、When、Scope）→ Tab 焦点循环。
- 指针：顶层非 Passive Overlay 解析；Dismissable 外部按压关闭并穿透；Modal 消费；Window 穿透。双击：同目标 + ≤6px + ≤0.32s，ClickCount==2 触发后复位。
- `UiRuntime.IsEditing` 沿 Focused 父链检查 `Widget.IsEditing`（TextField 聚焦、NumericField `_editing`）。

## 编辑器模式
- `EditorPanel : FreePanel`：`OnLayout(UiRect local)` + `OnPaintPanel(p)`，子控件用 `Place` 槽位；`LocalMouse/LocalPoint/HoverLocal/Text/TW/LH/CY` 助手。
- 滚动体模式：`ScrollView(body) { Name=... }`，body 继承 `SlotWidget`，`ArrangeCore` 里 `BodyLayout` → `ArrangeSlotChildren(rect)`；`MeasureCore` 返回内容高度并按需 `InvalidateLayout`。
- 自绘列表/画布：继承 `Widget` 重写 `OnPaint`（发布 `PublishRegion` 区域/world 坐标）与 `OnPointerPressed/Move/Released/Click/DoubleClick/Wheel/KeyDown`；拖拽用 `CapturePointer()/ReleasePointer()`；内嵌面板 `OnClick` 命中用 `e.Position - Body.Bounds`。
- 弹窗：`Ui.Overlay.Show(popup, new OverlayOptions { Kind = Dismissable, ExplicitRect = ..., ClampToViewport = false, AutoFocus = true, Closed = ... })`；`PopupPanelBase` 提供 `PlaceChild/PaintContent/Label`；`MenuPopup.Show/ShowAtPointer` 的 `MenuList.Name="popup.root"`，行区域 `prefix+index` 或 `MenuItemModel.Name`。
- 菜单/工具栏/状态栏由 `ShellRoot : FreePanel` + 自绘 widget 画出；`ui.AddShortcut` 的场景键条件必须用上一帧 `_renderSceneVisible/_renderSceneRect`（`State.SceneView*` 在 RunFrame 前被重置）。
- 截图/演示：DemoUi 1..29；Gallery `--state default|menu|dialog|light`；Demo `--state default|menu|delete|about|light`。

## 已知取舍
- 窄停靠区（~470px）里 Animator/ShaderGraph 的三栏会压缩画布；可拖出为浮动窗口或拉宽左侧栏。
- Animator 左侧实时预览为自绘控件（浮点拖拽滑条、Bool/Trigger 点击、Int 点击 +1、状态跳转按钮）；Inspector 使用真实 Trellis 控件（Rebuild on key change）。

## 使用文档 Wiki（2026-12-24）
- `ui/LinkEngine.UI.Trellis/wiki/`（GitHub Wiki 风格，17 文件含 `_Sidebar.md`/`_Footer.md`）：Home、Getting-Started、Core-Concepts、Layout-System、Widgets、Custom-Controls、Styling-and-Theming、Input-and-Events、Overlays-and-Dialogs、Text-Fonts-Icons、Rendering-and-Backends、Dock-Workspace、Testing-and-Automation、Best-Practices-and-FAQ、API-Reference；页首页尾互链，入口被根 README、`ui/README.md`、`ui/LinkEngine.UI.Trellis/README.md` 引用。
- 文档事实基线：BuiltInIcons 78 个（`Add("...")` 唯一名）；Trellis.Tests 134 断言；`--ui-test` 259；示例命令 `dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state ...`。

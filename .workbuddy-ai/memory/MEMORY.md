# LinkEngine 项目记忆（索引）

> 详细笔记在 `memory/topics/`：`trellis-ui.md`（Trellis 框架 + 编辑器全部面板，改 UI 前必读）、`editor.md`、`animation.md`、`build.md`、`rules.md`。

## 构建与回归
- 纯 C#（.NET 11 / 行向量 System.Numerics）Windows 3D 引擎：OpenGL 4.5 Forward+ + RenderGraph + ShaderGraph + BEPU v2 + Unity 风格编辑器；**整窗 UI 为自研保留模式框架 Trellis**（`ui/LinkEngine.UI.Trellis` + `Foundation` + `Trellis.Workspace` + `Text` + `OpenGL`；旧 Paper/UI.Core 已整体删除，无兼容层）。
- exe：`src/LinkEngine.Editor/bin/Debug/net11.0-windows/LinkEngine.Editor.exe`；构建 `dotnet build LinkEngine.sln`（被锁时 `-o .workbuddy-ai/scratch/build_out`）。
- 回归：`--selftest`(72)、`--input-test`(24)、`--player-test`(19)、`--ui-test --project samples/StarterProject`(259)、`dotnet run --project ui/LinkEngine.UI.Trellis.Tests`(134)。失败打印 `XXX FAIL` / `RESULT: PASS|FAIL`。Trellis 示例（独立可执行）：`dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state default|menu|dialog|light [--capture out.png --frames 40]`、`...Trellis.Demo -- --state default|menu|delete|about|light [...]`。

## 铁律（用户明确要求）
- **完全对齐 Unity**：动画模型与编辑器语义以 Unity 为准。
- **开发阶段不做旧数据兼容**：格式变化直接迁移现有数据、删 legacy 回退。
- **UI 框架自研不模仿 Prowl/Paper，完全新写法不兼容旧接口**：Trellis = 保留模式 Widget 树 + `UiRuntime.RunFrame` 管线（输入→绑定→Tick→布局→绘制→区域发布）+ 约束布局 + 显式输入路由 + OverlayService + UiTheme + `DockWorkspace`（独立 Workspace 程序集）；示例是 `ui/LinkEngine.UI.Trellis.Gallery` / `Trellis.Demo`（共用 `ui/Shared/UiAppHost.cs`）。**编辑器全部运行在 Trellis 上**（12 个面板 + Dock + 菜单/弹窗 + 自动化测试）。

## 编辑器结构（已全 Trellis）
- 入口：`EditorApplication.cs`（GameWindow/场景资产操作/OnUpdateFrame，`_uiBackend`/`_ui`），`EditorApplication.Trellis.cs`（`InitTrellisUi`、`ShellRoot` 布局、`MenuBarWidget`→`menubar.<Title>`、`MenuPopup`→`menuitem.N`、`StatusBarWidget`、播放组 `chrome.playgroup/tb_*`、`ShowIconSheet`、`Ui.AddShortcut`（含场景视口 W/E/R/Q/Y 工具键，依赖 `_renderSceneVisible/_renderSceneRect` 上一帧值）、`DockWorkspace` 注册面板、`TryGetRect→_ui.TryGetRect`、`RenderEditorFrameTrellis`）。
- 面板：`src/LinkEngine.Editor/Trellis/*.cs`（Hierarchy/Scene+Game/Inspector/Project/Console/Rendering/Animator/Animation/ShaderGraph/Preferences/Tags，统一 `EditorPanel : FreePanel`）；共用 `EditorWidgets.cs`（`PopupPanelBase`/`GraphViewport`/`EditorDraw`/`SlotWidget`）；`AnimationClipEditOps.cs` 在 Editor 根目录。
- 状态：`EditorState.Theme`（`UiTheme`，`EditorTheme.Create(EditorStyleConfig)`，`ApplyStyleConfig` 同步）、`EditorState.Workspace`（`DockWorkspace`）。`InputRouter` 写 `InputState` + `UiRuntime` 事件队列；`GlobalUsings` = System.Numerics + Foundation/Trellis/Trellis.Workspace/Text/OpenGL + `RectF=UiRect` + `Button/Label/Checkbox/Panel/Control` 别名（避免与 WinForms 冲突，`UseWindowsForms=true`）。
- 自动化：`app.Ui.HasBlockingOverlay`/`app.Ui.IsEditing`/`app.Ui.TooltipText`、`app.State.Workspace`、`app.AnimationPanel`、`app.State.Theme`；Dock 标签右键菜单 `dock.menu.float`/`dock.menu.close`。

## 关键易错点（详见 topics/trellis-ui.md）
- 矩阵 `world=local*parent`、GL 不转置；欧拉 `CreateFromYawPitchRoll(yaw=Y,pitch=X,roll=Z)`，相机 `Forward=-UnitZ`。
- Trellis 帧顺序：ProcessInputQueue（开头重置边沿，边沿保留到下一帧开头，便于测试读取）→ PullBindings → Tick → LayoutAll（仅 `_layoutDirty` 时）→ UpdateHover/Tooltip → PaintAll → 替换区域表。`Find(name)` 先搜 Overlay 树再搜 Root 控件树，最后查 `PublishRegion` 区域表（隐藏控件跳过）。
- 点击/双击：同一目标、0.32 s 内、位移 ≤ 6 px 才计入双击；`OnDoubleClick` 仅在 `ClickCount==2` 时触发并复位计数。`Dismissable` 外部按压会关闭浮层并穿透到下层（`Modal` 消费外部按压；`Window` 本就穿透）。
- 自定义滚动体（`Widget` 子类）用 `Place` 放子控件时必须自己 arrange（继承 `SlotWidget` 调用 `ArrangeSlotChildren(rect)` 或手动 Measure/Arrange），否则子控件 Bounds 为 0、区域缺失。`FreePanel.ArrangeCore` 只处理槽位；`Body.ArrangeCore` 里 `Place` 后同帧 arrange 即可，不必多等一帧。
- `Place`/`Add`/`Clear` 不立即 arrange；`Width/Height` 显式尺寸在 `MeasureCore` 里要尊重 `c.MaxWidth/MaxHeight`（`SlotWidget` 子类若覆盖 `MeasureCore` 自定义高度，用 `c.WidthBounded ? c.MaxWidth : 0`）。
- 自绘面板的 OnPaint 用世界坐标（`Bounds.X/Y` 偏移）；`EditorPanel.Text/CY` 与世界坐标混用时注意别把本地坐标直接传进去（TagsPanel 曾因此标题画到屏幕左上角）。
- 可双击的资产字段：单击先打开选择器浮层，第二次按压因 Dismissable 穿透回到面板 `OnClick`，面板按 `(_lastClickId, Ui.Time, ≤0.32s)` 自行判定双击调用 `OnDoubleClick`。
- 弹窗控件名：Animation `anim_loop`/`anim_name`/`anim_duration`/`anim_fps`/`anim_target`、`key_time/key_vx|key_rx/anim_del_key2`、Add Property `at_search/at_pos|at_rot|at_scale`；菜单根 `MenuList.Name = "popup.root"`；Inspector 加组件按钮 `add_component`、搜索框 `addcomp_search`、行 `addcomp.row.N`、SkinnedMeshRenderer 字段 `smr_mesh/smr_root/smr_mat_size/smr_cast/smr_recv/smr_sort`；Hierarchy 清除搜索 `hier_search_clear`；TagsPanel 删除按钮 `tag_del_<tag>`。

## 截图
`EXE --project samples/StarterProject --scene <Scene> --demo-ui N --capture out.png --frames 30`（1..29 全部验证通过；6/7 用 AnimatorDemo，8 用 FPSRange，28/29 用 AnimatorDemo；20 图标总览）；`--player --project ... --scene FPSRange --stats --capture ... --frames 60`；Trellis 示例 `dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state dialog --capture gal.png --frames 40` / `...Trellis.Demo -- --state delete --capture demo.png --frames 40`（`--width/--height` 可调）。

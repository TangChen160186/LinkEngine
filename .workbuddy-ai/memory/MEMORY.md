# LinkEngine 项目记忆（索引）

> 详细笔记在 `memory/topics/`：`paper-ui.md`（Paper 框架 + 编辑器全部面板，改 UI 前必读）、`editor.md`、`animation.md`、`build.md`、`rules.md`。

## 构建与回归
- 纯 C#（.NET 11 / 行向量 System.Numerics）Windows 3D 引擎：OpenGL 4.5 Forward+ + RenderGraph + ShaderGraph + BEPU v2 + Unity 风格编辑器；**整窗 UI 为自研 Paper 框架**（`ui/LinkEngine.UI.Paper`，Core 只保留 Paper 所需契约/基元/图标/文本。）。
- exe：`src/LinkEngine.Editor/bin/Debug/net11.0-windows/LinkEngine.Editor.exe`；构建 `dotnet build LinkEngine.sln`（被锁时 `-o .workbuddy-ai/scratch/build_out`）。
- 回归：`--selftest`(72)、`--input-test`(24)、`--player-test`(19)、`--ui-test --project samples/StarterProject`(259)、`dotnet run --project ui/LinkEngine.UI.Paper.Tests`(233)。失败打印 `XXX FAIL` / `RESULT: PASS|FAIL`。Paper 示例（独立可执行）：`dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state default|menu|dialog|light [--capture out.png --frames 40]`、`...Paper.Demo -- --state default|menu|delete|about|light [...]`。编辑器不再有 `--paper-ui` 开关。

## 铁律（用户明确要求）
- **完全对齐 Unity**：动画模型与编辑器语义以 Unity 为准。
- **开发阶段不做旧数据兼容**：格式变化直接迁移现有数据、删 legacy 回退。
- **UI 框架参考 Prowl 的 PaperUI 设计，完全新写法不兼容旧接口**：`ui/LinkEngine.UI.Paper`（自有输入设备、`Name/Find`、即时元素树+复合单位布局+状态样式+过渡+控件、纯元素 overlay `Backdrop/PopupPanel/MenuItem/Dropdown`、Paper 原生 Dock `PaperDockWorkspace`）；示例是 `ui/` 下两个独立可执行工程 `LinkEngine.UI.Paper.Gallery` / `LinkEngine.UI.Paper.Demo`（共用 `ui/Shared/PaperAppHost.cs`）。**编辑器全部运行在 Paper 上**（全部 12 个面板 + Dock + 菜单/弹窗 + 自动化测试）。

## 编辑器结构（已全 Paper）
- 入口：`EditorApplication.cs`（GameWindow/场景资产操作/OnUpdateFrame），`EditorApplication.Paper.cs`（菜单栏+播放组 `chrome.*`、`menubar.<Title>`、`EditorMenu` 菜单行 `menuitem.N`、状态栏、图标总览、快捷键、`PaperDockWorkspace` 注册面板、`TryGetRect→Paper.Find`、`RenderEditorFramePaper`）。`UsePaperMode`/`--paper-ui`/旧 UiContext/旧 Panels 已删除。
- 面板：`src/LinkEngine.Editor/Paper/Paper*Panel.cs`（Hierarchy/Scene+Game/Inspector/Project/Console/Rendering/Animator/Animation/ShaderGraph/Preferences/Tags）；共用 `Paper/PaperGraphView.cs`、`PaperInspectorWidgets.cs`（含 `AssetPickerEntry`/颜色/资产选择器弹窗）、`Ui/EditorUi.cs`（`EditorMenu`/`MenuItemDef`、`Eui` 绝对定位助手、`Canvas` 绘制助手、`CanvasInput`）、`Ui/EditorPaperTheme.cs`；`AnimationClipEditOps.cs` 在 Editor 根目录。
- 状态：`EditorState.PaperTheme`（`EditorPaperTheme.Create(EditorStyleConfig)`，`ApplyStyleConfig` 同步，`EditorStyleConfig` 独立类）、`EditorState.PaperWorkspace`；旧 `Theme`/`Workspace` 已删。`InputRouter` 只写 `InputState` + `PaperUi` 自有输入设备（`Key→UiKey` 映射）；`GlobalUsings` = Core/Paper/Text/OpenGL + `RectF=UiRect`；`UiCompatExtensions` 只剩 `ToUi()/ToEngine()`。

## 关键易错点（详见 topics/paper-ui.md）
- 矩阵 `world=local*parent`、GL 不转置；欧拉 `CreateFromYawPitchRoll(yaw=Y,pitch=X,roll=Z)`，相机 `Forward=-UnitZ`。
- Paper 帧顺序：Build（含 overlay 声明）→ UpdateStyles→Layout→Scroll→Publish（命名表/OnPostLayout）→HandleInteractions→Render（Draw 回调，此时 `IsElementHovered` 可用）→Cleanup；`BeginFrame` 重置 `IsEditing/HasBackdrop/BackdropDeclared`，所以快捷键/面板轮询要用上一帧状态：`SeedBackdrop(_pPrevBackdrop)` + `BackdropDeclared`，快捷键用 `_pPrevEditing/_pPrevBackdrop`。
- Build 期（自定义轮询）打开弹窗必须延迟一帧再声明 `Backdrop`（标记 `_openFrame`/`_tagPopupFrame` 并 `ui.FrameIndex > frame`），否则同一帧 `LeftPressed` 会触发新 Backdrop 的 OnPress 立刻关闭弹窗。
- 面板模式：根 `Box`（Stretch/Stretch/Clip + OnPostLayout 缓存 `_rect`），子元素本地坐标绝对定位；滚动 `Column(...).Clip().Scrollable(()=>_s,v=>_s=v,42)` + `extent` Box，子元素用内容坐标（框架自动平移，不手动减 scroll）；画布用 `Box(...).Clip().Draw((dl,r)=>...)`，世界坐标用 `r`/`_rect`，命中用 `ui.IsElementHovered(elId)` + `!ui.HasBackdrop && !ui.IsEditing`；循环元素用 `intId` 或 `ui.PushId(i)`（同父级重复 id 会抛异常）。
- 自定义轮询控件（Inspector Tag/Layer、Asset/ColorField）悬停用 `LocalMouse(ui)=Pointer-_rect` 对比内容坐标 rect；打开了 popup 时靠 `ui.HasBackdrop` 阻断。
- 自动化：`EditorOptions.Automation` 隐藏窗口/关 VSync/FixedDelta=1/60；`FrameScript`/`UiRobot`/`TryGetRect`；测试用 `app.Paper.HasBackdrop`/`app.Paper.IsEditing`/`app.Paper.TooltipText`/`app.State.PaperWorkspace`/`app.PaperAnimationPanel`/`PaperTheme`；Dock 标签右键菜单名为 `dock.menu.float`/`dock.menu.close`。

## 截图
`EXE --project samples/StarterProject --scene <Scene> --demo-ui N --capture out.png --frames 30`（1..29 全部验证通过；28/29 Animation 配 `--open animation --open-animation PropAnim` 或 scene AnimatorDemo；20 图标总览）；`--player --project ... --scene FPSRange --stats --capture ... --frames 60`；Paper 示例 `dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state dialog --capture gal.png --frames 40` / `...Paper.Demo -- --state delete --capture demo.png --frames 40`（`--width/--height` 可调）。

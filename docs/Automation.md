# 自动化验证规范（Automation）

目标：**全程不手动操作窗口**，只通过命令行完成「改代码 → 构建 → 跑测试 → 截图 → 看结果」的闭环。
所有测试、截图、演示都由同一个可执行程序通过开关驱动，工程不另建测试工程。

---

## 1. 单可执行程序

- 入口：`Program.Main(args) => App.Run(args)`（`src/LinkEngine.Editor/Program.cs` → `App.cs`）。
- 整个解决方案只产出 **一个** exe：`src/LinkEngine.Editor/bin/<cfg>/net11.0-windows/LinkEngine.Editor.exe`。
  编辑器、播放器、自检、交互回归、截图、演示状态全部是它的不同模式。
- 原 `LinkEngine.Player` 已并入（`--player`），原 `tests/LinkEngine.Tests` 已并入（`--selftest`）。新增功能不要再建工程。

```
LinkEngine.Editor.exe --help
```

## 2. 开关一览

| 开关 | 作用 |
| --- | --- |
| `--selftest` | 无窗口运行全部逻辑自检（72 个用例：数学、BC 编解码、ShaderGraph、资产库、动画（含 Unity 对齐：场景骨骼蒙皮、MeshRenderer 不蒙皮、路径绑定与模型实例化；Animation 面板片段编辑：建轨/关键帧增删移/采样/帧对齐与稳定关键帧引用/禁用轨道采样跳过/`.anim` 保存往返）、物理、玩法、FPS 运行时、RenderGraph、渲染提取 Enabled 过滤）。成功 `RESULT: PASS` 退出码 0，失败 `RESULT: FAIL` 退出码 1。`--verbose` 逐条打印。 |
| `--ui-test` | 编辑器 UI 交互回归（259 项）：标题栏结构、默认布局左右侧栏等宽且中央列/播放组位于窗口正中心、菜单栏、下拉、复选、文本/数值输入、页签、分隔条拖拽、Inspector（Unity 风格对象头＝图标+勾选+名称、组件启用勾选位于名称之后、Tag/Layer 下拉选择、Edit > Tags and Layers… 打开面板并新增/删除标签、Skinned Mesh Renderer 的 Mesh 字段单击展开下拉/双击定位只在 Project 面板高亮卡片而不切换 Inspector、渲染器只显示材质槽且分组为分割线常显、模型对象携带骨架子对象、动画片段为模型旁提取的独立 `.anim` 资产且控制器直接引用、Animation 面板（Unity 布局：临时 `.anim` 加属性轨：搜索过滤 Add Property 弹窗、双键关键帧弹窗编辑数值、首/末帧与逐帧步进、帧号输入框跳转、Preview 与播放开关、播放头加键、标尺按帧 scrub、框选多选、成组拖动按帧重定时、双击行加键、属性启用复选框禁用轨道、移除按钮删轨、片段菜单与 Clip Settings 弹窗（Loop/Name/Preview Target）、Record 自动打键/新建轨道、自动保存与预览写回、Dopesheet/Curves 标签切换、浮动窗口内的属性行/关键帧/标尺交互，用后删除）、Add Component 搜索并添加 Skinned Mesh Renderer）、Hierarchy（每行眼睛图标切换 Active、Unity 拖拽/多选/右键创建/重命名/搜索/右键 Cut·Copy·Paste）、Scene 视图（点选拾取、Ctrl+点击多选、空点清选、Move/Rotate/Scale/Transform Gizmo 拖动、Snap 吸附、Local 轴向、Actor 图标常显 / 范围与碰撞体仅选中显示、灯光与相机 Gizmo 编辑、固定顶部工具栏位于视口上方且包含全部控件（含 Snap 增量框与相机信息）、相机信息位于工具栏内而非视口、HUD 位于顶部、Statistics 面板固定在最左侧左上角、Statistics 开关、Snap 增量弹窗读取/修改/作用于拖动/恢复默认、Tooltip 延迟出现/移出隐藏/内容（Move 工具、Snap 设置、相机信息、Stats 按钮）、弹窗内数值框编辑保持会话）、剪贴板（Ctrl+C/Ctrl+X/Ctrl+V 多选整组复制剪切粘贴、粘贴为选中对象子级、Ctrl+D 多选复制、Ctrl+A 全选根对象、Delete 删除多选、Edit 菜单项与索引）、Project/Console、Preferences（分类栏切换 Editor Style/Fonts 页、Light/High Contrast 预设套用配色与强调色、强调色板与 Hex 提交、Reset 恢复默认、字体路径提交后缺文件回退、单个字体 Reset 恢复默认）、播放控制、Dock 浮动与五向引导。 |
| `--input-test` | 输入状态机回归（24 项，无窗口）：边沿锁存与单帧生命周期、同帧按下+抬起、鼠标增量、滚轮累积与清零、双击判定。 |
| `--player-test` | 第一人称玩法回归（19 项）：进入播放模式、点击 Game 视图捕获、捕获不误开火、单发/击杀/计分、换弹、鼠标视角、W 行走、Esc 释放、播放中移动静态碰撞体后物理体与碰撞跟随 Transform、播放中移动动态刚体后不再被物理弹回原位、停止恢复。 |
| `--capture <png> [--frames N]` | 隐藏窗口渲染 N 帧后保存整窗 PNG 并退出；`--screenshot` 为别名。 |
| `--scene <path\|name>` | 启动场景（相对路径 / 绝对路径 / 资产名）。 |
| `--demo-ui <N>` | 直接跳到第 N 个演示界面状态（见 §6），通常与 `--capture` 连用。 |
| `--player` | 播放器模式（`--width --height --fullscreen --no-vsync --stats`）。 |

**约定格式**：`--<模块>-test` 失败时打印 `XXX FAIL: <name>`（XXX 为模块大写，如 `UI`/`INPUT`/`PLAYER`），
结束时打印 `RESULT: PASS` 或 `RESULT: FAIL`；任一失败则进程退出码非零（1），参数错误（2）。

## 3. 按帧脚本 `frameScript(frame)`

渲染循环每帧调用一次测试钩子（`EditorApplication.RenderEditorFrame`）：

```csharp
FrameIndex++;
Options.FrameScript?.Invoke(FrameIndex);   // frameScript(frame)
```

- `FrameScript`（`Automation/FrameScript.cs`）按帧号登记步骤：`At(frame, name, action)`，每步**恰好执行一次**。
- 自动化模式（`EditorOptions.Automation`）下：窗口隐藏、关闭垂直同步、**帧步长固定为 1/60s**
  （`EditorOptions.FixedDelta`），`EngineTime.Advance` 由它推进，因此物理子步、HUD 计时、双击判定都可复现。
- **禁止** `Thread.Sleep`、`Task.Delay`、读取真实时钟或用「等若干毫秒」来同步；需要等待就等帧。
- 看门狗：模块测试会自动在 `LastFrame + 900` 帧安排一次失败并关闭窗口，脚本卡住不会挂死进程。

交互步骤的统一节奏（`UiRobot`）：

```
click:   f   SetMouse(中心) → f+2 MouseDown → f+4 MouseUp → f+4+settle 断言
quick:   f   SetMouse(中心) → f+2 MouseDown+MouseUp（同帧）→ f+2+settle 断言
drag:    f   SetMouse → f+1 MouseDown → 逐帧插值移动 → 松开 → 断言
```

## 4. 输入注入

`InputRouter`（`src/LinkEngine.Editor/InputRouter.cs`）是**唯一**输入入口，窗口后端与自动化脚本都走它：

```csharp
app.Input.SetMouse(Vector2 pos);        // 指针位置（逻辑客户区坐标）
app.Input.SetMouse(float x, float y);
app.Input.MouseDown(MouseButton.Left);  // / Right / Middle
app.Input.MouseUp(MouseButton.Left);
app.Input.Scroll(float dy, float dx = 0);
app.Input.KeyDown(Key k);               // 修饰键会自动更新 Shift/Ctrl/Alt 状态
app.Input.KeyUp(Key k);
app.Input.Text("abc");                  // 等价 WM_CHAR，输入到当前焦点文本框
app.Input.SetModifiers(shift, ctrl, alt);
```

- `EditorApplication.OnMouseMove/OnMouseDown/OnMouseUp/OnMouseWheel/OnKeyDown/OnKeyUp/OnTextInput`
  全部只是转发到 `InputRouter`，**不直接写输入状态**；注入的事件因此经过完全相同的
  Trellis 命中测试（Overlay 栈/裁剪/冒泡）、焦点分发（`OnKeyDown`/`OnTextInput`）与回调。
- UI 层只读 `UiRuntime` 自有事件队列（`SetViewport/SetPointerPosition/SetPointerButton/SetPointerWheel/SetKey/AddInputCharacter/SetModifiers`，下一帧 `RunFrame(dt)` 开头统一派发并提升为 `LeftPressed/LeftReleased/DoubleClick/PressedKeys` 等边沿，边沿保持到再下一帧开始），玩法层只读 `InputState`；两者都由 `InputRouter` 写入。
- 注入发生在两帧之间（帧尾脚本里），事件被锁存，下一帧 `RunFrame`/`NewFrame` 提升为该帧边沿——
  与真实窗口事件到达时机一致。

## 5. 布局矩形与 `TryGetRect`

控件在树里以 `Name` 标识，自绘区域在 `OnPaint` 调用 `PublishRegion(name, rect)`；`UiRuntime.Find(name)` 先按 `Name` 搜索 Overlay 与 Root 控件树，再查本帧发布的区域表（每帧绘制完成后替换持久表）。控制器通过 `TryGetRect`（委托 `UiRuntime.TryGetRect`）查询，测试不硬编码像素坐标：

```csharp
if (app.TryGetRect("hier_add", out RectF r)) app.Input.SetMouse(r.Center);
```

控件用 `Name = "..."`（或 `Named("...")`）命名；画布类自绘里动态定位的目标（Gizmo 手柄、时间轴关键帧、投影的 actor 图标、属性行）在 `OnPaint` 调用 `PublishRegion(name, rect)`。
常用命名空间：

| 前缀 / 形式 | 来源 |
| --- | --- |
| 元素 id / `Name` | 面板控件，例如 `hier_add` `hier_search` `hier_search_clear` `tb_play` `sc_tool_View/Move/Rotate/Scale/Transform` `sc_space` `sc_snap` `sc_snap_settings` `sc_gizmos` `sc_grid` `sc_tiles` `snap_move` `snap_rotate` `snap_scale` `scene.cam_info` `insp_active` `insp_name` `pos_X` `rs_quality` `rs_hdr` `rs_locallights` `con_clear` `proj_refresh` `proj_search` |
| `menubar.<Title>` | 菜单栏标题（`menubar.File` `menubar.Edit` …） |
| `menuitem.<n>` | 编辑器菜单（`EditorMenu`）与 Hierarchy 上下文菜单第 n 个可选项（跳过分隔线） |
| `popup.root` | 菜单/弹窗根矩形（`MenuPopup` 的 `MenuList`、资产/标签/图层选择器、快照设置等） |
| `<dropdownId>.item.<n>` | 下拉列表第 n 行（`rs_quality.item.0`、`anim_target.item.0`） |
| `tab.<panelId>` / `dock.<leafId>` / `dock.<leafId>.content` | Dock 页签与停靠区 |
| `dock.menu.float` / `dock.menu.close` | 标签页右键菜单（浮动 / 关闭） |
| `dock.drop.top` / `.left` / `.center` / `.right` / `.bottom` | 拖动时出现的五向停靠引导按钮（仅在引导显示期间存在，可用来投放/断言方向） |
| `window.<panelId>` / `.title` / `.dock` / `.close` | 浮动窗口 |
| `hier.row.<n>` | Hierarchy 行（第 n 个可见行，按当前展开/过滤状态） |
| `hier_list` | Hierarchy 列表滚动视图（滚轮 / 滚动条定位） |
| `key.<track>.<n>` / `trk_row.<n>` / `clipitem.<n>` | Animation 面板关键帧（`OnPaint` 中 `PublishRegion`）、属性行、剪辑菜单行 |
| `tooltip` | 当前显示的 Tooltip 矩形（`Ui.TooltipText` 给出文本） |
| `chrome.playgroup` / `chrome.menubar` / `chrome.statusbar` | 标题栏居中的播放控制组 / 标题栏整条区域 / 状态栏 |
| `proj.tree.<relPath>` | Project 文件夹树行（`proj.tree.Assets/Materials`） |
| `viewport.scene` / `viewport.game` | 3D 视口（`viewport.scene` 为 Scene 面板顶部固定工具栏下方的剩余区域，横跨整个面板宽度；测试用 `SceneCamera.ToInfo(aspect).WorldToViewport(...)` 把世界坐标换算到屏幕） |
| `scene.hud.axes` | 视口右上角方向指示器（X/Y/Z + `Persp`）矩形（视口内不再有相机信息胶囊；相机信息已移入工具栏 `scene.cam_info`） |
| `sc_toolbar` | Scene 面板顶部的固定工具栏整行（位于视口上方，不可拖动、没有 `sc_toolbar.grip`；左侧为 `sc_tool_*`、`sc_space`、`sc_snap`、`sc_snap_settings`、`sc_gizmos`、`sc_grid`、`sc_tiles`，右侧为 `scene.cam_info` 与 `sc_stats_toggle`） |
| `sc_snap_settings` | 工具栏上的 Snap 增量显示框（`0.25 · 15° · 0.1`），点击打开 Snap 设置弹窗（`popup.root` 内登记 `snap_move` / `snap_rotate` / `snap_scale` 三个数值框） |
| `scene.cam_info` | 工具栏右侧的相机信息（`FOV …° · x, y, z`，位于 `sc_stats_toggle` 左侧；悬停显示相机操作 tooltip） |
| `sc_stats_toggle` / `sc_stats` | 工具栏最右侧的 `Stats` 开关按钮 / 视口最左侧（左上角，`viewport.scene` 内偏移 12px）的 Statistics 面板矩形（关闭后 `sc_stats` 不再登记） |
| `tooltip` | 当前显示的 tooltip 矩形（悬停同一控件约 0.35 s 后登记，移开/按下/弹窗打开时消失；文本可用 `app.Ui.TooltipText` 查询） |
| `scene.icon.light.<Name>` / `scene.icon.camera.<Name>` | 相机与灯光图标（**始终登记**，无论是否选中；图标始终可点选） |
| `gizmo.origin` | 当前选中对象 Transform Gizmo 的原点（选中且工具不是 View 时登记） |
| `gizmo.move.X` / `.Y` / `.Z` | Move 三轴箭头末端（Move 或 Transform 工具） |
| `gizmo.ring.X` / `.Y` / `.Z` / `.view` | Rotate 圆环采样点（Rotate 或 Transform 工具；`.view` 为视角环） |
| `gizmo.scale.X` / `.Y` / `.Z` / `.center` | Scale 轴端方块与中心统一缩放方块（Scale 或 Transform 工具） |
| `gizmo.light.<Name>` / `gizmo.camera.<Name>` | 选中状态下的灯光/相机 gizmo（范围球/聚光锥/方向箭头与视锥），**仅在该对象被选中且投影在视口内时登记**（未选中只有 `scene.icon.*`，没有 `gizmo.*`） |
| `gizmo.collider.<Name>` | 带碰撞体对象被选中时的碰撞体线框标记（仅选中时登记） |
| `chrome.statusbar` | 状态栏整条区域 |
| `<scrollId>`（如 `inspector` `rendering` `proj_grid` `hier_list`） | `PushScroll` 的滚动视口矩形 |
| `insp_icon` / `insp_tag` / `insp_layer` / `mf_mesh` / `smr_mesh` / `smr_root` / `mr_mat_size` / `mr_mat.<n>` / `add_component` / `addcomp_search` / `addcomp.row.<n>` | Inspector 对象头图标、Tag/Layer 下拉、Mesh 对象字段、渲染器材质槽、Add Component 浏览器（弹窗内第 n 个可见行） |
| `anim_sheet` / `anim_curves` / `anim_ruler` / `anim_add_track` / `anim_clip_dropdown` / `clipitem.<n>` / `clip_settings` / `anim_name`·`anim_duration`·`anim_loop`·`anim_fps` / `anim_target` / `anim_target.item.<n>` / `anim_target_pick` / `anim_add_key` / `at_search` / `at_list` / `at_pos`·`at_rot`·`at_scale`（根对象）/ `at_pos.<i>`·`at_rot.<i>`·`at_scale.<i>`（后代）/ `trk_row.<n>` / `trk_enabled.<n>` / `trk_remove.<n>` / `key.<track>.<key>` / `anim_preview` / `anim_record` / `anim_first_frame`·`anim_prev_frame`·`anim_play`·`anim_next_frame`·`anim_last_frame` / `anim_frame` / `anim_tab_dopesheet`·`anim_tab_curves` / `key_time` / `key_vx`·`key_vy`·`key_vz` / `key_rx`·`key_ry`·`key_rz` / `anim_del_key2` / `clip_open` | Animation 面板（Unity 布局）：Dopesheet/Curves 视图与时间标尺、Add Property 搜索弹窗、片段下拉与 Clip Settings 弹窗、属性行（启用勾选/移除）、关键帧与 Keyframe 弹窗、Preview/Record/播放控制/帧输入框、底部标签、预览目标、片段页 Open Animation 按钮 |
| `tag_new` / `tag_add` / `tag_del_<tag>` / `layer_name_<i>` / `layer_new` / `layer_add` / `layer_clear_<i>` | Tags and Layers 面板（标签新增/删除、32 个图层槽改名/清空） |
| `prefs_page_style` / `prefs_page_fonts` / `pref_preset_<key>` / `pref_accent_<i>` / `pref_hex` / `pref_fs` / `pref_cr` / `pref_dn` / `pref_open_fonts` / `pref_prev_text` / `pref_prev_primary` / `pref_prev_default` / `pref_prev_check` / `pref_prev_slider` / `pref_reset` / `pref_font_<slot>` / `pref_font_<slot>_browse` / `pref_font_<slot>_reset` / `pref_fonts_reset_all` / `prefs_scroll` | Preferences 窗口：分类栏、预设卡片、色板与 Hex、滑条、Fonts 快捷按钮、实时预览控件、重置按钮、四个字体槽与滚动区 |
| `hier_active.<row>` / `en_<objId>:<compIndex>:<Type>` / `sub_open_<subKey>` / `model_apply` | Hierarchy 每行眼睛图标（Active 切换）、Inspector 组件启用勾选（位于名称之后）、模型资产子资产行的 Inspect 按钮 |

测试通过 id 点击即可：`robot.Click("hier_add", "hierarchy.add-button-opens-create-menu", () => ...)`；
子区域用 `robot.ClickOn("hier.row.0", r => new Vector2(r.X + 13, r.Center.Y), ...)`（如折叠箭头）；
拖拽用 `robot.DragTo/Drag/Action/DragAnchor`；滚轮用 `robot.Scroll("hier_list", 8f, 3)`。
视口 3D 目标用 `robot.ClickAt(() => 投影点)` 与 `robot.DragPoints(() => 起点, () => 终点)`（按世界坐标/句柄矩形实时换算屏幕点，不硬编码像素）。

## 6. 演示状态 `--demo-ui N`

`Automation/DemoUi.cs` 维护状态表；依赖交互的状态同样用注入机器人驱动（因此截图本身也是回归）。

| N | 状态 |
| --- | --- |
| 1 | 默认工作区 |
| 2 | Hierarchy `+` 菜单创建 Cube，Inspector 显示组件 |
| 3 | File 菜单展开 |
| 4 | Rendering 面板 Preset 下拉展开 |
| 5 | Preferences 浮动窗口 |
| 6 | Animator 面板 |
| 7 | Shader Graph 面板 |
| 8 | FPSRange 播放模式 + HUD |
| 9 | Console 多行日志 |
| 10 | Inspector 数值字段处于键盘编辑态 |
| 11 | Scene 视图：选中 `GlowCube_B`，Move Gizmo + 橙色轮廓 + 固定顶部工具栏 + 顶部 HUD + Statistics 面板 |
| 12 | Scene 视图：选中 `GlowCube_B`，Rotate 圆环 + 视角环 |
| 13 | Scene 视图：选中 `GlowCube_B`，Scale 句柄 |
| 14 | Scene 视图：Transform 组合 Gizmo + Snap 开启（按钮高亮） |
| 15 | Scene 视图：选中灯光 `DaisGlow` 的灯光范围 Gizmo（未选中灯光只显示图标） |
| 16 | Scene 视图：Unity 风格固定顶部工具栏 + 顶部 HUD + Statistics 面板（Transform + Snap 高亮） |
| 17 | Hierarchy 多选 `Fox_Scout` + `Fox_Elder`，Ctrl+C / Ctrl+V 粘贴两个副本并保持多选 |
| 18 | Scene 工具栏：点击 Snap 增量显示框打开的 `Snap increments` 弹窗（Move 0.25 / Rotate 15 / Scale 0.1） |
| 19 | Scene 工具栏：鼠标悬停在 Move 工具上约 0.5 s 后显示的 tooltip（`Move tool (W)`） |
| 20 | 图标族总览卡片（`LE Line` 24 网格图标族全部图标 + 名称） |
| 21 | Tags and Layers 工程设置浮动窗口（新增 / 删除标签与图层） |
| 22 | Inspector：模型对象的 `Mesh` 对象字段下拉展开（内置分组 + 网格子资产） |
| 23 | Inspector：带 Skinned Mesh Renderer 组件的模型对象 |
| 24 | Inspector：双击材质槽 → Project 面板定位并高亮材质卡片，Inspector 仍停留在对象上 |
| 25 | Inspector：双击模型对象的 Mesh 字段 → Project 面板定位并高亮 Fox 卡片（页脚显示 `Fox.glb : mesh:0`），Inspector 仍停留在对象上 |
| 26 | Preferences：Fonts 页（四个字体槽、loaded 状态、路径输入、Browse/Reset、预览） |
| 27 | Preferences：Light 主题预览（仅内存套用浅色调色板，不改写工程设置） |
| 28 | Animation 面板（Unity 布局）：`PropAnim.anim` 的扁平属性列表 + 时间码标尺 + 选中的关键帧，在 AnimatorDemo 的 `Props` 上预览（`--scene AnimatorDemo --demo-ui 28`） |
| 29 | Animation 面板 Curves 标签：`PropAnim.anim` 各轨道的 X/Y/Z 曲线与关键帧点（`--scene AnimatorDemo --demo-ui 29`） |

### Trellis UI 独立示例工程（不属于 `--demo-ui`，也不在编辑器中）

Trellis 框架 `LinkEngine.UI.Trellis` 附带两个独立可执行示例工程（解决方案文件夹 `UI`），只依赖 Trellis/Workspace/Foundation/Text/OpenGL/OpenTK，共用 `ui/Shared/UiAppHost.cs`；
它们不经过 `LinkEngine.Editor`，也不提供 `TryGetRect`，画面验证以 `--state` + `--capture` 截图为准；框架逻辑回归在 `dotnet run --project ui/LinkEngine.UI.Trellis.Tests`（134 项）。
编辑器本身已完全运行在 Trellis 上，`--ui-test` 259 项即通过 `TryGetRect` 驱动真实 Trellis 控件与自绘区域。

| 工程 | 参数 | 状态 |
| --- | --- | --- |
| `ui/LinkEngine.UI.Trellis.Gallery`（组件画廊） | `--state default\|menu\|dialog\|light`、`--width N`、`--height N`、`--capture out.png --frames N` | `default` 控件/色板/过渡/列表卡片；`menu` 顶栏 Menu 打开菜单 overlay；`dialog` 居中确认对话框（Modal + 遮罩）；`light` 浅色主题 |
| `ui/LinkEngine.UI.Trellis.Demo`（"Trellis Assets" 资产库小应用） | `--state default\|menu\|delete\|about\|light`、`--width N`、`--height N`、`--capture out.png --frames N` | `default` 三栏资产库（菜单栏/侧栏/换行卡片网格/Inspector/状态栏）；`menu` 打开 File 菜单；`delete` 删除确认对话框；`about` About 对话框；`light` 浅色主题 |

`--capture` 模式隐藏窗口、固定 1/60s 步长，渲染 `--frames` 帧后保存 PNG 并退出；不带 `--capture` 则打开普通交互窗口
（Gallery 默认 1360×860，Demo 默认 1360×860；Demo 支持 `Ctrl+N` 新建、`Ctrl+D` 复制、`Delete` 删除、`Esc` 关闭 overlay）。`--help` 打印完整参数。

## 7. 命令行闭环示例

```
dotnet build LinkEngine.sln
EXE --selftest
EXE --input-test
EXE --ui-test
EXE --player-test
dotnet run --project ui/LinkEngine.UI.Trellis.Tests  # Trellis 框架 134 项断言
EXE --project samples/StarterProject --scene Playground --demo-ui 4 --capture out/demo4.png --frames 30
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state menu --capture out/gallery-menu.png --frames 40
dotnet run --project ui/LinkEngine.UI.Trellis.Demo    -- --state delete --capture out/demo-delete.png --frames 40
```

- 模块测试前后会用 `ProjectSnapshot` 备份并还原 `ProjectSettings/`，测试不会污染示例工程；
  场景只改内存、不落盘。
- 回归用例位于 `Automation/UiTestSuite.cs`、`InputTestSuite.cs`、`PlayerTestSuite.cs`，逻辑用例在 `SelfTests/`。

## 8. 新增功能 / 面板 / 交互的检查清单（强制）

1. Trellis 控件设置稳定 `Name`；自绘画布/列表里动态定位的目标在 `OnPaint` 调用 `PublishRegion`，保证可被 `TryGetRect` 查到。
2. 在某个 `--<模块>-test` 里扩展一个用例（`UiRobot.Click/QuickClick/Drag/KeyTap/Type/Chord/Check`），
   用例名形如 `面板.行为`，只断言状态，不依赖真实时间。
3. 在 `DemoUi.States` 增加（或扩展）一个 `--demo-ui N` 状态并接入 `DemoUi.Apply`。
4. 运行 `--selftest` 与相关 `--*-test`，并生成该 demo 的截图确认画面。

# 编辑器使用指南

编辑器是一个纯 OpenGL 4.5 自绘窗口：标题栏（菜单 + 播放控制）、Trellis Dock 工作区（`LinkEngine.UI.Trellis.Workspace.DockWorkspace`）与状态栏全部由自研保留模式 UI 框架 `LinkEngine.UI.Trellis`（`UiRuntime`）绘制，3D 视口为离屏 Forward+ 渲染结果。

![Editor](images/editor.png)

## 1. 界面布局

默认工作区：

```
┌ 标题栏：File Edit Assets GameObject Animation Window Help ──────── ▶ ⏸ ⏭ ⏹ ──────── 场景名 ┐
├───────────────┬───────────────────────────────────────────────────────┬──────────────────────────────┤
│ Hierarchy     │ Scene / Game（中央）                                  │ Inspector                    │
│               │                                                       │                              │
├───────────────┤                                                       ├──────────────────────────────┤
│ Console       │ Project                                               │ Rendering                    │
├───────────────┴───────────────────────────────────────────────────────┴──────────────────────────────┤
│ 状态栏：选择摘要 │ 最近操作提示 │ 编辑/播放模式 │ DrawCalls / Tris / Lights / GPU / 分辨率            │
└──────────────────────────────────────────────────────────────────────────────────────────────────┘
```

### 停靠与浮动

- **默认布局对称居中**：左右侧栏各占 24%、中央 Scene/Game 栏占 52%，中央视口（以及其顶部工具栏）与标题栏播放控制组落在同一条窗口正中心线上；`Window > Reset Layout` 可恢复。
- **图标（LE Line 图标族）**：所有面板、工具栏、资产与组件图标均由同一套矢量图标绘制（`BuiltInIcons` 图标注册表 / `ui.DrawIcon` / `.Icon(...)`）——统一 24×24 设计网格、2 单位等宽圆头描边（圆角端点与连接）、内容收在 3..21 使每个图形视觉居中（中心 12,12），线型/实心/半透明阴影分层保持一致的视觉重量；面板标签页各有专属图标（Hierarchy 树、Scene 场记板、Game 手柄、Inspector 滑块、Project 文件夹、Console 终端、Rendering 图像、Animator 节点、Shader Graph 节点图、Preferences 齿轮）。`--demo-ui 20` 可查看整套图标预览。
- **拖动分割条**调整面板比例。
- **把面板拉出来（浮动）**：按住标签页拖出超过 5px，面板立刻变成跟随鼠标的浮动窗口；**在任意位置松开都保持浮动**，只有落在下方引导按钮上才会停靠。另外可以右键标签页 → `Float in New Window` 直接浮动（菜单里还有 `Close`），无需拖拽。
- **停靠引导（VS 风格五向十字）**：拖动浮动窗口/标签经过某个停靠面板时，该面板外框高亮，并在**该面板的正中心**固定显示 5 个方形按钮——上 / 左 / 中（并入标签组）/ 右 / 下（不随光标移动，只在光标移到另一个面板时跳到那个面板的中心）；每个按钮的小图标用填充半边表示停靠后新面板占据的位置，光标悬停的按钮变为强调色。**松开在按钮上**即按该方向停靠到该面板所在叶节点；**松开在其他位置**则窗口留在原地继续浮动。拖动起点 26px 内不弹引导，避免轻微抖动误触；双击标题栏仍会直接停靠回默认位置。
- **浮动窗口**：标题栏可拖动、右下角可缩放；右上角“停靠回默认位置”按钮与关闭按钮；关闭按钮隐藏面板（可通过 Window 菜单重新打开）。
- `Window` 菜单列出全部面板；`Window > Reset Layout` 恢复默认布局。
- 拖拽标签时如果只是单击不移动，则保持普通选择行为；拖离逻辑在移动超过 5px 后才激活。

## 2. 菜单与工具栏

| 菜单 | 主要条目 |
| --- | --- |
| File | New Scene (Ctrl+N)、Save Scene (Ctrl+S)、Save Scene As…、Open Project Folder、Exit |
| Edit | Cut (Ctrl+X)、Copy (Ctrl+C)、Paste (Ctrl+V)、Duplicate (Ctrl+D)、Delete (Del)、Select All (Ctrl+A)、Select None、Preferences… (Ctrl+,)、Tags and Layers… |
| Assets | Create Material / Shader Graph / Animator Controller / Folder、Refresh Assets (Ctrl+R)、Reimport All、Open Project in Explorer |
| GameObject | Create Empty、Cube/Sphere/Plane/Quad/Cylinder/Cone/Torus、Point/Spot/Directional Light、Camera 等 |
| Animation | 打开 Animator 面板 / 当前控制器的快捷入口 |
| Window | Hierarchy、Scene、Game、Inspector、Project、Console、Rendering、Animator、Shader Graph、Preferences…、Reset Layout |
| Help | About LinkEngine |

标题栏（单行，无独立主工具栏）：

- 左侧：菜单（无应用名/图标）；中间：播放控制组；右侧：当前场景名（带 `*` 未保存标记 / `[PLAY MODE]`）。
- 播放控制组（水平居中）：播放（进入 Play Mode）、暂停、单步、停止；播放时按钮高亮并切换为绿色/橙色状态。
- 创建对象统一走 Hierarchy 的 `+` 菜单或 `GameObject` 菜单；变换工具（View/Move/Rotate/Scale/Transform + Snap）、`Local/Global`、Gizmos/Grid/光照热力图、Stats 开关位于 Scene 面板**视口上方的固定工具栏行**（不遮挡 3D 画面），性能统计显示在视口最左侧（左上角）内嵌的 Statistics 面板中；Preferences 走 `Edit > Preferences…` 或 `Window > Preferences…`。

## 3. 面板

### 3.1 Hierarchy（对齐 Unity 的层级交互）

- **工具条**：左侧 `+` 创建菜单（Create Empty / Cube / Sphere / Plane / Cylinder / Cone / Torus / 三种灯光 / Camera），右侧搜索框（实时过滤：只保留匹配对象及其祖先链并展开，匹配文字高亮，框内 `×` 一键清空）。
- **创建位置（Unity 规则）**：`+` 菜单与 `GameObject` 菜单**始终在场景根**创建，与当前选中无关；要在某个对象下面创建，**右键该对象** → 选择 `Create Empty Child` / `Create Cube Child` / `Create Sphere Child` / `Create Plane Child` / `Create Cylinder Child` / `Create Cone Child` / `Create Torus Child` / `Create Point Light Child` / `Create Camera Child`（新对象局部坐标从 (0,0,0) 开始，父级自动展开并滚动到新对象）。
- **行**：按层级缩进（每级 14px，无导线）；有子对象时显示折叠箭头（`▸`/`▾`，点击箭头展开/折叠；无子对象时预留同宽空位使图标对齐）；类型图标（Cube/Sphere/Grid/Mesh、灯光/相机/Animator/物理/角色/靶标）；名称超宽省略；`ActiveInHierarchy` 为假的对象整行变暗。选中行为整行高亮；**每行右侧有眼睛图标**（`hier_active.<row>`：睁眼＝激活，带斜线＝未激活，点击切换 `ActiveSelf` 且不改变选择，hover 有高亮与 tooltip）。
- **选择**：单击单选；`Ctrl+Click` 切换多选；`Shift+Click` 按可见行范围多选；空白处点击清除选择。新建对象/外部选中对象时列表自动滚动到该行（Unity 行为）。
- **重命名**：`F2`，或再次单击已选中的行（Unity 方式），进入行内编辑；`Enter` 确认，`Esc` 取消，点击别处提交。双击（非箭头区域）聚焦到 Scene 视图并选中。`Delete` 删除，`Ctrl+D` 复制。
- **键盘导航**：`↑`/`↓` 在可见行间移动选择并滚动到可视区；`→` 展开折叠行，已展开则进入第一个子对象；`←` 折叠展开行，否则跳到父对象。
- **拖拽**（支持多选整组拖动：`Ctrl/Shift` 多选后按住其中任意一行拖动，所有选中对象一起移动；若选中的既有父又有子，只移动最上层的对象）——按住行拖动超过 6px 开始拖拽，靠近列表上下边缘会自动滚动：
  - 落在目标行**中部**：成为其子对象（目标行高亮描边，并自动展开新父级；多选则全部成为其子对象）；
  - 落在目标行**上/下 30% 边缘**：插入到该行之前/之后（显示强调色插入线，调整兄弟顺序）；
  - 落在列表底部的空白区（拖拽时列表末尾会留出一条空白投放带）：整组移动到场景根末尾；
  - **把子物体拖出父级**：拖到父级行（或任意根级行）的上/下边缘，插入线出现在该行处即成为其兄弟对象（根级）；也可直接拖到列表底部空白区。
  拖拽中状态栏提示当前投放方式；不能拖入自身或自己的后代。
- **多选与剪贴板**：Hierarchy（Ctrl/Shift 点击）与 Scene 视图（左键点选 + Ctrl/Shift 点击）都支持多选；Inspector 会显示 “N objects selected” 并批量编辑 Transform。
  - `Ctrl+C` 复制选中对象（整组，含完整子级树、组件属性与局部 Transform），`Ctrl+X` 剪切（复制后从场景删除），`Ctrl+V` 粘贴：若当前恰好选中一个对象则粘贴为它的子级（Unity 行为），否则粘贴到场景根；粘贴会分配全新 InstanceId、保留名称与相对变换并自动选中新对象，可连续粘贴；`Delete` 删除多选；
  - `Ctrl+D` 复制多选（克隆名称追加 ` (1)` 并偏移 0.6 m）；`Ctrl+A` 选中场景全部根对象；`Ctrl+Z` 撤销暂未实现。
  - 若多选中同时包含父对象与其子对象，复制/剪切/删除/复制克隆按“最上层对象”处理一次，避免重复或残留。
  - 快捷键在鼠标位于 Hierarchy 列表、Scene 视口或 Inspector 上且不在文本编辑/弹窗中时生效；Edit 菜单与 Hierarchy 右键菜单提供相同入口。
- **右键菜单**：对象上——Cut / Copy / Paste / Rename / Duplicate / Delete / Create Empty Child / Create Cube Child / Create Sphere Child / Create Plane Child / Create Cylinder Child / Create Cone Child / Create Torus Child / Create Point Light Child / Create Camera Child / Focus in Scene / Move to Scene Root（Paste 在剪贴板有对象时可用）；空白区——Paste + 根级创建菜单。

### 3.2 Scene 视图

- 渲染自编辑器 `SceneViewCamera`；打开场景时自动对齐场景中的 Main Camera（位置、朝向、FOV）。
- **顶部工具栏（Unity 风格，固定在视口上方的独立行，不在 3D 画面内）**：整行深色工具条横跨 Scene 面板顶部，3D 视口从工具条下方开始铺满剩余区域。左侧依次为：View / Move / Rotate / Scale / Transform 五种工具（对应 `Q / W / E / R / Y`）、Local/Global、Snap 吸附开关（Move 0.25 m · Rotate 15° · Scale 0.1，开启后高亮）、**Snap 增量显示框**（等宽 `0.25 · 15° · 0.1` + 下拉箭头，点击弹出与 Statistics 面板同样式的 `Snap increments` 设置浮窗，可分别编辑 Move (m) / Rotate (°) / Scale 三个增量，改动立即作用于启用 Snap 时的 Gizmo 拖动）、Gizmos 开关（图标/范围/碰撞体/轮廓总开关）、Grid 开关（`Gizmos.Grid` pass）、光照复杂度热力图开关；右侧从左到右为**相机信息**（相机图标 + 等宽 `FOV 55° · x, y, z`，播放时在其左侧显示 `PLAYING / PAUSED` 徽章）与 `Stats` 按钮（柱状图图标 + 文字，开启高亮）用于开关视口内的 Statistics 面板。所有工具与开关都带 **tooltip**（鼠标悬停约 0.35 s 后在指针旁显示说明；Trellis 的 `Widget.Tooltip` 对所有控件通用）。控件通过 `TryGetRect` 可定位：`sc_tool_*`、`sc_space`、`sc_snap`、`sc_snap_settings`、`sc_gizmos`、`sc_grid`、`sc_tiles`、`scene.cam_info`、`sc_stats_toggle`，弹窗内字段 `snap_move` / `snap_rotate` / `snap_scale`，整行为 `sc_toolbar`。
- **Statistics 面板**（默认显示，由工具栏右侧 `Stats` 按钮切换）：固定在视口最左侧（左上角，距视口左/上边 12px）的半透明 Statistics 卡片（类似 Unity Scene 的 Stats 浮窗），显示 FPS（含帧时间 ms）、Screen（渲染分辨率）、Draw calls、Triangles、Opaque / Transparent、Shadow casters、Local lights、GPU ms 以及渲染 pass 链（`Forward+ · Shadow → Depth → Light Cull → Sky → Opaque → Transparent → Tonemap`）。面板覆盖的区域不会触发视口拾取与相机导航。
- **导航**：按住右键 = 第一人称飞行（`WASD` 移动、`Q/E` 下降/上升、`Shift` 加速，鼠标转向）；`Alt + 左键拖动` 环绕焦点；`中键拖动` 平移；滚轮缩放（朝鼠标方向）；`F` 聚焦选中对象；悬停视口时 `Q/W/E/R/Y` 直接切换工具。
- **选择（Unity 行为）**：左键点击视口即可拾取对象——先按投影位置命中相机/灯光图标（16px），再以射线遍历所有网格三角形精确命中最近表面（支持蒙皮网格的最终姿态）；`Ctrl`/`Shift` 点击切换加选，点击空白处清空选择。
- **相机 / 灯光图标与 Actor Gizmos**：相机与灯光的图标**始终显示**（未选中时显示为较小、低饱和度但可点选的圆形图标，保证在 Scene 里随时能看见并选中它们）；它们的“范围”类视觉只在**选中后**出现——点光/聚光的 Range 范围球线框、聚光灯锥、方向光方向箭头、相机视锥线框。碰撞体线框同理：仅选中带 Box/Sphere/CapsuleCollider 的对象时显示，未选中不绘制。选中后的灯光、相机与碰撞体对象可立即用 Transform Gizmo 在 Scene 中编辑（移动/旋转/缩放，`Light.Position` 与相机随 Transform 实时更新）。
- **选中轮廓**：选中对象绘制基于网格的橙色轮廓线（三角形邻接 + 背面剔除得到的 silhouette，蒙皮网格使用当前动画姿态），不再绘制包围盒或名称胶囊。
- **Transform Gizmo**（仅在存在选中对象且工具不是 View 时绘制，支持悬停高亮、多选同步变换）：
  - Move：三轴箭头 + 三组平面方块（0.3× 句柄长度）；
  - Rotate：X/Y/Z 三色圆环 + 视角圆环（1.16× 半径）；
  - Scale：三轴线段 + 轴端方块 + 中心统一缩放方块（仅缩放被拖拽的轴分量）；
  - Transform：组合工具——Move 箭头（全长）+ Rotate 圆环（0.95×）+ Scale 轴（0.62×）与中心统一缩放方块；中心方块优先于从原点出发的移动轴线段；
  - 拖动时状态栏实时提示 `Move X: …` / `Rotate Y: …°` / `Scale X: …×`；开启 Snap 后位移/旋转/缩放按工具栏 Snap 增量（默认 0.25 m、15°、0.1，可在 `sc_snap_settings` 弹窗中修改）吸附；`Local/Global` 决定轴向（Global 用世界轴，Local 用对象自身 Right/Up/Forward）；
  - 句柄长度按对象深度换算为固定 86px 屏幕长度，远近操作手感一致。
- **视口内 HUD（全部位于顶部，不在 3D 画面外）**：视口最左侧（左上角）为 Statistics 面板；右上角方向指示器（X/Y/Z 轴，底部带 `Persp` 投影模式标签）；光照复杂度热力图开启时图例位于左上角（Statistics 显示时在其下方）。相机信息（`FOV …° · x, y, z`）不再悬浮于视口，而是显示在顶部工具栏右侧、`Stats` 按钮左边（悬停显示相机操作说明 tooltip），相机信息与 Statistics 均使用等宽字体。

### 3.3 Game 视图

- 以场景 Main Camera 渲染（无主相机时给出提示），显示分辨率/FPS/调用/三角形；未播放时居中显示 “Enter Play Mode” 按钮。
- 第三人称播放时底部提示：`WASD move · Shift run · Space jump · RMB orbit camera · Wheel zoom`。
- 第一人称播放时显示共享 FPS HUD（得分/精度/靶标卡片、弹药/换弹卡片、动态准星、命中/击杀标记、事件公告、操作提示）。点击 Game 视图即可锁定鼠标（首次点击不会开火），`Esc` 只释放鼠标而不停止 Play Mode；释放后可继续操作编辑器，再次点击 Game 视图重新捕获。

### 3.4 Inspector

**对象模式（单选）** —— Unity 布局：标签列 + 数值列，组件头带启用勾选 / 折叠箭头 / 图标 / 标题 / 移除按钮。

- 对象头：**只有类型图标**（不再显示材质球或预览缩略图）+ `Active` 复选框 + 名称输入框；下方 `Tag` / `Layer` 两行下拉，下拉底部提供 `Add / Remove Tags…`、`Add / Remove Layers…` 打开 **Tags and Layers** 面板（`ProjectSettings/TagManager.json`：`Untagged` 与 `Default` 为内置不可删除，其余标签与 32 个图层槽可新增 / 改名 / 删除；删除标签会把使用它的对象重置为 `Untagged`，清空图层会把对象重置为 `Default`）。
- 组件卡片（可折叠、**启用复选框紧跟在组件名称之后**、移除按钮）：按 `ComponentMenu` 顺序绘制属性；数值使用拖拽字段（单击可输入精确值）。
  - 渲染器等组件内的分组用**细分割线 + 居中标题**（`Materials · N slot(s)` / `Lighting` / `Advanced`），内容始终展开，不再使用折叠下拉。
  - Transform：Position / Rotation(Euler) / Scale 三行，每行三个字段，**X/Y/Z 轴字母以彩色前缀画在字段框内**并按行居中；多选时批量应用。
  - Mesh Filter：**只有一个 `Mesh` 对象字段**——单击展开下拉（内置 Cube/Sphere/Plane/Quad/Cylinder/Cone/Torus 分组 + 所有模型 Mesh 子资产，可搜索），**双击在 Project 面板定位该资源**（展开所在目录并高亮卡片，状态栏显示路径；子资产按 GUID 高亮其父资产卡片，页脚显示 `文件 : 子键`）。定位**不会切换 Inspector**——只有单击 / 双击 Project 面板里的资源才会在 Inspector 中显示它。
  - Mesh Renderer：**只显示材质槽**（`Materials` 折叠组：Size + Element 0..N 材质对象字段）、`Lighting`（Cast / Receive Shadows）、`Advanced`（Sorting Order）；材质属性只在材质资产检查器里编辑。
  - Skinned Mesh Renderer：`Mesh`（模型网格）、`Root Bone`（拥有 Animator/骨架的对象，默认自身→最近祖先）、材质槽、Lighting、Advanced。
  - Camera：Field of View、Clipping Planes（Near/Far）、Background、Depth、Main Camera、HDR、Align to Scene View。
  - Light：Type、Color、Intensity、Range、Spot / Inner Angle、Cast Shadows、Shadow Strength。
  - Animator：Controller 资产字段、Speed、Apply Root Motion、实时状态（当前状态、过渡、规范化时间）、参数只读列表。
  - Rigidbody / Box/Sphere/Capsule Collider / PlayerController / CameraFollow / Rotator：对应字段。
  - First Person Controller：Move/Sprint/Jump/Gravity、Eye Height、Mouse Sensitivity、FOV、Magazine、Fire Rate、Damage、Reload、Range、Recoil、Camera、Weapon Rig、Muzzle Flash。
  - Target Dummy：Health、Score Value、Respawn Seconds、Hit Pulse。
- **多选**：显示 “N objects selected” 摘要，Transform 批量编辑；其他组件列出共同类型。
- 底部 `Add Component` 按钮打开可搜索的组件浏览器（目录由 `ComponentMenu` 特性反射生成，新增组件自动出现）。

**资产模式（在 Project 面板选择资产）**

- 头部：大缩略图、名称、`Type · Imported artifact`、相对路径、`Locate in Project` 按钮、`Open`/`Edit in Scene` 按钮。
- Texture：导入设置（Max Size、Compression None/BC1/BC3/BC5、Wrap、Filter、Generate Mipmaps、sRGB、Flip Y、Aniso Level）、工件信息（Format、Resolution、Mip Levels、Data Size、各 mip 字节数）、解码后大预览（BC5 会重建蓝通道）。
- Model：Scale、Recalculate Normals/Tangents、Import Animations、Loop Clips、Import Materials、Add Collider Hint、Thumbnail Yaw/Pitch、`Apply Import Settings`（重新导入并刷新）、Import Summary（几何/材质/骨骼 post scale/动画时长）、Sub Assets 列表（Mesh/Clip 可点击查看）。
- Material：Shader 资产字段、所有属性的编辑器（颜色带色板弹窗、贴图带缩略图选择、浮点带滑条、向量 2/3 轴）、`Open Shader Graph`。
- ShaderGraph：摘要、编译状态（真实 GL 编译结果）、属性列表、`Open Graph`。
- AnimatorController：摘要、层/状态/过渡/参数列表、`Open Animator`。
- Scene：文件、对象数、根对象数、缩略图说明。

### 3.5 Project

- 左侧文件夹树（展开/折叠，高亮当前目录）；右侧面包屑 + 搜索框（全库搜索）+ 刷新 + 新建菜单。
- 卡片网格（列数随宽度自适应，滚轮滚动）：文件夹卡片；资产卡片包含 128×128 缩略图与类型徽章（TEX / GLB / MESH / MAT / FX / SM / ANIM / SCENE / DIR 等），名称省略显示，悬停 Tooltip 显示完整路径。
- 单击选中（Inspector 切换为资产视图），双击打开（场景/材质/ShaderGraph/控制器/模型预览），右键：Reimport、Rename（弹窗）、Delete、Show in Explorer、Locate。
- 底部信息条显示当前路径/选中项与列数。
- 从 Inspector 的 `Locate in Project` 或对象字段双击定位会展开所在目录并高亮对应卡片（页脚显示被定位资源；不切换 Inspector）。

### 3.6 Console

- 过滤计数芯片（All/Info/Warning/Error 切换）、搜索框、清理按钮、自动滚动。
- 每条日志：级别图标（颜色区分）、时间、来源、消息；长消息可 Tooltip 查看完整内容。

### 3.7 Rendering

- **Quality & Output**：Preset（Low/Medium/High/Ultra/Custom）、Tonemap（None/ACES/Reinhard）、Render Scale、Exposure、Ambient Intensity、Shadow Distance、HDR/Sky/Shadows/Grid/Light Tiles Overlay 开关、Shadow Map 分辨率、Render Target 尺寸。
- **Forward+ Light Culling**：Local Lights 开关、Tile Size（8/16/32/64）、Max Lights Per Tile、Max Local Lights、实际 tile 网格显示。
- **Performance Monitor**：大号 FPS 数字、帧时间与 GPU 时间、历史曲线 sparkline、8 个统计卡（Draw Calls、Triangles、Local Lights、Opaque、Transparent、Shadow Draws、Tiles 等）、CPU/Graph 时间与资源池统计。
- **Render Graph**：每个 pass 一行：名称、GPU 毫秒进度条、读/写资源数、`(culled)` 标记、侧效标记；悬停 Tooltip 列出资源名；底部 `Graph execution: N passes · GPU total`。
- 所有改动即时生效并保存到 `ProjectSettings/RenderSettings.json`（Player 读取同一文件）。

### 3.8 Preferences（浮动窗口）

`Edit > Preferences…` 或 `Window > Preferences…` 打开，默认居中浮动（760×720）、可拖动/停靠/缩放。左侧是分类栏（`Editor Style` / `Fonts`，底部提示自动保存位置），右侧页面可滚动，内容高度按实际布局计算，任何控件都不会被窗口底部裁掉。

**Editor Style 页**

- 主题预设卡片（按卡片宽度等比绘制的迷你界面预览）：Graphite、Midnight、Light、High Contrast——点击同时套用该预设的配色与强调色（`Light` → `#2F7DE1`，`HighContrast` → `#FFC83D`）。
- Accent Color 8 个色板 + Hex 输入（回车/失焦提交，6 位十六进制校验）。
- Base Font Size（11–24）、Corner Radius（0–14）、UI Density（0.85–1.25，影响 Hierarchy 行高）三个滑条，右侧是 Fonts 页快捷卡片。
- Live Preview 用**真实控件**（标签页、颜色行、文本框、Primary/Default 按钮、状态 chip、复选框、滑条）渲染，随主题、字号、圆角实时变化。
- `Reset to Defaults` 恢复预设、强调色、字号、圆角、密度（字体在 Fonts 页重置）。

**Fonts 页**

- 四个字体槽：UI Regular / UI Bold / Monospace / Monospace Bold；每行显示路径输入框（等宽）、`Browse…`（系统文件对话框，过滤 ttf/otf/ttc）、`Reset`，右上角状态为 `loaded`（绿）或 `not found · fallback`（橙，文件缺失时回退系统字体）。
- `Reset All Fonts` 一键恢复默认路径；底部 Preview 用 Regular / Bold / Mono 三种字体实时渲染样例行。

所有修改立即应用到整个编辑器并写入 `ProjectSettings/EditorStyle.json`。

### 3.9 Animation（片段编辑器）

打开方式：在 Project 双击 `.anim` 资产、Inspector 的动画片段页点 `Open Animation`、菜单 `Animation → Animation Panel`、或命令行 `--open-animation <name>` / `--open animation`。新建片段：Project `+` / `Assets` 菜单 / `Animation` 菜单的 `Animation Clip`（在 Project 当前文件夹生成 `NewAnimationClip.anim` 并打开面板）。面板停靠在中央区域（与 Scene/Game 同标签组，默认切到 Animation 标签）；需要一边看场景一边调关键帧时，可把标签拖出浮动，或配合 `Preview` 预览（面板打开期间预览会继续写入场景，包括切回 Scene 标签之后）。

- **顶部工具条**：`Preview` 开关、红色 Record 圆点（`anim_record`）、播放控制（首帧 / 上一帧 / 播放暂停 / 下一帧 / 末帧）、当前帧输入框（可拖动或点击输入帧号）；未保存时在工具条末尾显示琥珀色小点（0.4s 防抖自动保存，无独立 Save 按钮）。
- **第二行**：片段下拉 `anim_clip_dropdown`（列出项目里的 `.anim` 片段，底部 `Clip Settings…` 打开弹窗编辑 Name / Duration / Loop / FPS / Preview Target 与解析统计）；右侧是十字准星按钮（把当前 Hierarchy/Scene 选中对象设为预览目标）与菱形加号按钮（在播放头给选中属性加键）；再往右是按时间码（`0:00`、`0:01`…）标注的标尺，点击/拖动按帧对齐移动播放线。
- **左侧属性列表**：扁平属性行（cube 色标 + `对象名 : Transform.Position/Rotation/Scale` + 启用复选框 + 移除 `−` 按钮），下方是宽版 `Add Property` 按钮。取消勾选会禁用该轨道（不参与预览、运行时采样和曲线显示）；`−` 直接删除该轨道。
  - **Add Property 浏览器**：可搜索弹窗（过滤属性名、字段名或对象路径），按层级列出预览目标及其后代的 Position/Rotation/Scale；已有轨道的属性标 `animated`（点击只选中已有轨道），点击未动画的属性用对象当前值在帧 0 建轨并选中首键。
- **Dope Sheet 时间线**：时间码标尺 + 时间竖网格 + 行分隔线 + 白色播放线（Record 时为红色）；关键帧为灰色菱形（选中高亮）。单击选中、`Ctrl` 单击切换、空白处拖拽框选（`Ctrl` 追加）、拖动任意选中的键按整帧成组重定时（保持相对间隔并自动排序）、双击属性行在该帧加键（值取当前采样）、`Delete` 删除选中的键。
  - **Keyframe 弹窗**：双击关键帧打开，可修改 `Time (s)`（量化到帧并显示 `frame N`）与数值——Vector 轨道编辑 `X/Y/Z`，Rotation 轨道按欧拉角 `X/Y/Z`（度）编辑并转回四元数；`Delete Key` 删除该键。
- **Curves 标签**：底部 `Dopesheet | Curves` 切换；Curves 视图左侧仍为属性列表，右侧绘制每条轨道分量的曲线（X 红 / Y 绿 / Z 蓝，选中轨道加粗；旋转按欧拉角展开并做 ±360° 连续化），关键点可单击选中、拖动同时改时间和分量值，双击打开 Keyframe 弹窗。
- **Record 模式**：点击 Record 后，在场景里移动/旋转/缩放预览目标子树内的对象，会在播放头所在帧（帧对齐）自动写关键帧；已有轨道直接加/改键，新的属性自动建轨（帧 0 记录旧值、播放头记录新值）。
- **保存与预览**：编辑后 0.4s 防抖自动保存到 `.anim`（`AssetDatabase.SaveAnimationClip`，保留 `SourceGuid/SourceClip` 来源信息、刷新缩略图），保存时若场景中有 Animator 控制器使用该片段会重建其编辑模式预览；`Preview` 通过静默 Transform 写入把当前时间姿态实时应用到预览目标子树（不把场景标脏）。面板预览打开且 Animator 与预览目标存在祖先/后代关系时，该 Animator 的编辑模式预览会被临时抑制，避免覆盖面板正在编辑的 Transform。
- **停靠与浮动**：面板停靠在任意位置或右键标签页 `Float in New Window` / 拖出为浮动窗口后，dope sheet / curves 的选中、框选、拖动、标尺定位等交互完全一致。

## 4. 快捷键速查

| 位置 | 按键 | 功能 |
| --- | --- | --- |
| 全局 | `Ctrl+S` / `Ctrl+Shift+S` | 保存场景 / 另存为 |
| 全局 | `Ctrl+C` / `Ctrl+X` / `Ctrl+V` | 复制 / 剪切 / 粘贴选中对象（支持多选整组） |
| 全局 | `Ctrl+D` / `Delete` | 复制选中（多选整组）/ 删除选中 |
| 全局 | `Ctrl+A` | 选中场景全部根对象（多选） |
| 全局 | `F5` | 切换 Play Mode |
| 全局 | `Ctrl+,` | 打开 Preferences |
| 全局 | `F2` | 重命名（Hierarchy 聚焦时） |
| 全局 | `Ctrl+R` | 重新扫描资产 |
| Scene | `Q / W / E / R / Y` | 选择 / 移动 / 旋转 / 缩放 / Transform 组合工具（悬停视口时） |
| Scene | 右键 + `WASD QE`（`Shift` 加速） | 飞行相机 |
| Scene | `Alt+LMB` 拖动 / 中键拖动 / 滚轮 | 环绕 / 平移 / 缩放 |
| Scene | `F` | 聚焦选中对象 |
| Graph（Shader/Animator） | `Space+LMB`、`Alt+LMB` 或 `RMB` 拖动 | 平移画布（不强制使用中键） |
| Graph | 滚轮 | 以鼠标为中心缩放 |
| Graph | `RMB` 单击 | 上下文菜单（添加节点/状态、删除） |
| Graph | 左键拖动端口 | 建立连线；拖到空白或右键状态 “Make Transition” |
| Graph | `Delete` | 删除选中节点/状态/连线 |
| Graph | `Esc` | 取消正在创建的过渡 |
| Play（Game 标签聚焦，第三人称） | `WASD`、`Shift`、`Space`、鼠标右键拖动、滚轮 | 移动、奔跑、跳跃、环绕相机、缩放 |
| Play（Game 标签聚焦，第一人称） | 点击 Game 视图、`WASD`、`Shift`、`Space`、鼠标、左键、`R`、`Esc` | 锁定鼠标（不误开火）、移动、冲刺、跳跃、视角、按住连发、换弹、释放鼠标 |

## 5. Play Mode

- 点击播放：快照当前场景与选中对象 → 创建 `RuntimeWorld` → Game 视口切换为运行结果；场景视图仍可自由观察。
- 暂停 / 单步 / 停止；停止时完整恢复进入前的场景（包括运行时生成/变化的 Transform 与刚体状态）。
- **Play 中编辑场景对象**：在 Scene 视图/Inspector 修改 Transform 会实时同步到物理模拟——无 Rigidbody 的静态碰撞体（墙、掩体、柱子等）与运动学刚体跟随新的位置/旋转并更新碰撞（`PhysicsWorld.SetPose` 同步 update bounds）；带动态 Rigidbody 的物体（木箱、能量块等）被显式移动时，物理刚体会瞬移到新姿态并清零速度，此后继续正常受重力/碰撞影响，而不是被物理写回原位。注意：运行时修改缩放不会重建碰撞体形状（位移/旋转生效）；停止后所有 Play 中的改动仍会按启动快照还原。
- 只有 Game 标签处于激活状态时游戏才接收输入（避免与 Scene 视图导航冲突）。
- 第一人称场景在 Play Mode 中点击 Game 视图捕获鼠标；`Esc` 先释放鼠标（Play Mode 继续运行），切到暂停/停止或离开 Game 标签也会自动释放。
- 播放期间标题栏与状态栏显示 `[PLAY MODE]` / `● Playing`；渲染统计在 Game 视口与 Rendering 面板同步显示。

## 6. 编辑器自动化参数

编辑器与播放器、自检、回归测试共用同一个可执行程序，规范见 [Automation.md](Automation.md)。

- 截图：`--capture <png> --frames <n>` 隐藏窗口渲染 n 帧后保存整窗截图并退出（`--screenshot` 为别名）；加 `--demo-ui <N>` 可直接跳到第 N 个演示界面状态（1..29；11–16 为 Scene 视图 Gizmo / 选中灯光 / 固定顶部工具栏与 Statistics 面板演示，17 为多选复制粘贴，18 为 Snap 增量设置弹窗，19 为工具栏 hover tooltip，20 为图标族总览，28–29 为 Animation 面板 Dopesheet/Curves）。编辑器本身即由 Trellis 框架驱动；框架另附两个独立可执行示例工程 `ui/LinkEngine.UI.Trellis.Gallery` 与 `ui/LinkEngine.UI.Trellis.Demo`（`dotnet run --project … -- --state <name>`，见 `ui/LinkEngine.UI.Trellis/README.md`），不经过编辑器。
- 交互回归：`--ui-test`（控件点击/弹窗/输入/拖拽/Scene 视图拾取与 Gizmo）、`--player-test`（第一人称玩法）、`--input-test`（输入状态机），失败打印 `XXX FAIL: <name>` 与 `RESULT: FAIL` 并返回非零退出码。
- 逻辑自检：`--selftest` 无窗口运行 65 个用例。
- `--open`、`--open-graph`、`--open-animator`、`--asset`、`--select`、`--play`、`--prefs` 可直接切到目标界面；`--scene` 同时接受场景名（如 `--scene FPSRange`）、相对路径与绝对路径。

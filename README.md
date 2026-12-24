# LinkEngine

纯 C# 实现的 Windows 3D 游戏引擎（.NET 11 / C# 13）。渲染仅使用 OpenGL 4.5 Core（OpenTK 4.9.4），采用 **Forward+ 前向渲染 + RenderGraph**；物理完整调用 **BEPUphysics v2**；资产管线、动画状态机、编辑器工作流与玩法模型以 Unity 为蓝本，Shader 编辑采用 Godot 风格的 **ShaderGraph**；编辑器 UI 与 Dock 系统完全自研（OpenGL SDF 批渲染）。

![Main showcase](docs/images/main-scene.png)

---

## 1. 仓库结构

```
LinkEngine.sln
Directory.Build.props          全局构建属性（net11.0 / latest C# / unsafe / 统一告警抑制）
src/
  LinkEngine.Core              数学库（行向量约定）、日志、输入、JSON 工具           （无依赖）
  LinkEngine.Assets            .meta / 导入器 / BC1·BC3·BC5 编解码 / 缩略图 / ShaderGraph / glTF·OBJ
  LinkEngine.Animation         骨骼姿态、PoseSampler、Unity 风格 AnimatorRuntime
  LinkEngine.Physics           BEPU v2 封装（形状、回调、射线、逐刚体摩擦覆盖）
  LinkEngine.Rendering         GL 资源、RenderGraph、Forward+ 管线、材质绑定、渲染设置
  LinkEngine.Scene             GameObject/Component/Transform/Scene 序列化、内置玩法组件
  LinkEngine.Runtime           RuntimeWorld（物理同步、玩家、RootMotion、第三人称相机）、SceneRenderExtractor
  LinkEngine.Editor             唯一可执行程序：编辑器 + 播放器 + 自测 + 截图/演示（Main(args) -> App.Run(args)）
                                Automation/  按帧脚本、输入注入机器人、--ui-test/--input-test/--player-test、--demo-ui
                                SelfTests/   72 个逻辑自检用例（内置 xunit 兼容垫片，--selftest 无窗口运行）
ui/                             通用 Trellis UI 套件（解决方案文件夹 UI，详见 ui/README.md；不依赖引擎/图形后端/窗口）
  LinkEngine.UI.Foundation      零依赖契约层：UiColor/UiRect/UiEdges/UiKey/UiMouseButton/UiModifiers/UiCursor、UiFrameBuffer（帧命令缓冲）、IUiBackend（单方法 Render）/IUiTextureService/UiSurface、UiPainter、IUiFont/IFontProvider、UiIconRegistry + BuiltInIcons（LE Line 图标族）
  LinkEngine.UI.Trellis         自研保留模式 UI 框架：UiRuntime（输入→绑定→Tick→布局→绘制→区域发布）、Widget/Panel 布局协议、StackPanel/WrapPanel/GridPanel/FreePanel/ScrollView/KeyedList/KeyedWrap、OverlayService、UiTheme、Anim、TextEdit、控件（Button/IconButton/Checkbox/Slider/ProgressBar/TextField/NumericField/Dropdown/Label）、MenuPopup、Dialogs（见 ui/LinkEngine.UI.Trellis/README.md；使用文档 Wiki：ui/LinkEngine.UI.Trellis/wiki/Home.md）
  LinkEngine.UI.Trellis/wiki    Trellis 使用文档（GitHub Wiki 风格 16 篇：快速开始/核心概念/布局/控件/自定义控件/主题/输入/浮层/文本图标/渲染后端/Dock/测试/FAQ/API 速查，入口 Home.md，侧边栏 _Sidebar.md）
  LinkEngine.UI.Trellis.Workspace  Dock 模块：DockWorkspace（分割树/标签井/分割条/浮动窗口/五向停靠引导/布局 JSON）
  LinkEngine.UI.Text            TrueType 字形图集 FontManager/UiFont（StbTrueTypeSharp，经 IUiTextureService 上传）
  LinkEngine.UI.OpenGL          OpenGL 4.5 后端 UiBackend（SDF 批渲染，消费 UiFrameBuffer + 纹理服务，仅 OpenTK）
  LinkEngine.UI.Trellis.Tests   无窗口测试（134 项断言：布局/控件/运行时/TextEdit/主题动画/Dock）
  LinkEngine.UI.Trellis.Gallery 独立可执行示例：Trellis 组件画廊（OpenGL 窗口，--state default|menu|dialog|light，支持 --capture 截图）
  LinkEngine.UI.Trellis.Demo    独立可执行示例："Trellis Assets" 资产库小应用（--state default|menu|delete|about|light，支持 --capture 截图）
  Shared/UiAppHost.cs           Gallery/Demo 共用的最小 OpenGL 宿主（UiAppWindow：UiRuntime + UiBackend + FontManager + PNG 捕获）
samples/
  StarterProject               开箱即用的示例工程（Fox 骨骼动画角色、PBR/全息材质、第三人称 Playground 与第一人称 FPSRange 场景）
docs/                          架构与使用文档
```

### 依赖方向（自上而下，无环）

```
Editor  →  Trellis, Trellis.Workspace, Foundation, UI.Text, UI.OpenGL, Runtime, Rendering, Scene, Animation, Physics, Assets, Core   （含播放器/测试/自动化；全部面板与 Dock 运行在 Trellis 上）
Trellis.Gallery / Trellis.Demo → Trellis, Trellis.Workspace, Foundation, UI.OpenGL, UI.Text（+ OpenTK）  （独立示例宿主，不依赖 Editor）
Trellis → Foundation；Trellis.Workspace → Trellis, Foundation   （UI 套件不引用引擎类型；Text/OpenGL 后端由宿主接线）
Runtime →  Rendering, Scene, Animation, Physics, Assets, Core
Scene   →  Animation, Physics, Assets, Core
Rendering → Assets, Core      （不引用 Scene：通过 RenderSceneSnapshot 解耦）
Animation → Assets, Core
Assets  →  Core
```

分层规则由项目引用强制约束：`Rendering` 无法访问 `Scene`（由 `SceneRenderExtractor` 生成 `RenderSceneSnapshot`），`Core` 不依赖任何项目。

---

## 2. 快速开始

环境要求：Windows 10/11 x64、.NET SDK 11、支持 OpenGL 4.5 Core 的显卡驱动。

```
# 构建（整个解决方案只产出一个可执行程序 LinkEngine.Editor.exe）
dotnet build LinkEngine.sln

# 逻辑自检（无窗口，72 个用例，输出 RESULT: PASS/FAIL，退出码 0/1）
EXE --selftest

# 交互回归（按帧状态机 + 输入注入；失败打印 UI FAIL: <name>，结束打印 RESULT: PASS/FAIL）
EXE --input-test          # 输入状态机（边沿、同帧按下抬起、增量、滚轮）
EXE --ui-test             # 编辑器 UI：点击/弹窗/下拉/复选/输入框/拖拽/页签/播放
EXE --player-test         # 第一人称运行时：捕获/射击/击杀/换弹/视角/行走/释放/停止/播放中编辑同步物理

# 启动编辑器（默认打开 samples/StarterProject）
EXE --project samples/StarterProject

# 以播放器模式运行（原独立播放器已并入同一可执行程序）
EXE --player --project samples/StarterProject

# 第一人称 FPS 场景
EXE --project samples/StarterProject --scene FPSRange
EXE --player --project samples/StarterProject --scene FPSRange

# 截图 / 演示状态（全程无需手动操作窗口）
EXE --project samples/StarterProject --scene Playground --demo-ui 3 --capture out.png --frames 30

# Trellis UI 独立示例（两个独立可执行工程，不依赖编辑器）
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state default
dotnet run --project ui/LinkEngine.UI.Trellis.Demo -- --state default
```

其中 `EXE = src/LinkEngine.Editor/bin/Debug/net11.0-windows/LinkEngine.Editor.exe`，也可用
`dotnet run --project src/LinkEngine.Editor -- <参数>` 等价调用。

### 命令行参数（单可执行程序，`--help` 可查看完整列表）

**模式**

| 参数 | 说明 |
| --- | --- |
| `--selftest` | 无窗口运行逻辑自检后退出 |
| `--ui-test` / `--input-test` / `--player-test` | 交互回归模块；失败打印 `XXX FAIL: <name>`，结束打印 `RESULT: PASS/FAIL`，失败时退出码非零 |
| `--player` | 播放器模式（原独立 Player 已并入） |
| `--demo-ui <N>` | 直接跳到第 N 个演示界面状态（1..29，见 `docs/Automation.md`） |
| `--capture <png>` `--frames <n>` | 隐藏窗口渲染 n 帧后保存整窗截图并退出（`--screenshot` 为别名） |

**编辑器 / 演示**

| 参数 | 说明 |
| --- | --- |
| `--project <dir>` | 工程根目录（含 `Assets/`） |
| `--scene <name\|rel\|abs>` | 启动时打开的场景（场景名、相对路径或绝对路径），默认自动查找名为 `Main` 的场景 |
| `--open <a,b>` | 在中央停靠区打开面板：`game` `shadergraph` `animator` 等 |
| `--open-graph <name>` | 打开指定 ShaderGraph 资产 |
| `--open-animator <name>` | 打开指定 AnimatorController 资产 |
| `--asset <name>` | 在 Inspector 中查看指定资产并定位到 Project 面板 |
| `--select <object>` | 选中场景对象并将场景视图聚焦到它 |
| `--play` / `--paused` | 启动后直接进入播放模式 / 暂停状态 |
| `--prefs` | 打开浮动的 Preferences 窗口 |
| `--verbose` | 逐条打印通过的断言 |

### 播放器模式参数（`--player`）

| 参数 | 说明 |
| --- | --- |
| `--project <dir>` | 工程根目录 |
| `--scene <name\|path>` | 场景名或路径；缺省为 `Playground`，否则 `Main` |
| `--width/--height` | 窗口尺寸（默认 1280×720） |
| `--fullscreen` / `--no-vsync` | 全屏 / 关闭垂直同步 |
| `--stats` | 每秒输出 FPS、DrawCall、三角形、GPU/CPU 毫秒 |
| `--capture <png>` `--frames <n>` | 截帧后退出 |

**操作**：
- 第三人称（Playground / Main）：`WASD` 移动（相对相机方向）、`Shift` 奔跑、`Space` 跳跃、按住鼠标右键拖动环绕相机、滚轮缩放、`Esc` 退出。
- 第一人称（FPSRange）：点击窗口/Game 视图锁定鼠标，`WASD` 移动、`Shift` 冲刺、`Space` 跳跃、鼠标转向、左键射击（按住连发）、`R` 换弹；`Esc` 先释放鼠标，再按一次退出播放器（编辑器保持 Play Mode，可继续用标题栏右侧的播放控制暂停/停止）。

---

## 3. 功能总览

### 3.1 渲染（OpenGL 4.5 Core / Forward+ / RenderGraph）

- **RenderGraph**：显式声明每个 pass 读写的纹理/缓冲；从输出与带 `SetSideEffect` 的 pass 反向裁剪无用 pass；RAW/WAR/WAW 依赖构图 + 确定性拓扑排序；瞬态纹理/缓冲池按帧复用；每个 pass 独立 GPU timestamp 查询。
- **每帧 Pass 链**：`Shadow.Atlas`（方向光 2048² 深度图）→ `DepthPrepass` → `Forward+ Light Culling`（Compute，16×16 tile，min/max 深度 AABB 与视锥测试，输出 tile 光照网格与索引 SSBO）→ `Sky` → `Opaque` → `Transparent` → `Tonemap`（None / ACES / Reinhard + gamma + dither）→ 可选 `Gizmos.Grid`。
- **材质模型**：GGX 法线分布 + Smith 高度相关可见性 + Schlick 菲涅尔；方向光 PCF 3×3 阴影；本地点光/聚光经 tile 列表遍历；半球环境光；金属度/粗糙度/法线贴图/AO/自发光。
- **ShaderGraph**：Godot 风格节点图，仅提供图形化编辑，编译为 GLSL 4.50；Surface Master 可配置域（Opaque / Transparent / Unlit）、剔除模式、Alpha Clip、参与哪些 pass（Opaque / Transparent / ShadowCaster / DepthPrepass）；另有 Shadow / Depth 专用片元变体。
- **纹理**：离线导入为 BC1 / BC3 / BC5（RGTC2）压缩 + 完整 mip 链，`CompressedTexImage2D` 直传；sRGB 内部格式、各向异性过滤；BC5 法线图在着色器中由 XY 重建 Z。
- **渲染配置与监控**：质量预设（Low/Medium/High/Ultra/Custom）、Render Scale、HDR、Tonemap、曝光、环境光、阴影开关/分辨率/距离、Sky、Forward+ 本地光开关、瓦片大小、每瓦片最大灯数、最大本地灯数、网格与光照复杂度覆盖层；Rendering 面板实时显示 FPS、帧时间曲线、GPU/CPU 毫秒、8 项统计、每个 pass 的 GPU 耗时与读写资源。

详见 [docs/Architecture.md](docs/Architecture.md) 与 [docs/ShaderGraph.md](docs/ShaderGraph.md)。

### 3.2 资产管线

- 每个资产旁维护 `.meta`（稳定 GUID、导入器类型/版本、导入设置、依赖、源哈希、导入时间）；`Library/Artifacts/<guid>/` 存放导入产物（`texture.json` + `texture.bin`、`model.json`），`Library/Thumbnails/` 存放 128×128 PNG 缩略图（含模型子资产：每个 Mesh、每个 AnimationClip）。
- SHA256(源文件 + 导入设置 + 导入器版本) 判定是否需要重导入；修改贴图导入设置后自动以新压缩/尺寸重新导入并刷新依赖它的材质预览。
- 自研 glTF 2.0 / GLB 导入（节点层级、网格、法线/切线/UV/顶点色、蒙皮、逆绑定矩阵、CUBICSPLINE 动画、内嵌/外部纹理）与 OBJ 导入。
- 软件缩略图：模型（Z-buffer 软光栅 + 纹理采样 + PBR 近似）、贴图（BC 解码后缩放，BC5 重建蓝通道）、材质（PBR 球体）、ShaderGraph/AnimatorController 迷你图、动画曲线、场景等轴测盒模型。
- 运行时与离线共享同一 `AssetDatabase`；`RenderResourceManager` 按资产修改事件失效缓存。

详见 [docs/AssetPipeline.md](docs/AssetPipeline.md)。

### 3.3 动画

- 自研姿态框架：`Skeleton` / `SkeletonPose`（Local → World → SkinMatrices），`PoseSampler`（Sample / Blend / Additive），支持缩放导入补偿（`SkinPostScale`）。
- Unity 风格状态机 `AnimatorRuntime`：Float/Int/Bool/Trigger 参数；多层（Override / Additive + Weight）；State（Clip、Speed、CycleOffset、WriteDefaultValues、画布坐标）；Transition（Any State、HasExitTime/ExitTime 可大于 1 表示多循环、固定秒数或归一化时长、TransitionOffset、Conditions：If / IfNot / Greater / Less / Equals / NotEqual、Mute/Solo/Priority）；Trigger 在被选中后消耗；SmoothStep 交叉淡入淡出；RootMotion 增量输出。
- Animator 面板：图层/参数/Live Preview 实时驱动场景中物体、状态/过渡画布编辑、条件列表、默认状态、过渡曲线与激活进度。

详见 [docs/Animation.md](docs/Animation.md)。

### 3.4 玩法与物理

- 物理完全由 BEPUphysics v2 承担：静态/动态/运动学刚体、盒/球/胶囊形状、射线检测、逐刚体摩擦覆盖（角色控制器使用低摩擦）。
- 碰撞体按轴缩放（与 Unity 一致：Box 逐轴乘 LossyScale，Sphere/Capsule 取最大轴半径）。
- 内置组件：`Transform`、`MeshFilter`、`MeshRenderer`、`Camera`、`Light`、`Animator`、`Rigidbody`、`BoxCollider`、`SphereCollider`、`CapsuleCollider`、`PlayerController`、`FirstPersonController`、`TargetDummy`、`CameraFollow`、`Rotator`。
- `RuntimeWorld` 由编辑器 Play Mode 与独立 Player 共用：60Hz 固定步长、运动学刚体跟随、动态刚体阻尼/冻结旋转/重力补偿、玩家胶囊体速度驱动控制（碰撞墙体、可推动动态刚体、跳跃、地面探测）、动画 RootMotion、第三人称相机跟随与鼠标环绕。播放期间在 Scene/Inspector 修改 Transform 会同步回物理：静态碰撞体/运动学体跟随新位姿（含碰撞体包围盒更新），动态刚体被显式移动时瞬移并清零速度后继续模拟（不会被物理弹回原处）。
- 第一人称玩法（`FirstPersonController` + `TargetDummy`）：指针捕获下的鼠标视角（俯仰限制、后坐力）、冲刺 FOV、动态胶囊体移动/跳跃、BEPU 射线命中检测、弹匣/射速/换弹、靶标生命/缩放脉冲/计分/延迟重生、对动态刚体施加射击冲量、枪械视模摆动与后坐动画、枪口闪光（发光网格 + 点光）。
- 共享 FPS HUD（`LinkEngine.Editor.FpsHudRenderer`，编辑器 Game 视图与独立 Player 共用，记录到 `UiDrawList`，文本只用 `IUiFontProvider`）：动态准星与命中目标提示、命中/击杀标记、得分/精度/靶标计数卡片、弹药/换弹进度卡片、事件公告与指针捕获提示。

![FPSRange gameplay](docs/images/fps-range.png)

![Trellis UI gallery — standalone LinkEngine.UI.Trellis.Gallery](docs/images/paper-ui-gallery.png)

![Trellis UI demo — standalone LinkEngine.UI.Trellis.Demo ("Trellis Assets")](docs/images/paper-ui-demo.png)

上图分别为独立示例工程 `LinkEngine.UI.Trellis.Gallery`（组件画廊）与 `LinkEngine.UI.Trellis.Demo`（Trellis Assets 资产库小应用）的整窗截图，两者只依赖 `LinkEngine.UI.Trellis`/Workspace/Foundation/Text/OpenGL，不经过编辑器。

### 3.5 编辑器

- **Trellis UI 框架（概览 `ui/LinkEngine.UI.Trellis/README.md`，完整使用文档 Wiki `ui/LinkEngine.UI.Trellis/wiki/Home.md`）**：自研保留模式框架——`Widget` 持久对象树，`UiRuntime.RunFrame(dt)` 固定管线（输入队列 → 拉取绑定 → Tick → 布局 → 悬停/提示 → 绘制 → 区域发布）；`Measure/Arrange` 约束布局与 `Length = Auto/Px/Percent/Fill`；`StackPanel/WrapPanel/GridPanel/FreePanel/ScrollView/KeyedList/KeyedWrap`；`UiPainter → UiFrameBuffer → IUiBackend` 单方法绘制契约（OpenGL 后端 SDF 批渲染）；`OverlayService`（Dismissable/Modal/Passive/Window、锚点/翻转/夹取/显式矩形/焦点恢复）；`UiTheme` 语义色 + 预设（Graphite/Midnight/HighContrast/Light）+ `WithAccent/InkOn`；控件（Button/IconButton/Checkbox/Slider/ProgressBar/TextField/NumericField/Dropdown/Label）、`MenuPopup`、`Dialogs`；独立 Dock 模块 `LinkEngine.UI.Trellis.Workspace`（分割树/标签井/分割条拖动/标签拖出浮动窗口/五向停靠引导/布局 JSON 序列化）。**编辑器本体完全运行在 Trellis 上**：`EditorApplication.Trellis.cs` 构成外壳（菜单栏/播放组/状态栏/快捷键/图标总览），`Trellis/*.cs` 为全部面板，`EditorStyleConfig` 经 `EditorTheme.Create` 映射为 `UiTheme`。框架另附两个独立可执行示例工程（共用 `ui/Shared/UiAppHost.cs` 最小宿主）：`LinkEngine.UI.Trellis.Gallery`（`--state default|menu|dialog|light`）与 `LinkEngine.UI.Trellis.Demo`（Trellis Assets 资产库，`--state default|menu|delete|about|light`），均支持 `--capture out.png --frames N`，不依赖 `LinkEngine.Editor`。无窗口测试 `dotnet run --project ui/LinkEngine.UI.Trellis.Tests`（134 项断言）。
- 自研渲染：16 float/顶点 SDF 批处理（圆角矩形、软阴影、描边、纹理、R8 字形、纯色三角统一批次），StbTrueTypeSharp 动态字形图集（默认 16 号 Segoe UI，可配置字体）。
- 图标：统一 **LE Line 图标族**（24×24 网格、2 单位圆头描边、3..21 光学居中，全部数据化定义，可注册自定义图标，`--demo-ui 20` 可预览整套）。
- Dock 工作区（`DockWorkspace`）：默认布局左右侧栏等宽（各 24%）、中央 Scene/Game 栏 52%，中央视口与标题栏播放控制组同轴位于窗口正中心；可拖拽分割条、标签拖出为跟随鼠标的浮动窗口、投放方向提示（左/右/上/下/中心箭头 + 文字胶囊 + 预览高亮）、浮动窗口标题栏拖动/双击回停靠/停靠按钮/关闭/右下角缩放。
- 面板：Hierarchy、Scene、Game、Inspector、Project、Console、Rendering、Animator、Animation、Shader Graph、Preferences、Tags and Layers。
- 主题风格：Graphite / Midnight / Light / High Contrast 预设、强调色、字号、圆角、密度，实时生效并保存到 `ProjectSettings/EditorStyle.json`；渲染设置保存到 `ProjectSettings/RenderSettings.json`。
- 场景编辑（对齐 Unity）：Scene 面板顶部是固定在视口上方的 Unity 风格工具栏行（不遮挡 3D 画面）——左侧 Q/W/E/R/Y 工具（View/Move/Rotate/Scale/Transform 组合）、Local/Global、Snap 吸附开关与 Snap 增量显示框（默认 0.25 m / 15° / 0.1，点击弹出 `Snap increments` 设置窗分别编辑 Move/Rotate/Scale 增量）、Gizmos/Grid/光照热力图开关，右侧相机信息（`FOV …° · x, y, z`，播放时带 `PLAYING/PAUSED` 徽章）与 Stats 开关；所有面板控件悬停约 0.35 s 显示 tooltip；视口内 HUD 位于顶部：最左侧（左上角）为 Statistics 面板（FPS、Draw calls、Triangles、local lights、GPU、pass 链，由工具栏 Stats 开关控制），右上角为方向指示器（带 Persp 标签），光照复杂度热力图开启时图例在左上角 Statistics 下方；视口左键点选（图标优先 + 网格三角形精确射线，Ctrl/Shift 加选构成多选、空点清选）；Hierarchy/Scene/Inspector 支持全局编辑快捷键与 Edit 菜单：Ctrl+C / Ctrl+X / Ctrl+V 复制 / 剪切 / 粘贴（整组含子级与组件，选中单一对象时粘贴为其子级，否则粘贴到根，粘贴后自动选中新对象）、Ctrl+D 复制、Ctrl+A 全选根对象、Delete 删除；选中对象绘制橙色网格轮廓线（silhouette，非包围盒）与 Transform Gizmo（箭头/平面方块、三轴圆环+视角环、轴方块/中心统一缩放）；相机/灯光图标始终显示可点选，其范围（灯光范围球/聚光锥、相机视锥）与碰撞体线框仅选中时显示，选中后可直接在 Scene 中用 Gizmo 编辑；RMB 飞行、Alt+LMB 环绕、MMB 平移、滚轮缩放、F 聚焦；打开场景时场景相机自动对齐主相机。

详见 [docs/EditorGuide.md](docs/EditorGuide.md)。

---

## 4. 示例工程（samples/StarterProject）

| 内容 | 说明 |
| --- | --- |
| `Assets/Models/Fox.glb` | Khronos glTF Sample Assets 的 Fox（24 骨骼、576 三角形、Survey / Walk / Run 三段动画），导入比例 0.02 |
| `Assets/Textures/*.png` | 程序化石砖反照率、石砖法线图（BC5 导入）、红色木箱贴图（BC1 导入） |
| `Assets/Shaders/StandardPBR.lgraph` | 标准 PBR 图（11 属性、27 节点） |
| `Assets/Shaders/HologramScan.lgraph` | 透明全息扫描图（Transparent 域） |
| `Assets/Materials/*.mat` | StoneFloor、CrateRed、MetalPolished、TealRubber、GlowCyan、Brass、HoloBlue |
| `Assets/Animation/FoxController.controller` | Speed 参数驱动的 Survey / Walk / Run 状态机（5 条过渡） |
| `Assets/Scenes/Main.lescene` | 展示场景：石砖舞台 + 发光环 + 全息球 + 旋转黄铜环 + Fox + 方向光阴影 + 1 个聚光 + 3 个点光 |
| `Assets/Scenes/Playground.lescene` | 可玩场景：第三人称角色、动态木箱堆/塔、发光方块、金属球、圆形台座、两只 Fox、1 个聚光 + 3 个点光 + 4 盏角灯 |
| `Assets/Scenes/FPSRange.lescene` | 第一人称训练场（111 个对象）：第一人称玩家 + 程序化枪械视模/枪口闪光、6 个带旋转环的反应靶标、掩体/立柱/动态木箱/能量方块、青色发光条与核心环背景、方向光阴影 + 4 个本地灯、HUD/计分/换弹/重生 |
| `Assets/Materials/Range*.mat`、`Target*.mat`、`Gun*.mat`、`MuzzleFlash.mat` | FPSRange 专用材质（地砖/墙体/面板、青色发光条、靶标核心与饰环、枪身金属/发光条、枪口闪光） |

`Library/` 与 `ProjectSettings/` 为可再生的本地缓存/设置（首次打开或重新导入时自动生成）。

---

## 5. 测试与自动化验证

编辑器只有一个可执行程序，不另建测试工程：逻辑自检、交互回归、截图与演示全部经由命令行开关驱动，
详见 [docs/Automation.md](docs/Automation.md)。UI 套件自带独立无窗口测试工程 `ui/LinkEngine.UI.Trellis.Tests`（134 项），
Trellis 的两个可执行示例工程（`LinkEngine.UI.Trellis.Gallery` / `LinkEngine.UI.Trellis.Demo`）各有 `--state` / `--capture` 参数。

```
LinkEngine.Editor.exe --selftest        # 逻辑用例，无窗口
LinkEngine.Editor.exe --input-test      # 输入状态机回归
LinkEngine.Editor.exe --ui-test         # 编辑器 UI 交互回归（注入输入 + TryGetRect 定位控件）
LinkEngine.Editor.exe --player-test     # 第一人称玩法回归
LinkEngine.Editor.exe --demo-ui 8 --capture demo8.png --frames 30
dotnet run --project ui/LinkEngine.UI.Trellis.Gallery -- --state dialog --capture gallery.png --frames 40
dotnet run --project ui/LinkEngine.UI.Trellis.Demo    -- --state delete --capture demo.png --frames 40
```

覆盖：数学约定（Compose/Decompose、LookRotation、欧拉角往返、四元数层级组合、透视投影、射线/三角形/Bounds、Transform 层级与新对象父子关系）、`InputState` 边沿/鼠标增量/滚轮跨帧语义、BC1/BC3/BC5 编解码与法线重建、ShaderGraph 各模板与 pass 编译产物、资产库导入/重导入/索引稳定性/依赖/重命名删除/场景缩略图生成器/模型子资产、AnimatorRuntime（状态切换、循环时间、触发器等、Mute、CrossFade、RootMotion、姿态混合与叠加）、BEPU 物理（落体静止、射线、运动学、逐刚体摩擦覆盖、移除）、RuntimeWorld 无头玩法模拟（行走、撞墙、跳跃、推箱子、Rotator、运动学刚体）、第一人称玩法（移动/冲刺/跳跃/FOV、每帧单次鼠标视角、捕获点击不误开火、射击/击杀/计分/自动与手动换弹/靶标重生、动态刚体冲量、FPSRange 场景资产/视模/枪口闪光集成）、RenderGraph 裁剪与副作用 pass。

---

## 6. 文档索引

- [docs/Architecture.md](docs/Architecture.md) — 分层架构、渲染管线、FrameData 布局、关键设计决策
- [docs/EditorGuide.md](docs/EditorGuide.md) — 编辑器各面板、Dock 交互、快捷键、Play Mode
- [docs/AssetPipeline.md](docs/AssetPipeline.md) — 资产数据库、导入设置、BC 压缩、缩略图
- [docs/ShaderGraph.md](docs/ShaderGraph.md) — 节点参考、属性、Pass 配置、代码生成规则
- [docs/Animation.md](docs/Animation.md) — 动画框架、状态机语义、Animator 面板
- [docs/KnownLimitations.md](docs/KnownLimitations.md) — 已知限制与后续路线
- [docs/Automation.md](docs/Automation.md) — 命令行自动化验证规范：帧脚本、输入注入、TryGetRect、--demo-ui 约定

## 7. 第三方资源与许可

- [OpenTK 4.9.4](https://github.com/opentk/opentk)（MIT）— 窗口与 OpenGL 绑定
- [BEPUphysics v2 2.4.0](https://github.com/bepu/bepuphysics2)（Apache-2.0）— 物理
- StbImageSharp / StbImageWriteSharp / StbTrueTypeSharp（MIT / Public Domain）
- Fox 模型：PixelMannen 制作、tomkranis 绑定动画、AsoboStudio 与 scurest 转换，来自 Khronos glTF-Sample-Assets（CC0）

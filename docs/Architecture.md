# 架构说明

## 1. 分层与依赖

```
                        ┌──────────────┐   ┌──────────────┐
                        │    Editor    │   │    Player    │
                        └──────┬───────┘   └──────┬───────┘
             ┌─────────────────┼──────────────────┤
             ▼                 ▼                  ▼
      ┌────────────┐    ┌────────────┐     ┌──────────────┐
      │     UI     │    │  Runtime   │◄───►│  Rendering   │
      └─────┬──────┘    └─────┬──────┘     └──────┬───────┘
            │                 │                   │
            │       ┌─────────┼─────────┬─────────┘
            │       ▼         ▼         ▼
            │  ┌────────┐ ┌────────┐ ┌──────────┐
            └─►│ Scene  │ │Physics │ │Animation │──► Assets ──► Core
               └───┬────┘ └───┬────┘ └────┬─────┘
                   └──────────┴───────────┘
```

- **Core**：无外部项目依赖。`MathUtil`（`System.Numerics` 行向量约定）、`Color4`、`Ray`、`Bounds3`、`Intersect`、`Logger`、`InputState`/`EngineTime`、`JsonUtil`。
- **Assets**：可脱离 GL 上下文运行（离线导入、测试）。包含资产数据库、导入器、BC 编解码、软件缩略图、ShaderGraph 数据模型与 GLSL 编译器、材质/动画控制器资产模型、内置基元网格工厂。
- **Animation**：只依赖 Core 与 Assets，负责姿态求值与状态机运行，不含任何渲染/场景概念。
- **Physics**：只依赖 Core 与 BEPU。对外暴露引擎无关的形状/刚体/射线 API。
- **Rendering**：只依赖 Core 与 Assets。**不引用 Scene**；管线入口是纯数据 `RenderSceneSnapshot`（由 Runtime 的 `SceneRenderExtractor` 从场景构建），因此渲染层可独立测试与复用。
- **Scene**：场景对象模型与内置组件；引用 Assets（资产引用）、Animation（Animator 组件运行时）、Physics（碰撞体到物理形状）。`AnimatorBinding` 按对象路径把 clip 属性轨道绑定到场景 Transform。不引用 Rendering。
- **Runtime**：`RuntimeWorld`（模拟）与 `SceneRenderExtractor`（场景→渲染快照），把 Scene/Animation/Physics 与 Rendering 粘合起来；编辑器 Play Mode 与 Player 使用同一实现。
- **UI 套件（`ui/`，解决方案文件夹 UI）**：通用、与引擎/图形后端/窗口解耦的多项目库（详见 `ui/README.md` 与 `ui/LinkEngine.UI.Paper/README.md`）。
  `LinkEngine.UI.Core`（无项目依赖）：`UiColor`/`UiRect`/`UiKey`/`UiMouseButton`/`UiDrawList`（后端无关的帧显示列表：纯数据命令 + 有效裁剪 + 自定义载荷）/
  `UiSdfBatcher`/`IUiRenderer`（单方法 `Render(UiDrawList, UiSurfaceInfo)`）/`IUiFontProvider`/`IUiTextureService`/图标注册表（LE Line 图标数据 `BuiltInIcons`）。
  `LinkEngine.UI.Paper`（仅依赖 Core）：参考 Prowl PaperUI 的即时元素树 UI 框架——`PaperUi` 管理帧生命周期并**自己持有输入设备**
  （`SetResolution/SetPointerPosition/SetPointerButton/SetPointerWheel/SetKey/AddInputCharacter/SetModifiers` → `BeginFrame(dt)/EndFrame()`），
  调用方每帧用流式 `UiBuilder` 声明元素树（`Box/Row/Column/Grid/Overlay`、`Enter()` 作用域、`MoveToRoot()`、`Normal/Hovered/Active/Focused/If` 状态链与逐属性 `Transition`、
  冒泡事件、`Name/Find` 元素查找与 `PublishNamedRect`）；`EndFrame` 依次执行样式过渡、`UiLayoutTree` 布局（`UnitValue` = px+%+Grow+Auto+Shrink、Wrap、Grid、Overlay、
  绝对锚定、内容测量）、滚动偏移、裁剪与命名发布、交互路由（命中/悬停/按压/点击/拖拽/滚轮/键盘/文本/焦点/Tab）与图层化绘制，输出同一份 `UiDrawList`。
  `PaperTheme` 是语义属性集合（Graphite/Midnight/HighContrast/Light 预设 + Dock/编辑器语义色 + `WithAccent`），无 Token 表；overlay 全部是普通元素
  （`Backdrop`、`PopupPanel`、`MenuItem`、`Dropdown`、Tooltip，没有弹窗管理器/菜单队列）；内置控件在 `PaperWidgets.cs`，overlay 构件在 `PaperOverlays.cs`，
  Paper 原生 Dock 工作区 `PaperDockWorkspace` 在 `PaperDock.cs`（分栏、标签页、浮动窗口、五向投放引导）。
  `LinkEngine.UI.Text`：StbTrueTypeSharp 字形图集 `FontManager`（依赖 Core）；`LinkEngine.UI.OpenGL`：OpenTK 后端
  `UiRenderer : IUiRenderer, IUiRendererDiagnostics, IUiTextureService`（依赖 Core，消费 `UiDrawList`）。
  框架配有两个独立的可执行示例工程：`LinkEngine.UI.Paper.Gallery`（组件画廊）：`LinkEngine.UI.Paper.Gallery/GalleryApp.cs`）与
  `LinkEngine.UI.Paper.Demo`（"Paper Assets" 资产库小应用）：`LinkEngine.UI.Paper.Demo/DemoApp.cs`），整窗只由 `PaperUi` 驱动，共用
  `ui/Shared/PaperAppHost.cs` 最小 OpenGL 宿主（`GameWindow` + `UiRenderer` + `FontManager` + 直连 `PaperUi` 输入设备 + 自写 PNG 捕获），
  只依赖 Core/Paper/Text/OpenGL/OpenTK，不依赖 Editor。无窗口测试 `ui/LinkEngine.UI.Paper.Tests`（233 项断言）。
  整个 UI 套件不引用 `LinkEngine.Core`/`LinkEngine.Rendering`。**编辑器本体完全运行在 Paper 上**，
  通过 `GlobalUsings`、`UiCompatExtensions`（颜色桥接）与 `EditorPaperTheme`（`EditorStyleConfig` → `PaperTheme`）接线。
- **Editor**：组合所有模块；`EditorApplication` 是 OpenTK `GameWindow`，负责离屏视口渲染、整窗 Paper UI 绘制、输入分发与面板管理。

## 2. 数学与坐标约定

| 项目 | 约定 |
| --- | --- |
| 向量/矩阵 | `System.Numerics` 行向量：`v' = v * M`，`world = local * parent` |
| 四元数乘法 | `q1 * q2` 先应用 `q2` 再应用 `q1`；层级旋转 `worldRot = parentRot * localRot`（`MathUtil.ComposeRotation`） |
| 局部旋转增量 | `ApplyLocalDelta(baseLocal, delta) = baseLocal * delta`（delta 在父空间作用） |
| 欧拉角 | `EulerToQuaternion(yaw=Y, pitch=X, roll=Z) = CreateFromYawPitchRoll(y, p, r)`，与 `QuaternionToEuler` 互为逆（与 Unity Inspector 一致） |
| 相机朝向 | `Camera.Forward = -Transform.Forward(-UnitZ)`；`Transform.LookAt(target)` 让 +Z 对准目标，`Camera.LookAt` 使用 `LookAtMinusZ` |
| GL 上传 | CPU 行向量矩阵按原样写入 `float[16]` 传给 GLSL（在 GLSL 中等价于其转置，即列主序语义），不做手工转置 |
| 裁剪空间 | `GL.ClipControl(LowerLeft, ZeroToOne)`；`MathUtil.Perspective` 采用 `CreatePerspectiveFieldOfView`（深度 0..1，near→0，far→1） |
| 坐标系 | 右手系、Y 轴向上，单位米；注意相机默认沿 -Z 看，沿 +Z 看时 +X 出现在屏幕左侧 |

## 3. 渲染管线

### 3.1 RenderGraph

`RenderGraph`（`src/LinkEngine.Rendering/RenderGraph.cs`）是一个声明式的帧图：

```csharp
var graph = new RenderGraph { Name = "Forward+" };
var color = graph.CreateTexture(w, h, RenderTextureFormat.RGBA16F, "SceneColor");
var depth = graph.CreateTexture(w, h, RenderTextureFormat.Depth32F, "SceneDepth");

graph.AddPass("DepthPrepass", b => { b.WriteTexture(depth); b.Execute(ctx => ...); });
graph.AddPass("Opaque",      b => { b.ReadTexture(depth); b.WriteTexture(color); b.Execute(ctx => ...); });
graph.MarkOutput(color);
graph.Compile();          // 裁剪 + 依赖构图 + 拓扑排序
executor.Execute(graph);
```

要点：

1. **资源**：`CreateTexture/CreateBuffer` 创建瞬态资源（由 `RenderGraphPool` 按 (w,h,format) 复用，支持同帧内多次复用），`ImportTexture/ImportBuffer` 包装外部 GL 对象（不参与池化）。
2. **裁剪**：从 `MarkOutput` 的最后写入者以及所有 `SetSideEffect` 的 pass 出发，沿读依赖反向查找“读之前最近的生产者”（`ProducerBefore`）。即使某资源被多个 pass 写入/读改写，也不会误裁剪。
3. **依赖边**：按 pass 声明顺序处理读写：写-写（WAW）、写后读（RAW）、读后写（WAR）都会建立有向边；Kahn 拓扑排序并用原始顺序做确定性 tie-break。
4. **执行**：`RenderGraphExecutor` 每帧分配/别名瞬态资源、切 FBO 与视口、`PushDebugGroup`、通过 `GpuTimerSet` 为每个 pass 记录时间戳（先 Poll 上一帧结果再 Begin/End，避免读取未完成的查询）。GPU 耗时显示在 Rendering 面板的 RenderGraph 列表。
5. **调试数据**：`RenderGraph.DebugPasses` 提供每个 pass 的名称、是否被裁剪、是否副作用、读写资源列表，UI 直接消费。

### 3.2 每帧 Pass

| Pass | 读 | 写 | 说明 |
| --- | --- | --- | --- |
| `Shadow.Atlas` | — | `ShadowMap` (Depth32F 2048²) | 只对第一个启用阴影的方向光渲染；正交投影覆盖 `ShadowDistance`；`CastShadows` 的网格走 Shadow pass 程序 |
| `DepthPrepass` | — | `SceneDepth` (Depth32F) | 只写深度，供 Forward+ 光照裁剪与透明排序参考 |
| `Forward+ Light Culling` | `SceneDepth` | `TileGrid`、`LightIndices` (SSBO) | Compute：每 tile 16×16 像素，由逆投影重建视锥 AABB（深度线性化到视空间），与每个本地光的球体/聚光锥求交，固定槽位写入索引 |
| `Sky` | — | `SceneColor` | 全屏程序化天空（太阳光晕、云层、地平线雾），在深度最远处绘制 |
| `Opaque` | `ShadowMap`,`SceneDepth`,`TileGrid`,`LightIndices` | `SceneColor`,`Depth` | 按材质 Surface 程序绘制不透明队列；绑定 FrameData/BonePalette/Lights/TileGrid/LightIndices/ShadowMap/SceneDepth 与材质属性纹理 |
| `Transparent` | 同上 | `SceneColor` | 混合、不写深度；Hologram 等 Transparent 域材质 |
| `Tonemap` | `SceneColor` | `FinalColor` (RGBA8) | 曝光、ACES/Reinhard/None、gamma、抖动；输出纹理 ID 返回给编辑器/Player |
| `Gizmos.Grid`（仅场景视图） | `SceneColor`,`Depth` | `SceneColor` | 深度测试的编辑器地面网格覆盖层 |

`RenderResult` 返回最终纹理、每 pass 调试信息、`RenderStats`（DrawCall、三角形、顶点、Opaque/Transparent/Shadow 次数、本地光数、tile 尺寸、CPU 毫秒、Graph CPU、GPU 总毫秒、内部尺寸等）。

### 3.3 绑定约定（FrameData / SSBO / 纹理）

| Binding | 资源 | 内容 |
| --- | --- | --- |
| UBO 0 | `FrameData`（实例名 `uFrame`，512 字节） | `uView,uProj,uViewProj,uSunViewProj,uInvProj,uInvView`（各 mat4）、`uCameraPos,uSunDir,uSunColor,uAmbientSky,uAmbientGround,uFogColor`、`uSceneParams`(time, exposure, shadowEnabled, lightCullingEnabled)、`uTileParams`(tileSize, tilesX, tilesY, maxLightsPerTile) |
| UBO 1 | `BonePalette` | `mat4 uBones[128]`，蒙皮调色板 |
| SSBO 2 | `LightBuffer` | `GpuLight { posRange, colorIntensity, dirCos, params }` 64 字节/灯 |
| SSBO 3 | `TileGrid` | `uvec2 uTileGrid[]`（offset, count） |
| SSBO 4 | `LightIndices` | `uint uLightIndices[]` |
| 采样器 5 | `uShadowMap` | 方向光深度图 |
| 采样器 6 | `uSceneDepth` | 深度预通道纹理 |
| 采样器 8+ | ShaderGraph 纹理属性 | `layout(binding = 8 + propertyIndex) uniform sampler2D uProp_xxx`（非纹理属性同样占位，运行时按编译器输出 `TextureBindings` 绑定） |

### 3.4 ShaderGraph → GLSL

`ShaderGraphCompiler.Compile(graph, passKind)` 输出 `CompiledShader`：`VertexSource`、`FragmentSource`、`Errors`、`Warnings`、`TextureBindings`、`Hash`。

- 顶点着色器：`#version 450 core`，属性 location 0..6：`aPosition vec3, aNormal vec3, aTangent vec4, aTexCoord vec2, aColor vec4, aBones vec4, aWeights vec4`；`uModel`、`uSkinned`；蒙皮时 `skin = Σ uBones[i]*w` 作用于位置/法线/切线；输出 `PositionWS/NormalWS/TangentWS/UV/Color/PositionOS/NormalOS`；`gl_Position = (Shadow ? uFrame.uSunViewProj : uFrame.uViewProj) * worldPos`。
- 片元着色器：由节点图自底向上生成 `SurfaceOut EvaluateSurface(SurfaceIn s)`；`NormalUnpack(vec4)` 由 XY 重建 Z（兼容 BC5）；`GlslTemplates.SurfaceLighting` 提供 `ShadeForwardPlus(s, surf)`（Opaque/Transparent/Unlit、AlphaClip、GGX、阴影 PCF、tile 光照遍历、半球环境光、雾/自发光）。
- Shadow / Depth 变体不含光照，只输出深度；`DepthPrepass` 与 `ShadowCaster` 由 Surface Master 的 `Passes` 标志决定是否启用。
- 运行时 `ShaderLibrary` 按 `HashKey` 缓存已链接的 GL 程序；`ValidateWithGl` 在真实 GL 上下文中编译并返回日志，用于 Shader Graph 面板的编译状态。

## 4. 资产管线概要

详见 [AssetPipeline.md](AssetPipeline.md)。核心结构：

```csharp
AssetMeta { Guid, Importer, ImporterVersion, Settings, Dependencies, SourceHash, ImportedAtUtc, CustomThumbnail }
```

- `AssetDatabase.Scan()` 每次从磁盘重建 meta 映射（避免陈旧 GUID 冲突）、为新增文件创建 `.meta`、按 `NeedsImport`（哈希/版本/产物/缩略图缺失或场景缩略图为占位图）决定是否导入。
- `ImportInternal` 分派：`TextureImportSettings → ImportTexture`（解码→缩放→mip 链→BC 编码→`texture.json/bin`→缩略图）、`ModelImportSettings → ImportModel`（`ModelImporter.Import` → `model.json` → 主缩略图 + 每个 Mesh/Clip 子缩略图）、其余 `ImportNative`（校验 JSON、计算依赖、生成缩略图）。
- `Reimport` 后调用 `RefreshDependents` 刷新引用该资产的材质/控制器/场景缩略图。

## 5. 动画框架

详见 [Animation.md](Animation.md)。

```
ModelArtifact.Nodes + Skeleton ──► ModelInstantiator ──► 模型根对象（SkinnedMeshRenderer + Animator）+ 骨骼/节点子对象
AnimationClipData.Tracks（Path + Property）──► AnimatorBinding ──► AnimPropertyTarget[]（场景 Transform 绑定）
AnimatorControllerData ──► AnimatorRuntime（Layers → LayerRuntime）──► PoseSampler.Sample / Blend / Additive
                                                                              ▼
                                 FinalPose ──ApplyTargets──► Transform.SetLocal*Animated（localPosition/localRotation/localScale）
SkinnedMeshRenderer.Bones（场景 Transform 路径）──► SceneRenderExtractor.ComputeSkinMatrices ──► GpuBonePalette
```

- 骨骼是场景 Transform：`Animator` 按相对自身对象的路径驱动层级内 Transform（骨骼与普通子对象一视同仁），不引用任何渲染器。
- 只有 `SkinnedMeshRenderer` 蒙皮：`skin[i] = postScale(InverseBindRow[i] * boneWorld[i] * inverse(rendererWorld))`；`MeshFilter + MeshRenderer` 永不蒙皮（按静态网格绘制）。
- 导入缩放 `S` 由 glTF 场景根节点（`Nodes` 的根，`LocalScale = 源缩放 × S`）承载，节点局部 TRS 与平移曲线保持源单位；`SkinPostScale = 1/S` 只作用于蒙皮矩阵线性部分。

## 6. 物理与玩法运行时

- `PhysicsWorld`：BEPU `Simulation.Create(pool, callbacks, poseCallbacks, SolveDescription(8, 1))`；`LinkNarrowPhaseCallbacks` 配置摩擦力/弹性/弹簧；`LinkPoseIntegratorCallbacks` 施加常量重力；`SetBodyFriction(id, μ)` 写入按 `(worldId, bodyHandle)` 分键的覆盖表，使角色控制器（μ=0.01）不被地面摩擦拖慢，而其它刚体保持默认 0.85。
- 碰撞体形状：`Collider.ToShape(Vector3 lossyScale)` —— Box 逐轴缩放，Sphere 取最大轴半径，Capsule 半径取 X/Z 最大轴、高度按 Y 轴缩放。
- `RuntimeWorld`：每帧累积固定步长（最多 5 步）：
  1. 运动学刚体从 Transform 同步位姿；
  2. `UpdatePlayerInput`：相机相对输入 → 目标水平速度 → 平滑加速；向下射线探测地面；跳跃与自定义重力；面向移动方向；写入胶囊体速度并保持旋转；
  3. 动态刚体：`UseGravity=false` 反向补偿、`FreezeRotation` 锁角速度、阻尼；
  4. `Physics.Step(dt)`；
  5. 后处理：动态刚体由解算后位姿回写 Transform（`Position = center - rot * CenterLocal`），玩家读取解算后水平速度作为真实速度（被墙阻挡/推箱子时自然衰减），同步动画器 `Speed` 参数，第三人称相机与 Rotator 行为更新。
- 编辑器 Play Mode 在进入时快照场景 JSON，停止时完整恢复。

## 7. 编辑器架构

- **渲染**：`EditorApplication.RenderEditorFramePaper` 先用上一帧记录的视口矩形把 Scene / Game 渲染到离屏纹理（各自的 `RenderPipeline`），再绑定默认帧缓冲整窗绘制 UI（`Paper.SetResolution → BeginFrame(FrameDelta) → BuildPaperFrame → EndFrame() → UiRenderer.Render(Paper.DrawList, uiSurface)`；渲染器同时作为 `IUiTextureService` 供 `Text.FontManager` 上传字形图集）。场景视图的 `editorGridOverlay=true` 会追加 `Gizmos.Grid` pass。整窗（菜单栏 + 播放组 + `PaperDockWorkspace` 面板 + 状态栏 + 菜单 overlay）只由 `PaperUi` 驱动。
- **输入**：OpenTK 事件与自动化脚本都经 `InputRouter`：写入引擎 `InputState`（玩法，`LinkEngine.Core.Key`），并把 `Key→UiKey` / `MouseButton→UiMouseButton` 转换后转发给 `PaperUi` 自有输入设备（`SetPointerPosition/SetPointerButton/SetPointerWheel/SetKey/AddInputCharacter/SetModifiers`）。
- **UI 面板**：`EditorApplication.Paper.cs` 负责 Paper 外壳（菜单栏、编辑器菜单 overlay、图标总览、快捷键、启动参数、工作区助手），`Paper/*.cs` 是全部面板（Hierarchy、Scene/Game、Inspector、Project、Console、Rendering、Animator、Animation、Shader Graph、Preferences、Tags and Layers）及共用件（`EditorMenu`、`Eui`、`Canvas`、`CanvasInput`、`PaperDockWorkspace`、`PaperGraphView`、`PaperInspectorWidgets`）。面板用 `UiBuilder` 声明绝对定位元素（坐标相对所在 Dock 内容容器），画布类区域（Scene 视口、节点图、时间轴、曲线图、代码视图）通过 `Draw` 回调向 `PaperUi.DrawList` 绘制并轮询只读 `CanvasInput`；弹窗/菜单/颜色与资产选择器全部是声明式 overlay（`Backdrop` + `PopupPanel` 或普通元素状态）。`Editor.FpsHudRenderer` 记录到 `UiDrawList`，文本只用 `IUiFontProvider`。
- **编辑操作**：`EditorState` 保存选择（多选 + 历史）、选中资产、播放状态、工具栏、场景相机、渲染设置与 `PaperTheme`；`PaperScenePanel` 实现拾取、Gizmo 拖拽、相机导航与各类 Gizmo 叠加。
- **风格**：`EditorStyleConfig`（预设/强调色/字号/圆角/密度/四套字体路径）经 `EditorPaperTheme.Create` 映射为 `PaperTheme`；`PaperPreferencesPanel` 修改后立即应用并保存到 `ProjectSettings/EditorStyle.json`。

## 8. 关键设计决策

1. **Rendering 不依赖 Scene**：保证渲染层可独立演进（例如未来替换场景表示），也让 GPU 管线测试可以只用快照构造数据。
2. **资产导入不依赖 GL**：纹理压缩、mip、缩略图全部在 CPU/软件侧完成，使离线导入可在无窗口环境运行（测试即如此）。
3. **自研 BC 编解码**：避免 Windows 原生编码器依赖；BC1/BC3/BC5 覆盖本项目所有纹理类别（颜色/带 alpha/法线）。
4. **Player 与 Play Mode 共用 RuntimeWorld**：行为一致，Play Mode 的自动化测试等价于独立运行时逻辑。
5. **动态胶囊体角色而非运动学**：换来真实的阻挡、推动与接触反馈；通过逐刚体低摩擦避免速度被地面摩擦吞掉（测试覆盖了撞墙停止与推箱子）。
6. **GPU 定时器延迟一帧读取**：避免轮询未完成查询导致始终为 0。

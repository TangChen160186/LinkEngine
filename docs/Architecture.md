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
- **UI 套件（`ui/`，解决方案文件夹 UI）**：通用、与引擎/图形后端/窗口解耦的多项目库（详见 `ui/README.md` 与 `ui/LinkEngine.UI.Trellis/README.md`）。
  `LinkEngine.UI.Foundation`（零项目依赖契约层）：`UiColor`/`UiRect`/`UiEdges`/`UiKey`/`UiMouseButton`/`UiModifiers`/`UiCursor`、`UiFrameBuffer`（后端无关的帧命令缓冲：裁剪/平移/透明度 + 矩形/圆/阴影/线/三角/旋转矩形/纹理/字形原语）、`IUiBackend`（单方法 `Render(UiFrameBuffer, in UiSurface)`）、`IUiTextureService`、`UiPainter`（高层绘制原语 + 状态栈）、`IUiFont`/`IFontProvider`、图标注册表（LE Line 图标数据 `BuiltInIcons`）。
  `LinkEngine.UI.Trellis`（仅依赖 Foundation）：自研**保留模式** UI 框架——`Widget` 持久对象树 + `UiRuntime.RunFrame(dt)` 固定管线
  （输入队列 → 拉取 `BindXxx` 绑定 → Tick 动画 → 布局（仅脏时）→ 悬停/Tooltip → 绘制 → 区域发布）。输入事件在布局/绘制之前分发，
  按压/释放/点击/双击/右键/滚轮/键盘/文本/焦点/Capture 经冒泡派发；`OverlayService`（Dismissable/Modal/Passive/Window，支持锚点/翻转/夹取/
  显式矩形/遮罩/焦点恢复）在输入阶段即开即关并同帧生效；布局协议 `Measure(BoxConstraints)/Arrange(UiRect)` + `Length = Auto/Px/Percent/Fill`，
  面板 `StackPanel/WrapPanel/GridPanel/FreePanel/ScrollView/KeyedList/KeyedWrap`；`UiTheme` 语义色 + 预设（Graphite/Midnight/HighContrast/Light）+
  `WithAccent/InkOn`；`Anim` 缓动/趋近；`TextEdit` 编辑模型；内置控件（Button/IconButton/Checkbox/Slider/ProgressBar/TextField/NumericField/Dropdown/Label）、
  `MenuPopup` 与 `Dialogs`（Confirm/Alert）。
  `LinkEngine.UI.Trellis.Workspace`：独立 Dock 模块 `DockWorkspace`（分割树 + 标签井 + 4 px 分割条 + 标签拖出浮动窗口 + 五向停靠引导 + 布局 JSON 序列化；
  面板内容 Widget 持久复用）。
  `LinkEngine.UI.Text`：StbTrueTypeSharp 字形图集 `FontManager`（依赖 Foundation）；`LinkEngine.UI.OpenGL`：OpenTK 后端
  `UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService`（依赖 Foundation，SDF 批渲染消费 `UiFrameBuffer`）。
  框架配有两个独立可执行示例工程：`LinkEngine.UI.Trellis.Gallery`（组件画廊）与 `LinkEngine.UI.Trellis.Demo`（"Trellis Assets" 资产库小应用），
  整窗只由 `UiRuntime` 驱动，共用 `ui/Shared/UiAppHost.cs` 最小 OpenGL 宿主（`UiAppWindow`：`GameWindow` + `UiBackend` + `FontManager` + 事件转发 + PNG 捕获），
  只依赖 Trellis/Workspace/Foundation/Text/OpenGL/OpenTK，不依赖 Editor。无窗口测试 `ui/LinkEngine.UI.Trellis.Tests`（134 项断言）。
  整个 UI 套件不引用 `LinkEngine.Core`/`LinkEngine.Rendering`。**编辑器本体完全运行在 Trellis 上**，通过 `GlobalUsings` 与
  `EditorTheme`（`EditorStyleConfig` → `UiTheme`）接线。
- **Editor**：组合所有模块；`EditorApplication` 是 OpenTK `GameWindow`，负责离屏视口渲染、整窗 Trellis UI 绘制、输入分发与面板管理。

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

- **渲染**：`EditorApplication.RenderEditorFrameTrellis` 先用上一帧记录的视口矩形把 Scene / Game 渲染到离屏纹理（各自的 `RenderPipeline`），再绑定默认帧缓冲整窗绘制 UI（`Ui.SetViewport → Ui.RunFrame(FrameDelta) → UiBackend.Render(Ui.FrameBuffer, uiSurface)`；`UiBackend` 同时作为 `IUiTextureService` 供 `FontManager` 上传字形图集）。场景视图的 `editorGridOverlay=true` 会追加 `Gizmos.Grid` pass。整窗（菜单栏 + 播放组 + `DockWorkspace` 面板 + 状态栏 + 菜单/弹窗 overlay）只由 `UiRuntime` 驱动。
- **输入**：OpenTK 事件与自动化脚本都经 `InputRouter`：写入引擎 `InputState`（玩法，`LinkEngine.Core.Key`），并把 `Key→UiKey` / `MouseButton→UiMouseButton` 转换后转发给 `UiRuntime` 事件队列（`SetPointerPosition/SetPointerButton/SetPointerWheel/SetKey/AddInputCharacter/SetModifiers`），由运行时在下一帧开头统一派发。
- **UI 面板**：`EditorApplication.Trellis.cs` 负责外壳（`ShellRoot`：`MenuBarWidget` 菜单栏 + 居中播放组 + `StatusBarWidget` 状态栏、`MenuPopup` 菜单、`Ui.AddShortcut` 快捷键、图标总览 overlay、`DockWorkspace` 面板注册与默认布局），`Trellis/*.cs` 是全部面板（Hierarchy、Scene/Game、Inspector、Project、Console、Rendering、Animator、Animation、Shader Graph、Preferences、Tags and Layers），统一继承 `EditorPanel : FreePanel`（子控件槽位布局；画布类区域由持久 `Widget` 子类自绘并在 `OnPaint` 发布区域；弹窗用 `OverlayOptions` + `PopupPanelBase`；共用件 `EditorWidgets.cs` 提供 `PopupPanelBase`、`GraphViewport`、`EditorDraw`、`SlotWidget`）。`Editor.FpsHudRenderer.Draw(UiPainter, UiRect, FpsHudState)` 在编辑器 Game 视图与独立 Player 中复用。
- **编辑操作**：`EditorState` 保存选择（多选 + 历史）、选中资产、播放状态、工具栏、场景相机、渲染设置与 `Theme/Workspace`；`SceneViewPanel` 实现拾取、Gizmo 拖拽、相机导航与各类 Gizmo 叠加。
- **风格**：`EditorStyleConfig`（预设/强调色/字号/圆角/密度/四套字体路径）经 `EditorTheme.Create` 映射为 `UiTheme`；`PreferencesPanel` 修改后立即应用并保存到 `ProjectSettings/EditorStyle.json`。

## 8. 关键设计决策

1. **Rendering 不依赖 Scene**：保证渲染层可独立演进（例如未来替换场景表示），也让 GPU 管线测试可以只用快照构造数据。
2. **资产导入不依赖 GL**：纹理压缩、mip、缩略图全部在 CPU/软件侧完成，使离线导入可在无窗口环境运行（测试即如此）。
3. **自研 BC 编解码**：避免 Windows 原生编码器依赖；BC1/BC3/BC5 覆盖本项目所有纹理类别（颜色/带 alpha/法线）。
4. **Player 与 Play Mode 共用 RuntimeWorld**：行为一致，Play Mode 的自动化测试等价于独立运行时逻辑。
5. **动态胶囊体角色而非运动学**：换来真实的阻挡、推动与接触反馈；通过逐刚体低摩擦避免速度被地面摩擦吞掉（测试覆盖了撞墙停止与推箱子）。
6. **GPU 定时器延迟一帧读取**：避免轮询未完成查询导致始终为 0。

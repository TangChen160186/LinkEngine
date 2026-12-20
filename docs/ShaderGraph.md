# ShaderGraph

LinkEngine 的 Shader 编辑采用 Godot 风格的图形化设计，但只提供节点图（ShaderGraph），不手写着色器源码。图在导入/编辑时编译为 GLSL 4.50，可配置域、剔除、Alpha Clip 以及参与哪些渲染 pass。

## 1. 数据模型

`.lgraph` 是 `ShaderGraphData` 的 JSON：

```json
{
  "Name": "StandardPBR",
  "Description": "...",
  "Properties": [ { "Name": "baseColor", "DisplayName": "Base Color", "Type": "Color", "ColorDefault": [1,1,1,1] } ],
  "Nodes": [ { "Id": 1, "Type": "Master.Surface", "X": 900, "Y": 120, "Domain": "Opaque", "CullMode": "Back", "UseAlphaClip": false, "AlphaCutoff": 0.5, "Passes": "Opaque, ShadowCaster, DepthPrepass" } ],
  "Links": [ { "FromNode": 2, "FromPort": "RGBA", "ToNode": 1, "ToPort": "Albedo" } ]
}
```

- **Properties**（Blackboard 属性，材质中按名驱动）：`Float / Color / Vector2 / Vector3 / Texture2D`。贴图属性带 `SRGB` 与 `TextureDefault`（默认贴图资产引用，作为依赖参与缩略图刷新）。属性节点引用属性名，重命名属性时编辑器同步更新所有引用。
- **Nodes**：`Id/Type/X/Y`，外加常量值（`FloatValue/Vector2Value/Vector3Value/ColorValue`，颜色以 `Color4` 存储）、`PropertyName`，以及 Surface Master 的 `Domain/CullMode/UseAlphaClip/AlphaCutoff/Passes`。
- **Links**：每个输入端口最多一条连线（`Connect` 会替换旧连线）。端口类型 `Any/Float/Vec2/Vec3/Vec4/Texture2D`，`Any` 可连接任意数值类型，编译器自动做类型提升（标量→向量广播）。

## 2. 节点参考

| 分类 | 节点 | 输入 → 输出 | 说明 |
| --- | --- | --- | --- |
| Input | `Input.UV` | — → Vec2 | 顶点 UV |
| Input | `Input.PositionOS` / `NormalOS` | — → Vec3 | 对象空间位置/法线（蒙皮后） |
| Input | `Input.PositionWS` / `NormalWS` | — → Vec3 | 世界空间位置/法线 |
| Input | `Input.TangentWS` / `BitangentWS` | — → Vec3 | 世界空间切线/副切线 |
| Input | `Input.ViewDirWS` | — → Vec3 | 指向相机的单位向量 |
| Input | `Input.VertexColor` | — → Vec4 | 顶点色 |
| Input | `Input.Time` | — → Float | `uFrame.uSceneParams.x`（秒） |
| Property | `Property.Float/Color/Vector2/Vector3` | — → 对应类型 | 引用一个图属性（Blackboard 中管理） |
| Texture | `Texture.Sample` | `UV:Vec2` → `RGBA,R,G,B,A` | 采样一个 Texture2D 属性；未连接 UV 时使用 `Input.UV` |
| Const | `Const.Float/Color/Vector2/Vector3` | — → 对应类型 | 内联常量 |
| Math | `Add/Subtract/Multiply/Divide` | A,B → Out | 向量-向量逐分量或向量-标量；`Multiply` 对向量做逐分量乘法，对两个标量做乘法 |
| Math | `Lerp` | A,B,T → Out | 线性插值 |
| Math | `Power` | A,Exp → Out | `pow` |
| Math | `Clamp` | Value,Min,Max → Out | 截断 |
| Math | `Saturate` | Value → Out | `clamp01` |
| Math | `OneMinus` | Value → Out | `1 - v` |
| Math | `Sin` | Value → Out | 正弦 |
| Math | `Dot` / `Cross` | A,B → Out | 点积（标量）/ 叉积（Vec3） |
| Math | `Normalize` | Value → Out | 归一化 |
| Math | `Fresnel` | Normal,Power → Out | `pow(1 - dot(N,V), Power)`，未连接 Normal 时使用表面法线 |
| Normal | `Normal.Unpack` | `Color:Vec4` → `Normal:Vec3` | 由切空间 XY 重建 Z 并归一化，兼容 BC5 两通道法线图 |
| Master | `Master.Surface` | Albedo(Vec4), Metallic(Float), Roughness(Float), Normal(Vec3), Emission(Vec3), AmbientOcclusion(Float) → — | 表面输出；未连接端口使用默认值（白基色、金属 0、粗糙 0.5、切空间法线 `(0,0,1)`、无自发光、AO 1） |
| Master | `Master.Vertex` | PositionOffset(Vec3) → — | 顶点位移（对象空间），在蒙皮之后、模型矩阵之前叠加 |

所有数值端口都可以留空，编译器使用端口定义中的默认常量。

## 3. Surface Master 配置

| 配置 | 取值 | 作用 |
| --- | --- | --- |
| Domain | `Opaque` / `Transparent` / `Unlit` | Opaque：完整 Forward+ 光照 + 可选 Alpha Clip；Transparent：进入透明队列（混合，不写深度），输出基色 alpha；Unlit：跳过光照直接输出 Albedo（+ 可选 Alpha Clip） |
| CullMode | `Back` / `Front` / `Off` | 材质面剔除（逐 pass 应用） |
| UseAlphaClip + AlphaCutoff | bool + float | Opaque 域内在片元阶段 `albedo.a < cutoff` 时 `discard` |
| Passes | `Opaque` / `Transparent` / `ShadowCaster` / `DepthPrepass` 位标志 | 该图参与哪些渲染阶段；Shadow/Depth 变体只做顶点变换与可选出 alpha clip，不执行光照 |

编辑器 PASS CONFIGURATION 区域说明：颜色 pass 由 Domain 自动决定并按常量写入 `Passes`；Shadow Caster 与 Depth Prepass 可分别开关。

## 4. 内置模板

| 模板 | 属性 | 说明 |
| --- | --- | --- |
| `StandardPBR`（默认名） | `baseColor, albedoTex, normalTex, ormTex, metallic, roughness, normalStrength, occlusionStrength, emissionColor, emissionStrength, uvTiling` | 标准金属度/粗糙度 PBR：UV × uvTiling；albedo = baseColor × albedoTex；ORM 的 G/B 通道调制粗糙度/AO、B 通道可选覆盖金属度；法线图经 `Normal.Unpack` 与 normalStrength 混合；自发光 = emissionColor × emissionStrength。27 节点、30 连线 |
| `HologramScan` | `tint, rimColor, rimPower, scanDensity, scanSpeed, brightness` | 透明全息：菲涅尔边缘光 + 时间驱动的水平扫描条纹；Domain = Transparent、Cull = Off |
| `UnlitColor` | `color` | 纯色无光照对象 |

示例工程把 `StandardPBR` 与 `HologramScan` 作为独立资产保存，可在 Shader Graph 面板中继续编辑。

## 5. 编译规则与 GLSL 约定

`ShaderGraphCompiler.Compile(graph, passKind)`：

1. **校验**：必须存在 `Master.Surface`；检测未连接输入（使用默认值并给出 Warning）、类型不匹配、未知节点类型等（写入 `Errors/Warnings`）。
2. **属性声明**：`uniform float/vec3/vec4 uProp_<name>;`（`Color` → `vec4`）；`Texture2D` → `layout(binding = 8 + propertyIndex) uniform sampler2D uProp_<name>;`。`TextureBindings` 记录每个纹理属性的 uniform 名与 binding。
3. **顶点函数**：`vec3 EvaluateVertexOffset(VertexIn s)`，仅当存在 `Master.Vertex` 时包含位移表达式，否则返回 `vec3(0)`。
4. **片元函数**：`SurfaceOut EvaluateSurface(SurfaceIn s)`，按节点拓扑求值生成临时变量 `t0, t1, ...`；`SurfaceIn` 提供 `PositionOS/NormalOS/PositionWS/NormalWS/TangentWS/BitangentWS/UV/Color/ViewDirWS/Time`。
5. **顶点着色器模板**（`#version 450 core`）：
   - 属性：`aPosition(loc 0, vec3)`、`aNormal(1, vec3)`、`aTangent(2, vec4)`、`aTexCoord(3, vec2)`、`aColor(4, vec4)`、`aBones(5, vec4 浮点索引)`、`aWeights(6, vec4)`。
   - `layout(std140, binding = 1) uniform BonePalette { mat4 uBones[128]; }`；`uniform mat4 uModel; uniform int uSkinned;`。
   - 蒙皮：`skin = Σ uBones[bi] * w`，变换位置、法线、切线。
   - 输出到 `VSOut`，`gl_Position = (Shadow 变体 ? uFrame.uSunViewProj : uFrame.uViewProj) * worldPos`。
6. **片元着色器模板**：
   - 引入 `GlslTemplates.FrameBlock`、`LightBuffers`、`uShadowMap`、`uSceneDepth`、`NormalUnpack(vec4)`、属性声明、`EvaluateSurface`。
   - `BuildSurfaceIn()` 由插值输入重建正交切线框架（`T = normalize(T - N·dot(N,T))`，`B = cross(N,T) * handedness`）。
   - Surface 变体调用 `ShadeForwardPlus(s, surf)`：选择 Opaque / Transparent / Unlit 分支；Opaque 支持 Alpha Clip；法线贴图经 TBN 变换到世界空间；GGX/Smith/Schlick BRDF；方向光 PCF 阴影；遍历当前 tile 的本地光；半球环境光、AO、自发光、雾；Transparent 直接输出 `vec4(color + emission, albedo.a)`。
   - Shadow / Depth 变体不包含光照，只保留 alpha clip 并输出深度占位。

`CompiledShader.Success`、`Errors`、`Warnings`、`TextureBindings`、`Hash/HashKey` 供 `ShaderLibrary` 缓存程序与编辑器状态显示。`ShaderLibrary.ValidateWithGl(graph, out errors)` 在 GL 上下文中实际编译链接，返回驱动日志。

## 6. 运行时绑定

`MaterialBinding`（`RenderResourceManager`）对每个材质按 Surface/Shadow/Depth 三个 pass 缓存已链接程序：

- 每帧按 pass 选择 `SurfaceProgram / ShadowProgram / DepthProgram`，若该 pass 未在 `Passes` 中启用或程序无效则跳过绘制；
- `ApplyPropertyUniforms(program)`：Float→`SetFloat`、Color→`SetVector4`、Vector2/3→`SetVector2/3`；`ApplySurfaceState`：把 Domain/Cull/AlphaClip/Cutoff 写入保留 uniform；
- `BindTextures()`：遍历 `CompiledShader.TextureBindings`，将材质属性对应的 `GpuTexture`（或默认 White/FlatNormal）绑定到指定纹理单元；缺失的贴图回退到白色纹理。

## 7. Shader Graph 面板

- 打开：Project 面板双击 `.lgraph`，Inspector 的 `Open Graph`，或在 Scene/Inspector 的材质区跳转；`--open-graph <name>` 可从命令行直接打开。
- 画布：平移/缩放不要求中键——`Space+LMB`、`Alt+LMB` 或 `RMB` 拖动平移，滚轮以鼠标为中心缩放，`RMB` 单击打开上下文菜单。
- 连线：左键按在输出端口拖到兼容输入端口松开即连接；从已连接的输入端口拖出可重连（替换旧连线）；不兼容端口给出提示；Delete 删除选中节点/连线。
- 左栏：属性列表（类型标记、点击选中）、`Add Property` 菜单、PASS CONFIGURATION（Domain、Culling、Alpha Clip/Cutoff、Shadow Caster / Depth Prepass 开关与说明）。
- 右栏 Inspector：选中属性（名称/显示名/类型/默认值/贴图 sRGB 与默认贴图/删除/Used by 节点列表）、选中节点（常量值、Master 配置、属性绑定）、选中连线（信息与删除）；空选时显示快捷键与图统计。
- `Code` 切换：显示编译后的 Surface Fragment / Vertex、Shadow/Depth Fragment、Compute Culler 源码（带行号与单色语法高亮），便于排查编译问题。
- 工具栏：Save（空闲自动保存）、编译状态胶囊（`Compiled · GLSL 450` 或错误计数）、Add Node、Fit、缩放百分比、图统计。
- 面板打开或图变更后在真实 GL 上下文中验证编译，错误/警告显示在状态胶囊与提示中。

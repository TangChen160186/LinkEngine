# 资产管线

资产管线位于 `src/LinkEngine.Assets`，完全脱离 OpenGL 上下文运行：离线导入、压缩、mip 生成与缩略图都在 CPU 完成；运行时通过同一个 `AssetDatabase` 加载产物并上传 GPU。

## 1. 目录结构

```
<Project>/
  Assets/                         源资产（唯一需要版本管理的资产目录）
    Textures/TileAlbedo.png
    Textures/TileAlbedo.png.meta  sidecar：GUID + 导入设置 + 依赖 + 哈希
    Models/Fox.glb
    Models/Fox.glb.meta
    Shaders/StandardPBR.lgraph
    Materials/StoneFloor.mat
    Animation/FoxController.controller
    Scenes/Main.lescene
  Library/                        可再生的导入缓存
    Artifacts/<guid>/texture.json + texture.bin   （纹理：元数据 + 压缩 mip 数据）
    Artifacts/<guid>/model.json                   （模型：网格/骨骼/动画/内嵌材质贴图）
    Thumbnails/<guid>.png                         （主缩略图，128×128）
    Thumbnails/<guid>_mesh_0.png                  （模型子网格缩略图）
    Thumbnails/<guid>_anim_Survey.png             （动画片段缩略图）
  ProjectSettings/
    EditorStyle.json              （Preferences 保存）
    RenderSettings.json           （Rendering 面板保存；Player 共用）
```

## 2. `.meta` 与资产类型

```csharp
public sealed class AssetMeta
{
    public string Guid;                 // 稳定 32 位 hex
    public string Importer;             // Native / Texture / Model
    public int ImporterVersion;         // 与 DetectImporter 的版本比较，升级即强制重导入
    public ImporterSettings Settings;   // 多态 JSON（$type: native/texture/model）
    public List<string> Dependencies;   // 引用的 ShaderGraph / Texture / Clip 所属模型 GUID
    public string SourceHash;           // SHA256(源文件字节 + 导入器版本 + 设置 JSON)
    public string ImportedAtUtc;
    public bool CustomThumbnail;        // 场景/预制体缩略图是否由编辑器注册的生成器生成
}
```

| 扩展名 | 资产类型 | 导入器 |
| --- | --- | --- |
| `.png .jpg .bmp .tga` | Texture | Texture（BC 压缩 + mip + 缩略图） |
| `.glb .gltf .obj` | Model | Model（解析为 `model.json`） |
| `.lgraph` | ShaderGraph | Native（校验 + 渲染迷你图缩略图 + 收集默认贴图依赖） |
| `.mat` | Material | Native（渲染 PBR 球缩略图 + 依赖 ShaderGraph/贴图） |
| `.controller` | AnimatorController | Native（渲染状态机缩略图 + 依赖动画片段） |
| `.lescene` / `.prefab` | Scene / Prefab | Native（调用编辑器注册的 `SceneThumbnails.Generate`） |
| 其他 | Other | Native |

模型还会派生 Mesh 子资产（`IsSubAsset = true`，Key 形如 `guid:mesh:0`）：每个子网格一条，拥有独立的缩略图路径。动画不再作为模型子资产，而是提取为独立 `.anim` 主资产（见 §5 动画提取）。

## 3. 扫描与导入决策

`AssetDatabase.Open(root, scan)` / `Scan(forceAll)`：

1. 清空内存 meta 映射并从 `Assets/**/*.meta` 重新加载（确保多次扫描幂等，GUID 不漂移）。
2. 对每个源文件：若缺失 `.meta`、meta 损坏、或 GUID 与另一文件冲突，则新建 meta（新 GUID）并保存。
3. 若扩展名对应的导入器类型变化，重置设置并触发重导入。
4. `NeedsImport`：`forceAll`、新建、`ImporterVersion` 变化、`SourceHash` 变化、对应产物缺失、主缩略图缺失。
5. 需导入的文件进入 `ImportInternal`；否则进入 `EnsureThumbnails`（补全缺失的主/子缩略图，或在场景缩略图仍是占位图且已注册生成器时重新生成）。
6. 删除没有源文件的孤立 `.meta`；`RebuildIndex` 构建 `MainAssets/AllAssets/GetSubAssets/GetDependencies` 与反向依赖表。

`Reimport(guid)` 重新导入后调用 `RefreshDependents`：沿反向依赖递归重新生成引用者（例如更换贴图 → 材质缩略图更新 → 引用该材质的场景/预制体缩略图更新），并触发 `OnAssetModified` 使 GPU 缓存失效。

## 4. 纹理导入

`TextureImportSettings`：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| MaxSize | 1024 | 最大边尺寸，超出则等比缩小；0 保持原尺寸 |
| Compression | BC1 | None（RGBA8）/ BC1（DXT1，可选 1-bit alpha）/ BC3（DXT5，带 alpha）/ BC5（RGTC2 两通道，法线图） |
| Wrap | Repeat | Repeat / Clamp / Mirror |
| Filter | Trilinear | Point / Bilinear / Trilinear |
| GenerateMipmaps | true | 逐级 2× 盒式下采样直到 1×1 |
| SRGB | true | 上传使用 sRGB 内部格式（BC1: 0x8C4D / BC3: 0x8C4F / RGBA8: SRGB8_ALPHA8） |
| FlipY | false | 导入时上下翻转 |
| AnisoLevel | 4 | Trilinear 时启用各向异性过滤（上限取驱动能力） |

产物 `texture.json`：`Width/Height/SourceWidth/SourceHeight/Format/SRGB/Wrap/Filter/AnisoLevel/DataSize/Levels[{Width,Height,Offset,Size}]`；`texture.bin` 为各级 BC 块连续存储。GPU 侧 `GpuTexture.FromImported` 对每个 mip 调用 `CompressedTexImage2D`，并设置过滤/包裹/各向异性。

### BC 编解码（`BcCodec.cs`）

- 统一以 4×4 块处理，边界块以边缘像素钳制填充。
- **BC1**：块内端点取 min/max 并向内收缩 1/16 以降低离群色影响；透明块（存在 alpha<128）走 3 色+透明模式（`c0 ≤ c1`，索引 3 透明）；不透明块 `c0 ≥ c1` 走 4 色模式；每个像素在 4 色调色板中选最近色。
- **BC3**：BC4 编码 alpha（8 个插值值）+ 不透明 BC1 颜色。
- **BC5**：R、G 通道各一个 BC4 块；解码时蓝通道置 0、alpha 置 255。预览/缩略图使用 `BcCodec.ReconstructNormalBlue` 由 XY 重建 Z 显示为正常法线图；着色器中 `NormalUnpack` 同样由 XY 重建 Z，因此运行时无需 3 通道法线贴图。
- `Decode` 用于缩略图、材质预览与大图预览（例如 Inspector 的 Imported Preview）。

## 5. 模型导入

`ModelImportSettings`：`Scale`（默认 1；Fox 示例为 0.02）、`GenerateNormals`、`GenerateTangents`、`ImportAnimations`、`ImportMaterials`、`LoopAnimations`、`AddCollider`、`ThumbnailYawPitch`（默认 `"35,20"`）。

产物 `model.json`（`ModelArtifact`）：

- `Meshes[]`：`Positions/Normals/Tangents/TexCoords/Colors/BoneIndices/BoneWeights/Indices`、`SubMeshes`、`Bounds`、`Skinned`、`VertexCount/TriangleCount`。
- `Materials[]`（含 PBR 因子与贴图索引）、`Textures[]`（内嵌图片字节，用于 GPU 上传与材质缩略图）。
- `Nodes[]`：模型完整节点层级（`ModelNodeData { Name, Parent, BoneIndex, MeshIndex, SkinnedMesh, LocalPosition, LocalRotation, LocalScale }`），模型实例化时重建为场景对象（骨骼/辅助节点/非蒙皮网格节点）；蒙皮网格节点由模型根对象的 `SkinnedMeshRenderer` 承载。
- `Skeleton`（`Bones[{Name, Parent, RestPosition, RestRotation, RestScale, InverseBindRow}]`、`RootBone`、`SkinPostScale`）。
- `Animations[]`：`Name/Duration/Loop/FrameRate/Tracks[{Path, Property, VectorKeys | RotationKeys}]` —— Unity 式属性轨道：`Path` 为相对模型根节点的对象路径（如 `root/_rootJoint/b_Root_00/b_Hip_01`），`Property` 为 `localPosition | localRotation | localScale`；所有节点的 TRS 通道均导入（非关节节点也可动画）。
- **动画提取**：导入完成后 `ExtractAnimationClips` 把 `Animations[]` 写成模型旁边的独立 `.anim` 资产（`Assets/Models/Fox.glb` → `Assets/Models/Fox/Walk.anim` 等），内容为 `AnimationClipAsset { Version, SourceGuid, SourceClip, Clip }`；`.anim` 是主资产类型 `AssetType.AnimationClip`（`AnimationClipImporter`，缩略图为曲线图，元数据依赖 SourceGuid）。模型本身不再暴露 `anim:` 子资产（仅剩 `mesh:` 子资产）。重新导入模型时就地覆盖由该模型提取的 `.anim`（保留其 `.meta` 与 GUID，控制器引用不断），删除模型中已不存在的旧片段文件，从不覆盖手写/外来的 `.anim`；`Scan` 会多跑一轮以登记提取出的新文件。`AssetDatabase.LoadClip(AssetRef/string)` 只解析 `.anim` 主资产 GUID；旧的 `guid:anim:Name` 模型子资产键不再解析（旧控制器由迁移直接改写，不做运行时兼容）。

**缩放处理**：顶点按 `Scale` 预缩放并烘焙进网格；`Nodes` 的局部 TRS 与动画平移保持源文件单位，由 glTF 场景根节点承载统一导入缩放（`LocalScale = 源缩放 × Scale`），使骨骼世界矩阵为 `S · g_bind`，与不缩放的 `InverseBindRow` 相消并记录 `SkinPostScale = 1/scale`。`SkinnedMeshRenderer` 蒙皮矩阵为 `invBind · boneWorld · inv(rendererWorld)` 后仅将线性 3×3 部分乘以 `SkinPostScale`，等价于 `S⁻¹ · invBind · jointWorld`，在任意导入比例下保持正确外形。`SkeletonData` 的根骨骼静止缩放同样记录 `Scale`。

**glTF 2.0 / GLB**：支持 JSON 与二进制 chunk、bufferView/accessor（含 stride、归一化整数）、节点层级与局部 TRS/矩阵、网格 primitive、蒙皮（JOINTS_0/WEIGHTS_0、inverseBindMatrices）、动画采样器（LINEAR/STEP/CUBICSPLINE）、内嵌与外部图片、材质 PBR 因子。**OBJ**：v/vt/vn/f，缺失法线时自动生成。

导入后生成主缩略图（软光栅）以及每个子网格、每个动画片段的缩略图。

## 6. 缩略图

`ThumbnailCanvas` 是纯软件 2D 画布（2× 超采样后盒式降采样到 128×128），提供渐变、径向光晕、圆角矩形/描边、圆、线、折线、Bezier、多边形填充、位图 Blit。

`ThumbnailGenerator`：

| 类型 | 生成方式 |
| --- | --- |
| Texture | 棋盘背景 + BC 解码后的顶 mip 缩放（Point 过滤显示块状感）；BC5 重建蓝通道；外框 |
| Model / Mesh | 透视投影 + Z-buffer 三角形软光栅，采样反照率贴图，简化 PBR 着色（主光 + 环境 + 高光），默认 yaw 35° / pitch 20°（导入设置可调） |
| AnimationClip | 独立 `.anim` 资产：在若干采样时间点计算属性变化并绘制运动强度/主属性曲线图（模型已不再有 anim 子缩略图） |
| Material | PBR 球体（基色/金属度/粗糙度/自发光 + 反照率贴图预览 + 法线扰动） |
| ShaderGraph | 按节点坐标缩略绘制迷你节点图与连线 |
| AnimatorController | 迷你状态节点与过渡线 |
| Scene / Prefab | 编辑器注册的 `SceneThumbnails.Generate`：解析场景，把每个带网格的对象按其世界包围盒投影为等轴测盒模型（Z 排序、受光着色、取材质基色），叠加灯光/相机标记 |

缩略图缓存键与源资产 GUID 绑定，统一存放在 `Library/Thumbnails/`，由 Project/Inspector/选择器通过 `TextureCache` 上传显示。

## 7. 资产数据库 API 摘要

```csharp
AssetDatabase.Open(projectRoot, scan: true);
db.Scan(forceAll: false);
db.Reimport(guid);
db.ApplyImportSettings(guid);          // 修改 meta.Settings 后调用
db.RegenerateThumbnail(guid);
db.LoadTextureArtifact(guid);          // ImportedTexture { Meta, Data }
db.LoadModel(guid);                    // ModelArtifact
db.LoadShaderGraph(AssetRef);          // 不存在时 fallbackToStandard 可选
db.LoadShaderGraphByGuid(guid);
db.LoadMaterial(AssetRef);             // SaveMaterial(guid, mat)
db.LoadController(AssetRef);           // SaveController(guid, ctrl)
db.CreateAsset(type, folder, name, data);
db.CreateShaderGraph(folder, name, graph);
db.CreateMaterial(folder, name, graph, shaderGuid);
db.CreateAnimatorController(folder, name, controller);
db.CreateFolder(folder, name);
db.RenameAsset(guid, newName); db.MoveAsset(guid, folder); db.DeleteAsset(guid);
db.FindRefByPath(path); db.GetSubAssets(guid); db.GetDependencies(guid);
db.LoadThumbnail(AssetRef);            // 主资产或子资产缩略图 RawImage
```

`AssetRef` 以字符串 `guid` 或 `guid:sub` 作为稳定键（场景/材质/控制器中所有资产引用均存储该键）。

## 8. 运行时资源缓存

`RenderResourceManager`（`LinkEngine.Rendering`）：

- 纹理缓存：按 GUID 上传 `GpuTexture`（含预算好的默认 White / FlatNormal 纹理）。
- 模型缓存：`CachedModel { GpuMesh, GpuTexture[] textures, ModelArtifact, MaterialBinding[] defaultMaterials }`。
- 材质绑定：`MaterialBinding` 缓存按 ShaderGraph + Pass 编译的 GL 程序，并把属性字典映射到 uniform / 采样器绑定（`uProp_xxx`、`binding = 8 + index`），每个 submesh 的材质覆盖若为空则使用模型内嵌默认材质（由嵌入材质生成 PBR 默认图实例）。
- 订阅 `AssetDatabase.OnAssetModified`，资产重导入后淘汰对应缓存。

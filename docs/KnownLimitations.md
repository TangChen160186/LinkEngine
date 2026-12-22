# 已知限制与后续路线

本文档如实记录当前实现的边界，便于评估使用范围与后续迭代。

## 1. 渲染

- **阴影仅支持方向光**：`Shadow.Atlas` 只为第一个启用 `CastShadows` 的方向光渲染 2048²（可配置）深度图；点光/聚光不产生阴影。
- **局部光照上限**：受 `BonePalette[128]` 与 tile 固定槽位约束，每场景最多 64 个本地光（可配置到 128），每 tile 最多 `MaxLightsPerTile` 个；超出部分被忽略且不会提示。
- **透明队列未按距离排序**：按对象顺序绘制，半透明物体互相重叠时可能出现排序错误；Hologram 这类单一透明体不受影响。
- **后处理仅 Tonemap**：没有 Bloom、SSAO、运动模糊、抗锯齿（MSAA/FXAA/TAA）；场景视图使用 `Grid` 覆盖层 pass 代替屏幕空间 gizmo 深度测试。
- **天空为程序化模型**：太阳 + 云 + 地平线雾，不支持 HDRI 天空盒/反射探针；环境光为固定半球颜色，无 IBL。
- **材质仅支持 ShaderGraph 模板生成的节点集**：不支持自定义 GLSL 注入、步骤/自定义函数节点；阴影/深度变体只执行顶点位移与可选 alpha clip。
- **Wireframe 设置**：`RenderSettings.Wireframe` 字段存在并保存，但当前管线未切换到线框绘制（仅保存配置）。
- **GL 仅 Windows 验证**：代码使用 OpenTK 4.9 与 GL 4.5 Core，理论上跨平台但只在 Windows 上测试。

## 2. 资产

- **离线导入器**：glTF 2.0 / GLB / OBJ。未实现 FBX、USD、DDS/KTX 容器导入；纹理源仅 PNG/JPG/BMP/TGA（8-bit）。
- **glTF 特性子集**：不支持 Draco 压缩、mesh quantization 扩展、动画权重 morph targets、KHR_materials_* 扩展（只读基础 PBR 因子与 baseColor 贴图）、纹理坐标多套（仅 TEXCOORD_0）。
- **压缩格式**：BC1 / BC3 / BC5（以及未压缩 RGBA8）。编码器质量为角点/包围盒快速实现，非离线最优；BC5 仅用于两通道/法线贴图。
- **缩略图生成在主线程同步执行**：大模型（数万三角形以上）首次导入时软光栅缩略图会占用数百毫秒；没有后台导入队列进度条。
- **资产引用用 GUID 字符串**：重命名/移动安全，但删除被引用资产时不会阻止，引用者会回退到默认材质/空引用。
- **无版本控制集成与冲突合并**：`.meta` 为纯文本 JSON，可手工合并但未提供工具。
- **场景/Prefab**：`AssetType.Prefab` 枚举与缩略图路径存在，但没有独立的预制体工作流（创建/实例化/覆盖/嵌套），场景内复制对象由 `SceneSerializer.CloneObject` 完成。

## 3. 动画

- **属性轨道范围**：clip 来自 glTF 节点动画，只驱动 Transform 的 `localPosition / localRotation / localScale`；不支持材质属性、BlendShape、灯光或脚本属性曲线（这些不是导入通道），也没有曲线编辑器/Dope Sheet。
- **状态机**：单层内的过渡由条件与退出时间驱动，未实现 Unity 的 Blend Tree（1D/2D 混合）、Avatar Mask、Humanoid 重定向、IK、动画事件（Animation Events）、State Machine Behaviours 与 Sync Layer。
- **过渡中断**：过渡进行中不会重新评估其它过渡（没有 "Interruption Source"），需要等待当前过渡结束。
- **RootMotion**：根运动源固定为 Animator 对象上 `SkinnedMeshRenderer` 绑定的骨架根骨骼（或最近的后代渲染器）；只输出相对 Animator 的位移/旋转增量，不处理缩放与根运动曲线提取（Bake Into Pose 等），也没有 Avatar 配置。
- **骨骼引用方式**：`SkinnedMeshRenderer.Bones` / `RootBone` 与 clip 轨道都以对象路径（相对渲染器/Animator 对象）序列化；重命名或移动骨骼节点会使路径失效（需重新绑定/重新实例化模型）。每个模型只取第一个 skin 作为骨架；多个蒙皮网格时只有第一个挂在模型根对象的 `SkinnedMeshRenderer` 上（其余蒙皮网格节点各自带 `SkinnedMeshRenderer`，使用根相对骨骼路径）。
- **片段编辑**：Animation 面板可创建并编辑 `.anim` 的 Transform 属性轨道与关键帧，但仅支持 `localPosition / localRotation / localScale` 与线性/Slerp 插值——没有贝塞尔切线/曲线手柄、分轴曲线、曲线缩放/镜像、关键帧框选与复制粘贴、动画事件或 BlendShape/材质属性轨道；重新导入模型会覆盖由该模型提取的 `.anim`（手写或外来的 `.anim` 不会被覆盖）；旧的 `guid:anim:Name` 模型子资产键不再解析——开发阶段不做运行时兼容，旧引用通过迁移直接改写为 `.anim` GUID。
- **Write Defaults 标记**：`AnimatorStateData.WriteDefaultValues` 字段存在并序列化，但运行时始终按默认值回写未被当前片段动画的属性（等价于 Write Defaults 开启）。
- **编辑模式预览的默认值**：`Write Defaults` 的默认值在创建运行时从当前场景 Transform 读取；控制器重建预览时若骨骼正处于预览姿势，该姿势会被当作新的默认值（切换控制器/重开场景后恢复）。
- **Animator Panel 的 Live Preview** 驱动场景中正在使用该控制器的第一个对象，不支持同时预览多个实例。

## 4. 物理与玩法

- **角色控制器**：动态胶囊体 + 速度驱动，不是完整的运动学 CharacterController：没有台阶自动上台阶、坡度限制、贴墙滑动参数（第一人称控制器提供固定 `AirControl` 系数）；在极陡斜面或高速撞击下依赖 BEPU 求解器表现。
- **第一人称/FPS 玩法边界**：射击固定为即时射线（无弹道下坠/投射物、无霰弹扩散、无换弹/切枪动画与音效）；命中只对 `TargetDummy` 造成生命/计分效果，动态刚体仅受线性冲量（不施加命中点扭矩），其他物体无破坏/贴花；没有敌人 AI、玩家生命/受伤、关卡目标流程或联机；靶标后坐/命中脉冲只改视觉缩放，不改碰撞体尺寸；枪械视模由内置几何体拼装，没有骨骼动画。FPS HUD 仅作界面覆盖，不接收鼠标点击。
- **逐刚体摩擦覆盖的副作用**：角色胶囊体摩擦系数被设为 0.01，因此角色站在斜面上时不会因静摩擦停驻（但速度由控制器每步直接给定，实际影响很小）。
- **BEPU 多接触点摩擦**：盒体与地面 4 点接触时，受 BEPU 每接触点法向冲量分配影响，等效滑动减速度低于 μ·g（实测约为 μ·g/4）。这是底层求解器的行为，需要更真实的滑动摩擦时可降低物体接触点数或自行调节摩擦系数。
- **触发体（IsTrigger）**：`Collider.IsTrigger` 字段存在并序列化，但尚未接入 Overlap/Trigger 事件，仅参与形状构建时被跳过。
- **物理材质与层**：摩擦/弹性为全局 0.85 与回调常量（除逐刚体覆盖），没有碰撞层/矩阵或触发器回调 API。
- **无导航、音频、粒子系统**。
- **Play Mode 停止时恢复**：通过进入前的场景 JSON 快照整体还原；运行期间在脚本外对场景对象的引用会失效。

## 5. 编辑器

- **没有通用撤销/重做栈（Ctrl+Z）**：场景编辑操作（Gizmo、Inspector 数值、层级变更）不会记录历史；只有 Inspect 修改的场景对象本身即时生效并标记 dirty。
- **保存场景为同步磁盘写入**；关闭窗口前不会自动询问未保存修改（可在标题栏看到 `*` 标记）。
- **场景视图 Gizmo 拾取**为 CPU 侧屏幕空间命中 + 射线几何计算，未实现遮挡关系判断（被遮挡的对象仍可能被选中，与 Unity 行为一致）。
- **Sprite/2D、地形、光照探针、Reflection Probe、后处理 Volume** 等 Unity 高级功能未实现。
- **本地化**：界面文案为英文；字体默认 Segoe UI（Windows 系统字体），无 CJK 字体回退链（可配置字体路径加载含 CJK 字形的 TTF）。
- **Preferences 的 Font Family** 字段目前为只读信息文本，字体文件路径通过 `EditorStyleConfig` 字体路径字段配置。
- **命令行截图/测试模式**：`--capture` 与 `--*-test` 为自动化验证而设（隐藏窗口、固定 1/60s 步长），会等待固定帧数后退出；不适合作为常规交互使用。
- **测试覆盖**：UI 回归依赖布局 id（`TryGetRect`），未登记 id 的自绘区域（如曲线画布内部节点）只能通过视口/画布矩形间接定位。
- **Paper UI 框架边界**：编辑器已完全迁移到 `LinkEngine.UI.Paper`（全部面板、Paper 原生 Dock 工作区、菜单/弹窗 overlay、主题映射 `EditorPaperTheme`），框架自带 233 项无窗口测试，两个独立示例工程 `ui/LinkEngine.UI.Paper.Gallery` / `ui/LinkEngine.UI.Paper.Demo` 整窗只由 `PaperUi` 渲染。框架目前仍缺少：多行文本框、富文本与内联排版、变换（旋转/缩放）后的命中测试、可拖拽滚动条滑块、overlay 自动翻转/夹取的通用约束（由调用方或控件如 Dropdown 自行计算）与 DevTools。示例工程只用 `--state` + `--capture` 截图与库测试验证，没有像编辑器那样的 `UiRobot` 交互回归（编辑器 `--ui-test` 259 项通过 `TryGetRect` 驱动真实 Paper 元素）。

## 6. 平台与工程

- 仅面向 Windows x64（BEPU 与 OpenTK 跨平台，但 `Editor` 使用 `net11.0-windows` + WinForms 剪贴板与保存对话框；采样纹理 BC 格式在 Windows 桌面 GPU 上支持良好）。
- 解决方案内没有 CI 配置文件；单元测试不依赖 GL 上下文，可在无显卡机器上运行（资产测试中的模型测试在示例工程缺失时自动跳过）。
- `Library/` 为可再生缓存，未加入 `.gitignore` 的自动清理（仓库已提供 `.gitignore` 建议忽略 `bin/obj/Library`）。

## 7. 后续路线（按优先级建议）

1. 编辑器撤销/重做命令栈（覆盖 Transform、创建/删除、Inspector 字段、Hierarchy 改名与拖拽）。
2. 点光/聚光阴影（cubemap / 单张 atlas）与透明队列按相机距离排序。
3. 动画 Blend Tree、Avatar Mask、动画事件。
4. Prefab 工作流与资产引用完整性校验。
5. 触发器/物理材质/碰撞层。
6. 后台导入队列与导入进度显示、Bloom/SSAO 后处理。

# 动画框架与 Animator

动画模块位于 `src/LinkEngine.Animation`（属性姿态与状态机运行时）、`src/LinkEngine.Scene/AnimatorBinding.cs`（场景属性绑定）与 `src/LinkEngine.Editor/Panels/AnimatorPanel.cs`（编辑工具链）；动画数据来自 `LinkEngine.Assets.ModelData`（`ModelNodeData`、`SkeletonData`、`AnimationClipData`）。

整体架构对齐 Unity 的 Generic 动画模型：

- **骨骼是场景对象**：模型的节点层级（`ModelArtifact.Nodes`，含骨骼、网格节点与辅助节点）实例化后是普通 GameObject/Transform（`ModelInstantiator`），由 `Animator` 驱动它们的 `localPosition / localRotation / localScale`。
- **Clip 是独立资产**：导入模型时，其动画会被提取为模型旁边的独立 `.anim` 资产（`Assets/Models/Fox.glb` → `Assets/Models/Fox/Walk.anim`，各自拥有独立 GUID、`.meta` 与曲线缩略图，`AnimationClipAsset { SourceGuid, SourceClip, Clip }`）；控制器状态直接引用 `.anim` 资产（`Clip = <clip guid>`），不再指向模型文件。开发阶段不做旧数据运行时兼容：旧的 `guid:anim:Name` 引用已由迁移改写为 `.anim` GUID，`AssetDatabase.LoadClip` 不再解析子资产键。
- **Clip 是属性轨道**：`AnimPropertyTrackData { Path, Property }`，`Path` 是相对 Animator 所在对象的对象路径（如 `root/_rootJoint/b_Root_00/b_Hip_01`），`Property` 为 `localPosition | localRotation | localScale`。`Path` 为空字符串时指向 Animator 所在对象自身（Unity 语义，常用于旋转门/转台等自转物件）；glTF 中所有节点的 TRS 通道都会导入（不再只限关节），没有骨骼的模型也能导入节点动画。
- **Animator 不依赖渲染器**：`AnimatorComponent` 只按路径把曲线绑定到自身层级下的 Transform 并写回数值。
- **只有 `SkinnedMeshRenderer` 做蒙皮**：它不引用 Animator，而是引用场景里的骨骼 Transform（`Bones` / `RootBone`，序列化为相对自身或祖先的对象路径）；`MeshFilter + MeshRenderer` 永不蒙皮（带蒙皮的网格资产按其静态顶点/绑定姿势绘制，与 Unity 一致）。

## 1. 姿态管线

```
Controller.States[].Clip ──► AnimationClipData.Tracks（Path + Property 曲线）
                                   │
AnimatorBinding.CreateRuntime ─► AnimPropertyTarget[]（Path+Kind → 场景 Transform 的默认值与写入委托）
                                   │
AnimationClipData ──PoseSampler.Sample──► AnimPose.Values（每个目标一个值：Vector 或 Quaternion）
                                   │ Blend / Additive（层与过渡）
                                   ▼
                              FinalPose ──ApplyTargets──► Transform.SetLocal*Animated（不标脏场景）
                                   │
SkinnedMeshRenderer.Bones ─► SceneRenderExtractor.ComputeSkinMatrices ─► GpuBonePalette（UBO 1）
```

- `AnimPropertyTarget { Path, Kind, DefaultVector, DefaultRotation, SetVector/SetRotation }`：默认值在创建运行时从场景 Transform 读取（对应 Unity 的 Write Defaults）；路径找不到的目标保留为未绑定（只记一条警告，不写入）。
- `AnimPose` 为 `AnimValue[]` 缓冲：旋转目标 Slerp，平移/缩放目标 Lerp。
- `PoseSampler.Sample(pose, clip, time, trackTargets)`：线性插值平移/缩放、Slerp 旋转；循环动画使用 `NormalizeTime` 取模；片段未包含的属性保持默认值。`trackTargets` 把每条轨道映射到目标下标（-1 跳过未绑定轨道）。
- `PoseSampler.Blend(a, b, t, dest)`：平移/缩放 Lerp、旋转 Slerp（用于交叉淡入淡出与 Override 层）。
- `PoseSampler.Additive(basePose, layer, weight, dest)`：以目标默认值为基准取增量（位置差、旋转 `layer * inv(default)` Slerp 到单位元后作为局部增量 `baseLocal * delta`、缩放比值）。
- 写回使用 `Transform.SetLocalPositionAnimated / SetLocalRotationAnimated / SetLocalScaleAnimated`，不触发 `NotifyHierarchyChanged`，因此动画每帧写 Transform 不会把场景标脏。

## 2. 蒙皮与导入缩放

- **导入比例约定**：网格顶点按 `Scale` 预缩放；`ModelArtifact.Nodes` 的局部 TRS 保持源文件单位，**glTF 场景根节点**携带统一导入缩放（`LocalScale = 源缩放 × Scale`），因此骨骼世界矩阵 = `S · g_bind`，与 `SkeletonData` 的不缩放逆绑定矩阵 `InverseBindRow` 相消（再乘以 `SkinPostScale = 1/S` 补偿线性部分）。
- **Clip 平移曲线**与节点局部平移同为源单位，场景根节点的缩放自然作用于整棵骨骼树。
- **蒙皮矩阵**（`SceneRenderExtractor.ComputeSkinMatrices(SkinnedMeshRenderer, db)`）：
  `skin[i] = postScale( InverseBindRow[i] * boneWorld[i] * inverse(rendererWorld) )`，`postScale` 只作用在线性行上。渲染时 `uModel = renderer.worldMatrix`，于是世界位置 = `v · InverseBind · boneWorld`。
- `SkinnedMeshRenderer.Bones` 按模型骨架的关节顺序保存路径（`BindBonesFromModel` 从 `ModelNodeData.BoneIndex` 生成）；`RootBone` 为根骨骼路径。任一骨骼无法解析时整个网格退回静态绑定姿势（`inst.Skinned = false`）。
- 模型网格节点若带蒙皮，由模型根对象上的 `SkinnedMeshRenderer` 承载（跳过该节点自身 GameObject）；非蒙皮网格节点成为带 `MeshFilter + MeshRenderer` 的子对象；模型含动画时根对象自动附加空 `Animator`（需在 Inspector 指定 Controller）。

## 3. AnimatorController 资产

`.controller`（`AnimatorControllerData`）：

| 结构 | 字段 |
| --- | --- |
| Parameter | `Name`、`Type (Float/Int/Bool/Trigger)`、`FloatDefault/IntDefault/BoolDefault` |
| State | `Id`、`Name`、`Clip`（独立 `.anim` 资产 GUID）、`Speed`（默认 1）、`CycleOffset`（0..1）、`WriteDefaultValues`、画布坐标 `X/Y` |
| Transition | `Id`、`FromStateId`（状态 id 或 `"Any"`）、`ToStateId`、`HasExitTime`、`ExitTime`（连续归一化时间，可 >1 表示跨越多个循环）、`HasFixedDuration`、`TransitionDuration`（秒或源状态时长倍数）、`TransitionOffset`（目标状态起始归一化偏移）、`Conditions[]`、`Mute`、`Solo`、`Priority` |
| Condition | `Mode (If/IfNot/Greater/Less/Equals/NotEqual)`、`Parameter`、`Threshold` |
| Layer | `Name`、`Weight`、`BlendMode (Override/Additive)`、`DefaultStateId`、`States[]`、`Transitions[]`、若干画布布局坐标 |

Entry 通过 `DefaultStateId` 表达（没有专门的 Entry 转换条件）。

## 4. 运行时语义（`AnimatorRuntime`）

- **构造**：`AnimatorRuntime(controller, targets, clipResolver, rootWorldProvider)`；`AnimatorBinding.CreateRuntime(animator, db)` 收集控制器内所有状态引用片段（经 `db.LoadClip(state.Clip)` 加载独立 `.anim` 资产）的 `(Path, Property)` 唯一键并绑定到场景 Transform，`AnimatorComponent.CreateRuntime(db)` 是入口。
- **参数**：`SetFloat/SetInt/SetBool/SetTrigger/ResetTrigger`；Trigger 初始为 false，`SetBool` 对 Trigger 参数同样有效，方便编辑器复选/按钮驱动。
- **初始化**：构造时按默认状态进入默认状态并 `Update(0)`；`Speed` 为全局播放倍率。
- **状态时间**：`Time` 连续累加（不取模），`CurrentNormalizedTime = Time / Duration`，`WrappedNormalizedTime` 为取模结果；循环片段的采样时间取模，非循环片段钳制在 `[0, Duration]`。
- **过渡选择 `PickTransition(normalized)`**：
  1. 先检查 `FromStateId == "Any"` 的过渡，再检查当前状态出发的过渡；候选按 `Priority` 降序，其次声明顺序。
  2. 跳过 `Mute` 的过渡；若同一层的所有过渡存在 `Solo`，则只考虑 `Solo`。
  3. Any State 过渡不能转入当前正在播放的状态；其它过渡也不能以当前状态为目标。
  4. `HasExitTime`：当前连续归一化时间必须达到 `ExitTime`（`ExitTime > 1` 时等价于至少播放 N 个循环）。
  5. Conditions 全部满足才匹配：`If`（Bool=true 或 Trigger=true）、`IfNot`（Bool=false）、`Greater/Less/Equals/NotEqual`（参数值与 Threshold 比较）。
  6. 选中过渡后立即消耗其中所有 Trigger 条件。
- **过渡执行**：记录 `FromStateId/ToStateId`，`From` 与 `To` 两个时间线同时推进；`TransitionDuration` 按 `HasFixedDuration` 取秒数或 `源状态时长 × 值`；`TransitionOffset` 作为目标状态起始偏移（归一化）。`TransitionAlpha = smoothstep(Elapsed / Duration)`；到达时长后当前状态切换为 `To`，过渡结束。
- **姿态输出**：每层独立求值（过渡中为两个姿态按 SmoothStep 混合）；第 0 层按 `Weight` 与默认姿态混合；后续非空 Override 层按权重 Lerp、Additive 层按权重叠加（没有状态的层不产生影响，与 Unity 一致）；最终姿态经 `ApplyTargets()` 写回各目标的 Transform 属性。
- **RootMotion**：`RootWorldProvider` 提供根运动源 Transform 相对 Animator 对象的矩阵；`AnimatorBinding` 优先取 Animator 对象（或其后代）上 `SkinnedMeshRenderer` 所绑定的骨架根骨骼（`SkeletonData.RootBone` 对应关节）。`ApplyRootMotion` 为真时 `RootMotionDelta = prevRoot⁻¹ * currentRoot` 的平移分量（`RootMotionDeltaRotation` 为旋转分量），仅表示最近一次 `Update` 的增量；`RuntimeWorld` 用它驱动未挂 `PlayerController` 的动画对象。
- **调试接口**：`CurrentStateName`、`IsTransitioning`、`TransitionTargetName`、`TransitionProgress`、`GetBaseLayerDebug()/GetLayerDebug(i)`、`Layers[i].GetDebug()` 返回 `AnimatorLayerDebug { LayerName, CurrentStateId, CurrentStateName, NormalizedTime, InTransition, FromStateId, ToStateId, FromStateName, ToStateName, TransitionAlpha, TransitionElapsed, TransitionDuration, ActiveTransitionId }`。
- **手动控制**：`CrossFade(stateId, normalizedTime, duration)`（调试跳转）、`SetNormalizedTime(t)`。

## 5. Animator 面板

打开方式：Project 双击 `.controller`；Inspector 点击 `Open Animator`；`--open-animator <name>`；或 Animation 菜单。

```
┌ 工具栏：Save │ ● Synced（自动保存）│ + Add State │ Fit │ 34% │ ● Live: Survey（运行时）│ 名称 · 层数 · 状态数 ┐
├──────────────────────┬──────────────────────────────────────────────┬──────────────────────────────┤
│ LAYERS（+ / 右键删除）│ 画布                                         │ INSPECTOR / LAYER SUMMARY    │
│  Base Layer          │  Entry(绿) ─► 默认状态                        │  LAYER SUMMARY               │
│ PARAMETERS（+）       │  Any State(橙)  ─┐                            │  SHORTCUTS                   │
│  ● Speed   Float     │        ┌──► Walk ◄──► Run                       │                              │
│ LIVE PREVIEW         │  Survey└──► Walk ──► Survey                  │                              │
│  目标对象 / 当前状态  │                                              │                              │
│  参数实时控件         │ [RMB/平移/缩放提示条]                         │                              │
└──────────────────────┴──────────────────────────────────────────────┴──────────────────────────────┘
```

- **工具栏**：Save、`Synced` 自动保存状态、Add State（打开 Clip Picker：搜索 + 缩略图列表 + Empty State）、Fit（适配画布）、缩放百分比、Live 运行时状态胶囊（当前状态与进度条）、控制器统计。默认状态通过 Entry 的绿色箭头指向。
- **画布**：
  - 节点显示：标题条、动画片段缩略图、状态名、Speed、`Default` 标记、激活状态进度条、选中/激活/默认边框；Entry / Any State / Exit 为特殊节点。
  - 过渡：普通过渡灰白曲线，Any State 过渡橙色带弯曲；选中金色、激活橙色并带进度圆点；Mute 淡出；线上小徽章显示条件数量。
  - 交互：左键拖动状态；点击选中状态/过渡/连线；Delete 删除；`RMB` 状态菜单（Make Transition、Set as Default State、Duplicate State、Delete State、Make Transition from Any State）；`RMB` 连线菜单（Delete、Toggle Mute）；空白处右键 Add State…；`Esc` 取消正在绘制的过渡。
  - 平移缩放：`Space+LMB`、`Alt+LMB`、`RMB` 拖动或中键；滚轮以鼠标为中心缩放；Fit 一键全览。不要求使用中键。
- **左栏**：
  - LAYERS：列表显示每层名称与 `BlendMode Weight`，点击切换当前编辑层，`Add Layer` 新增，右键非基础层可 `Delete Layer`；列表下方直接编辑选中层的 Name、Weight（滑条）与 Blend Mode（Override / Additive 下拉）。
  - PARAMETERS：类型色点、名称、类型、选中编辑、删除、`+ Add Parameter` 菜单；选中参数后 Inspector 可改 Name（同步所有条件引用）/ Type / 默认值 / 删除。
  - LIVE PREVIEW：自动寻找场景中挂载该控制器的对象（优先当前选中对象），显示其预览运行时当前状态/过渡进度，并为每个参数生成实时控件（Float 滑条、Int 拖拽、Bool 复选、Trigger 触发按钮），以及 `Jump to state` 按钮用于强制切换状态，便于调试过渡。
- **右栏 Inspector**：
  - 状态：Name、Clip 资产字段（缩略图 + 可搜索选择器）、Speed、Cycle Offset、Write Default Values、实时状态（Playing / Transitioning in）、Clip 信息（时长/循环/属性轨道数）、`Set as Default State`、`Make Transition`、`Delete State`。
  - 过渡：From → To、Has Exit Time + Exit Time、Fixed Duration + Duration（秒或归一化）、Offset、Conditions 列表（每行：模式下拉 + 参数下拉 + 阈值 + 删除；空条件给出提示）、`Add Condition`、Mute/Solo/Priority、`Delete Transition`。
  - 参数：Name、Type、Default、Delete。
  - 未选中时显示 Layer Summary、快捷键与统计。
- **片段字段**：状态 Clip 字段的可搜索下拉列出项目中的独立 `.anim` 资产（`Assets/Models/Fox/…`），右侧显示时长/循环/属性轨道数；控制器资产元数据依赖记录所引用的 `.anim` GUID。
- **自动保存**：修改后短暂防抖写入 `.controller`；保存时重建场景中该控制器对象的 `PreviewRuntime` 以立即反映变更。
- **编辑模式预览**：`RuntimeWorld.EnsurePreviewAnimators(scene, db)` 为场景内所有 `AnimatorComponent` 创建 `PreviewRuntime`（按当前场景路径绑定目标）；编辑器 `OnUpdateFrame` 每帧调用 `UpdatePreviewAnimators(scene, dt)` 推进状态机并写回骨骼/子对象 Transform，Scene 视图与 Game 视图渲染更新后的蒙皮。`PlayerController` 在编辑模式下不会驱动它（`Speed` 保持默认），播放模式下由 `RuntimeWorld` 按实际速度写入 `Speed` 参数。

## 6. Animation 面板（Unity 对齐的片段编辑器）

`src/LinkEngine.Editor/Panels/AnimationPanel.cs`（UI）与 `AnimationClipEditOps.cs`（纯数据操作，带无窗口自测）。面板布局对齐 Unity Animation 窗口：顶部工具条（Preview/Record/播放控制/当前帧），第二行片段下拉 + 时间码标尺，左侧扁平属性列表（带启用勾选、移除按钮和宽版 Add Property），右侧时间线（关键帧/曲线），底部 `Dopesheet / Curves` 标签。

- **打开**：Project 双击 `.anim`、Inspector 片段页 `Open Animation` 按钮、菜单 `Animation → Animation Panel`、`--open-animation <name>` 或 `--open animation`；Project `+` / `Assets` 菜单 / `Animation` 菜单的 `Animation Clip` 创建新片段（`AssetDatabase.CreateAnimationClip`）。面板停靠中央标签组。
- **编辑模型**：一条轨道 = `(Path, Property, Enabled)`，关键帧按时间排序；`Enabled` 为属性行复选框（禁用轨道在 `PoseSampler`、`AnimPropertyTarget` 采样、编辑器预览与 Curves 视图中都会被跳过，回到目标默认值）。插值为线性（平移/缩放）与四元数 Slerp（旋转），无切线手柄。`AnimationClipEditOps` 提供 `EnsureTrack / AddOrReplaceKey / MoveKey / SetKeyValue / DeleteKey / DeleteTrack / ClampKeys / Sample / TotalKeyCount`，帧工具 `Fps / SnapToFrame / FrameOf / FrameTime / TotalFrames / FindKeyNear`，以及稳定键引用 `KeyRef / KeyRefTime / SetKeyRefTime / IndexOfKeyRef / SortKeys`。
- **顶部工具条**：`Preview` 开关按钮、红色 Record 圆点（`anim_record`）、五个播放控制（首帧 / 上一帧 / 播放暂停 / 下一帧 / 末帧，`anim_first_frame`、`anim_prev_frame`、`anim_play`、`anim_next_frame`、`anim_last_frame`）以及当前帧输入框 `anim_frame`（可拖动或点击输入帧号，跳转播放线）；未保存时显示琥珀色小点（0.4s 防抖自动保存，无独立 Save 按钮）。
- **第二行**：左侧片段下拉 `anim_clip_dropdown`（列表所有 `.anim` 片段，底部 `Clip Settings…` 打开片段设置弹窗：`anim_name`、`anim_duration`、`anim_loop`、`anim_fps`、预览目标下拉 `anim_target` 与统计信息）；右侧十字准星按钮 `anim_target_pick`（把当前 Scene/Hierarchy 选中对象设为预览目标，贴合 Unity “对选中对象打关键帧”的用法）与菱形加号按钮 `anim_add_key`（在播放头给选中属性/首条轨道加键）；右侧为时间码标尺 `anim_ruler`（`0:00` 格式主标签 + 细刻度，点击/拖动按帧对齐 scrub 播放线）。
- **左侧属性列表**（与时间线共享垂直滚动）：扁平属性行 `trk_row.<i>`，显示属性色 cube 图标 + `对象名 : Transform.Position/Rotation/Scale`（悬停 tooltip 给出完整路径与字段名）+ 启用复选框 `trk_enabled.<i>` + 移除按钮 `trk_remove.<i>`；行下方是宽版 `Add Property` 按钮 `anim_add_track`。
  - **Add Property 浏览器**：可搜索弹窗（`at_search` 过滤属性名/字段名/对象路径，`at_list` 列表），列出预览目标及后代（缩进层级）的 Position/Rotation/Scale；已有轨道的属性标 `animated`（点击只选中该轨道）；根对象条目 `at_pos / at_rot / at_scale`，后代 `at_pos.<i> / at_rot.<i> / at_scale.<i>`。
- **Dope Sheet 时间线**：时间码标尺下的网格（主/次时间竖线、行分隔线、白色播放线，Record 时播放线为红色）；关键帧菱形 `key.<track>.<key>`（未选中灰色、选中高亮加粗）。交互：单击选中、Ctrl 单击切换、空白拖拽框选（Ctrl 追加）、拖动任意选中键按整帧增量成组重定时（保持间隔、自动排序）、双击属性行在帧对齐位置加键（取当前采样）、双击关键帧打开 **Keyframe 弹窗**（`key_time` 量化到帧并显示 `frame N`、Vector `key_vx/vy/vz` 或 Rotation 欧拉 `key_rx/ry/rz`、`anim_del_key2` 删除）、`Delete` 删除选中的键；点击时间线空白会选中所在属性行。
- **Curves 标签**：左侧仍是属性列表，右侧绘制当前片段各轨道分量曲线（X 红 / Y 绿 / Z 蓝，选中轨道加粗、其余淡化；旋转轨道按欧拉角展开并对多圈旋转做 ±360° 连续化处理避免回绕跳线）；关键点可单击选中、拖拽同时修改时间（帧对齐）与该分量数值，双击打开 Keyframe 弹窗；背景显示时间竖网格与数值横网格/刻度，播放线与标尺共享同一时间映射。
- **Record 模式**：点击 `anim_record` 开启后每帧比较预览目标子树 Transform 与上次快照；有改动则在播放头帧（帧对齐）打键——已有轨道直接 `AddOrReplaceKey`，新属性自动建轨并在帧 0 写入旧值、在播放头写入新值。播放边录时同样在推进的当前帧打键。
- **停靠与浮动**：面板在停靠标签或浮动窗口中行为一致（自绘时间线/曲线命中判定使用 `ui.CurrentLayer`，浮窗位于 layer 1 也能正常选中/框选/拖动/标尺定位）；窄宽度下属性列收窄、工具栏自适应，时间轴保持可用宽度。
- **预览**：`EditorApplication` 每帧（编辑模式）先 `RuntimeWorld.UpdatePreviewAnimators(State.Scene, FrameDelta, skip)` 再 `AnimationPanel.TickPreview(scene, dt)`：推进播放时钟、处理录制，并把当前时间的姿态通过 `Transform.SetLocal*Animated` 写入场景（不标脏；即使切到 Scene 标签、面板仍打开也继续生效）。`SuppressesAnimatorPreview(animatorGo)` 在面板预览启用且 Animator 与预览目标存在祖先/后代关系时跳过该 Animator 的编辑模式预览，避免两套驱动互相覆盖。
- **保存**：编辑后 0.4s 防抖调用 `AssetDatabase.SaveAnimationClip(guid, clip)`（保留 `AnimationClipAsset.SourceGuid/SourceClip`、重导缩略图、刷新依赖），并重建引用该片段的 Animator 编辑预览（`RebuildDependentPreviews`）。

## 7. 在场景中使用

1. 导入带骨骼动画的模型（如 `Fox.glb`），资产库生成 `model.json`（`Nodes`/`Skeleton`），并把每个动画提取为 `Assets/Models/Fox/*.anim` 独立资产（各自 `.meta`、缩略图；glTF 节点动画即使没有骨骼也会导入）。模型本身只保留 Mesh 子资产；`.anim` 资产检查器显示时长/循环/属性轨道及来源模型（`Locate Model`）。
2. 在 Project 中右键模型选择 `Instantiate in Scene`（或 Hierarchy `+` → `Model: Fox`）：模型根对象创建 `SkinnedMeshRenderer`（带 24 个骨骼路径与 `RootBone`）和 `Animator`，骨骼节点（`root/_rootJoint/b_Root_00/...`）成为真实子对象；也可在对象 Inspector 中添加 `Animator` / `SkinnedMeshRenderer`。
3. 在 Project 中创建 Animator Controller，打开 Animator 面板，添加状态并选择 Clip（从 `.anim` 资产中挑选），设置默认状态与过渡/条件。
4. 在 Inspector 为 `Animator` 指定 Controller。同一模型可实例化多次，各自拥有独立运行时并共享控制器。
5. 进入 Play Mode：`RuntimeWorld` 为每个 Animator 创建独立运行时；带 `PlayerController` 的对象每帧把实际水平速度写入 `SpeedParameter`（默认 `"Speed"`），驱动 Survey → Walk → Run 状态机。
6. 示例场景 `samples/StarterProject/Assets/Scenes/AnimatorDemo.lescene` 演示静态物件（`MeshFilter + MeshRenderer`，无骨骼）配合 Animator 的两种用法：
   - `Props` 根对象挂 Animator，clip `PropAnim.anim` 用相对路径同时驱动三个子对象：`DoorRig/Door` 的 `localRotation`（门绕铰链开合，`DoorRig` 是铰链空物体、`Door` 是偏移的 Cube）、`Lift` 的 `localPosition`（升降台上下）、`Spinner` 的 `localRotation`（发光横杆旋转）；控制器为 `PropAnimController`。
   - `Turntable` 自己挂 Animator，clip `TurntableSpin.anim` 只有一条 `Path = ""` 的 `localRotation` 轨道（旋转自身 Transform，子对象 `Base`/`Marker` 跟随）；控制器为 `TurntableController`。

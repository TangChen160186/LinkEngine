# 资产导入与动画

## 资产与模型导入
- `.meta` 稳定 GUID；`Scan` 多轮登记新文件；缩略图（场景/曲线/材质）需编辑器 `CustomThumbnail` 生成器。
- 模型导入 v7：`ModelArtifact.Nodes` 完整节点层级（局部 TRS 源单位，场景根 `LocalScale = 源缩放 × Scale`），网格顶点按 Scale 预缩放，`SkinPostScale=1/S` 只乘蒙皮矩阵线性行。`AnimationClipData.Tracks` 为 `AnimPropertyTrackData{Path, Property(localPosition/localRotation/localScale), VectorKeys|RotationKeys}`，导入所有节点 TRS，Path 相对模型根。
- 动画片段为独立资产：`ExtractAnimationClips` 把每个 clip 写成 `Assets/<模型目录>/<模型名>/<Clip>.anim`（`AnimationClipAsset{Version, SourceGuid, SourceClip, Clip}`、`AssetType.AnimationClip`、曲线缩略图）；重导就地覆盖保 GUID、删过期文件、不碰手写文件；模型只留 `mesh:` 子资产。`LoadClip(AssetRef|string)` 只认 `.anim` 主 GUID；`SaveAnimationClip` 保留 wrapper/清 `_clipCache`；`CreateAnimationClip`。样例 `Assets/Models/Fox/{Run,Survey,Walk}.anim` 已接控制器。


## 场景与动画（Unity 对齐）
- `Renderer` 抽象→`MeshRenderer`、`SkinnedMeshRenderer`（ModelGuid/MeshSubKey/RootBone + `Bones: List<string>`；`ResolveBonePath` 自身后祖先链；`BindBonesFromModel`；`ResolveRootBone`）。`AnimatorComponent.CreateRuntime(db)`、`ResolveClip => db.LoadClip`。
- `ModelInstantiator.Instantiate(scene, model, modelRef, pos, rot?, parent?)`：根 GO=SMR（跳过主蒙皮节点）+空 Animator；骨骼/辅助/静态网格为子对象（非蒙皮网格 `MeshFilter+MeshRenderer`，非主蒙皮节点各自 SMR），重定向骨骼路径。样例 Fox/Fox_Scout/Fox_Elder = `[Transform, SkinnedMeshRenderer, Animator(, SphereCollider)]` + 骨架子对象（root LocalScale 0.02）。
- 蒙皮仅 SMR：`skin[i]=postScale(InverseBindRow[i]*boneWorld[i]*inv(rendererWorld))`，缺骨骼退回静态绑定姿势；`MeshFilter+MeshRenderer` 永不蒙皮；`SceneRenderExtractor.ComputeSkinMatrices` 共用。
- Animator：`AnimatorBinding.CreateRuntime(ac, db)` 收集控制器所有 clip 的 `(Path,Property)` → `AnimPropertyTarget[]`（空路径=Animator 自身；默认值取场景当前 Transform；setter 用 `SetLocal*Animated` 静默不标脏；空状态层忽略 `if (layer.Data.States.Count==0) continue;`）；`AnimatorRuntime` 混合 Override/Additive，RootMotion 源=Animator 或后代 SMR 的 `SkeletonData.RootBone`。`Transform.FindInHierarchy(path)`（空路径返回自身）。
- `AnimatorDemo.lescene`：`Props`(Animator→`PropAnim`) 驱动 `DoorRig/Door`(rot)、`Lift`(pos)、`Spinner`(rot)；`Turntable`(Animator→`TurntableSpin`) 空路径驱动自身。GUID：PropAnim 920b1c29…、PropAnimController 88dd2c21…、TurntableSpin e35ca0d5…、TurntableController 0d8ee4d2…。


## Animation 面板（Unity Animation 窗口布局，`Panels/AnimationPanel.cs`）
- Dock id `animation`（图标 animator，`center` 标签组）；打开：Project 双击 `.anim`、Inspector `clip_open`、菜单 Animation→Animation Panel、`--open-animation <name>`、`--open animation`；新建 `CreateAnimationClipAsset()`。公开成员：`SetPreviewState(track,key,time)`、`SetCurvesView(bool)`、`IsRecording`、`PlayheadTime`、`IsPlayingPreview`、`IsPreviewEnabled`、`IsCurvesView`、`SelectedKeyCount`、`SelectedTrackIndex`、`SuppressesAnimatorPreview(go)`。
- 布局（对齐 Unity 截图）：Row1 `Preview` 开关 + Record 圆点 `anim_record` + 首/上/播放/下/末帧（`anim_first_frame/prev_frame/play/next_frame/last_frame`）+ 当前帧 DragInt `anim_frame`（+未保存小点）；Row2 片段下拉 `anim_clip_dropdown`（弹出片段列表 `clipitem.<i>` + `clip_settings`→Clip Settings 弹窗：`anim_name/duration/loop/fps/target`）+ 准星 `anim_target_pick`（把当前选中对象设为预览目标）+ 菱形加号 `anim_add_key` + 时间码标尺 `anim_ruler`（`0:00` 标签，`NiceTimeStep` 主刻度 + `/5` 次刻度，标签右端对齐 clamp）。Content 左列 `propW=clamp(0.32w,220,340)` 扁平属性行 `trk_row.<i>`（cube 色标 + `对象名 : Transform.Position/Rotation/Scale` + 启用复选框 `trk_enabled.<i>` + 移除 `trk_remove.<i>`）+ 宽版 `anim_add_track` Add Property；右列时间线/曲线；底部 `anim_tab_dopesheet` / `anim_tab_curves`。
- 交互：标尺 scrub 按帧；关键帧 `key.<t>.<k>` 灰/白菱形（选中加粗），单击选择、Ctrl 切换、空白拖拽框选（Ctrl 追加）、Delete 删键、成组拖动 `Snap(orig+delta/fps)`+`SortKeys`（KeyRef 追踪）、双击行按帧加键、**双击关键帧打开 Keyframe 弹窗**（`key_time/key_vx..`/`key_rx..`/`anim_del_key2`，Esc 关闭）；点击空时间线聚焦所在行。**Curves 标签**：绘制所有启用轨道 X/Y/Z 曲线（X=Danger/Y=Success/Z=Accent，选中轨加粗）、水平数值网格 + 时间竖网格；旋转轨道欧拉角按顺序 `UnwrapEuler`（±360 连续化）避免多圈跳线；关键点可拖（帧对齐改时间 + 按冻结范围映射改该分量，旋转先欧拉改再转回四元数）、双击开 Keyframe 弹窗。曲线范围冻结在 `_curveRangeFrozen/_curveRangeMin/Max`。
- 轨道启用：`AnimPropertyTrackData.Enabled`（默认 true，`ModelData.cs`）；`PoseSampler.SampleTrack`/`Sample`、`AnimationClipEditOps.Sample` 与面板 `ApplyPreview`（禁用时写回默认值）都跳过禁用轨道。UI 测试断言保存 JSON 含 `"Enabled": false`。
- Add Property 弹窗：`at_search` 过滤 + `at_list` 滚动；根 `at_pos/at_rot/at_scale`，后代 `at_pos.<i>` 等；已动画标 `animated`（点击仅选轨）。`SearchField` 编辑态不画清除按钮，测试用 Ctrl+A+Backspace 清空。
- Record：`CaptureSeen` 快照→`DetectRecordedChanges`→`RecordIfChanged`（播放头帧打键；新属性 `EnsureTrack` 帧 0 写旧值再写新值）→`ApplyPreview`→`CaptureSeen`；播放边录同样推进帧打键。
- 预览：`RuntimeWorld.UpdatePreviewAnimators(scene, dt, skip)` + `AnimationPanel.TickPreview`（`SuppressesAnimatorPreview`：预览开/非播放/面板开/root 存在且 go 与 root 互为自身或祖孙）；`ApplyPreview` 静默写入；0.4s 防抖 `Save` 在 TickPreview/Draw；`SaveAnimationClip` 后 `RebuildDependentPreviews`（清 PreviewRuntime→ApplyDefaults→EnsurePreviewAnimators）。`TickPreview` 处理 `_pendingOpenClip`（片段下拉切换）。
- `AnimationClipEditOps` 纯函数：`ClampTime/WrapOrClampTime/Sample/EnsureTrack/AddOrReplaceKey/MoveKey/SetKeyValue/DeleteKey/DeleteTrack/ClampKeys/TotalKeyCount/PropertyLabel` + 帧/引用 `Fps/SnapToFrame/FrameOf/FrameTime/TotalFrames/FindKeyNear/KeyRef/KeyRefTime/SetKeyRefTime/IndexOfKeyRef/SortKeys`。
- 图标：`UiContext` 新增 `frame-first/frame-prev/frame-next/frame-last/key-add`（实心 transport 风格，同 play/record）。
- 已知限制（docs/KnownLimitations.md）：仅方向光阴影、透明未排序、无撤销栈、无 Prefab/BlendTree/触发器事件、无后处理（仅 Tonemap）、Wireframe 未接线；关键帧仅线性/Slerp 无切线；Animation 面板无 Add Event（事件系统未实现）、无切线曲线编辑。

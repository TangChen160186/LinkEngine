# 编辑器要点

## 编辑器要点
- Dock：默认左右各 0.24、中央 0.52（与标题栏播放组同轴）；拖动在叶节点中心固定五向十字 `dock.drop.*`（距起点 26px 才显示），落在按钮上才停靠；标签右键 Float/Close。标题栏 `MenuBarH=30` 单行无 logo，`tb_play/pause/step/stop`；创建规则按 Unity（Hierarchy `+`/GameObject 菜单总建根，子级只在右键 Create Child）。`GameObject` 构造即 `Transform.Attach(this)`。
- 图标：`BuiltInIcons` 把 LE Line 全部 78 个图标数据化为 24 网格形状（`UiIconRegistry`/`UiIconBuilder`，`ui.RegisterIcon` 可加自定义），`UiContext.DrawIcon`/`IconNames` 保持旧接口，`--demo-ui 20` 总览；`CheckboxBox=14`。
- Hierarchy：`hier_search(_clear)`、行 `hier.row.N`（缩进 14，箭头区 `r.X+6..22`）、再点/F2 重命名、多选整组拖拽（`TopMostSelection`：中部改父/上下 30% 插前后/底部空白移根）、右侧眼睛 `hier_active.<ri>`（只切 SetActive，不触发选中/拖拽/双击）；测试折叠大分组并 `Wait(24)`。
- Scene：`TransformTool {View,Move,Rotate,Scale,Transform}`（Q/W/E/R/Y）；`SnapEnabled`，Move 0.25/Rotate 15/Scale 0.1；`PickAt` 图标 16px 优先再三角形，Ctrl/Shift 加选，选中橙色轮廓；图标常显 `scene.icon.light/camera.<Name>`，选中才画 `gizmo.*`；句柄长=世界/像素×86px；顶部 `SceneToolbarH=36`（`sc_toolbar`、`sc_snap_settings`、`scene.cam_info`、`sc_stats_toggle` 等），Snap 弹窗 `sc_snap_popup`；HUD 右上 `scene.hud.axes`、左上 `sc_stats`、光照图例在其下。
- 剪贴板：`_objectClipboard`（`CloneObject`/`CloneInto` 新 InstanceId）；Edit 菜单 Cut0 Copy1 Paste2 Dup3 Del4 SelectAll5 None6 Preferences7 Tags&Layers8；全局快捷键用上一帧缓存矩形门控。
- Inspector：对象头=类型图标+`insp_active`+`insp_name`（无预览图），下 `insp_tag/insp_layer` 弹窗（Add/Remove 打开 `tags`）；组件头箭头+图标+标题+启用勾选 `en_<objId>:<ci>:<Type>`+移除；字段标签列 `labelW=clamp(w*0.40,92,132)`；分组用 `SectionDivider` 常显；`AxisVec3` 用 `ui.DragFloat(..., prefix, prefixColor)` 彩色 X/Y/Z。`AssetField` 单击展开可搜索下拉、双击 `LocateAssetInProject`（只 ping 不改 Inspector/不 ClearSelection），`PopupId==uid` 再点收起；Mesh 选子资产、AnimationClip 选主资产；材质属性只在材质资产检查器编辑。Add Component 反射生成 `addcomp.row.N`。必保 id `insp_name/insp_active/pos_X`。Fox 对象只有 SMR（UI 测试用 `smr_*`）。
- Tag/Layer：`Editor.TagManager`（`ProjectSettings/TagManager.json`）；`Untagged`/layer 0 内置；删标签回 Untagged、清层回 0；面板 `TagsAndLayersPanel` id `tags`。
- Preferences 浮窗 760×720：`prefs_page_style/_fonts`、`prefs_scroll`（`_contentH` 回写）；`pref_preset_<key>`（需 `HighContrast` 命中 `UiTheme.Create`）、`pref_accent_<i>`、`pref_hex`、`pref_fs/cr/dn`、`pref_font_<slot>(_browse/_reset)`、`pref_fonts_reset_all`、`pref_reset`。


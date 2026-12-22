# 铁律（用户明确要求）

## 铁律（用户明确要求）
- **完全对齐 Unity**：动画模型与编辑器语义以 Unity 为准（骨骼=场景 Transform、仅 SMR 蒙皮、Animator 按路径驱动、dope sheet 按帧/多选/框选/成组拖动/Record/可搜索 Add Property）。
- **开发阶段不做旧数据兼容**：格式变化直接迁移现有场景/资产/测试并删除 legacy 回退（`LoadClip` 不认 `guid:anim:Name`；`AnimatorRuntime.ResolveClip` 已删）。


# 构建、回归与通用易错点

## 构建与验证
- 纯 C#（.NET 11 / 行向量 System.Numerics）Windows 3D 引擎：OpenGL 4.5 Core Forward+ + RenderGraph + ShaderGraph + BEPU v2 + 自研 SDF UI/Dock 的 Unity 风格编辑器。
- exe：`src/LinkEngine.Editor/bin/Debug/net11.0-windows/LinkEngine.Editor.exe`；构建 `dotnet build LinkEngine.sln`（被 VS 锁定时 `-o .workbuddy-ai/scratch/build_out`）。
- 回归：`--selftest`（72 逻辑）/ `--ui-test`（259，需 `--project samples/StarterProject`）/ `--input-test`（24）/ `--player-test`（19）；库测试 `dotnet run --project ui/LinkEngine.UI.Paper.Tests`（233，无窗口）。失败打印 `XXX FAIL: <name>`、`RESULT: PASS/FAIL`，退出码 1。最新计数与 demo 列表见 `docs/Automation.md`。
- UI 套件在 `ui/`（解决方案文件夹 UI，详见 `ui/README.md`）：`LinkEngine.UI.Core`（契约/基元/图标数据 BuiltInIcons/IUiRenderer/IUiTextureService/IUiFontProvider/UiInputState，零依赖）、`LinkEngine.UI.Paper`（唯一 UI 框架，仅 Core：PaperUi/UiBuilder/布局/样式/控件/overlay/PaperTheme/PaperDock）、`LinkEngine.UI.Text`、`LinkEngine.UI.OpenGL`、`LinkEngine.UI.Paper.Tests`、`LinkEngine.UI.Paper.Gallery`、`LinkEngine.UI.Paper.Demo`（共用 `ui/Shared/PaperAppHost.cs`）；**均不引用 LinkEngine.Core/Rendering**。旧 `LinkEngine.UI`/`Docking`/`Tests` 已删。Editor 只依赖 Core/Paper/Text/OpenGL，经 `GlobalUsings.cs`（`RectF=UiRect`）、`UiCompatExtensions`（仅 ToUi/ToEngine 颜色转换）、`EditorPaperTheme`（EditorStyleConfig→PaperTheme）接线；`InputRouter` 转换 UiKey/UiMouseButton 喂 `PaperUi` 输入设备 + `InputState`；`FpsHudRenderer` 在 `src/LinkEngine.Editor/Player/`。
- 截图：`EXE --project samples/StarterProject --scene <Scene> --demo-ui N --capture out.png --frames 30`（1..29；20 图标总览、28 Animation 面板配 `--scene AnimatorDemo`）；`--open-animation <name>`；`--player --project ... --scene FPSRange --stats --capture ... --frames 60`；Paper 示例 `dotnet run --project ui/LinkEngine.UI.Paper.Gallery -- --state default|menu|dialog|light [--width W --height H] --capture out.png --frames 40`、`dotnet run --project ui/LinkEngine.UI.Paper.Demo -- --state default|menu|delete|about|light ...`。


## 通用易错点
- 矩阵 `world=local*parent`、`worldRot=parentRot*localRot`、`ApplyLocalDelta(base,delta)=base*delta`，GL 不转置；欧拉 `CreateFromYawPitchRoll(yaw=Y,pitch=X,roll=Z)`，相机 `Forward=-UnitZ`。Shader 纹理 binding 从 8 起占位；`NormalUnpack` 由 XY 重建 Z。
- BEPU：盒体 4 接触点摩擦≈μg/4；逐刚体摩擦键 `(worldId,bodyHandle)`；`PhysicsWorld.SetPose` 静态体更新 Pose+Bounds。RuntimeWorld 同步用 `PhysicsBodyBinding` 缓存 `SyncedPosition/SyncedRotation`（FixedStep 前检测外部改动：静态/运动学 SetPose，动态 SetPose+清速度；Play 中缩放不重建碰撞体）。
- 玩家=动态胶囊+速度驱动+`SetBodyFriction(0.01)`+贴地-0.35；FPS 根 yaw（-Z 前）、相机子节点 `Euler(pitch,yaw,0)`；鼠标增量每帧只在 `Update` 处理一次；跳跃 0.12s 缓冲；`FpsHudState` 由 `Editor.FpsHudRenderer` 共用（仅用 IUiRenderer/IUiFontProvider）。
- `InputState` 边沿在事件到达时锁存、`NewFrame` 提升并清空；`EditorApplication.Input` 唯一入口，UI 读 `PaperUi` 自有输入设备（`InputRouter` 转发 SetPointer*/SetKey/AddInputCharacter/SetModifiers），玩法读 `InputState`；`TryGetRect` 查 Paper 上一帧命名表（元素字符串 id / `.Name` / `PublishNamedRect`）。Paper 面板要点与踩坑见 `topics/paper-ui.md`（SeedBackdrop、overlay 延迟一帧、快捷键用上一帧状态等）。
- 自动化：`EditorOptions.Automation` 隐藏窗口/关 VSync/FixedDelta=1/60；`FrameScript` 每帧；`ProjectSnapshot` 还原 `ProjectSettings/`。


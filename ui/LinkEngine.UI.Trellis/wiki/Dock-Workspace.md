[← Wiki 首页](Home.md)

# Dock 工作区（`LinkEngine.UI.Trellis.Workspace`）

`DockWorkspace` 是一个可直接放进任意 Trellis 树的面板容器控件（`FreePanel` 子类），提供类似 Unity / Visual Studio 的可停靠工作区：

- **分割树**：水平/垂直分割（`DockSplit`），可拖动的 4px 分割条；叶子是**标签井**（`DockLeaf`），多个面板以标签页堆叠。
- **浮动窗口**：标签可拖出为独立浮层窗口（`OverlayKind.Window` + 显式矩形），支持标题栏拖动、双击停靠、右下角缩放；`OpenPanelFloating` 也可直接打开浮动面板。
- **五向停靠引导**：拖动浮动窗口或标签经过某个叶子时显示上/下/左/右/中心五个投放区及高亮预览；松手即按该区域停靠（左/右生成水平分割，上/下生成垂直分割，中心合并为标签）。
- **标签页右键菜单**：`Float in New Window`（`dock.menu.float`）与 `Close`（`dock.menu.close`，仅 `Closable` 面板）。
- **面板内容持久复用**：面板内容 Widget 由 `ContentFactory` 创建一次；在停靠/浮动/标签切换之间重新挂载（`Add`/`Remove`）但实例不变，内部状态与滚动位置全部保留。
- **布局 JSON 序列化**：`SerializeLayout()` / `LoadLayout(json)`。

## 1. 最小示例

```csharp
using LinkEngine.UI.Trellis;
using LinkEngine.UI.Trellis.Workspace;

var ws = new DockWorkspace { Name = "dock.workspace" };
ws.DefaultDockLeafId = "center";

// 1) 注册面板：ContentFactory 仅在首次需要时调用一次
ws.RegisterPanel(new DockPanelInfo
{
    Id = "hierarchy", Title = "Hierarchy", Icon = "hierarchy", Closable = true,
    ContentFactory = () => new MyHierarchyPanel(),
});
ws.RegisterPanel(new DockPanelInfo { Id = "scene",  Title = "Scene",  Icon = "scene",  Closable = false, ContentFactory = () => new MyScenePanel() });
ws.RegisterPanel(new DockPanelInfo { Id = "inspector", Title = "Inspector", Icon = "inspector", ContentFactory = () => new MyInspectorPanel() });

// 2) 布局树：并排三栏，中间上下分割
var left = DockWorkspace.Leaf("left", "hierarchy");
var center = DockWorkspace.Leaf("center", "scene");
var right = DockWorkspace.Leaf("right", "inspector");
ws.SetLayout(DockWorkspace.Split(true, (left, 0.24f), (center, 0.52f), (right, 0.24f)));

// 3) 放进你的界面（通常铺满某个区域）
shell.Add(ws);
shell.Place(ws, 0, 30, width, height - 30);
```

`DockPanelInfo` 字段：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `Id` | `""` | 面板唯一标识（用于 `OpenPanel`/`ActivatePanel`/`tab.<id>` 等） |
| `Title` | `""` | 标签与浮动窗口标题 |
| `Icon` | `"component"` | 标签/窗口标题图标（`UiIconRegistry` 名称） |
| `Closable` | `true` | `false` 时标签不显示关闭按钮，右键菜单没有 Close |
| `ContentFactory` | `null` | 返回面板内容 Widget 的工厂；`GetOrCreateContent()` 惰性创建并缓存 |

## 2. 布局树 API

```csharp
public abstract class DockNode { public DockSplit Parent { get; internal set; } }

public sealed class DockLeaf : DockNode
{
    public string Id { get; set; } = "leaf";
    public List<string> Tabs { get; set; } = new();
    public string ActiveTab { get; set; } = "";
}

public sealed class DockSplit : DockNode
{
    public string Id { get; set; } = "split";
    public bool Horizontal { get; set; } = true;      // true = 左右排列；false = 上下排列
    public List<DockNode> Children { get; set; } = new();
    public List<float> Ratios { get; set; } = new();  // 与 Children 等长，归一化为 1
}

// 工厂
DockLeaf Leaf(string id, params string[] tabs);                            // ActiveTab 默认第一个
DockSplit Split(bool horizontal, params (DockNode node, float ratio)[] children);

// 工作区属性/方法
void SetLayout(DockNode root);           // 替换整棵树（关闭旧浮动窗口；保留面板实例）
void ClearLayout();
DockNode Root { get; }
IReadOnlyList<DockPanelInfo> Panels { get; }   // 注册顺序
string DefaultDockLeafId { get; set; }        // OpenPanel 未指定目标叶子时使用；回退到第一个叶子
```

- 添加一个关闭着的标签：直接编辑 `leaf.Tabs`/`leaf.ActiveTab` 后调用 `ws.InvalidateLayout()`（或用 `OpenPanel`）。
- 分割条两侧比例在拖动时保持两者之和不变（各自最小 8% 或对之和的 30% 取小）；嵌套分割树可以任意深。
- 只有一个子节点的分割节点会在删除叶子/关闭面板时自动折叠，根为单叶子时直接成为根。

## 3. 面板管理

```csharp
bool RegisterPanel/GetPanel/HasPanel
bool IsPanelOpen(string panelId);                 // 在某个叶子标签页里或在浮动窗口中
bool OpenPanel(string panelId, string targetLeafId = null, DockZone zone = DockZone.Center);
bool OpenPanelFloating(string panelId, UiRect rect);
void ActivatePanel(string panelId);               // 已停靠 → 激活其标签页；已浮动 → 提到最前
void ClosePanel(string panelId);                  // 停靠 → 移除标签并折叠空叶子；浮动 → 关闭窗口
string GetActiveTab(string leafId);
```

### `OpenPanel(panelId, targetLeafId, zone)`

- 面板未知 → `LastError = "DockWorkspace: unknown panel '…'"` 并返回 false。
- 已经打开（停靠或浮动）→ 仅 `ActivatePanel(panelId)`。
- 目标叶子 = 指定 id → `DefaultDockLeafId` → 树的第一个叶子；树为空时新建名为 `targetLeafId ?? "center"` 的叶子。
- `zone` 语义：
  - `Center`：加入目标叶子的标签列表末尾并激活。
  - `Left` / `Right`：在目标处拆出一个**水平**分割，新叶子放在目标左/右侧（0.5/0.5）。
  - `Top` / `Bottom`：在目标处拆出一个**垂直**分割，新叶子放在目标上/下侧。
- 面板若原本在其他叶子/浮窗中，会先从原位置移除（旧叶子空了会折叠/删除）。

### `OpenPanelFloating(panelId, rect)`

- `rect` 是逻辑像素世界坐标；宽高至少 `260×180`；若工作区已布局，位置会被夹取到工作区范围内（保留至少 40px 标题栏可见）。
- 浮动窗口的 Overlay 使用 `Window` + `ExplicitRect` + `CloseOnAnchorDetached=false`；窗口标题栏：图标 + 标题 + 停靠按钮（`dock` 图标，区域 `window.<id>.dock`）+ 关闭按钮（`window.<id>.close`）+ 右下角缩放手柄。双击标题栏或点击停靠按钮会回到 `DefaultDockLeafId` 的中心标签页。

```csharp
// 打开一个 760×720 的偏好设置浮窗并居中
float w = 760, h = 720;
ws.OpenPanelFloating("preferences", new UiRect((ui.Width - w) / 2f, (ui.Height - h) / 2f, w, h));
```

## 4. 交互细节

| 手势 | 行为 |
| --- | --- |
| 左键点击标签 | 激活该面板（`leaf.ActiveTab = panelId`）；点击标签上的 `×` 关闭面板 |
| 左键拖动标签（位移 > 5px） | 标签脱离当前叶子成为跟随指针的浮动窗口（`DragMode.WindowMove`），进入拖放引导；松手落点按引导区停靠，否则保留为浮动窗口 |
| 拖动浮动窗口标题栏 | 移动窗口（`ExplicitRect` 实时更新并夹取在工作区附近）；经过某个停靠叶子上方时更新引导区 |
| 松开拖动 | 若引导区有效 → 停靠到该叶子/区域；否则保留浮动 |
| 拖动分割条 | 调整相邻两个比例（`InvalidateLayout` 实时重排） |
| 浮动窗口右下角手柄拖动 | 改变窗口尺寸（最小 260×180）；标题栏双击 → 停靠回默认位置 |
| 右键标签 | 弹出菜单：`Float in New Window` / `Close` |
| 点击浮动窗口关闭按钮 | `ClosePanel(panelId)` |

**停靠引导（`DockGuideWidget`）**：`OverlayKind.Passive` 浮层，覆盖当前悬停的目标叶子，发布以下区域：

| 区域 | 说明 |
| --- | --- |
| `dock.guide` | 引导层根 |
| `dock.drop.outline` | 目标叶子高亮外框 |
| `dock.drop.center` / `.left` / `.right` / `.top` / `.bottom` | 五个投放按钮（中心 + 四向） |

`DockWorkspace` 自身发布的区域：

| 区域 | 说明 |
| --- | --- |
| `dock.<leafId>` | 叶子区域（含标签栏） |
| `dock.tabs.<leafId>` | 叶子的标签栏 |
| `dock.<leafId>.content` | 叶子当前激活面板的内容区域 |
| `tab.<panelId>` | 标签页（`TabBarHeight = 33`，宽 86..190 自适应，含 18×18 关闭按钮若可关闭） |
| `dock.splitter.<splitId>.<index>` | 分割条（`SplitterSize = 4`） |
| `window.<panelId>` | 浮动窗口根（`FloatingTitleHeight = 32`） |
| `window.<panelId>.title` / `.dock` / `.close` / `.content` | 标题栏拖动区 / 停靠按钮 / 关闭按钮 / 内容区 |
| `dock.menu.float` / `dock.menu.close` | 标签右键菜单项（显式 `MenuItemModel.Name`） |

### 面板内容体如何被放置

- **停靠**：`DockWorkspace` 把当前激活的面板内容 Widget 作为自己的直接子控件，并用 `Place(w, content.X - area.X, content.Y - area.Y, content.W, content.H)` 放进内容区域槽位（`DockWorkspace : FreePanel`，`ArrangeLeaf` 里完成）。因此面板内容应当自行填满分配到的矩形（例如继承 `FreePanel` 或重写 `MeasureCore` 返回有界最大值）。
- **浮动**：内容 Widget 成为 `DockFloatingWidget` 的子控件，由它在标题栏下方 `Arrange`。
- **不可见/非活动标签**：只有 `ActiveTab` 的内容在树中；其它标签内容被移出（保留实例与状态），切换标签时重新挂上。
- 面板内容的 `OnAttached/OnDetached` 会在切换标签/浮动/关闭时触发，可用于暂停渲染类工作（编辑器场景/游戏视口就是通过是否在树中来判断可见性）。

## 5. 状态查询与辅助

```csharp
DockNode Root { get; }
IReadOnlyList<DockPanelInfo> Panels { get; }
IReadOnlyList<DockFloating> FloatingWindows { get; }
int FloatingCount { get; }
bool IsDragging { get; }                 // 正在拖动浮动窗口
DockZone GuideZone { get; }              // 当前引导区
bool IsGuideVisible { get; }
Vector2 PointerPositionSafe { get; }
string LastError { get; }
void ResetInteraction();                 // 取消进行中的拖动/引导（异常恢复或测试夹具用）
```

`DockFloating`：`Id`、`PanelId`、`Rect`（当前窗口矩形）、`Options`（传给 Overlay 的选项）。

## 6. 布局序列化

```csharp
string json = ws.SerializeLayout();
bool ok = ws.LoadLayout(json);           // 解析失败返回 false（保留原布局）
```

JSON 结构（`DockNodeDto`）：

```json
{
  "Kind": "split",
  "Id": "split_ab12cd",
  "Horizontal": true,
  "Ratios": [0.24, 0.52, 0.24],
  "Children": [
    { "Kind": "leaf", "Id": "left",  "Tabs": ["hierarchy", "console"], "Active": "hierarchy" },
    { "Kind": "split", "Id": "split_ef34gh", "Horizontal": false, "Ratios": [0.68, 0.32],
      "Children": [
        { "Kind": "leaf", "Id": "center", "Tabs": ["scene", "game"], "Active": "scene" },
        { "Kind": "leaf", "Id": "centerBottom", "Tabs": ["project"], "Active": "project" }
      ] },
    { "Kind": "leaf", "Id": "right", "Tabs": ["inspector", "rendering"], "Active": "inspector" }
  ]
}
```

- 只序列化停靠树，不序列化浮动窗口（浮动窗口为临时状态；重新打开可用 `OpenPanelFloating`）。
- 未注册的面板 id 会在布局排列时被自动从标签列表中剔除。
- 空标签的叶子会在加载时保留（显示为空槽），需要清理可在 `LoadLayout` 后手动整理或调用 `SetLayout` 重建。

## 7. 主题与外观

`DockWorkspace` 与 `DockFloatingWidget` 使用 `UiTheme` 的 Dock 令牌：

| 令牌 | 用途 |
| --- | --- |
| `TabBarBg` / `TabActiveBg` / `TabHoverBg` | 标签栏、活动标签、悬停标签 |
| `PanelBg` / `Border` / `BorderStrong` | 面板背景与边框 |
| `FloatingBg` / `FloatingTitleBg` | 浮动窗口背景 / 标题栏 |
| `Splitter` / `SplitterHover` | 分割条 / 悬停与拖动高亮（也使用 `Accent`） |
| `Accent` / `Text` / `TextDim` / `TextDisabled` | 图标、标题、关闭按钮悬停 |
| `TabBarHeight = 33`、`FloatingTitleHeight = 32`、`SplitterSize = 4` | 固定常量（布局模块内一致） |

切换主题（`ui.Theme = ...`）后 Dock 外观在下一帧自动更新，无需重建布局树。

## 8. 测试要点（`DockTests.cs`）

`ui/LinkEngine.UI.Trellis.Tests/DockTests.cs` 覆盖：三栏布局区域宽度与比例、标签切换与内容挂载、分割条拖动、布局序列化往返、关闭面板折叠空叶子、标签右键菜单浮动、浮动窗口停靠回、标签拖出并与引导区交互。写你自己的 Dock 测试时可以复用同样的模式：

```csharp
var h = new Host();                       // 1280×720 的 UiRuntime + 事件助手
var ws = new DockWorkspace(); h.Ui.Root.Add(ws);
ws.RegisterPanel(new DockPanelInfo { Id = "a", Title = "A", ContentFactory = () => new Label("A") });
ws.RegisterPanel(new DockPanelInfo { Id = "b", Title = "B", ContentFactory = () => new Label("B") });
ws.SetLayout(DockWorkspace.Split(true, (DockWorkspace.Leaf("l", "a"), 0.5f), (DockWorkspace.Leaf("r", "b"), 0.5f)));
h.Frame();
// 用 h.Ui.TryGetRect("tab.b") / "dock.l" / "dock.splitter.<splitId>.0" 定位，模拟点击或拖动
```

> 自动化/Dock 相关的区域名清单也在 [测试与自动化](Testing-and-Automation.md) 中汇总。

## 9. 常见问题

| 问题 | 原因 / 解决 |
| --- | --- |
| 面板内容不显示或尺寸为 0 | 面板内容没有填满分配区域：继承 `FreePanel` 或重写 `MeasureCore` 返回 `(c.WidthBounded ? c.MaxWidth : 0, c.HeightBounded ? c.MaxHeight : 0)`。`DockWorkspace` 用槽位 `Place` 排布内容 |
| `OpenPanel` 返回 false | 面板没有 `RegisterPanel`；查看 `ws.LastError` |
| 切换标签后内部状态丢失 | 不要每次在 `ContentFactory` 里新建；工厂只调用一次（也可以把重要数据放外部模型） |
| 标签拖出后不会停靠 | 松手时必须在目标叶子上方且引导区有效；拖动阈值 5px；引导区只在拖动期间更新 |
| 窗口拖到屏幕外 | 浮动窗口位置受 `ClampWindowRect` 限制（工作区范围内移动，宽度不可超过右边界等） |
| `LoadLayout` 返回 false | JSON 不是 `DockNodeDto` 结构；解析失败保留旧布局 |
| 浮动窗口在关闭工作区后仍残留 | 工作区 `OnDetached` 会关闭全部浮层；不要在未附加的 `DockWorkspace` 上调用 `OpenPanelFloating` |

---

[← 渲染与后端](Rendering-and-Backends.md) · [Wiki 首页](Home.md) · [测试与自动化 →](Testing-and-Automation.md)

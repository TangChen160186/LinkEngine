[← Wiki 首页](Home.md)

# API 速查

按命名空间列出常用类型与成员；详细说明见各专题页面。所有 UI 类型位于 `ui/` 下的五个程序集，不依赖 `LinkEngine.Core`。

---

## `LinkEngine.UI.Foundation`

### 值类型与枚举（`Primitives.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `UiColor` | `R,G,B,A`；`FromHex`、`ToHex`、`ToHexRgba`、`WithAlpha`、`Lighten`、`Darken`、`Lerp`、`Luminance`、`Transparent/White/Black`、`*` 运算符 |
| `UiRect` | `X,Y,W,H`；`Left/Top/Right/Bottom/Center/TopLeft/TopRight/BottomLeft/BottomRight/Size`、`IsEmpty`、`Contains(Vector2/float,float)`、`Intersects`、`Inset(...)`、`Offset`、`Expand`、`Clip`、`Union`、`FromLTRB`、`FromCenter` |
| `UiEdges` | `Left,Top,Right,Bottom`、`Horizontal/Vertical`（推导）、隐式 `float`；`Inset(UiEdges)` |
| `UiKey` | `Unknown`、`A..Z`、`D0..D9`、`Escape, Enter, Tab, Backspace, Delete, Insert, Home, End, PageUp, PageDown, Left/Right/Up/Down, Space`、`Minus..Slash`、`LeftShift..RightAlt`、`F1..F12` |
| `UiMouseButton` | `Left, Right, Middle` |
| `UiModifiers`（Flags） | `None, Shift, Ctrl, Alt` |
| `UiCursor` | `Arrow, Hand, IBeam, SizeWE, SizeNS, SizeNWSE, SizeNESW, Crosshair, Move` |

### 绘制契约（`Graphics.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `UiSurface` | `LogicalWidth/Height`、`FramebufferWidth/Height`、`PixelRatio`；构造 `(logicalW, logicalH, fbW, fbH)` |
| `UiTextureFormat` | `R8, RGBA8` |
| `IUiTextureService` | `CreateTexture(w, h, pixels, format, linearFilter=true, clamp=true)`、`UpdateTexture(id, x, y, w, h, pixels)`、`DestroyTexture(id)` |
| `IUiBackend` | `Render(UiFrameBuffer frame, in UiSurface surface)` |
| `IUiBackendDiagnostics` | `DrawCallCount`、`VertexCount` |
| `UiCommandKind` | `Rect, Shadow, Stroke, Texture, Glyph, Line, Triangle, RotatedRect, Custom` |
| `UiCommand` | `Kind, Rect, Clip, Color, Radius, Thickness, Opacity, Angle, P0/P1/P2, U0..V1, Texture, Flags, CustomId, DataIndex` |
| `UiFrameBuffer` | `Begin(surface)`、`Push/PopClip`、`Push/PopTranslate`、`Push/PopOpacity`、`FillRect`、`StrokeRect`、`Circle`、`Shadow`、`Line`、`Triangle`、`RotatedRect`、`Texture`、`Glyph`、`Custom`、`Commands/Payloads/Count/CountOf(kind)/CurrentClip/Translation/Opacity/Surface` |

### `UiPainter`（`UiPainter.cs`）

`Begin(frame, fonts, icons)`；`Frame/Fonts/Icons`；`Push/PopClip`、`Push/PopTranslate`、`Push/PopOpacity`；`FillRect`、`StrokeRect`、`Circle`、`Shadow`、`Line`、`Triangle`、`RotatedRect`、`Texture`、`Custom`；`Font`、`LineHeight`、`TextWidth`、`TextCenterY`、`Text`、`Ellipsis`、`Label`、`DrawIcon`。

### 文本契约（`Text.cs`）

`UiGlyph`（`Codepoint, HasBitmap, X0,Y0,X1,Y1, U0,V0,U1,V1, Advance`）；`IUiFont`（`LogicalSize, Ascent, Descent, LineHeight, AtlasTexture, GetGlyph, GetKerning, Measure`）；`IFontProvider`（`SetPixelRatio, Get(logicalSize, bold, mono)`）。

### 图标（`UiIcons.cs` / `BuiltInIcons.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `UiIconDefinition` | `Name`、`Shapes`（`List<UiIconShape>`） |
| `UiIconBuilder` | `Line, Poly, Arc, Circle, Dot, FillCircle, RoundRect, FillRoundRect, Triangle`、`Definition` |
| `UiIconRegistry` | `Names/Count`、`Contains`、`this[name]`、`Register(name, Action<UiIconBuilder>)`、`Register(name, def)`、`Remove`、`TryGet`、`Get`、`GetOrFallback`、`Draw(frameBuffer, name, x, y, size, color)`、`Clone()` |
| `BuiltInIcons` | `Names`（78 个内置图标名）、`Register(registry)`、`EnsureDefault()` |
| `UiIconPainter` | `Draw(UiFrameBuffer, UiIconDefinition, x, y, size, color)` |

---

## `LinkEngine.UI.Trellis`

### 运行时（`UiRuntime.cs`）

| 成员 | 说明 |
| --- | --- |
| 构造函数 | `UiRuntime(IFontProvider fonts, UiTheme theme, UiIconRegistry icons = null)` |
| 属性 | `Fonts, Icons, Theme, Root, Overlay, FrameBuffer, Painter, Width, Height, PixelRatio, Time, FrameIndex, LastDelta` |
| 指针状态 | `PointerPosition, PointerDelta, Modifiers, LeftDown/RightDown/MiddleDown, LeftPressed/LeftReleased/... , DoubleClick, WheelDelta, LastKey, ShiftDown/CtrlDown/AltDown` |
| 目标/交互 | `Hovered, Focused, Captured, PressedWidget, Cursor, TooltipText, TooltipAnchor, IsEditing, HasBlockingOverlay, HasModal, IsDragging, DragPayload, DragPosition, DropHint` |
| 输入注入 | `SetViewport(lw, lh, ratio=1)`、`SetPointerPosition`、`SetPointerButton`、`SetPointerWheel(dy, dx=0)`、`SetKey`、`AddInputCharacter`、`SetModifiers`、`ClearInput` |
| 剪贴板 | `SetClipboard(get, set)`、`GetClipboard()`、`SetClipboardText(text)` |
| 帧驱动 | `RunFrame(float dt)` |
| 查询 | `IsKeyDown(UiKey)`、`WasKeyPressed(UiKey)`、`IsPointerOver(Widget)`、`Find(string)`、`TryGetRect(string, out UiRect)`、`PublishRegion(string, UiRect)` |
| 焦点/捕获 | `FocusWidget(Widget)`、`FocusFirstIn(Widget)`、`CapturePointer(Widget)`、`ReleasePointer(Widget)`、`InvalidateLayout()` |
| 快捷键 | `AddShortcut(key, modifiers, handler, when=null, scope=null)`、`ClearShortcuts()` |
| 拖放 | `BeginDrag(payload, source=null, ghost=null)`、`CancelDrag()` |
| 辅助类型 | `FoundElement { Found, Bounds, Center, Widget, Contains }`、`ShortcutBinding { Key, Modifiers, Handler, When, Scope }`、`IDropTarget { CanDrop, DragOver, Drop, DragLeave }` |

### 控件基类（`Widget.cs`）

- **事件对象**：`PointerEvent { Button, Position, PressPosition, Delta, Modifiers, ClickCount, Handled, Handle(), HasShift, HasCtrl, HasAlt }`；
  `WheelEvent { Position, DeltaX, DeltaY, Modifiers, Handled }`；
  `KeyEvent { Key, Modifiers, IsRepeat, Handled, HasShift, HasCtrl, HasAlt }`；
  `TextInputEvent { Text, Handled }`。
- **Widget 属性**：`Name, Parent, Children, Ui, Bounds, ContentRect, DesiredSize, IsAttached`；
  `Background, BorderColor, BorderThickness, CornerRadius, Opacity`；
  `Width, Height, MinWidth, MaxWidth, MinHeight, MaxHeight, Margin, Padding, HAlign, VAlign`；
  `IsVisible, IsEnabled, IsHitTestVisible, ClipChildren, Focusable, Tooltip, Cursor`；
  `IsEditing (virtual), IsHovered, IsFocused, IsPressed, IsEffectivelyEnabled`。
- **Widget 方法**：`Add/AddRange/Remove/Clear/BringToFront`、`Place(child, x, y, w, h)` / `Place(child, UiRect)`、`TryGetSlot(child, out slot)`、`AddBinding(Action)`、`InvalidateLayout()`、`Measure(BoxConstraints)`、`Arrange(UiRect)`、`CapturePointer/ReleasePointer/Focus/Blur`、`PublishRegion(name, rect)`。
- **Widget 虚方法**：`MeasureCore, ArrangeCore, OnPaint, OnPaintForeground, HitTestCore, OnTick, OnAttached, OnDetached, OnPointerEnter/Leave, OnPointerMove/Pressed/Released, OnPointerWheel, OnClick, OnDoubleClick, OnRightClick, OnKeyDown/Up, OnTextInput, OnFocusChanged`。
- **WidgetExtensions**：`Named(name)`、`WithTooltip(text)`、`Bind(action)`。

### 布局（`Layout.cs` / `Panels.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `Length` | `Auto, Px(v), Percent(%), Fill(weight=1), Stretch(weight=1)`、`+/- offset`、隐式 `float` |
| `UiAlign` / `UiOrientation` | `Start, Center, End, Stretch` / `Vertical, Horizontal` |
| `BoxConstraints` | `Loose(maxW,maxH)`、`Tight(w,h)`、`Infinite`、`WidthBounded/HeightBounded`、`Constrain`、`Deflate`、`WithWidthMax/WithHeightMax` |
| `Panel` | 基础容器（无布局） |
| `StackPanel` | `Orientation`（默认 Vertical）、`Spacing` |
| `WrapPanel` | `Spacing`（默认 8）、`LineSpacing`（默认 8） |
| `GridPanel` | `Columns`, `Rows`（`List<Length>`）、`ColumnSpacing`, `RowSpacing`、`Cell(child, col, row)`、`SetColumn/SetRow` |
| `FreePanel` | 绝对定位面板（子控件通过槽位 `Place`） |
| `ScrollView` | `Content`, `ScrollY`, `MaxScroll`, `LineSize`, `ShowScrollBar`, `ScrollChanged`、`ScrollToTop/ScrollToEnd/ScrollBy/EnsureVisible` |
| `KeyedList<T>` / `KeyedWrap<T>` | `(keySelector, viewFactory)`、`BindItems(source)`、`SetItems(items)`、`Reconcile()`、`Views/Items/Count`、`OnReconciled()` |

### 控件（`Widgets.cs`）

| 控件 | 主要成员 |
| --- | --- |
| `Label` | `Text, FontSize, TextColor, Bold, Mono, Align, Ellipsis, BindText` |
| `Button`（`ButtonVariant`） | `Text, Icon, Variant, FontSize, Clicked, BindEnabled` |
| `IconButton` | `Icon, IconSize, Toggled, Tint, Clicked, BindToggled, BindEnabled` |
| `Checkbox` | `Checked, Text, FontSize, Changed, BindChecked, Toggle()` |
| `Slider` | `Value, Min, Max, Format, Label, LabelWidth, Changed, BindValue` |
| `ProgressBar` | `Value01, Color` |
| `TextField` | `Text, Placeholder, Mono, FontSize, Submitted, Changed, EditingText, BindText, FocusAndSelectAll, IsEditing` |
| `NumericField` | `Value, Speed, Min, Max, Format, Prefix, PrefixColor, Mono, FontSize, Changed, BindValue, IsEditing` |
| `Dropdown` | `Options, SelectedIndex, Placeholder, ItemHeight, PopupMaxHeight, FontSize, Changed, IsOpen, BindSelected, SetOptions` |

### 浮层（`Overlay.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `OverlayKind` | `Dismissable, Modal, Passive, Window` |
| `OverlayOptions` | `Kind, Anchor, AnchorRect, AtPointer, Gap, Flip, ClampToViewport, MatchAnchorWidth, Centered, MaxHeight, Dim, CloseOnOutsidePress, CloseOnEscape, CloseOnAnchorDetached, AutoFocus, ExplicitRect, Closed` |
| `OverlayHandle` | `Content, Options, IsOpen, Close()` |
| `OverlayService` | `Entries, Count, HasBlocking, HasModal, Top, TopBlocking, HandleFor(content), Show(content, options), CloseTop(), CloseAll(), CloseAllOfKind(kind), CloseFor(content)` |

### 菜单与对话框（`Menu.cs` / `Dialogs.cs`）

| 类型 | 关键成员 |
| --- | --- |
| `MenuItemModel` | 字段 `Text, Icon, Shortcut, Action, Separator, Enabled, Checked, Name`；`Sep()` |
| `MenuList` | `(items, width=236, itemNamePrefix="menuitem.", itemHeight=28)`、`Items, FontSize` |
| `MenuPopup` | `Show(ui, anchorRect, items, width=236, prefix="menuitem.", flip=false, gap=0)`、`ShowAtPointer(ui, items, width=220, prefix="menuitem.")` |
| `DialogPanel` | `(title, message, width)`、`AddButton(label, action, name, variant=Default)` |
| `Dialogs` | `Confirm(ui, title, message, confirmText, cancelText, onConfirm, onCancel=null, width=400, confirmName="dialog.confirm", cancelName="dialog.cancel")`、`Alert(ui, title, message, okText="OK", width=400, onClose=null)` |

### 主题与动画（`Theme.cs` / `Anim.cs`）

- `UiTheme`：度量 `Name, IsLight, BaseFontSize, SmallFontSize, HeaderFontSize, CornerRadius, Density, FontSmall, FontHeader`；
  全部语义色（见 [样式与主题 §2.2](Styling-and-Theming.md)）；`InkOn(fill)`、`C(string)`、`Dark()`、`Graphite()`、`Midnight()`、`HighContrast()`、`Light()`、`Preset(name)`、`WithAccent(color)`。
- `UiEasing`：`Linear, QuadIn, QuadOut, QuadInOut, CubicIn, CubicOut, CubicInOut, BackOut, SineInOut, Spring`。
- `Anim`：`Ease(easing, t)`、`Approach(float, target, dt, speed)`、`Approach(UiColor, target, dt, speed)`。
- `Tween`：`From, To, Duration, Easing, Elapsed, Active, Value`、`Set(target)`、`Tick(dt)`。

### 文本编辑（`TextEdit.cs`）

`Text, Caret, Anchor, HasSelection, SelStart, SelEnd, SelectedText`；`BeginEdit, SetText, SetSelection, SelectAll, SetCaret, Replace, Insert, Backspace, Delete, DeleteWordBackward, Move, MoveTo, PreviousWord, NextWord, Undo, IsWordChar`。

---

## `LinkEngine.UI.Trellis.Workspace`

| 类型 | 关键成员 |
| --- | --- |
| `DockZone` | `None, Center, Left, Right, Top, Bottom` |
| `DockPanelInfo` | `Id, Title, Icon, Closable, ContentFactory, GetOrCreateContent()` |
| `DockNode` / `DockLeaf` / `DockSplit` | `Parent`；Leaf `Id, Tabs, ActiveTab`；Split `Id, Horizontal, Children, Ratios` |
| `DockFloating` | `Id, PanelId, Rect, Options` |
| `DockWorkspace` | 常量 `TabBarHeight(33), FloatingTitleHeight(32), SplitterSize(4)`；`DefaultDockLeafId, Root, Panels, FloatingWindows, FloatingCount, IsDragging, GuideZone, IsGuideVisible, LastError, PointerPositionSafe`；`RegisterPanel, GetPanel, HasPanel, Leaf, Split, SetLayout, ClearLayout, OpenPanel, OpenPanelFloating, ClosePanel, ActivatePanel, IsPanelOpen, GetActiveTab, ResetInteraction, SerializeLayout, LoadLayout` |
| `DockNodeDto` / `DockLayoutCodec` | JSON 序列化结构（`Kind, Id, Tabs, Active, Horizontal, Children, Ratios`）、`ToDto/FromDto` |

---

## `LinkEngine.UI.Text`

| 类型 | 关键成员 |
| --- | --- |
| `FontFace` | `(path)`、`Valid`、`Info` |
| `UiFont : IUiFont, IDisposable` | `(face, logicalSize, pixelRatio, textures)`、`Face, PixelSize, PixelRatio, LogicalSize, AtlasTexture, Ascent, Descent, LineHeight, Size, IntAscent, IntDescent`、`GetGlyph, GetKerning, Measure, Dispose` |
| `FontManager : IFontProvider, IDisposable` | `(textures, regular, bold, mono=null, monoBold=null)`、`PixelRatio`、`FallbackFont(bold)`、`SetPixelRatio(ratio)`、`SetFontPaths(regular, bold, mono, monoBold)`、`Get(...)`、`GetFont(...)`、`Dispose()` |

---

## `LinkEngine.UI.OpenGL`

| 类型 | 关键成员 |
| --- | --- |
| `UiBackend : IUiBackend, IUiBackendDiagnostics, IUiTextureService, IDisposable` | 构造（需当前 GL 4.5 上下文）；`LastError, PixelRatio, LogicalWidth/Height, FramebufferWidth/Height, DrawCallCount, VertexCount`；`Render(frame, surface)`、`CreateTexture/UpdateTexture/DestroyTexture`、`Dispose()` |

---

[← 最佳实践与 FAQ](Best-Practices-and-FAQ.md) · [Wiki 首页](Home.md)

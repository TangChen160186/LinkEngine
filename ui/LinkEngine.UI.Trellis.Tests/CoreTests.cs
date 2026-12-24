using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.UI.Trellis.Tests;

public static class CoreTests
{
    private sealed class Probe : Widget
    {
        public int Clicks, DoubleClicks, RightClicks, Presses, Releases, Moves, WheelEvents;
        public Vector2 LastClickPos, LastMovePos; public float LastWheel;
        public bool CaptureOnPress;
        public override void OnPointerPressed(PointerEvent e) { Presses++; if (CaptureOnPress) CapturePointer(); }
        public override void OnPointerReleased(PointerEvent e) { Releases++; }
        public override void OnPointerMove(PointerEvent e) { Moves++; LastMovePos = e.Position; }
        public override void OnClick(PointerEvent e) { Clicks++; LastClickPos = e.Position; }
        public override void OnDoubleClick(PointerEvent e) { DoubleClicks++; }
        public override void OnRightClick(PointerEvent e) { RightClicks++; }
        public override void OnPointerWheel(WheelEvent e) { WheelEvents++; LastWheel = e.DeltaY; e.Handle(); }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(40f, 40f);
    }

    private sealed class ReversedPanel : Panel
    {
        protected override Vector2 MeasureCore(BoxConstraints c)
        {
            float w = 0f, h = 0f;
            foreach (var ch in Children) { var d = ch.Measure(BoxConstraints.Loose(100f, 100f)); w += d.X; h = MathF.Max(h, d.Y); }
            return new Vector2(w, h);
        }
        protected override void ArrangeCore(UiRect rect)
        {
            float x = rect.Right;
            foreach (var ch in Children) { var d = ch.DesiredSize; x -= d.X; ch.Arrange(new UiRect(x, rect.Y, d.X, d.Y)); }
        }
    }

    private sealed class Item { public int Key; public string Name; }

    private static StackPanel VStack(Host h)
    {
        var s = new StackPanel(UiOrientation.Vertical);
        h.Ui.Root.Add(s);
        return s;
    }

    public static void Run()
    {
        LayoutTests();
        WidgetTests();
        RuntimeTests();
        TextEditTests();
        ThemeAnimTests();
    }

    // ================================================================ layout
    private static void LayoutTests()
    {
        Test.Section("layout");
        {
            var h = new Host(); var stack = new StackPanel(UiOrientation.Vertical);
            var a = new Panel { Height = 100 }; var b = new Panel { Height = Length.Fill(1) }; var c = new Panel { Height = Length.Fill(3) };
            stack.AddRange(a, b, c); h.Ui.Root.Add(stack); h.Frame();
            Test.Check("layout.fill.distributes-remaining", MathF.Abs(a.Bounds.H - 100) < 0.01f && MathF.Abs(b.Bounds.H - 125) < 0.01f && MathF.Abs(c.Bounds.H - 375) < 0.01f && MathF.Abs(c.Bounds.Y - 225) < 0.01f);
            Test.Check("layout.fill.cross-stretches", MathF.Abs(a.Bounds.W - 800) < 0.01f && MathF.Abs(b.Bounds.X) < 0.01f);
        }
        {
            var h = new Host(); var stack = new StackPanel(UiOrientation.Vertical, 10);
            var a = new Panel { Height = 50 }; var b = new Panel { Height = 50 }; stack.AddRange(a, b);
            h.Ui.Root.Add(stack); h.Frame();
            Test.Check("layout.stack.spacing", MathF.Abs(a.Bounds.Y) < 0.01f && MathF.Abs(b.Bounds.Y - 60) < 0.01f && MathF.Abs(b.Bounds.H - 50) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var row = new StackPanel(UiOrientation.Horizontal) { Height = 100 };
            var p1 = new Panel { Width = 50, Height = 20, VAlign = UiAlign.Center, HAlign = UiAlign.Start };
            var p2 = new Panel { Width = 80, Height = 100 };
            row.AddRange(p1, p2); outer.Add(row); h.Frame();
            Test.Check("layout.row.cross-center", MathF.Abs(p1.Bounds.X) < 0.01f && MathF.Abs(p1.Bounds.Y - 40) < 0.01f && MathF.Abs(p1.Bounds.H - 20) < 0.01f);
            Test.Check("layout.row.advances-main-axis", MathF.Abs(p2.Bounds.X - 50) < 0.01f && MathF.Abs(p2.Bounds.Y) < 0.01f && MathF.Abs(p2.Bounds.W - 80) < 0.01f);
            Test.Check("layout.row.explicit-cross-kept", MathF.Abs(row.Bounds.H - 100) < 0.01f && MathF.Abs(row.Bounds.W - 800) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var stack = new StackPanel(UiOrientation.Vertical) { Padding = 10, Height = 100 };
            var a = new Panel { Height = 30 }; stack.Add(a); outer.Add(stack); h.Frame();
            Test.Check("layout.padding.content-box", MathF.Abs(a.Bounds.X - 10) < 0.01f && MathF.Abs(a.Bounds.Y - 10) < 0.01f && MathF.Abs(a.Bounds.W - 780) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var wrap = new WrapPanel { Width = 300, HAlign = UiAlign.Start, Spacing = 5, LineSpacing = 5 };
            var items = new List<Panel>();
            for (int i = 0; i < 5; i++) { var p = new Panel { Width = 100, Height = 20 }; items.Add(p); wrap.Add(p); }
            outer.Add(wrap); h.Frame();
            Test.Check("layout.wrap.wraps-lines", MathF.Abs(wrap.Bounds.W - 300) < 0.01f && MathF.Abs(items[2].Bounds.Y - 25) < 0.01f && MathF.Abs(items[4].Bounds.Y - 50) < 0.01f && MathF.Abs(items[1].Bounds.X - 105) < 0.01f && MathF.Abs(wrap.Bounds.H - 70) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var grid = new GridPanel { HAlign = UiAlign.Start };
            grid.Columns.Add(100f); grid.Columns.Add(Length.Fill(1)); grid.Columns.Add(Length.Fill(2));
            grid.Rows.Add(40f);
            var a = grid.Cell(new Panel(), 0, 0); var b = grid.Cell(new Panel(), 1, 0); var c = grid.Cell(new Panel(), 2, 0);
            outer.Add(grid); h.Frame();
            Test.Check("layout.grid.fixed-and-fill-columns", MathF.Abs(a.Bounds.W - 100) < 0.02f && MathF.Abs(b.Bounds.X - 100) < 0.02f && MathF.Abs(b.Bounds.W - 700f / 3f) < 0.05f && MathF.Abs(c.Bounds.X - (100f + 700f / 3f)) < 0.05f && MathF.Abs(c.Bounds.W - 1400f / 3f) < 0.05f);
            Test.Check("layout.grid.row-height", MathF.Abs(a.Bounds.H - 40) < 0.01f && MathF.Abs(c.Bounds.H - 40) < 0.01f);
        }
        {
            var h = new Host(); var free = new FreePanel(); h.Ui.Root.Add(free);
            var child = new Panel { Name = "placed" }; free.Place(child, 10, 20, 100, 30); h.Frame();
            Test.Check("layout.free.slot", MathF.Abs(child.Bounds.X - 10) < 0.01f && MathF.Abs(child.Bounds.Y - 20) < 0.01f && MathF.Abs(child.Bounds.W - 100) < 0.01f && MathF.Abs(child.Bounds.H - 30) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var l = new Label("Hello") { Width = Length.Percent(50), HAlign = UiAlign.Start }; outer.Add(l); h.Frame();
            Test.Check("layout.percent.of-available", MathF.Abs(l.Bounds.W - 400) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var sv = new ScrollView { Height = 200 };
            var content = new StackPanel(UiOrientation.Vertical);
            var rows = new List<Panel>();
            for (int i = 0; i < 30; i++) { var r = new Panel { Height = 30 }; rows.Add(r); content.Add(r); }
            sv.Content = content; outer.Add(sv); h.Frame();
            Test.Check("layout.scroll.arranges-content", MathF.Abs(sv.Bounds.H - 200) < 0.01f && MathF.Abs(content.Bounds.H - 900) < 0.01f && MathF.Abs(sv.MaxScroll - 700) < 0.01f);
            h.Move(sv.Bounds.Center.X, sv.Bounds.Center.Y);
            h.Wheel(-1); h.Frame();
            Test.Check("layout.scroll.wheel-scrolls", MathF.Abs(sv.ScrollY - 42) < 0.01f && MathF.Abs(content.Bounds.Y - (sv.Bounds.Y - 42)) < 0.01f && MathF.Abs(rows[0].Bounds.Y - (sv.Bounds.Y - 42)) < 0.01f);
            h.Wheel(5); h.Frame();
            Test.Check("layout.scroll.clamps-top", MathF.Abs(sv.ScrollY) < 0.01f);
            sv.ScrollToEnd(); h.Frame();
            Test.Check("layout.scroll.end", MathF.Abs(sv.ScrollY - 700) < 0.01f && MathF.Abs(content.Bounds.Y - (sv.Bounds.Y - 700)) < 0.01f);
            sv.EnsureVisible(300, 30); h.Frame();
            Test.Check("layout.scroll.ensure-visible", MathF.Abs(sv.ScrollY - 300) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var p = new Panel { Width = 200, MaxWidth = 50, Height = 10, HAlign = UiAlign.Start };
            var q = new Panel { MinWidth = 120, Height = 10, HAlign = UiAlign.Start };
            outer.AddRange(p, q); h.Frame();
            Test.Check("layout.min-max.constraints", MathF.Abs(p.Bounds.W - 50) < 0.01f && MathF.Abs(q.Bounds.W - 120) < 0.01f);
        }
    }

    // ================================================================ widgets & bindings
    private static void WidgetTests()
    {
        Test.Section("widgets");
        {
            var h = new Host(); var outer = VStack(h);
            string text = "one"; var lbl = new Label { Name = "lbl", HAlign = UiAlign.Start }; lbl.BindText(() => text); outer.Add(lbl); h.Frame();
            float w1 = lbl.Bounds.W;
            text = "a much longer label"; h.Frame();
            Test.Check("binding.label.updates-and-invalidates", w1 > 0 && lbl.Bounds.W > w1 && h.Rect("lbl").W == lbl.Bounds.W);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            int clicks = 0; var btn = new Button("Go", () => clicks++) { Name = "btn" }; fr.Place(btn, 10, 10, 100, 28); h.Frame();
            h.ClickWidget(btn);
            Test.Check("button.click-fires-once", clicks == 1);
            h.ClickWidget(btn);
            Test.Check("button.click-fires-again", clicks == 2);
            btn.IsEnabled = false; h.ClickWidget(btn);
            Test.Check("button.disabled-ignores-click", clicks == 2);
            btn.IsEnabled = true; h.MoveTo(btn);
            Test.Check("button.hover-state", btn.IsHovered);
            h.Move(1, 1);
            Test.Check("button.hover-clears", !btn.IsHovered);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            bool? changed = null; bool model = false;
            var cb = new Checkbox("Enable", false, v => { changed = v; model = v; }) { Name = "cb" }; cb.BindChecked(() => model, v => { }); fr.Place(cb, 10, 10, 160, 24); h.Frame();
            h.ClickWidget(cb);
            Test.Check("checkbox.click-toggles", cb.Checked && changed == true);
            model = false; h.Frame();
            Test.Check("checkbox.bind-pulls-state", !cb.Checked);
            h.ClickWidget(cb);
            Test.Check("checkbox.click-toggles-back", cb.Checked && model);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            float value = 0f; var s = new Slider("Exposure", 0f, 0f, 1f, v => value = v) { Name = "sl" }; fr.Place(s, 10, 10, 260, 26); h.Frame();
            float cy = s.Bounds.Center.Y;
            h.Click(10 + 78 + 136 * 0.5f, cy);
            Test.Check("slider.click-sets-value", value > 0.4f && value < 0.6f && MathF.Abs(s.Value - value) < 1e-4f);
            float x0 = 10 + 78 + 136 * 0.2f;
            h.Press(x0, cy); float beforeDrag = s.Value;
            h.Move(x0 + 40, cy); h.Release(x0 + 40, cy);
            Test.Check("slider.drag-updates-value", s.Value > beforeDrag + 0.2f && MathF.Abs(value - s.Value) < 1e-4f);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            string submitted = null; var tf = new TextField { Name = "tf", Placeholder = "Name" }; tf.Submitted = s => submitted = s;
            fr.Place(tf, 10, 10, 220, 28); h.Frame();
            h.ClickWidget(tf);
            Test.Check("textfield.click-focuses-and-edits", tf.IsFocused && h.Ui.IsEditing && h.Ui.Focused == tf);
            h.Type("abc");
            Test.Check("textfield.typing-appends", tf.Text == "abc");
            h.Key(UiKey.Enter);
            Test.Check("textfield.enter-submits-and-blurs", submitted == "abc" && !tf.IsFocused && !h.Ui.IsEditing);
            h.ClickWidget(tf); h.Type("zz"); h.Key(UiKey.Escape);
            Test.Check("textfield.esc-reverts", tf.Text == "abc" && !tf.IsFocused);
            h.ClickWidget(tf); h.Key(UiKey.A, ctrl: true); h.Type("X");
            Test.Check("textfield.ctrl-a-replaces", tf.Text == "X");
            h.Key(UiKey.End); h.Key(UiKey.A, ctrl: true); h.Key(UiKey.C, ctrl: true);
            Test.Check("textfield.ctrl-c-copies", h.Clipboard == "X");
            h.Key(UiKey.End); h.Key(UiKey.V, ctrl: true);
            Test.Check("textfield.ctrl-v-pastes", tf.Text == "XX");
            h.Key(UiKey.Backspace);
            Test.Check("textfield.backspace", tf.Text == "X");
            h.Key(UiKey.Home); h.Key(UiKey.Delete);
            Test.Check("textfield.delete", tf.Text == "");
            h.Key(UiKey.Enter);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            string model = "model"; var tf = new TextField { Name = "tf" }; h.Frame();
            tf.BindText(() => model, v => model = v);
            fr.Place(tf, 10, 10, 200, 28); h.Frame();
            Test.Check("textfield.bind-pulls", tf.Text == "model");
            h.ClickWidget(tf); model = "changed-while-editing"; h.Frame();
            Test.Check("textfield.bind-does-not-overwrite-while-editing", tf.EditingText == "model");
            h.Type("!"); h.Frame();
            Test.Check("textfield.bind-writes-through", model == "model!");
            h.Key(UiKey.Enter);
            Test.Check("textfield.bind-commits", tf.Text == "model!" && model == "model!");
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            float changed = 0f; var nf = new NumericField(1f, v => changed = v, 0.5f, 0f, 100f, "0.##") { Name = "nf" };
            fr.Place(nf, 10, 10, 100, 26); h.Frame();
            h.ClickWidget(nf);
            Test.Check("numeric.click-enters-edit", nf.IsEditing && h.Ui.IsEditing);
            h.Key(UiKey.A, ctrl: true); h.Type("7"); h.Key(UiKey.Enter);
            Test.Check("numeric.typed-value-commits", MathF.Abs(nf.Value - 7f) < 0.001f && MathF.Abs(changed - 7f) < 0.001f && !nf.IsEditing && !h.Ui.IsEditing);
            h.ClickWidget(nf); h.Key(UiKey.A, ctrl: true); h.Type("99"); h.Key(UiKey.Escape);
            Test.Check("numeric.esc-reverts", MathF.Abs(nf.Value - 7f) < 0.001f && !nf.IsEditing);
            float cx = nf.Bounds.Center.X, cy = nf.Bounds.Center.Y; float before = nf.Value;
            h.Press(cx, cy); h.Move(cx + 40, cy); h.Release(cx + 40, cy);
            Test.Check("numeric.drag-scrubs-value", nf.Value > before + 15f && !nf.IsEditing);
            h.Frame();
            Test.Check("numeric.drag-does-not-enter-edit", !nf.IsEditing);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            int selected = -1; var dd = new Dropdown(new[] { "Low", "Medium", "High" }, 1, i => selected = i) { Name = "dd" };
            fr.Place(dd, 10, 10, 150, 27); h.Frame();
            h.ClickWidget(dd);
            Test.Check("dropdown.opens-popup", h.Ui.HasBlockingOverlay && h.Has("dd.item.0") && h.Has("dd.item.2"));
            var item2 = h.Rect("dd.item.2");
            h.Click(item2.Center.X, item2.Center.Y);
            Test.Check("dropdown.item-selects-and-closes", selected == 2 && dd.SelectedIndex == 2 && !h.Ui.HasBlockingOverlay);
            h.ClickWidget(dd);
            Test.Check("dropdown.reopens", h.Ui.HasBlockingOverlay);
            h.Click(500, 400);
            Test.Check("dropdown.outside-click-closes", !h.Ui.HasBlockingOverlay && selected == 2);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var items = new List<Item>();
            for (int i = 0; i < 3; i++) items.Add(new Item { Key = i, Name = "row" + i });
            var list = new KeyedList<Item>(i => i.Key, i => new Label(i.Name) { Name = "row." + i.Key });
            var snapshot = new List<Item>();
            list.BindItems(() => { snapshot.Clear(); snapshot.AddRange(items); return snapshot; });
            outer.Add(list); h.Frame();
            Test.Check("keyedlist.builds-rows", list.Children.Count == 3 && h.Has("row.0") && h.Has("row.2"));
            var widget1 = list.Views[1];
            items.Insert(0, new Item { Key = 9, Name = "row9" }); h.Frame();
            Test.Check("keyedlist.reconciles-insert-and-reuses", list.Children.Count == 4 && ReferenceEquals(list.Views[2], widget1) && h.Has("row.9"));
            items.RemoveAll(i => i.Key == 1); h.Frame();
            Test.Check("keyedlist.reconciles-removal", list.Children.Count == 3 && !h.Has("row.1") && !list.Children.Contains(widget1));
        }
        {
            var h = new Host(); var outer = VStack(h);
            var wrap = new WrapPanel { Width = 300, HAlign = UiAlign.Start, Spacing = 5, LineSpacing = 5 };
            var items = new List<Item>(); for (int i = 0; i < 5; i++) items.Add(new Item { Key = i, Name = "card" + i });
            var grid = new KeyedWrap<Item>(i => i.Key, i => new Panel { Width = 100, Height = 20 }) { Spacing = 5, LineSpacing = 5 };
            grid.BindItems(() => items);
            wrap.Add(grid); outer.Add(wrap); h.Frame();
            Test.Check("keyedwrap.wraps-cards", grid.Children.Count == 5 && MathF.Abs(grid.Children[2].Bounds.Y - 25) < 0.01f && MathF.Abs(grid.Children[1].Bounds.X - 105) < 0.01f);
        }
    }

    // ================================================================ runtime: input, focus, overlays, tooltips, shortcuts
    private static void RuntimeTests()
    {
        Test.Section("runtime");
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var probe = new Probe { Name = "probe" }; fr.Place(probe, 10, 10, 80, 40);
            var popup = new Panel { Width = 120, Height = 80, Name = "pop" };
            h.Frame();
            var handle = h.Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new UiRect(0, 300, 0, 0) }); h.Frame();
            Test.Check("overlay.layout-anchor", !popup.Bounds.IsEmpty && MathF.Abs(popup.Bounds.X - 4) < 0.01f && MathF.Abs(popup.Bounds.Y - 304) < 0.01f);
            h.ClickWidget(probe);
            Test.Check("overlay.outside-press-dismisses-and-falls-through", !handle.IsOpen && probe.Clicks == 1);
            var h2 = h.Ui.Overlay.Show(new Panel { Width = 120, Height = 80 }, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new UiRect(0, 300, 0, 0) }); h.Frame();
            h.Click(60, 340);
            Test.Check("overlay.inside-press-keeps-open", h2.IsOpen);
            h.Key(UiKey.Escape);
            Test.Check("overlay.esc-closes", !h2.IsOpen);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var probe = new Probe(); fr.Place(probe, 10, 10, 80, 40);
            var modal = new Panel { Width = 100, Height = 60 }; h.Frame();
            var handle = h.Ui.Overlay.Show(modal, new OverlayOptions { Kind = OverlayKind.Modal, Centered = true, CloseOnOutsidePress = false }); h.Frame();
            Test.Check("overlay.modal-centered", MathF.Abs(modal.Bounds.X - 350) < 0.5f && MathF.Abs(modal.Bounds.Y - 270) < 0.5f && h.Ui.HasModal);
            h.ClickWidget(probe);
            Test.Check("overlay.modal-blocks-underlying", handle.IsOpen && probe.Clicks == 0);
            h.Key(UiKey.Escape);
            Test.Check("overlay.modal-esc-closes", !handle.IsOpen && !h.Ui.HasModal);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var probe = new Probe(); fr.Place(probe, 10, 10, 80, 40); h.Frame();
            var content = new Panel { Width = 100, Height = 100 };
            var handle = h.Ui.Overlay.Show(content, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new UiRect(100, 560, 80, 20), Gap = 4 }); h.Frame();
            Test.Check("overlay.flips-above-when-no-space", MathF.Abs(content.Bounds.Y - 456) < 0.01f);
            handle.Close();
            var wide = new Panel { Height = 40 };
            var handle2 = h.Ui.Overlay.Show(wide, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new UiRect(760, 300, 250, 20), MatchAnchorWidth = true, Flip = false }); h.Frame();
            Test.Check("overlay.clamps-x-and-matches-width", MathF.Abs(wide.Bounds.W - 250) < 0.01f && MathF.Abs(wide.Bounds.X - (800 - 250 - 4)) < 0.01f);
            handle2.Close();
            var fixedContent = new Panel();
            var handle3 = h.Ui.Overlay.Show(fixedContent, new OverlayOptions { Kind = OverlayKind.Window, ExplicitRect = new UiRect(50, 60, 200, 120) }); h.Frame();
            Test.Check("overlay.explicit-rect", fixedContent.Bounds == new UiRect(50, 60, 200, 120));
            handle3.Close(); h.Frame();
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var tip = new Label("Hover") { Tooltip = "Tip text", Name = "tip", Width = 100, Height = 30 }; fr.Place(tip, 10, 10, 100, 30); h.Frame();
            h.MoveTo(tip);
            for (int i = 0; i < 10; i++) h.Frame(1f / 60f); // 0.167 s
            Test.Check("tooltip.not-before-delay", h.Ui.TooltipText == "" && !h.Has("tooltip"));
            for (int i = 0; i < 14; i++) h.Frame(1f / 60f); // total 0.4 s
            Test.Check("tooltip.shown-after-delay", h.Ui.TooltipText == "Tip text" && h.Has("tooltip"));
            h.Move(500, 500);
            Test.Check("tooltip.hides-on-leave", h.Ui.TooltipText == "" && !h.Has("tooltip"));
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            int fired = 0;
            h.Ui.AddShortcut(UiKey.S, UiModifiers.Ctrl, () => fired++);
            var tf = new TextField { Name = "tf" }; fr.Place(tf, 10, 10, 200, 28); h.Frame();
            h.Key(UiKey.S);
            Test.Check("shortcut.requires-modifier", fired == 0);
            h.Key(UiKey.S, ctrl: true);
            Test.Check("shortcut.ctrl-fires", fired == 1);
            h.ClickWidget(tf); h.Key(UiKey.S, ctrl: true);
            Test.Check("shortcut.suppressed-while-text-editing", fired == 1 && tf.IsFocused);
            h.Click(600, 500); h.Key(UiKey.S, ctrl: true);
            Test.Check("shortcut.fires-after-blur", fired == 2 && !tf.IsFocused);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var a = new TextField { Name = "a" }; var b = new TextField { Name = "b" };
            fr.Place(a, 10, 10, 150, 28); fr.Place(b, 10, 50, 150, 28); h.Frame();
            h.ClickWidget(a);
            Test.Check("focus.first-field", a.IsFocused);
            h.Key(UiKey.Tab);
            Test.Check("focus.tab-moves-next", b.IsFocused && !a.IsFocused);
            h.Key(UiKey.Tab, shift: true);
            Test.Check("focus.shift-tab-moves-back", a.IsFocused && !b.IsFocused);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var probe = new Probe { Name = "p" }; fr.Place(probe, 10, 10, 60, 60); h.Frame();
            h.ClickWidget(probe); h.ClickWidget(probe);
            Test.Check("pointer.double-click-synthesized", probe.Clicks == 2 && probe.DoubleClicks == 1);
            for (int i = 0; i < 40; i++) h.Frame(); // leave double-click window
            h.ClickWidget(probe);
            Test.Check("pointer.slow-clicks-not-double", probe.Clicks == 3 && probe.DoubleClicks == 1);
            h.RightClickWidget(probe);
            Test.Check("pointer.right-click", probe.RightClicks == 1);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var probe = new Probe { CaptureOnPress = true }; fr.Place(probe, 10, 10, 40, 40); h.Frame();
            h.Press(20, 20);
            Test.Check("pointer.capture-on-press", h.Ui.Captured == probe);
            h.Move(300, 300); h.Move(350, 320);
            Test.Check("pointer.capture-receives-moves-outside", probe.Moves == 3 && probe.LastMovePos == new Vector2(350, 320));
            h.Release(350, 320);
            Test.Check("pointer.release-outside-no-click-and-uncaptures", probe.Clicks == 0 && probe.Releases == 1 && h.Ui.Captured == null);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var a = new TextField { Name = "a" }; fr.Place(a, 10, 10, 150, 28); h.Frame();
            h.ClickWidget(a);
            var other = new TextField { Name = "other" };
            var handle = h.Ui.Overlay.Show(other, new OverlayOptions { Kind = OverlayKind.Modal, Centered = true, AutoFocus = true }); h.Frame();
            Test.Check("overlay.autofocus-focuses-content", other.IsFocused && h.Ui.Focused == other);
            handle.Close(); h.Frame();
            Test.Check("overlay.close-restores-focus", a.IsFocused && h.Ui.Focused == a);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr); h.Frame();
            var rev = new ReversedPanel(); rev.Name = "rev";
            var c1 = new Panel { Width = 50, Height = 20 }; var c2 = new Panel { Width = 50, Height = 20 };
            rev.AddRange(c1, c2); fr.Place(rev, 0, 0, 800, 100); h.Frame();
            Test.Check("custom.layout-panel-arranges-children", MathF.Abs(c1.Bounds.X - 750) < 0.01f && MathF.Abs(c2.Bounds.X - 700) < 0.01f && MathF.Abs(c1.Bounds.W - 50) < 0.01f);
        }
        {
            var h = new Host(); var outer = VStack(h);
            var lbl = new Label("Hello") { HAlign = UiAlign.Start }; outer.Add(lbl); h.Frame();
            // stub font: 5 chars * 0.55 * 16 = 44 wide, line height = ceil(16 * 1.3) = 21
            Test.Check("custom.measure-uses-content-size", MathF.Abs(lbl.Bounds.W - 44f) < 0.5f && MathF.Abs(lbl.Bounds.H - 21f) < 0.01f);
        }
        {
            var h = new Host(); var fr = new FreePanel(); h.Ui.Root.Add(fr);
            var disabled = new Probe { IsEnabled = false }; fr.Place(disabled, 10, 10, 60, 60); h.Frame();
            h.ClickWidget(disabled);
            Test.Check("input.disabled-widget-ignored", disabled.Presses == 0 && disabled.Clicks == 0);
            disabled.IsVisible = false; h.Frame(); h.ClickWidget(disabled);
            Test.Check("input.invisible-widget-ignored", disabled.Clicks == 0);
        }
    }

    // ================================================================ text edit model
    private static void TextEditTests()
    {
        Test.Section("textedit");
        var e = new TextEdit(); e.BeginEdit("hello world  foo");
        Test.Check("textedit.begin-caret-at-end", e.Caret == 16 && !e.HasSelection);
        e.SelectAll(); e.Insert("abc");
        Test.Check("textedit.selection-replace", e.Text == "abc" && e.Caret == 3 && e.Anchor == 3);
        e.Backspace(); Test.Check("textedit.backspace", e.Text == "ab" && e.Caret == 2);
        e.SetCaret(0, false); e.Delete(); Test.Check("textedit.delete", e.Text == "b");
        e.Undo(); Test.Check("textedit.undo", e.Text == "ab");
        e.BeginEdit("hello world  foo");
        e.SetCaret(0, false);
        e.Move(1, false, byWord: true); Test.Check("textedit.next-word", e.Caret == 6);
        e.Move(1, false, byWord: true); Test.Check("textedit.next-word-skips-spaces", e.Caret == 13);
        e.Move(-1, false, byWord: true); Test.Check("textedit.prev-word", e.Caret == 6);
        e.SetCaret(2, false); e.Move(1, true, byWord: true);
        Test.Check("textedit.extend-selection-by-word", e.SelStart == 2 && e.SelEnd == 6 && e.SelectedText == "llo ");
        e.Move(-1, false);
        Test.Check("textedit.arrow-collapses-selection", !e.HasSelection && e.Caret == 2);
    }

    // ================================================================ theme & animation
    private static void ThemeAnimTests()
    {
        Test.Section("theme-anim");
        var light = UiTheme.Preset("light");
        Test.Check("theme.presets", light.IsLight && UiTheme.Preset("midnight").Name == "Midnight" && UiTheme.Preset("highcontrast").Name == "HighContrast" && UiTheme.Preset("nope").Name == "Graphite");
        var accent = UiColor.FromHex("#FF8800");
        var t = UiTheme.Graphite().WithAccent(accent);
        Test.Check("theme.with-accent-derives", t.Accent == accent && t.AccentHover.G > accent.G && t.AccentSoft.R == accent.R && MathF.Abs(t.AccentSoft.A - 0.22f) < 0.001f && MathF.Abs(t.Selection.A - 0.30f) < 0.001f && t.InputFocus == accent);
        Test.Check("theme.ink-contrast", t.InkOn(UiColor.FromHex("#F0F0F0")).Luminance < 0.2f && t.InkOn(UiColor.FromHex("#102030")) == UiColor.White);
        Test.Check("anim.ease-endpoints", MathF.Abs(Anim.Ease(UiEasing.CubicOut, 0f)) < 1e-6f && MathF.Abs(Anim.Ease(UiEasing.CubicOut, 1f) - 1f) < 1e-6f && Anim.Ease(UiEasing.QuadIn, 0.5f) < 0.5f);
        Test.Check("anim.approach-converges", Anim.Approach(0f, 10f, 1f / 60f, 1000f) > 9.99f);
        var tw = new Tween(0.2f);
        tw.Set(10f);
        Test.Check("tween.first-set-snaps", tw.Value == 10f && !tw.Active);
        tw.Set(20f);
        Test.Check("tween.animates-from-current", tw.Active && tw.Value == 10f);
        tw.Tick(0.1f);
        Test.Check("tween.midway-between", tw.Value > 10f && tw.Value < 20f);
        tw.Tick(0.2f);
        Test.Check("tween.snaps-at-end", !tw.Active && tw.Value == 20f);
    }
}

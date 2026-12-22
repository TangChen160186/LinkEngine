using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.UI.Paper.Tests;

internal static partial class Program
{
    private static void SetCtrl(Sim sim, bool ctrl) => sim.SetModifiers(false, ctrl, false);

    private static void TestWidgets()
    {
        // ---- buttons
        {
            var theme = PaperTheme.Dark();
            var sim = new Sim(400, 200, theme);
            int clicks = 0, disabledClicks = 0, iconClicks = 0; int priId = 0, okId = 0, disId = 0;
            void Build()
            {
                var ui = sim.Ui;
                var ok = ui.Button("ok", "OK", () => clicks++).Position(10, 10);
                var pri = ui.Button("pri", "Primary", variant: ButtonVariant.Primary).Position(10, 60);
                var dis = ui.Button("dis", "Disabled", () => disabledClicks++, enabled: false).Position(10, 110);
                var ib = ui.IconButton("ib", "plus", () => iconClicks++, tooltip: "Add").Position(120, 10);
                okId = ok.ElementId; priId = pri.ElementId; disId = dis.ElementId;
            }
            sim.Frames(2, Build);
            var okR = sim.Rect("ok");
            Check("button rect natural", okR.H == 26f && okR.W > 30f && okR.W < 60f, Fmt(okR));
            Check("button primary style", sim.Ui.GetElementStyle(priId).BackgroundColor == theme.Accent && sim.Ui.GetElementStyle(priId).TextColor == theme.InkOn(theme.Accent));
            Check("button default style", sim.Ui.GetElementStyle(okId).BackgroundColor == theme.ButtonBg);
            Check("button disabled style", sim.Ui.GetElementStyle(disId).Opacity < 1f);
            sim.Click(Build, "ok");
            Check("button click", clicks == 1, $"clicks={clicks}");
            sim.Click(Build, "dis");
            Check("disabled button ignores click", disabledClicks == 0);
            sim.Click(Build, "ib");
            Check("icon button click", iconClicks == 1, $"iconClicks={iconClicks}");
            var ibR = sim.Rect("ib");
            Check("icon button square", Near(ibR.W, ibR.H) && ibR.H >= 26f, Fmt(ibR));
        }
        // ---- checkbox & switch
        {
            var sim = new Sim(400, 200);
            bool flag = false;
            void Build()
            {
                sim.Ui.Checkbox("cb", () => flag, v => flag = v, "Enable feature").Position(20, 20);
                sim.Ui.Checkbox("sw", () => flag, v => flag = v, "Switch", style: ToggleStyle.Switch).Position(20, 60);
            }
            sim.Frames(2, Build);
            sim.Click(Build, "cb");
            Check("checkbox toggles on", flag);
            sim.Click(Build, "cb");
            Check("checkbox toggles off", !flag);
            sim.Click(Build, "sw");
            Check("switch toggles on", flag);
            // Space on the focused checkbox toggles it
            sim.Click(Build, "cb"); // flag true -> false, focus on cb
            Check("checkbox third click toggles off", !flag);
            sim.KeyTap(Build, UiKey.Space);
            Check("checkbox Space toggles", flag, $"flag={flag}");
        }
        // ---- slider
        {
            var sim = new Sim(400, 200);
            float val = 50f;
            void Build() { sim.Ui.Slider("sl", () => val, v => val = v, 0f, 100f).Position(20, 20).Width(220); }
            sim.Frames(2, Build);
            var tr = sim.Rect("sl.track");
            Check("slider track geometry", Near(tr.W, 220f - 44f - 8f, 0.1f) && Near(tr.H, 20f), Fmt(tr));
            var valRect = sim.Rect("sl.value");
            int valGlyphs = 0;
            foreach (var c in sim.Ui.DrawList.Commands)
                if (c.Kind == UiDrawCommandKind.Glyph && c.Color == sim.Ui.Theme.TextDim && c.Rect.X >= valRect.X - 0.5f && c.Rect.X < valRect.Right) valGlyphs++;
            Check("slider value label shows formatted number", valGlyphs == 2, $"glyphs={valGlyphs} valueRect={Fmt(valRect)}");
            float x75 = tr.X + 7f + 0.75f * (tr.W - 14f);
            sim.ClickAt(Build, x75, tr.Center.Y);
            Check("slider click sets value", Near(val, 75f, 0.1f), $"val={val}");
            float x25 = tr.X + 7f + 0.25f * (tr.W - 14f), x60 = tr.X + 7f + 0.6f * (tr.W - 14f);
            sim.MoveTo(new Vector2(x25, tr.Center.Y)); sim.Frames(2, Build);
            sim.Down(); sim.Frame(Build);
            Check("slider press sets value", Near(val, 25f, 0.1f), $"val={val}");
            sim.MoveTo(new Vector2(x60, tr.Center.Y)); sim.Frame(Build);
            Check("slider drag updates value", Near(val, 60f, 0.1f), $"val={val}");
            sim.Up(); sim.Frame(Build);
            Check("slider value label registered", sim.HasRect("sl.value"));
        }
        // ---- progress bar
        {
            var theme = PaperTheme.Dark();
            var sim = new Sim(400, 200, theme);
            void Build() { sim.Ui.ProgressBar("pb", 0.5f).Position(20, 60).Width(200); }
            sim.Frame(Build);
            bool found = false;
            foreach (var c in sim.Ui.DrawList.Commands)
                if (c.Kind == UiDrawCommandKind.Rect && Near(c.Rect.W, 100f, 0.2f) && Near(c.Rect.H, 6f) && Near(c.Rect.X, 20f) && c.Color == theme.Accent) found = true;
            Check("progress bar half fill drawn", found);
        }
        // ---- text field
        {
            var sim = new Sim(400, 200);
            string text = "abc";
            void Build() { sim.Ui.TextField("tf", () => text, v => text = v, "placeholder").Position(20, 20).Width(200); }
            sim.Frames(2, Build);
            Check("textfield initial draw", sim.HasRect("tf") && !sim.Ui.IsEditing);
            sim.Click(Build, "tf");
            Check("textfield begins editing on click", sim.Ui.IsEditing);
            sim.Type(Build, "d");
            Check("textfield appends typed text", text == "abcd", text);
            sim.KeyTap(Build, UiKey.Backspace);
            Check("textfield backspace", text == "abc", text);
            sim.Type(Build, "xy");
            Check("textfield setter called live", text == "abcxy", text);
            sim.KeyTap(Build, UiKey.Escape);
            Check("textfield escape reverts", text == "abc", text);
            sim.Type(Build, "q");
            Check("textfield typing after escape restarts edit", text == "abcq", text);
            SetCtrl(sim, true); sim.KeyTap(Build, UiKey.A); SetCtrl(sim, false);
            sim.Type(Build, "hi");
            Check("textfield Ctrl+A replace", text == "hi", text);
            sim.Type(Build, "!");
            sim.KeyTap(Build, UiKey.Enter);
            Check("textfield enter commits", text == "hi!");
            sim.KeyTap(Build, UiKey.Enter); // Enter while not editing: starts editing with original snapshot (no text change)
            sim.KeyTap(Build, UiKey.Enter);
            Check("textfield enter toggles edit without changing text", text == "hi!");
            // click near the left edge places the caret at 0
            var r = sim.Rect("tf");
            sim.MoveTo(new Vector2(r.X + 9f, r.Center.Y)); sim.Frames(2, Build);
            sim.Down(); sim.Frame(Build); sim.Up(); sim.Frame(Build);
            sim.Type(Build, "A");
            Check("textfield click places caret", text == "Ahi!", text);
            // clipboard
            SetCtrl(sim, true); sim.KeyTap(Build, UiKey.A); sim.KeyTap(Build, UiKey.C); SetCtrl(sim, false);
            Check("textfield Ctrl+C writes clipboard", sim.Clipboard == "Ahi!", sim.Clipboard);
        }
        // ---- numeric field
        {
            var sim = new Sim(400, 200);
            float num = 10f;
            void Build() { sim.Ui.NumericField("nf", () => num, v => num = v, speed: 0.5f, format: "0.###").Position(20, 20).Width(140); }
            sim.Frames(2, Build);
            sim.Click(Build, "nf");
            Check("numeric click enters edit mode", sim.Ui.IsEditing);
            SetCtrl(sim, true); sim.KeyTap(Build, UiKey.A); SetCtrl(sim, false);
            sim.Type(Build, "25");
            Check("numeric typed value applied live", Near(num, 25f), $"num={num}");
            sim.KeyTap(Build, UiKey.Enter);
            Check("numeric enter commits", Near(num, 25f) && !sim.Ui.IsEditing);
            // drag to scrub: 30 px at speed 0.5 → +15
            var r = sim.Rect("nf");
            sim.MoveTo(r.Center); sim.Frames(2, Build);
            sim.Down(); sim.Frame(Build);
            sim.MoveBy(10f, 0f); sim.Frame(Build); // DragStart
            sim.MoveBy(20f, 0f); sim.Frame(Build); // Dragging total 30
            Check("numeric drag scrub", Near(num, 40f, 0.01f), $"num={num}");
            sim.MoveBy(20f, 0f); sim.Frame(Build); // total 50 → +25
            Check("numeric drag accumulates from press", Near(num, 50f, 0.01f), $"num={num}");
            sim.Up(); sim.Frame(Build);
            Check("numeric drag end does not start edit", !sim.Ui.IsEditing && Near(num, 50f, 0.01f));
            // Escape reverts a typed edit
            sim.Click(Build, "nf");
            SetCtrl(sim, true); sim.KeyTap(Build, UiKey.A); SetCtrl(sim, false);
            sim.Type(Build, "7");
            Check("numeric live preview", Near(num, 7f));
            sim.KeyTap(Build, UiKey.Escape);
            Check("numeric escape restores original", Near(num, 50f, 0.01f), $"num={num}");
        }
        // ---- dropdown
        {
            var sim = new Sim(400, 300);
            int sel = 0; string[] opts = { "Alpha", "Beta", "Gamma" };
            void Build() { sim.Ui.Dropdown("dd", () => sel, v => sel = v, opts).Position(20, 20).Width(180); }
            sim.Frames(2, Build);
            var trig = sim.Rect("dd");
            sim.Click(Build, "dd");
            Check("dropdown popup not built on toggle frame", !sim.HasRect("dd.popup"));
            sim.Frame(Build);
            Check("dropdown overlay built next frame", sim.HasRect("dd.popup"));
            var pop = sim.Rect("dd.popup");
            Check("dropdown popup anchored under trigger", Near(pop.X, trig.X) && Near(pop.Y, trig.Bottom + 2f) && Near(pop.W, 180f), Fmt(pop));
            Check("dropdown item rects registered", sim.HasRect("dd.item.0") && sim.HasRect("dd.item.2"));
            sim.Click(Build, "dd.item.2");
            Check("dropdown selects item", sel == 2, $"sel={sel}");
            sim.Frame(Build);
            Check("dropdown closes after selection", !sim.HasRect("dd.popup"));
            // trigger shows new selection: click again to open, then press trigger to toggle closed
            sim.Click(Build, "dd"); sim.Frame(Build);
            bool openNow = sim.HasRect("dd.popup");
            sim.Click(Build, "dd");
            sim.Frame(Build);
            Check("dropdown trigger toggles closed", openNow && !sim.HasRect("dd.popup"));
            // outside click dismisses and is swallowed (no click reaches the element underneath)
            int underClicks = 0;
            void Build2()
            {
                sim.Ui.Dropdown("dd", () => sel, v => sel = v, opts).Position(20, 20).Width(180);
                sim.Ui.Box("under").Position(250, 180).Size(120, 80).OnClick(() => underClicks++);
            }
            sim.Frames(2, Build2);
            sim.Click(Build2, "dd"); sim.Frame(Build2);
            openNow = sim.HasRect("dd.popup");
            sim.ClickAt(Build2, 300, 220);
            sim.Frame(Build2);
            Check("dropdown outside click dismisses without selecting", openNow && !sim.HasRect("dd.popup") && sel == 2, $"open={openNow} sel={sel}");
            Check("dropdown dismiss swallows underlying click", underClicks == 0, $"under={underClicks}");
        }
        // ---- scroll container
        {
            var sim = new Sim(400, 300);
            float scroll = 0f; int itemClicks = 0;
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Column("list").Position(10, 10).Width(150).Height(60).Scrollable(() => scroll, v => scroll = v).BackgroundColor(ui.Theme.PanelAlt).Enter())
                {
                    for (int i = 0; i < 5; i++)
                        ui.Box("item", i).Height(30).Width(UnitValue.Stretch()).Name("item." + i).OnClick(() => itemClicks++);
                }
            }
            sim.Frames(2, Build);
            Check("scroll initial item0", RectNear(sim.Rect("item.0"), 10, 10, 150, 30), Fmt(sim.Rect("item.0")));
            sim.MoveTo(80, 40); sim.Frame(Build);
            sim.Scroll(-1f); sim.Frame(Build);
            Check("wheel down scrolls", Near(scroll, 42f), $"scroll={scroll}");
            sim.Frame(Build);
            Check("scrolled children shift", Near(sim.Rect("item.0").Y, 10f - 42f, 0.05f), Fmt(sim.Rect("item.0")));
            sim.Scroll(-5f); sim.Frame(Build);
            Check("wheel clamps at max scroll", Near(scroll, 90f), $"scroll={scroll}");
            sim.Scroll(1f); sim.Frame(Build);
            Check("wheel up decreases scroll", Near(scroll, 48f), $"scroll={scroll}");
            sim.Frame(Build);
            sim.Click(Build, "item.2");
            Check("click visible scrolled item", itemClicks == 1, $"clicks={itemClicks}");
            float before = scroll;
            sim.MoveTo(320, 220); sim.Frame(Build);
            sim.Scroll(-1f); sim.Frame(Build);
            Check("wheel outside scroll container does not scroll", Near(scroll, before), $"{scroll} vs {before}");
            // at max scroll item 2 spans y -20..10: its upper part lies outside the list viewport clip, so a pointer at y=8 must not hit it
            sim.MoveTo(80, 40); sim.Frame(Build);
            sim.Scroll(-5f); sim.Frame(Build); sim.Frame(Build);
            int clicksBefore = itemClicks;
            Check("item2 shifted above viewport edge", Near(sim.Rect("item.2").Y, -20f, 0.05f), Fmt(sim.Rect("item.2")));
            sim.ClickAt(Build, 80, 8);
            Check("clipped part of scrolled item not hittable", itemClicks == clicksBefore, $"clicks={itemClicks} before={clicksBefore}");
        }
        // ---- overlays declared as plain elements (Backdrop + PopupPanel + MenuItem) and tooltip delay
        {
            var sim = new Sim(400, 300);
            int chosen = -1, closed = 0; bool menuOpen = false;
            void Build()
            {
                var ui = sim.Ui;
                var btn = ui.Button("menuBtn", "Menu", null).Position(10, 10);
                btn.OnClick(() => { menuOpen = true; });
                ui.Button("tipBtn", "Hover").Tooltip("Hello tooltip").Position(10, 100);
                if (menuOpen)
                {
                    ui.Backdrop("menu.backdrop", () => { menuOpen = false; closed++; });
                    using (ui.PopupPanel("menu.panel", 20, 50, 200).Padding(4).Gap(1).Enter())
                    {
                        ui.MenuItem("item", 0, "Copy", () => { menuOpen = false; chosen = 1; }, "Ctrl+C");
                        ui.Box("sep", 0).Height(1).Margin(4, 4).BackgroundColor(ui.Theme.BorderSoft).IsNotInteractable();
                        ui.MenuItem("item", 1, "Paste", () => { menuOpen = false; chosen = 2; });
                    }
                }
            }
            sim.Frames(2, Build);
            sim.Click(Build, "menuBtn");
            sim.Frame(Build);
            Check("overlay panel built from tree state", sim.HasRect("menu.panel") && sim.HasRect("menu.backdrop") && sim.HasRect("item"));
            var pr = sim.Rect("menu.panel");
            Check("overlay panel at screen coordinates", RectNear(pr, 20, 50, 200, 71, 0.1f), Fmt(pr));
            int closedBefore = closed;
            sim.ClickAt(Build, 350, 250); // backdrop shield consumes the outside press
            sim.Frame(Build);
            Check("backdrop press closes overlay and swallows click", !menuOpen && closed == closedBefore + 1 && chosen == -1 && !sim.HasRect("menu.panel"), $"open={menuOpen} closed={closed} chosen={chosen}");
            sim.Click(Build, "menuBtn"); sim.Frame(Build);
            sim.ClickAt(Build, sim.Rect("item").X + 20f, sim.Rect("item").Y + 10f); // first item
            Check("menu item invokes and caller closes overlay", chosen == 1 && !menuOpen, $"chosen={chosen} open={menuOpen}");
            sim.Frame(Build);
            Check("overlay removed from tree when state closes", !sim.HasRect("menu.panel") && !sim.HasRect("menu.backdrop"));

            // tooltip delay 0.35s
            sim.MoveTo("tipBtn");
            sim.Frame(Build);
            sim.Frames(2, Build, 0.1f);
            Check("tooltip not shown before delay", sim.Ui.TooltipText == "", sim.Ui.TooltipText);
            sim.Frame(Build, 0.2f);
            Check("tooltip shown after delay", sim.Ui.TooltipText == "Hello tooltip", sim.Ui.TooltipText);
            sim.MoveTo(350, 280); sim.Frame(Build);
            Check("tooltip hides on leave", sim.Ui.TooltipText == "", sim.Ui.TooltipText);
        }
        // ---- helpers: label, separator, spacer
        {
            var sim = new Sim(300, 200);
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Column("col").Position(10, 10).Width(200).Enter())
                {
                    ui.Label("title", "Hello").Bold();
                    ui.Separator("sep");
                    ui.Spacer("gap", 12f);
                    ui.Label("sub", "World", dim: true);
                }
            }
            sim.Frames(2, Build);
            var col = sim.Rect("col");
            Check("label column stacks children", Near(col.H, 18f + 6f + 1f + 12f + 18f, 1.5f), Fmt(col));
            Check("separator spans width", sim.Rect("sep").W > 150f && sim.Rect("sep").H == 1f, Fmt(sim.Rect("sep")));
        }
    }
}

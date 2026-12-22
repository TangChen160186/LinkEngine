using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.UI.Paper.Tests;

internal static partial class Program
{
    // ================================================================ runtime: element tree, styles, transitions, layers, animation
    private static void TestRuntime()
    {
        // ---- basic build, layout registration, draw output
        {
            var sim = new Sim(400, 300);
            int barId = 0, b1Id = 0, b2Id = 0;
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Row("bar").Height(34).Padding(4).Gap(6).BackgroundColor(new UiColor(0.1f, 0.1f, 0.1f, 1f)).Enter())
                {
                    var b1 = ui.Button("b1", "One");
                    var b2 = ui.Button("b2", "Two");
                    barId = ui.CurrentElementId; b1Id = b1.ElementId; b2Id = b2.ElementId;
                }
            }
            sim.Frame(Build);
            var bar = sim.Rect("bar");
            Check("runtime root child fills width", RectNear(bar, 0f, 0f, 400f, 34f), Fmt(bar));
            var r1 = sim.Rect("b1"); var r2 = sim.Rect("b2");
            Check("runtime button laid out inside bar", Near(r1.X, 4f) && Near(r1.Y, 4f) && Near(r1.H, 26f) && Near(r2.X, r1.Right + 6f), $"{Fmt(r1)} {Fmt(r2)}");
            Check("runtime button natural width", r1.W > 30f && r1.W < 80f, $"w={r1.W}");
            Check("runtime draw list emitted", sim.Ui.DrawList.Count > 3, $"cmds={sim.Ui.DrawList.Count}");
            Check("runtime element count", sim.Ui.ElementCount == 6, $"count={sim.Ui.ElementCount}");
            Check("runtime ids nonzero/distinct", barId != 0 && b1Id != 0 && b2Id != 0 && b1Id != b2Id);
        }
        // ---- duplicate ids & int id / scope disambiguation
        {
            var sim = new Sim();
            bool threw = false;
            try { sim.Frame(() => { for (int i = 0; i < 2; i++) sim.Ui.Box("dup"); }); } catch (InvalidOperationException) { threw = true; }
            Check("runtime duplicate id throws", threw);

            sim = new Sim();
            threw = false;
            try { sim.Frame(() => { for (int i = 0; i < 2; i++) sim.Ui.Box("row", i); }); } catch (InvalidOperationException) { threw = true; }
            Check("runtime intId disambiguates loops", !threw);

            sim = new Sim();
            threw = false;
            try
            {
                sim.Frame(() =>
                {
                    using (sim.Ui.PushId("a")) sim.Ui.Box("x");
                    using (sim.Ui.PushId("b")) sim.Ui.Box("x");
                });
            }
            catch (InvalidOperationException) { threw = true; }
            Check("runtime PushId scopes ids", !threw);
        }
        // ---- storage lifetime & pruning
        {
            var sim = new Sim(200, 100);
            bool show = true; int id = 0; int stored = 0; bool existedAfterPrune = true;
            void Build()
            {
                var ui = sim.Ui;
                if (!show) return;
                var b = ui.Box("keep").Position(10, 10).Size(40, 40);
                id = b.ElementId;
                if (!ui.HasElementStorage(id, "k")) ui.SetElementStorage(id, "k", 42);
                stored = ui.GetElementStorage(id, "k", 0);
            }
            sim.Frame(Build);
            Check("storage persists", stored == 42 && sim.Ui.HasElementStorage(id, "k"));
            show = false; sim.Frame(Build); show = true;
            existedAfterPrune = sim.Ui.HasElementStorage(id, "k");
            sim.Frame(Build);
            Check("storage pruned with element", !existedAfterPrune && stored == 42, $"existed={existedAfterPrune} stored={stored}");
            sim.Ui.SetRootStorage("greeting", "hi");
            Check("root storage", sim.Ui.GetRootStorage("greeting", "") == "hi");
        }
        // ---- state styles (previous-frame states) + transitions
        {
            var sim = new Sim(200, 100);
            var baseC = new UiColor(0.2f, 0.2f, 0.2f, 1f);
            var hoverC = new UiColor(0.4f, 0.4f, 0.4f, 1f);
            var activeC = new UiColor(0.6f, 0.6f, 0.6f, 1f);
            var theme = sim.Ui.Theme;
            int id = 0;
            void Build()
            {
                var b = sim.Ui.Box("s").Position(10, 10).Size(100, 40).Focusable()
                    .BackgroundColor(baseC).BorderColor(UiColor.Transparent).BorderWidth(1f)
                    .Hovered.BackgroundColor(hoverC).End()
                    .Active.BackgroundColor(activeC).End()
                    .Focused.BorderColor(theme.Accent).End();
                id = b.ElementId;
            }
            sim.Frames(2, Build);
            var st = sim.Ui.GetElementStyle(id);
            Check("state normal bg", st != null && st.BackgroundColor == baseC, st != null ? Fmt(st.BackgroundColor) : "null");
            sim.MoveTo(60, 30); sim.Frame(Build); // hover path updates this frame
            Check("state hover applies next frame (still base now)", st.BackgroundColor == baseC);
            sim.Frame(Build);
            Check("state hover bg applied", st.BackgroundColor == hoverC, Fmt(st.BackgroundColor));
            sim.Down(); sim.Frame(Build); // press: focused + active now
            sim.Frame(Build);
            Check("state active bg applied", st.BackgroundColor == activeC, Fmt(st.BackgroundColor));
            Check("state focused border applied", st.BorderColor == theme.Accent, Fmt(st.BorderColor));
            sim.Up(); sim.Frame(Build);
            sim.Frame(Build);
            Check("state returns to hover after release", st.BackgroundColor == hoverC, Fmt(st.BackgroundColor));
            sim.MoveTo(180, 90); sim.Frame(Build); sim.Frame(Build);
            Check("state returns to normal on leave", st.BackgroundColor == baseC, Fmt(st.BackgroundColor));
        }
        {
            var sim = new Sim(200, 100);
            var c1 = new UiColor(0.2f, 0.3f, 0.4f, 1f); var c2 = new UiColor(0.8f, 0.1f, 0.1f, 1f);
            bool target = false; int id = 0;
            void Build()
            {
                var b = sim.Ui.Box("t").Size(50, 50).BackgroundColor(target ? c2 : c1).Transition(UiProp.BackgroundColor, 0.2f, UiEasing.Linear);
                id = b.ElementId;
            }
            sim.Frame(Build);
            var st = sim.Ui.GetElementStyle(id);
            Check("transition snaps first frame", Near(st.BackgroundColor.R, c1.R, 0.001f), Fmt(st.BackgroundColor));
            target = true; sim.Frame(Build, 0.1f);
            Check("transition halfway", Near(st.BackgroundColor.R, 0.5f, 0.03f), Fmt(st.BackgroundColor));
            Check("transition is active", st.IsTransitioning);
            sim.Frame(Build, 0.12f);
            Check("transition completes", Near(st.BackgroundColor.R, c2.R, 0.001f) && !st.IsTransitioning, Fmt(st.BackgroundColor));
            target = false; sim.Frames(4, Build, 0.25f);
            Check("transition back completes", Near(st.BackgroundColor.R, c1.R, 0.001f), Fmt(st.BackgroundColor));
        }
        // ---- layers, hit priority, paint order, opacity
        {
            var sim = new Sim(300, 200);
            int baseClicks = 0, topClicks = 0;
            var red = new UiColor(1f, 0f, 0f, 1f); var blue = new UiColor(0f, 0f, 1f, 1f);
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Overlay("page").Position(0, 0).Size(300, 200).Enter())
                {
                    ui.Box("base").Position(10, 10).Size(100, 60).BackgroundColor(red).OnClick(() => baseClicks++);
                    ui.Box("onTop").Position(10, 10).Size(100, 60).BackgroundColor(blue).Layer(PaperUi.LayerOverlay).OnClick(() => topClicks++);
                    using (ui.Box("dim").Position(130, 10).Size(80, 60).Opacity(0.5f).BackgroundColor(UiColor.White).Enter())
                        ui.Box("inner").Width(UnitValue.Stretch()).Height(20).Opacity(0.5f).BackgroundColor(UiColor.White);
                }
            }
            sim.Frames(2, Build);
            sim.ClickAt(Build, 60, 40);
            Check("layer hit prefers higher layer", topClicks == 1 && baseClicks == 0, $"top={topClicks} base={baseClicks}");
            int redIdx = -1, blueIdx = -1; float innerAlpha = -1f;
            var cmds = sim.Ui.DrawList.Commands;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Kind != UiDrawCommandKind.Rect) continue;
                if (cmds[i].Color == red && redIdx < 0) redIdx = i;
                if (cmds[i].Color == blue && blueIdx < 0) blueIdx = i;
                if (Near(cmds[i].Rect.X, 130f) && Near(cmds[i].Rect.W, 80f) && Near(cmds[i].Rect.H, 20f)) innerAlpha = cmds[i].Color.A;
            }
            Check("layer paint order (overlay later)", redIdx >= 0 && blueIdx >= 0 && blueIdx > redIdx, $"red={redIdx} blue={blueIdx}");
            Check("opacity multiplies through hierarchy", Near(innerAlpha, 0.25f, 0.01f), $"alpha={innerAlpha}");
        }
        // ---- animation helpers
        {
            var sim = new Sim(100, 100);
            float target = 0f, chase = 0f, boolV = 0f; bool boolTarget = false; UiColor colTarget = new(0f, 0f, 0f, 1f), col = default;
            void Build()
            {
                chase = sim.Ui.AnimateFloat(target, 8f);
                boolV = sim.Ui.AnimateBool(boolTarget, 0.2f);
                col = sim.Ui.AnimateColor(colTarget, 8f);
            }
            sim.Frame(Build, 0.1f);
            Check("anim float snaps first frame", Near(chase, 0f) && Near(col.R, 0f));
            target = 1f; colTarget = new UiColor(1f, 0f, 0f, 1f); sim.Frame(Build, 0.1f);
            float expectChase = 1f - MathF.Exp(-0.8f);
            Check("anim float chase", Near(chase, expectChase, 0.01f), $"{chase} vs {expectChase}");
            Check("anim color chase", Near(col.R, expectChase, 0.01f), $"{col.R}");
            boolTarget = true; sim.Frame(Build, 0.1f);
            Check("anim bool halfway eased", Near(boolV, UiEasingFunctions.Evaluate(UiEasing.CubicOut, 0.5f), 0.01f), $"{boolV}");
            sim.Frame(Build, 0.1f);
            Check("anim bool completes", Near(boolV, 1f, 0.001f), $"{boolV}");
            boolTarget = false; sim.Frame(Build, 0.05f);
            Check("anim bool reverses", boolV > 0.1f && boolV < 0.95f, $"{boolV}");
        }
        // ---- custom draw callbacks & draw order
        {
            var sim = new Sim(200, 100);
            var order = new List<string>();
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Box("outer").Size(100, 50).Draw((dl, r) => order.Add("outer-bg")).DrawForeground((dl, r) => order.Add("outer-fg")).Enter())
                {
                    using (ui.Box("inner").Size(40, 20).Draw((dl, r) => order.Add("inner-bg")).Enter()) { }
                }
            }
            sim.Frame(Build);
            Check("custom draw order bg→children→fg", string.Join(",", order) == "outer-bg,inner-bg,outer-fg", string.Join(",", order));
        }
        // ---- hidden elements
        {
            var sim = new Sim(200, 100);
            bool visible = true;
            void Build() { sim.Ui.Box("v").Size(30, 30).Visible(visible).BackgroundColor(UiColor.White); }
            sim.Frame(Build);
            Check("visible rect present", sim.Rect("v").W == 30f);
            visible = false; sim.Frame(Build);
            Check("hidden rect zero", sim.Rect("v").W == 0f && sim.Rect("v").H == 0f);
        }
    }

    // ================================================================ events: hover, click, bubble, drag, wheel, focus, keyboard
    private static void TestEvents()
    {
        // ---- press / release / click / hover enter/leave sequence
        {
            var sim = new Sim(300, 200);
            int clicks = 0, presses = 0, releases = 0, enters = 0, leaves = 0, hovers = 0, focusIn = 0, focusOut = 0;
            void Build()
            {
                sim.Ui.Box("btn").Position(10, 10).Size(100, 40).Focusable()
                    .OnPress(() => presses++).OnRelease(() => releases++).OnClick(() => clicks++)
                    .OnEnter(() => enters++).OnLeave(() => leaves++).OnHover(() => hovers++)
                    .OnFocusChange(f => { if (f) focusIn++; else focusOut++; });
            }
            sim.Frames(2, Build);
            Check("hover none initially", enters == 0 && hovers == 0);
            sim.MoveTo(60, 30); sim.Frame(Build); sim.Frame(Build); sim.Frame(Build);
            Check("enter fires once", enters == 1, $"enters={enters}");
            Check("hover fires each frame", hovers == 3, $"hovers={hovers}");
            sim.Down(); sim.Frame(Build);
            Check("press fires on down", presses == 1 && clicks == 0);
            Check("focus on press", focusIn == 1 && sim.Ui.FocusedElementId != 0);
            sim.Up(); sim.Frame(Build);
            Check("click fires on release over element", clicks == 1 && releases == 1);
            sim.Frame(Build);
            Check("focus stays after click", focusOut == 0 && sim.Ui.FocusedElementId != 0);
            sim.MoveTo(250, 150); sim.Frame(Build); sim.Frame(Build);
            Check("leave fires once", leaves == 1, $"leaves={leaves}");
            sim.MoveTo(60, 30); sim.Frames(2, Build);
            // press inside, leave while held, release outside: no click (drag suppresses it), focus stays on the pressed element
            sim.Down(); sim.Frame(Build); sim.MoveTo(250, 150); sim.Frame(Build); sim.Up(); sim.Frame(Build);
            Check("release outside does not click", clicks == 1, $"clicks={clicks}");
            Check("focus survives press that became a drag", focusOut == 0 && sim.Ui.FocusedElementId != 0, $"focusOut={focusOut}");
            // pressing empty space clears focus
            sim.Down(); sim.Frame(Build); sim.Up(); sim.Frame(Build); sim.Frame(Build);
            Check("clicking elsewhere clears focus", focusOut == 1, $"focusOut={focusOut}");
            // click the button again, then a micro-moved press still counts as a click
            sim.Click(Build, "btn");
            Check("click after focus loss", clicks == 2 && focusIn == 2, $"clicks={clicks} focusIn={focusIn}");
            sim.MoveTo(60, 30); sim.Frame(Build);
            sim.Down(); sim.Frame(Build); sim.MoveBy(2, 2); sim.Frame(Build); sim.Up(); sim.Frame(Build);
            Check("micro movement still clicks", clicks == 3, $"clicks={clicks}");
        }
        // ---- bubbling, non-interactable labels, StopPropagation, right click, double click
        {
            var sim = new Sim(300, 200);
            int page = 0, child = 0, stopped = 0, stopParent = 0, right = 0, dbl = 0, labelHit = 0;
            void Build()
            {
                var ui = sim.Ui;
                using (ui.Overlay("page").Position(0, 0).Size(300, 200).OnClick(() => page++).OnRightClick(() => right++).Enter())
                {
                    ui.Box("c1").Position(10, 10).Size(100, 40);
                    ui.Box("c2").Position(120, 10).Size(100, 40).OnClick(() => { child++; }).StopPropagation();
                    ui.Box("c3").Position(10, 60).Size(100, 40).OnDoubleClick(() => dbl++);
                    using (ui.Box("c4").Position(120, 60).Size(100, 40).OnClick(() => { labelHit++; }).Enter())
                    {
                        ui.Box("c4lbl").Position(0, 0).Width(UnitValue.Stretch()).Height(40).Text("label").Draw((dl, r) => { }).IsNotInteractable();
                    }
                    ui.Box("plain").Position(10, 110).Size(100, 40).OnClick(() => stopParent++).StopPropagation();
                }
            }
            sim.Frames(2, Build);
            sim.ClickAt(Build, 50, 30); // c1 (no handler) -> bubbles to page
            Check("click bubbles to parent", page == 1, $"page={page}");
            sim.ClickAt(Build, 170, 30); // c2 handles + StopPropagation -> page not invoked
            Check("StopPropagation stops bubbling", child == 1 && page == 1, $"child={child} page={page}");
            sim.MoveTo(50, 30); sim.Frame(Build);
            sim.RightDown(); sim.Frame(Build); sim.RightUp(); sim.Frame(Build);
            Check("right click bubbles", right == 1, $"right={right}");
            sim.ClickAt(Build, 50, 80); sim.ClickAt(Build, 50, 80); // two quick clicks => double click + two clicks
            Check("double click fires", dbl == 1 && page == 3, $"dbl={dbl} page={page}");
            sim.ClickAt(Build, 170, 80); // c4: label non-interactable, c4 handles click, bubbles to page
            Check("non-interactable label passes hit to parent", labelHit == 1 && page == 4, $"labelHit={labelHit} page={page}");
            // click outside all children directly on the page
            sim.ClickAt(Build, 280, 180);
            Check("click on empty page area", page == 5, $"page={page}");
        }
        // ---- drag state machine
        {
            var sim = new Sim(300, 200);
            int presses = 0, starts = 0, drags = 0, ends = 0, clicks = 0; float lastTotal = 0f, endTotal = 0f;
            void Build()
            {
                sim.Ui.Box("d").Position(20, 20).Size(100, 60)
                    .OnPress(() => presses++).OnClick(() => clicks++)
                    .OnDragStart(e => starts++).OnDragging(e => { drags++; lastTotal = e.TotalDelta.X; }).OnDragEnd(e => { ends++; endTotal = e.TotalDelta.X; });
            }
            sim.Frames(2, Build);
            sim.MoveTo(70, 50); sim.Frame(Build);
            sim.Down(); sim.Frame(Build);
            sim.MoveTo(80, 50); sim.Frame(Build);           // +10 → DragStart
            sim.MoveTo(95, 50); sim.Frame(Build);           // total 25 → Dragging
            sim.MoveTo(100, 50); sim.Frame(Build);          // total 30 → Dragging
            sim.Up(); sim.Frame(Build);                     // End
            Check("drag sequence", presses == 1 && starts == 1 && drags == 2 && ends == 1 && clicks == 0, $"p={presses} s={starts} d={drags} e={ends} c={clicks}");
            Check("drag totals", Near(lastTotal, 30f) && Near(endTotal, 30f), $"{lastTotal} {endTotal}");
            sim.Frame(Build);
            sim.Down(); sim.Frame(Build); sim.Up(); sim.Frame(Build);
            Check("plain click after drag", clicks == 1 && starts == 1);
        }
        // ---- focus, keyboard, text input, Tab navigation
        {
            var sim = new Sim(300, 200);
            int f1In = 0, f1Out = 0, f2In = 0, f2Out = 0, keys = 0; string typed = ""; UiKey lastKey = UiKey.Unknown;
            void Build()
            {
                sim.Ui.Box("f1").Position(10, 10).Size(80, 30).Focusable()
                    .OnFocusChange(f => { if (f) f1In++; else f1Out++; })
                    .OnTextInput((string t) => typed += t).OnKeyPressed(k => { keys++; lastKey = k.Key; });
                sim.Ui.Box("f2").Position(110, 10).Size(80, 30).Focusable().OnFocusChange(f => { if (f) f2In++; else f2Out++; });
                sim.Ui.Box("plain").Position(10, 60).Size(80, 30);
            }
            sim.Frames(2, Build);
            sim.ClickAt(Build, 50, 25);
            Check("focus set on click", sim.Ui.FocusedElementId != 0 && f1In == 1);
            sim.Type(Build, "ab");
            Check("text input goes to focused element", typed == "ab", typed);
            sim.KeyDown(UiKey.A); sim.Frame(Build); sim.KeyUp(UiKey.A); sim.Frame(Build);
            Check("key pressed goes to focused element", keys == 1 && lastKey == UiKey.A, $"keys={keys} last={lastKey}");
            sim.TapTab(Build);
            Check("Tab moves focus forward", f1Out == 1 && f2In == 1, $"f1Out={f1Out} f2In={f2In}");
            sim.SetModifiers(true, false, false);
            sim.TapTab(Build);
            sim.SetModifiers(false, false, false);
            Check("Shift+Tab moves focus back", f2Out >= 1 && f1In >= 2, $"f2Out={f2Out} f1In={f1In}");
            bool blurOnPlain = false;
            sim.ClickAt(Build, 50, 75);
            blurOnPlain = f1Out >= 2;
            Check("clicking non-focusable clears focus", blurOnPlain && sim.Ui.FocusedElementId == 0, $"f1Out={f1Out}");
        }
    }

    private static void TapTab(this Sim sim, Action build) => sim.KeyTap(build, UiKey.Tab);
}

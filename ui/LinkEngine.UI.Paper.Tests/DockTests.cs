using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.UI.Paper.Tests;

internal static partial class Program
{
    // ================================================================ PaperDockWorkspace: layout, tabs, splitters, floating windows, dock guide
    private static void TestDock()
    {
        // ---- default layout: three columns with weighted Grow, tabs and panel content
        PaperDockWorkspace BuildDefaultWs(int active = 0)
        {
            var ws = new PaperDockWorkspace();
            int clicks = 0;
            ws.RegisterPanel(new PaperDockPanel { Id = "hierarchy", Title = "Hierarchy", Icon = "hierarchy", Build = ui => ui.Label("p_hier", "Hierarchy Content", 14f) });
            ws.RegisterPanel(new PaperDockPanel { Id = "console", Title = "Console", Icon = "console", Build = ui => { clicks++; ui.Label("p_console", "Console Content", 14f); } });
            ws.RegisterPanel(new PaperDockPanel { Id = "scene", Title = "Scene", Icon = "scene", Closable = false, Build = ui => ui.Label("p_scene", "Scene Content", 14f) });
            ws.RegisterPanel(new PaperDockPanel { Id = "game", Title = "Game", Icon = "gamepad", Closable = false, Build = ui => ui.Label("p_game", "Game Content", 14f) });
            ws.RegisterPanel(new PaperDockPanel { Id = "inspector", Title = "Inspector", Icon = "inspector", Build = ui => ui.Label("p_insp", "Inspector Content", 14f) });
            ws.RegisterPanel(new PaperDockPanel { Id = "rendering", Title = "Rendering", Icon = "rendering", Build = ui => ui.Label("p_render", "Rendering Content", 14f) });
            ws.DefaultDockLeafId = "center";
            var left = PaperDockWorkspace.Leaf("left", "hierarchy", "console");
            var center = PaperDockWorkspace.Leaf("center", "scene", "game");
            var right = PaperDockWorkspace.Leaf("right", "inspector", "rendering");
            if (active != 0) left.ActiveTab = active == 1 ? "hierarchy" : "console";
            ws.SetLayout(PaperDockWorkspace.Split(true, (left, 0.24f), (center, 0.52f), (right, 0.24f)));
            return ws;
        }

        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            var l = sim.Rect("dock.left"); var c = sim.Rect("dock.center"); var r = sim.Rect("dock.right");
            Check("dock: three columns laid out", l.W > 200f && c.W > 480f && r.W > 200f && Near(l.X, 0f) && Near(r.Right, 1000f), $"{Fmt(l)} {Fmt(c)} {Fmt(r)}");
            Check("dock: columns split by 4px splitters", Near(c.X - l.Right, 4f) && Near(r.X - c.Right, 4f), $"gap1={c.X - l.Right} gap2={r.X - c.Right}");
            Check("dock: full height", Near(l.H, 700f) && Near(c.H, 700f) && Near(r.H, 700f), $"{l.H} {c.H} {r.H}");
            var content = sim.Rect("dock.center.content");
            Check("dock: content below tab bar", Near(content.Y, PaperDockWorkspace.TabBarHeight) && Near(content.H, 700f - PaperDockWorkspace.TabBarHeight), Fmt(content));
            Check("dock: active panel content built", sim.HasRect("p_scene") && !sim.HasRect("p_game"), "scene visible");
            Check("dock: tabs present", sim.HasRect("tab.scene") && sim.HasRect("tab.game") && sim.HasRect("tab.inspector"));
            Check("dock: content element named", RectNear(content, 0f, 0f, 0f, 0f) == false);
            Check("dock: no error", string.IsNullOrEmpty(ws.LastError), ws.LastError);
        }

        // ---- tab activation
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            sim.Click(() => ws.Build(sim.Ui), "tab.game");
            sim.Frames(2, () => ws.Build(sim.Ui));
            Check("dock: clicking tab activates panel", ws.GetActiveTab("center") == "game", ws.GetActiveTab("center"));
            Check("dock: active panel content switched", sim.HasRect("p_game") && !sim.HasRect("p_scene"));
        }

        // ---- splitter drag resizes adjacent columns
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            var root = (PaperDockSplit)ws.Root;
            string splitter = "dock.splitter." + root.Id + ".0";
            float w0 = sim.Rect("dock.left").W;
            var sp = sim.Center(splitter);
            sim.MoveTo(sp); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.Down(); sim.Frame(() => ws.Build(sim.Ui));
            sim.MoveBy(60f, 0f); sim.Frame(() => ws.Build(sim.Ui));
            sim.Frame(() => ws.Build(sim.Ui));
            sim.Up(); sim.Frame(() => ws.Build(sim.Ui));
            sim.Frames(2, () => ws.Build(sim.Ui));
            float w1 = sim.Rect("dock.left").W;
            Check("dock: splitter drag widens left column", w1 > w0 + 30f, $"{w0:0.#} -> {w1:0.#}");
        }

        // ---- tab context menu: float in new window, then dock back with the title button
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            var ip = sim.Center("tab.inspector");
            sim.MoveTo(ip); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.RightDown(); sim.Frame(() => ws.Build(sim.Ui));
            sim.RightUp(); sim.Frame(() => ws.Build(sim.Ui));
            sim.Frames(2, () => ws.Build(sim.Ui));
            Check("dock: tab context menu opens", sim.HasRect("dock.menu.panel") && sim.HasRect("dock.menu.float"));
            sim.Click(() => ws.Build(sim.Ui), "dock.menu.float");
            sim.Frames(3, () => ws.Build(sim.Ui));
            Check("dock: menu float creates floating window", sim.HasRect("window.inspector") && !sim.HasRect("tab.inspector") && ws.FloatingCount == 1, $"float={ws.FloatingCount}");
            Check("dock: context menu closed after invoking", !sim.HasRect("dock.menu.panel"));
            Check("dock: floating content built", sim.HasRect("p_insp"));
            sim.Click(() => ws.Build(sim.Ui), "window.inspector.dock");
            sim.Frames(3, () => ws.Build(sim.Ui));
            Check("dock: floating panel docks back", sim.HasRect("tab.inspector") && !sim.HasRect("window.inspector") && ws.IsPanelOpen("inspector"));
        }

        // ---- close button on tab removes the panel
        {
            var ws = BuildDefaultWs(1);
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            // tab.hierarchy is active (closable); its close child lives inside the tab element
            var t = sim.Rect("tab.hierarchy");
            sim.MoveTo(new Vector2(t.Right - 16f, t.Center.Y)); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.Down(); sim.Frame(() => ws.Build(sim.Ui));
            sim.Up(); sim.Frame(() => ws.Build(sim.Ui));
            sim.Frames(2, () => ws.Build(sim.Ui));
            Check("dock: tab close button closes panel", !ws.IsPanelOpen("hierarchy") && !sim.HasRect("tab.hierarchy") && !sim.HasRect("p_hier"));
        }

        // ---- drag a tab out of its leaf: becomes a floating window following the pointer
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            var tab = sim.Center("tab.console");
            sim.MoveTo(tab); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.Down(); sim.Frame(() => ws.Build(sim.Ui));
            sim.MoveBy(80f, 40f); sim.Frame(() => ws.Build(sim.Ui));
            sim.Frame(() => ws.Build(sim.Ui));
            Check("dock: dragging a tab detaches to floating", sim.HasRect("window.console") && !sim.HasRect("tab.console") && ws.FloatingCount == 1, $"float={ws.FloatingCount}");
            sim.Up(); sim.Frames(2, () => ws.Build(sim.Ui)); // release far from any guide: stays floating
            Check("dock: release away from guide keeps floating", ws.FloatingCount == 1 && sim.HasRect("window.console") && !sim.HasRect("tab.console") && sim.HasRect("p_console"));
        }

        // ---- drag floating window over a leaf: five-way guide appears; dropping on the right button docks it as a new column
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(3, () => ws.Build(sim.Ui));
            // float inspector via context menu
            var ip = sim.Center("tab.inspector");
            sim.MoveTo(ip); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.RightDown(); sim.Frame(() => ws.Build(sim.Ui)); sim.RightUp(); sim.Frame(() => ws.Build(sim.Ui));
            sim.Click(() => ws.Build(sim.Ui), "dock.menu.float");
            sim.Frames(3, () => ws.Build(sim.Ui));
            float centerW0 = sim.Rect("dock.center").W;
            var title = sim.Rect("window.inspector.title");
            sim.MoveTo(new Vector2(title.X + 60f, title.Center.Y)); sim.Frames(2, () => ws.Build(sim.Ui));
            sim.Down(); sim.Frame(() => ws.Build(sim.Ui));
            // move over the centre leaf's content, past the drag threshold, and settle a few frames
            var cc = sim.Rect("dock.center"); sim.MoveTo(new Vector2(cc.X + cc.W * 0.5f, cc.Y + cc.H * 0.5f));
            sim.Frames(4, () => ws.Build(sim.Ui));
            bool guide = sim.HasRect("dock.drop.center") && sim.HasRect("dock.drop.left") && sim.HasRect("dock.drop.right") && sim.HasRect("dock.drop.top") && sim.HasRect("dock.drop.bottom");
            Check("dock: dragging over a leaf shows five-way guide", guide);
            if (guide)
            {
                var g = sim.Center("dock.drop.right");
                sim.MoveTo(g); sim.Frames(2, () => ws.Build(sim.Ui));
                sim.Up(); sim.Frames(4, () => ws.Build(sim.Ui));
                Check("dock: dropping on guide right docks panel beside leaf", sim.HasRect("tab.inspector") && !sim.HasRect("window.inspector") && ws.FloatingCount == 0, $"float={ws.FloatingCount}");
                Check("dock: guide right splits the centre leaf", sim.Rect("dock.center").W < centerW0 * 0.8f, $"{centerW0:0.#} -> {sim.Rect("dock.center").W:0.#}");
                Check("dock: guide disappears after drop", !sim.HasRect("dock.drop.center"));
            }
        }

        // ---- opening / closing panels programmatically & floating open
        {
            var ws = BuildDefaultWs();
            var sim = new Sim(1000, 700);
            sim.Frames(2, () => ws.Build(sim.Ui));
            ws.ClosePanel("console");
            sim.Frames(2, () => ws.Build(sim.Ui));
            Check("dock: ClosePanel removes tab", !sim.HasRect("tab.console") && ws.IsPanelOpen("hierarchy"));
            Check("dock: OpenPanel reopens in target leaf", ws.OpenPanel("console", "left") && ws.IsPanelOpen("console"));
            sim.Frames(2, () => ws.Build(sim.Ui));
            Check("dock: reopened panel gets tab and content", sim.HasRect("tab.console") && sim.HasRect("p_console"), ws.GetActiveTab("left"));
            ws.SetLayout(null);
            sim.Frame(() => ws.Build(sim.Ui));
            Check("dock: empty layout shows placeholder", sim.HasRect("dock.empty"), ws.LastError);
        }
    }
}

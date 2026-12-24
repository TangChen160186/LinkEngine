using System.Numerics;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;
using LinkEngine.UI.Trellis.Workspace;

namespace LinkEngine.UI.Trellis.Tests;

public static class DockTests
{
    private sealed class DockRig
    {
        public readonly Host H = new();
        public readonly DockWorkspace Ws = new();
        public readonly Dictionary<string, Panel> Contents = new();
        public readonly HashSet<string> Closable = new();

        public DockRig()
        {
            H.Ui.Root.Add(Ws);
            foreach (var id in new[] { "hierarchy", "console", "scene", "game", "project", "inspector", "rendering", "animation", "tags", "preferences" })
            {
                string pid = id;
                var content = new Panel { Name = "content." + id };
                Contents[id] = content;
                Ws.RegisterPanel(new DockPanelInfo { Id = id, Title = char.ToUpper(id[0]) + id[1..], Icon = "scene", Closable = true, ContentFactory = () => content });
            }
            Ws.DefaultDockLeafId = "center";
            var leftTop = DockWorkspace.Leaf("leftTop", "hierarchy");
            var leftBottom = DockWorkspace.Leaf("leftBottom", "console");
            var center = DockWorkspace.Leaf("center", "scene", "game");
            var centerBottom = DockWorkspace.Leaf("centerBottom", "project");
            var rightTop = DockWorkspace.Leaf("rightTop", "inspector");
            var rightBottom = DockWorkspace.Leaf("rightBottom", "rendering");
            var left = DockWorkspace.Split(false, (leftTop, 0.56f), (leftBottom, 0.44f));
            var mid = DockWorkspace.Split(false, (center, 0.68f), (centerBottom, 0.32f));
            var right = DockWorkspace.Split(false, (rightTop, 0.64f), (rightBottom, 0.36f));
            Ws.SetLayout(DockWorkspace.Split(true, (left, 0.24f), (mid, 0.52f), (right, 0.24f)));
            H.Frame(); H.Frame(); H.Frame();
        }

        public void ClickRegion(string name)
        {
            if (!H.Has(name)) { Test.Check("dock.region-exists:" + name, false); return; }
            var r = H.Rect(name);
            H.Click(r.Center.X, r.Center.Y);
        }

        public void DragRegion(string name, Func<UiRect, Vector2> pick, Vector2 to, int steps = 8)
        {
            var r = H.Rect(name);
            var from = pick(r);
            H.Press(from.X, from.Y);
            for (int i = 1; i <= steps; i++) { var p = from + (to - from) * (i / (float)steps); H.Move(p.X, p.Y); }
            H.Release(to.X, to.Y);
            H.Frame();
        }
    }

    public static void Run()
    {
        Test.Section("dock");
        {
            var rig = new DockRig(); var h = rig.H; var ws = rig.Ws;
            Test.Check("dock.three-column-layout", h.Has("dock.leftTop") && h.Has("dock.center") && h.Has("dock.rightTop"));
            var lt = h.Rect("dock.leftTop"); var center = h.Rect("dock.center"); var rt = h.Rect("dock.rightTop");
            Test.Check("dock.ratios-applied", MathF.Abs(lt.W - 190.08f) < 0.5f && MathF.Abs(center.W - 411.84f) < 0.5f && MathF.Abs(rt.W - 190.08f) < 0.5f && MathF.Abs(lt.X) < 0.01f && MathF.Abs(center.X - 194.08f) < 0.5f);
            var cc = h.Rect("dock.center.content");
            Test.Check("dock.content-region-below-tabbar", MathF.Abs(cc.Y - (center.Y + 33f)) < 0.01f && MathF.Abs(cc.H - (center.H - 33f)) < 0.01f);
            Test.Check("dock.active-panel-attached", rig.Contents["scene"].Parent == ws && rig.Contents["scene"].Bounds == cc && rig.Contents["game"].Parent == null);
            Test.Check("dock.tab-regions", h.Has("tab.scene") && h.Has("tab.game") && h.Has("tab.hierarchy") && h.Has("dock.tabs.center"));
            Test.Check("dock.default-tab-active", ws.GetActiveTab("center") == "scene");

            // tab activation swaps the attached content widget (same instance)
            rig.ClickRegion("tab.game");
            Test.Check("dock.click-tab-activates", ws.GetActiveTab("center") == "game");
            Test.Check("dock.click-tab-swaps-content", rig.Contents["game"].Parent == ws && rig.Contents["scene"].Parent == null && rig.Contents["game"].Bounds == h.Rect("dock.center.content"));
            rig.ClickRegion("tab.scene");
            Test.Check("dock.switch-back-reuses-widget", ws.GetActiveTab("center") == "scene" && rig.Contents["scene"].Parent == ws && rig.Contents["game"].Parent == null);

            // splitter drag resizes columns
            float beforeW = h.Rect("dock.leftTop").W;
            var ltRect = h.Rect("dock.leftTop");
            var from = new Vector2(ltRect.Right + 2f, ltRect.Center.Y);
            h.Press(from.X, from.Y);
            for (int i = 1; i <= 6; i++) h.Move(from.X + 60f * i / 6f, from.Y);
            h.Release(from.X + 60f, from.Y); h.Frame();
            Test.Check("dock.splitter-drag-resizes", h.Rect("dock.leftTop").W > beforeW + 30f);

            // layout serialization roundtrip
            string json = ws.SerializeLayout();
            var copy = new DockWorkspace();
            bool loaded = copy.LoadLayout(json);
            Test.Check("dock.serialize-roundtrip", loaded && copy.SerializeLayout() == json);

            // closing a panel collapses its empty leaf
            ws.ClosePanel("console"); h.Frame();
            Test.Check("dock.close-panel-collapses-leaf", !ws.IsPanelOpen("console") && !h.Has("tab.console") && !h.Has("dock.leftBottom"));
            ws.OpenPanel("console"); h.Frame();
            Test.Check("dock.reopen-panel-adds-tab", ws.IsPanelOpen("console") && h.Has("tab.console"));
        }

        {
            // tab context menu -> float -> dock back -> float again -> close
            var rig = new DockRig(); var h = rig.H; var ws = rig.Ws;
            var tr = h.Rect("tab.inspector");
            h.Ui.SetPointerPosition(tr.Center.X, tr.Center.Y); h.Frame();
            h.Ui.SetPointerButton(UiMouseButton.Right, true); h.Frame();
            h.Ui.SetPointerButton(UiMouseButton.Right, false); h.Frame();
            Test.Check("dock.tab-menu-opens", h.Ui.HasBlockingOverlay && h.Has("dock.menu.float") && h.Has("dock.menu.close"));
            rig.ClickRegion("dock.menu.float");
            Test.Check("dock.float-creates-window", ws.IsPanelOpen("inspector") && ws.FloatingCount == 1 && h.Has("window.inspector") && h.Has("window.inspector.title") && h.Has("window.inspector.dock") && h.Has("window.inspector.close") && !h.Has("tab.inspector"));
            Test.Check("dock.window-hosts-content-widget", rig.Contents["inspector"].Parent != null && rig.Contents["inspector"].Parent != ws && rig.Contents["inspector"].Parent.Name == "window.inspector" && h.Has("window.inspector.content"));
            rig.ClickRegion("window.inspector.dock"); h.Frame();
            Test.Check("dock.window-dock-button-redocks", ws.FloatingCount == 0 && !h.Has("window.inspector") && h.Has("tab.inspector") && rig.Contents["inspector"].Parent == ws);
            // open another panel directly as a floating window, then close it through the window close button
            ws.OpenPanelFloating("tags", new UiRect(300, 200, 300, 220)); h.Frame(); h.Frame();
            Test.Check("dock.open-panel-floating", ws.FloatingCount == 1 && h.Has("window.tags") && !h.Has("tab.tags"));
            rig.ClickRegion("window.tags.close"); h.Frame(); h.Frame();
            Test.Check("dock.window-close-button-closes", ws.FloatingCount == 0 && !ws.IsPanelOpen("tags") && !h.Has("window.tags"));
        }

        {
            // tab tear-off by dragging: release away from guide buttons keeps it floating
            var rig = new DockRig(); var h = rig.H; var ws = rig.Ws;
            var tr = h.Rect("tab.hierarchy");
            var from = tr.Center;
            h.Press(from.X, from.Y);
            h.Move(from.X + 12f, from.Y); // crosses the 5px threshold -> becomes a floating window
            Test.Check("dock.tab-drag-starts-floating", ws.FloatingCount == 1 && h.Has("window.hierarchy"));
            h.Move(250, 560); h.Move(260, 565);
            Test.Check("dock.guide-shown-while-dragging", h.Has("dock.drop.center") && h.Has("dock.drop.left") && h.Has("dock.drop.right") && h.Has("dock.drop.top") && h.Has("dock.drop.bottom"));
            h.Release(260, 565); h.Frame(); h.Frame();
            Test.Check("dock.release-away-keeps-floating", ws.FloatingCount == 1 && h.Has("window.hierarchy") && !h.Has("tab.hierarchy") && !h.Has("dock.drop.center"));
        }

        {
            // drag a floating window over a leaf -> five-way guide -> drop on right splits the leaf
            var rig = new DockRig(); var h = rig.H; var ws = rig.Ws;
            ws.OpenPanelFloating("tags", new UiRect(300, 200, 280, 180)); h.Frame(); h.Frame();
            Test.Check("dock.floating-window-laid-out", h.Has("window.tags") && h.Has("window.tags.title"));
            var title = h.Rect("window.tags.title");
            var center = h.Rect("dock.center");
            float centerW0 = center.W;
            var from = new Vector2(title.X + 80f, title.Center.Y);
            var target = new Vector2(center.X + 150f, center.Y + 120f);
            h.Press(from.X, from.Y);
            for (int i = 1; i <= 8; i++) { var p = from + (target - from) * (i / 8f); h.Move(p.X, p.Y); }
            Test.Check("dock.floating-drag-shows-guide", h.Has("dock.drop.center") && h.Has("dock.drop.left") && h.Has("dock.drop.top") && h.Has("dock.drop.right") && h.Has("dock.drop.bottom") && h.Has("dock.drop.outline"));
            var gr = h.Rect("dock.drop.right");
            h.Move(gr.Center.X, gr.Center.Y); h.Frame();
            Test.Check("dock.guide-hot-zone-tracks-pointer", ws.GuideZone == DockZone.Right);
            h.Release(gr.Center.X, gr.Center.Y); h.Frame(); h.Frame();
            Test.Check("dock.drop-on-right-splits-leaf", ws.IsPanelOpen("tags") && h.Has("tab.tags") && !h.Has("window.tags") && ws.FloatingCount == 0);
            Test.Check("dock.drop-right-shrinks-center", h.Rect("dock.center").W < centerW0 * 0.8f);
            Test.Check("dock.drop-right-new-tab-visible", h.Has("tab.tags") && h.Rect("tab.tags").X > h.Rect("tab.scene").X);
        }
    }
}

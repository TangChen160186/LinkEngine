using System.Diagnostics;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Paper Project panel: folder tree, breadcrumb + search header, asset card grid with thumbnails, footer info and context menus.</summary>
public sealed class PaperProjectPanel
{
    private readonly EditorApplication _app;
    public string CurrentFolder { get; private set; } = "Assets";
    private string _query = "";
    private float _scrollY, _treeScroll;
    private readonly HashSet<string> _expandedFolders = new(StringComparer.OrdinalIgnoreCase) { "Assets" };
    private AssetRef _lastLocated;
    private RectF _rect;
    private readonly EditorMenu _menu = new() { PopupId = "proj.menu.popup", BackdropId = "proj.menu.backdrop" };

    // rename popup state
    private AssetInfo _renameInfo;
    private string _renameValue = "";
    private Vector2 _renamePos;
    private bool _renameFocusPending;

    public PaperProjectPanel(EditorApplication app)
    {
        _app = app;
        _expandedFolders.Add("Assets/Scenes"); _expandedFolders.Add("Assets/Models"); _expandedFolders.Add("Assets/Materials"); _expandedFolders.Add("Assets/Shaders"); _expandedFolders.Add("Assets/Animation");
    }

    public void Invalidate() { }
    public void Locate(AssetRef r)
    {
        var info = _app.Db.GetInfo(r); if (info == null) return;
        _query = ""; CurrentFolder = string.IsNullOrEmpty(info.RelativeFolder) ? "Assets" : info.RelativeFolder;
        ExpandAncestors(CurrentFolder);
        _app.State.LocatedAsset = r;
        _app.State.Hint("Located asset: " + info.RelativePath);
        _lastLocated = r;
    }
    private void ExpandAncestors(string folder)
    {
        var cur = folder; while (!string.IsNullOrEmpty(cur)) { _expandedFolders.Add(cur); int i = cur.LastIndexOf('/'); if (i < 0) break; cur = cur[..i]; }
    }

    private static string TypeBadge(AssetType type) => type switch
    {
        AssetType.Texture => "TEX", AssetType.Model => "GLB", AssetType.Mesh => "MESH", AssetType.Material => "MAT", AssetType.ShaderGraph => "FX", AssetType.AnimatorController => "SM", AssetType.AnimationClip => "ANIM", AssetType.Scene => "SCENE", AssetType.Prefab => "PREFAB", _ => "FILE"
    };
    private static string TypeIcon(AssetType type) => type switch
    {
        AssetType.Texture => "texture", AssetType.Model => "mesh", AssetType.Mesh => "mesh", AssetType.Material => "material", AssetType.ShaderGraph => "shader", AssetType.AnimatorController => "animator", AssetType.AnimationClip => "animator", AssetType.Scene => "scene", _ => "component"
    };
    private static UiColor TypeColor(AssetType type) => type switch
    {
        AssetType.Texture => UiColor.FromHex("#4A9BFF"), AssetType.Model => UiColor.FromHex("#48C78E"), AssetType.Mesh => UiColor.FromHex("#48C78E"), AssetType.Material => UiColor.FromHex("#E7974A"), AssetType.ShaderGraph => UiColor.FromHex("#C77DD6"), AssetType.AnimatorController => UiColor.FromHex("#53C08A"), AssetType.AnimationClip => UiColor.FromHex("#F0B44C"), AssetType.Scene => UiColor.FromHex("#5CA8FF"), _ => UiColor.FromHex("#8C9BAE")
    };

    public void Build(PaperUi ui)
    {
        var app = _app; var db = app.Db; var st = app.State; var t = ui.Theme;
        var root = ui.Box("project.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { BuildOverlays(ui); return; }
            Vector2 mouse = ui.PointerPosition;
            var local = new Vector2(mouse.X - _rect.X, mouse.Y - _rect.Y);
            bool blocked = ui.HasBackdrop;

            float treeW = Math.Clamp(W * 0.26f, 168f, 246f);
            var treeRect = new RectF(0, 0, treeW, H - 24f);
            var rightRect = new RectF(treeW + 1, 0, W - treeW - 1, H);
            // ---------------- folder tree
            bool treeHover = treeRect.Contains(local) && !blocked;
            var treeScroll = ui.Column("proj_tree_scroll").Position(treeRect.X, treeRect.Y).Size(treeRect.W, treeRect.H).Clip()
                .Scrollable(() => _treeScroll, v => _treeScroll = v, 40f);
            using (treeScroll.Enter())
            {
                DrawFolderTree(ui, db, treeRect, local, blocked, treeHover);
            }
            ui.Box("project.tree.divider").Position(treeRect.Right, 0).Size(1f, H - 24f).BackgroundColor(t.Border).IsNotInteractable();

            // ---------------- right header
            const float tbH = 36f; var head = new RectF(rightRect.X, rightRect.Y, rightRect.W, tbH);
            ui.Box("project.header").Position(head.X, head.Y).Size(head.W, tbH).BackgroundColor(t.PanelAlt)
                .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border)).IsNotInteractable();
            float cy = head.Center.Y;
            var parts = CurrentFolder.Split('/', StringSplitOptions.RemoveEmptyEntries); string accum = "";
            if (_query.Length == 0)
            {
                float bx = head.X + 8f;
                for (int i = 0; i < parts.Length; i++)
                {
                    accum = i == 0 ? parts[i] : accum + "/" + parts[i];
                    string label = parts[i]; bool last = i == parts.Length - 1; string target = accum;
                    float tw = ui.TextWidth(label, 13.5f, last) + 12f; var cr = new RectF(bx, cy - 12f, tw, 24f);
                    var cb = ui.Box("crumb_" + i).Position(cr.X, cr.Y).Size(cr.W, cr.H).Rounded(4f)
                        .BackgroundColor(UiColor.Transparent).Text(label).FontSize(13.5f).Bold(last).TextColor(last ? t.Text : t.TextDim)
                        .Alignment(UiTextAlignment.Center).TextTruncate()
                        .Hovered.BackgroundColor(last ? t.Hover.WithAlpha(0.5f) : t.Hover).End();
                    if (!last) cb.OnClick(() => { CurrentFolder = target; _scrollY = 0; });
                    bx += tw + 2f;
                    if (!last)
                    {
                        ui.IconAt("crumb.chev." + i, "chevron-right", bx, cy - 6f, 12f, t.TextDisabled);
                        bx += 14f;
                    }
                }
            }
            else
            {
                int matches = db.AllAssets.Count(a => a.Name.IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0);
                ui.TextAt("proj.search.info", $"Search: \"{_query}\" — {matches} results", head.X + 10f, cy - 9f, MathF.Max(60, head.W - 290), t.Text, 13.5f, true);
            }
            float sx = head.Right - 228f;
            var searchR = new RectF(sx, cy - 13f, 168f, 26f);
            ui.TextField("proj_search", () => _query, v => { _query = v; _scrollY = 0; }, "Search assets…").Position(searchR.X, searchR.Y).Size(searchR.W - 22f, searchR.H);
            Eui.IconButtonAt(ui, "proj_search_clear", new RectF(searchR.Right - 22f, searchR.Y + 3f, 20f, 20f), "close", () => { _query = ""; _scrollY = 0; }, false, true, t.TextDim, 11f, "Clear search");
            Eui.IconButtonAt(ui, "proj_refresh", new RectF(head.Right - 54f, cy - 13f, 24f, 26f), "refresh", () => { db.Scan(); st.Hint("Assets refreshed"); }, false, true, null, 14f, "Refresh (rescan Assets)");
            Eui.IconButtonAt(ui, "proj_add", new RectF(head.Right - 29f, cy - 13f, 24f, 26f), "plus", () => OpenCreateMenu(_rect.X + head.Right - 200f, _rect.Y + head.Bottom + 2f), false, true, null, 14f, "Create asset");

            // ---------------- grid content
            var bottom = new RectF(rightRect.X, rightRect.Bottom - 24f, rightRect.W, 24f);
            var grid = new RectF(rightRect.X, head.Bottom, rightRect.W, MathF.Max(1f, rightRect.H - tbH - 24f));
            var folders = new List<(string rel, string name)>();
            var assets = new List<AssetInfo>();
            bool searching = _query.Trim().Length > 0;
            if (searching)
            {
                string q = _query.Trim();
                foreach (var a in db.AllAssets) if (a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || a.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) assets.Add(a);
            }
            else
            {
                string dir = Path.Combine(app.State.ProjectRoot, CurrentFolder.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (Directory.Exists(dir))
                        foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                            folders.Add((CurrentFolder + "/" + Path.GetFileName(d), Path.GetFileName(d)));
                }
                catch { }
                foreach (var a in db.MainAssets) if (!a.IsSubAsset && string.Equals(a.RelativeFolder, CurrentFolder, StringComparison.OrdinalIgnoreCase)) assets.Add(a);
            }
            assets = assets.OrderBy(a => a.IsSubAsset ? 1 : 0).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            float gridPad = 12f, tileW = 104f, tileH = 118f;
            int cols = Math.Max(1, (int)((grid.W - gridPad * 2 + 12) / (tileW + 12)));
            int rowsCount = (int)MathF.Ceiling((folders.Count + assets.Count) / (float)cols);
            float contentH = MathF.Max(grid.H, rowsCount * (tileH + 12) + 20);
            _scrollY = Math.Clamp(_scrollY, 0f, MathF.Max(0f, contentH - grid.H));

            var gridScroll = ui.Column("proj_grid").Position(grid.X, grid.Y).Size(grid.W, grid.H).Clip().Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            using (gridScroll.Enter())
            {
                ui.Box("proj.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                int idx = 0;
                // grid-local content coordinates (origin = grid content box top-left)
                float CardX(int col) => gridPad + col * (tileW + 12f);
                float CardTop(int row) => 12f + row * (tileH + 12f);
                bool Hit(Vector2 lm, int i) { int col = i % cols, row = i / cols; var r = new RectF(grid.X + CardX(col), grid.Y + CardTop(row) - _scrollY, tileW, tileH); return r.Contains(lm); }
                bool Visible(int i) { int col = i % cols, row = i / cols; float top = grid.Y + CardTop(row) - _scrollY; return top + tileH >= grid.Y && top <= grid.Bottom; }

                foreach (var (rel, name) in folders)
                {
                    int i = idx++; if (!Visible(i)) continue;
                    int col = i % cols, row = i / cols;
                    bool hover = !blocked && Hit(local, i);
                    DrawCard(ui, "proj.folder.card", i, new RectF(CardX(col), 12f + row * (tileH + 12f), tileW, tileH), 0, name, "DIR", "folder", UiColor.FromHex("#E7B04B"), false, hover, grid);
                    if (!hover) continue;
                    if (ui.RightPressed) OpenFolderMenu(mouse, rel);
                }
                foreach (var a in assets)
                {
                    int i = idx++; if (!Visible(i)) continue;
                    int col = i % cols, row = i / cols;
                    var aref = new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null);
                    bool pinged = !st.LocatedAsset.IsEmpty && st.LocatedAsset.Guid.Equals(a.Guid, StringComparison.OrdinalIgnoreCase) && !a.IsSubAsset;
                    bool selected = st.SelectedAsset == aref || pinged;
                    bool hover = !blocked && Hit(local, i);
                    int thumb = app.Textures.Get(a.ThumbnailPath);
                    DrawCard(ui, "proj.asset.card", i, new RectF(CardX(col), 12f + row * (tileH + 12f), tileW, tileH), thumb, a.DisplayName, TypeBadge(a.Type), TypeIcon(a.Type), TypeColor(a.Type), selected, hover, grid);
                    if (!hover) continue;
                    if (ui.LeftPressed) { st.ClearSelection(); st.SelectedAsset = aref; }
                    if (ui.DoubleClick) app.OpenAsset(aref);
                    if (ui.RightPressed) { st.ClearSelection(); st.SelectedAsset = aref; OpenAssetMenu(mouse, a, aref); }
                }
                if (folders.Count + assets.Count == 0)
                {
                    var box = new RectF(grid.X + 24f, grid.Y + 30f, MathF.Max(40f, grid.W - 48f), 110f);
                    ui.Box("proj.empty").Position(24f, 30f).Size(MathF.Max(40f, grid.W - 48f), 110f).Border(t.Border, 1f).Rounded(t.CornerRadius)
                        .Draw((dl, r) =>
                        {
                            dl.PushClip(r);
                            Canvas.Label(ui, searching ? "No assets match your search" : "This folder is empty", r.X, r.Y + 26f, r.W, t.TextDim, t.BaseFontSize, false, false, 1);
                            Canvas.Label(ui, "Use the + button or Asset menu to create Materials, Shader Graphs, Controllers or Folders.", r.X, r.Y + 54f, r.W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
                            dl.PopClip();
                        });
                }
            }
            // clicking blank grid space clears the asset selection
            if (!blocked && grid.Contains(local) && ui.LeftPressed)
            {
                int total = folders.Count + assets.Count; bool overAny = false;
                for (int i = 0; i < total; i++)
                {
                    int col = i % cols, row = i / cols;
                    var r = new RectF(grid.X + gridPad + col * (tileW + 12f), grid.Y + 12f - _scrollY + row * (tileH + 12f), tileW, tileH);
                    if (r.Contains(local)) { overAny = true; break; }
                }
                if (!overAny) st.SelectedAsset = AssetRef.None;
            }

            // ---------------- footer
            var selInfo = db.GetInfo(st.HasLocatedAsset ? st.LocatedAsset : st.SelectedAsset);
            var capturedSel = selInfo; var capturedCols = cols; var capturedAssets = assets.Count; var capturedFolders = folders.Count;
            ui.Box("project.footer").Position(bottom.X, bottom.Y).Size(bottom.W, bottom.H).BackgroundColor(t.PanelAlt)
                .Draw((dl, r) =>
                {
                    dl.PushClip(r);
                    dl.DrawRect(r.X, r.Y, r.W, 1f, t.Border);
                    float fy = r.Y + (r.H - ui.FontLineHeight(t.SmallFontSize)) * 0.5f;
                    if (capturedSel != null)
                    {
                        ui.DrawIcon(TypeIcon(capturedSel.Type), r.X + 8f, r.Y + 4f, 15f, TypeColor(capturedSel.Type));
                        Canvas.Label(ui, capturedSel.RelativePath + (capturedSel.IsSubAsset ? " : " + capturedSel.SubKey : ""), r.X + 29f, fy, r.W * 0.52f, t.Text, t.SmallFontSize, false, true);
                        string extra = capturedSel.Type + (capturedSel.IsSubAsset ? " (sub-asset)" : "") + $"   {capturedCols} columns";
                        Canvas.Label(ui, extra, r.X + r.W * 0.55f, fy, r.W * 0.43f, t.TextDim, t.SmallFontSize, false, false, 2);
                    }
                    else Canvas.Label(ui, $"{capturedAssets} asset(s), {capturedFolders} folder(s)", r.X + 10f, fy, r.W - 20f, t.TextDim, t.SmallFontSize);
                    dl.PopClip();
                });
        }
        BuildOverlays(ui);
    }

    private void BuildOverlays(PaperUi ui)
    {
        _menu.Build(ui);
        if (_renameInfo == null) return;
        var app = _app; var t = ui.Theme;
        float x = Math.Clamp(_renamePos.X, 4f, MathF.Max(4f, ui.Width - 284f));
        float y = Math.Clamp(_renamePos.Y, 4f, MathF.Max(4f, ui.Height - 100f));
        var info = _renameInfo;
        ui.Backdrop("proj_rename.backdrop", () => _renameInfo = null);
        using (ui.PopupPanel("proj_rename", x, y, 280f).Name("popup.root").Height(92f).Padding(12, 8).Enter())
        {
            ui.Box("proj_rename.title").Text("Rename asset").FontSize(14f).Bold().TextColor(t.Text).IsNotInteractable();
            var tf = ui.TextField("proj_rename_field", () => _renameValue, v => _renameValue = v, "New name", true, true, 0f, s =>
            {
                if (!string.IsNullOrWhiteSpace(s) && app.Db.RenameAsset(info.Guid, s.Trim()))
                {
                    app.State.Hint("Renamed asset to " + s.Trim()); app.State.SelectedAsset = new AssetRef(info.Guid);
                }
                _renameInfo = null;
            }).Position(4f, 26f).Size(256f, 28f);
            if (_renameFocusPending) { ui.FocusElement(tf.ElementId); _renameFocusPending = false; }
            if (ui.IsKeyPressed(UiKey.Escape)) { _renameInfo = null; ui.ClearFocus(); }
        }
    }

    private void DrawCard(PaperUi ui, string id, int intId, RectF localContentRect, int thumbnail, string name, string badge, string fallbackIcon, UiColor badgeColor, bool selected, bool hover, RectF grid)
    {
        var t = ui.Theme;
        // element lives in the scroll container content coordinates; position is relative to the grid content box
        var card = ui.Box(id, intId).Position(localContentRect.X, localContentRect.Y).Size(localContentRect.W, localContentRect.H)
            .BackgroundColor(UiColor.Transparent)
            .Draw((dl, r) =>
            {
                dl.PushClip(r);
                if (selected) { Canvas.Rect(dl, r.X, r.Y, r.W, r.H, t.Selection, 7f); Canvas.Stroke(dl, r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.Accent, 1.5f, 7f); }
                else if (hover) { Canvas.Rect(dl, r.X, r.Y, r.W, r.H, t.Hover, 7f); Canvas.Stroke(dl, r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.BorderStrong, 1f, 7f); }
                float th = 72f; var tr = new RectF(r.X + (r.W - th) * 0.5f, r.Y + 8f, th, th);
                if (thumbnail != 0)
                {
                    Canvas.Shadow(dl, tr.X + 2f, tr.Y + 3f, th - 4f, th - 4f, 6f, 5f, hover ? 0.8f : 0.4f);
                    dl.DrawTexture(thumbnail, tr, null, 6f);
                    Canvas.Stroke(dl, tr.X + 0.5f, tr.Y + 0.5f, th - 1f, th - 1f, selected ? t.Accent.WithAlpha(0.8f) : t.Border, 1f, 6f);
                }
                else
                {
                    Canvas.Rect(dl, tr.X, tr.Y, th, th, t.PanelAlt, 6f); Canvas.Stroke(dl, tr.X + 0.5f, tr.Y + 0.5f, th - 1f, th - 1f, t.Border, 1f, 6f);
                    ui.DrawIcon(badge == "DIR" ? "folder" : fallbackIcon, tr.X + 19f, tr.Y + 19f, 34f, badgeColor);
                }
                if (badge != "DIR")
                {
                    float bw = Canvas.TextWidth(ui, badge, 10f, true) + 10f; var br = new RectF(tr.X + 4f, tr.Bottom - 17f, bw, 14f);
                    Canvas.Rect(dl, br.X, br.Y, br.W, br.H, badgeColor.WithAlpha(0.92f), 3.5f);
                    Canvas.Label(ui, badge, br.X, br.Y + 1f, br.W, UiColor.White, 10f, true, false, 1, false);
                }
                string line1 = Canvas.Ellipsis(ui, name, r.W - 8f, t.SmallFontSize);
                Canvas.Label(ui, line1, r.X + 4f, r.Y + 86f, r.W - 8f, t.Text, t.SmallFontSize, selected, false, 1);
                dl.PopClip();
            });
        if (Canvas.TextWidth(ui, name, t.SmallFontSize) > localContentRect.W - 8f) card.Tooltip(name + "\nDouble-click to open");
    }

    private void DrawFolderTree(PaperUi ui, AssetDatabase db, RectF treeRect, Vector2 local, bool blocked, bool treeHovered)
    {
        var app = _app; var t = ui.Theme;
        string assetsRoot = Path.Combine(app.State.ProjectRoot, "Assets");
        if (!Directory.Exists(assetsRoot)) return;
        var rows = new List<(string rel, string name, int depth)>();
        void Walk(string full, string rel, int depth)
        {
            rows.Add((rel, Path.GetFileName(full) is { Length: > 0 } n ? n : "Assets", depth));
            if (!_expandedFolders.Contains(rel)) return;
            try { foreach (var d in Directory.EnumerateDirectories(full).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) Walk(d, rel + "/" + Path.GetFileName(d), depth + 1); } catch { }
        }
        Walk(assetsRoot, "Assets", 0);
        const float rowH = 24f; float contentH = rows.Count * rowH + 12f;
        _treeScroll = Math.Clamp(_treeScroll, 0f, MathF.Max(0f, contentH - treeRect.H));
        ui.Box("proj.tree.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
        float fsize = MathF.Max(1f, t.BaseFontSize - 1f);
        var font = ui.Fonts.Get(fsize);
        for (int i = 0; i < rows.Count; i++)
        {
            var (rel, name, depth) = rows[i];
            float topContent = 6f + i * rowH;
            if (topContent + rowH < _treeScroll - 1 || topContent > _treeScroll + treeRect.H + 1) continue;
            bool current = _query.Length == 0 && string.Equals(rel, CurrentFolder, StringComparison.OrdinalIgnoreCase);
            bool hover = !blocked && treeHovered && local.X >= treeRect.X + 4 && local.X <= treeRect.Right - 4 && local.Y >= treeRect.Y + topContent - _treeScroll && local.Y <= treeRect.Y + topContent - _treeScroll + rowH;
            bool hasSub = depth == 0 || Directory.EnumerateDirectories(Path.Combine(app.State.ProjectRoot, rel)).Any();
            bool expanded = _expandedFolders.Contains(rel);
            string relC = rel;
            var rowEl = ui.Box("proj.tree.row", i).Name("proj.tree." + rel).Position(4f, topContent).Size(MathF.Max(10f, treeRect.W - 8f), rowH)
                .BackgroundColor(current ? t.Selection : hover ? t.Hover : UiColor.Transparent).Rounded(4f);
            if (current) rowEl.DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, 2.5f, r.H, t.Accent));
            rowEl.Draw((dl, r) =>
            {
                dl.PushClip(r);
                float ix = r.X + 6f + depth * 14f;
                if (hasSub) ui.DrawIcon(expanded ? "chevron-down" : "chevron-right", ix, r.Center.Y - 6f, 12f, t.TextDim);
                ui.DrawIcon(expanded && hasSub ? "folder-open" : "folder", ix + 15f, r.Center.Y - 7f, 15f, current ? t.Accent : UiColor.FromHex("#E7B04B"));
                Canvas.Label(ui, name, ix + 35f, r.Center.Y - font.LineHeight * 0.5f, r.W - (ix - r.X) - 38f, t.Text, fsize, current);
                dl.PopClip();
            });
            rowEl.OnClick(ev =>
            {
                var lm = new Vector2(ev.PointerPos.X - _rect.X, ev.PointerPos.Y - _rect.Y);
                float ixLocal = treeRect.X + 4f + 6f + depth * 14f;
                if (hasSub && lm.X < ixLocal + 16f) { if (!_expandedFolders.Add(relC)) _expandedFolders.Remove(relC); }
                else { CurrentFolder = relC; _query = ""; _scrollY = 0; _expandedFolders.Add(relC); }
            });
            rowEl.OnRightClick(() => OpenFolderMenu(ui.PointerPosition, relC));
        }
    }

    private void OpenCreateMenu(float x, float y)
    {
        var app = _app;
        var items = new List<MenuItemDef>
        {
            new("Material", app.CreateMaterialAsset) { Icon = "material" },
            new("Shader Graph", app.CreateShaderGraphAsset) { Icon = "shader" },
            new("Animator Controller", app.CreateAnimatorAsset) { Icon = "animator" },
            new("Animation Clip", app.CreateAnimationClipAsset) { Icon = "animator" },
            new("Folder", app.CreateFolderAsset) { Icon = "folder-plus" },
            MenuItemDef.Sep(),
            new("Refresh", () => { app.Db.Scan(); app.State.Hint("Assets refreshed"); }) { Icon = "refresh", Shortcut = "Ctrl+R" },
        };
        _menu.Open(x, y, items, 220);
    }

    private void OpenFolderMenu(Vector2 pos, string rel)
    {
        var app = _app; string full = Path.Combine(app.State.ProjectRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        _menu.Open(pos.X, pos.Y, new List<MenuItemDef>
        {
            new("Open in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", full) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" },
            new("Set as Current Folder", () => { CurrentFolder = rel; _query = ""; }) { Icon = "folder" },
        }, 210);
    }

    private void OpenAssetMenu(Vector2 pos, AssetInfo info, AssetRef aref)
    {
        var app = _app; var db = app.Db;
        var items = new List<MenuItemDef>
        {
            new("Open", () => app.OpenAsset(aref)) { Icon = "folder-open" },
            new("Show in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + info.FullPath + "\"") { UseShellExecute = true }); } catch { } }) { Icon = "locate" },
        };
        if (info.Type == AssetType.Model && !info.IsSubAsset)
            items.Add(new("Instantiate in Scene", () => app.InstantiateModel(new AssetRef(info.Guid))) { Icon = "plus" });
        items.AddRange(new[]
        {
            MenuItemDef.Sep(),
            new MenuItemDef("Reimport", () => { db.Reimport(aref); app.State.Hint("Reimported " + info.DisplayName); }) { Icon = "refresh" },
            new MenuItemDef("Rename…", () => OpenRenamePopup(pos, info)) { Icon = "script" },
            MenuItemDef.Sep(),
            new MenuItemDef("Delete", () => { string name = info.DisplayName; if (db.DeleteAsset(aref.Guid)) { app.State.SelectedAsset = AssetRef.None; app.State.Hint($"Deleted '{name}'"); } }) { Icon = "trash" },
        });
        _menu.Open(pos.X, pos.Y, items, 220);
    }

    private void OpenRenamePopup(Vector2 pos, AssetInfo info)
    {
        _renameInfo = info; _renameValue = info.Name; _renamePos = new Vector2(pos.X + 280f, pos.Y); _renameFocusPending = true;
        // place next to the click, clamped by the overlay build
        _renamePos = pos;
    }
}

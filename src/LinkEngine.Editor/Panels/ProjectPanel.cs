using System.Diagnostics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor;

public sealed class ProjectPanel
{
    private readonly EditorApplication _app;
    public string CurrentFolder { get; private set; } = "Assets";
    private string _query = "";
    private float _scrollY, _treeScroll;
    private readonly HashSet<string> _expandedFolders = new(StringComparer.OrdinalIgnoreCase) { "Assets" };
    private AssetRef _lastLocated;
    private FileSystemWatcher _watcher; private DateTime _watcherDirty;
    private float _tileSize = 96f;

    public ProjectPanel(EditorApplication app)
    {
        _app = app;
        _expandedFolders.Add("Assets/Scenes"); _expandedFolders.Add("Assets/Models"); _expandedFolders.Add("Assets/Materials"); _expandedFolders.Add("Assets/Shaders"); _expandedFolders.Add("Assets/Animation");
    }

    public void Invalidate() { }
    /// <summary>Reveals the asset's folder and highlights its card. Does not change the scene selection or the
    /// Inspector (a ping only selects inside the Project panel).</summary>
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
    private static Color4 TypeColor(AssetType type) => type switch
    {
        AssetType.Texture => Color4.FromHex("#4A9BFF"), AssetType.Model => Color4.FromHex("#48C78E"), AssetType.Mesh => Color4.FromHex("#48C78E"), AssetType.Material => Color4.FromHex("#E7974A"), AssetType.ShaderGraph => Color4.FromHex("#C77DD6"), AssetType.AnimatorController => Color4.FromHex("#53C08A"), AssetType.AnimationClip => Color4.FromHex("#F0B44C"), AssetType.Scene => Color4.FromHex("#5CA8FF"), _ => Color4.FromHex("#8C9BAE")
    };

    public void Draw(UiContext ui, RectF rect)
    {
        var app = _app; var db = app.Db; var st = app.State; var t = st.Theme;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        float treeW = Math.Clamp(rect.W * 0.26f, 168f, 246f);
        var treeRect = new RectF(rect.X, rect.Y, treeW, rect.H - 24f);
        var rightRect = new RectF(rect.X + treeW + 1, rect.Y, rect.W - treeW - 1, rect.H);
        // ---------------- folder tree
        ui.Renderer.DrawRect(treeRect.X, treeRect.Y, treeRect.W, treeRect.H, t.PanelAlt);
        ui.Renderer.DrawRect(treeRect.Right, treeRect.Y, 1, treeRect.H, t.Border);
        DrawFolderTree(ui, db, treeRect);
        // ---------------- right header
        float tbH = 36f; var head = new RectF(rightRect.X, rightRect.Y, rightRect.W, tbH);
        ui.Renderer.DrawRect(head.X, head.Y, head.W, tbH, t.PanelAlt); ui.Renderer.DrawRect(head.X, head.Bottom - 1, head.W, 1, t.Border);
        // breadcrumb
        float bx = head.X + 8; float cy = head.Center.Y;
        var parts = CurrentFolder.Split('/', StringSplitOptions.RemoveEmptyEntries); string accum = "";
        if (_query.Length == 0)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                accum = i == 0 ? parts[i] : accum + "/" + parts[i];
                string label = parts[i]; float tw = ui.TextWidth(label, 13.5f, i == parts.Length - 1) + 12; var cr = new RectF(bx, cy - 12, tw, 24);
                bool last = i == parts.Length - 1; string? target = accum;
                if (!last && cr.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner)) ui.Renderer.DrawRect(cr.X, cr.Y, cr.W, cr.H, t.Hover, 4f);
                if (ui.Button("crumb_" + i, cr, label, null, false, true, false, true)) { CurrentFolder = target; _scrollY = 0; }
                bx += tw + 2;
                if (!last) { ui.DrawIcon("chevron-right", bx, cy - 6, 12, t.TextDisabled); bx += 14; }
            }
        }
        else ui.Label($"Search: \"{_query}\" — {db.AllAssets.Count(a => a.Name.IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0)} results", head.X + 10, cy - 9, MathF.Max(60, head.W - 290), t.Text, 13.5f, true);
        // search + buttons
        float sx = head.Right - 228;
        var searchR = new RectF(sx, cy - 13, 168, 26);
        ui.SearchField("proj_search", searchR, ref _query, "Search assets…", s => { _scrollY = 0; });
        if (ui.IconButton("proj_refresh", new RectF(head.Right - 54, cy - 13, 24, 26), "refresh", false, true, null, 14, "Refresh (rescan Assets)")) { db.Scan(); st.Hint("Assets refreshed"); }
        if (ui.IconButton("proj_add", new RectF(head.Right - 29, cy - 13, 24, 26), "plus", false, true, null, 14, "Create asset")) OpenCreateMenu(ui, head.Right - 200, head.Bottom + 2);
        // ---------------- grid content
        var bottom = new RectF(rightRect.X, rightRect.Bottom - 24, rightRect.W, 24);
        var grid = new RectF(rightRect.X, head.Bottom, rightRect.W, rightRect.H - tbH - 24);
        // gather folders and assets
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
            string rootFull = Path.Combine(app.State.ProjectRoot, "Assets");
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
        float gridPad = 12, tileW = 104f, tileH = 118f;
        int cols = Math.Max(1, (int)((grid.W - gridPad * 2 + 12) / (tileW + 12)));
        int rowsCount = (int)MathF.Ceiling((folders.Count + assets.Count) / (float)cols);
        float contentH = MathF.Max(grid.H, rowsCount * (tileH + 12) + 20);
        ui.PushScroll("proj_grid", grid, contentH, ref _scrollY);
        // background dotted? keep flat
        int idx = 0;
        bool blocked = ui.IsPointerBlockedNow(0, ui.CurrentOwner) || ui.HasPopup;
        foreach (var (rel, name) in folders)
        {
            int col = idx % cols, row = idx / cols;
            var r = new RectF(grid.X + gridPad + col * (tileW + 12), grid.Y + 12 - _scrollY + row * (tileH + 12), tileW, tileH);
            idx++;
            if (r.Bottom < grid.Y || r.Y > grid.Bottom) continue;
            DrawCard(ui, r, 0, name, "DIR", "folder", Color4.FromHex("#E7B04B"), false, 0, fi =>
            {
                if (ui.Input.DoubleClick) { CurrentFolder = rel; _scrollY = 0; ExpandAncestors(CurrentFolder); }
            });
            if (blocked || !r.Contains(ui.Input.Mouse)) continue;
            if (ui.Input.LeftPressed) { }
            if (ui.Input.RightPressed) OpenFolderMenu(ui, rel);
        }
        foreach (var a in assets)
        {
            int col = idx % cols, row = idx / cols;
            var r = new RectF(grid.X + gridPad + col * (tileW + 12), grid.Y + 12 - _scrollY + row * (tileH + 12), tileW, tileH);
            idx++;
            if (r.Bottom < grid.Y || r.Y > grid.Bottom) continue;
            var aref = new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null);
            // a pinged asset (locate) highlights its card (by GUID, so a located mesh sub-asset lights up its model)
            bool pinged = !st.LocatedAsset.IsEmpty && st.LocatedAsset.Guid.Equals(a.Guid, StringComparison.OrdinalIgnoreCase) && !a.IsSubAsset;
            bool selected = st.SelectedAsset == aref || pinged;
            int thumb = app.Textures.Get(a.ThumbnailPath);
            DrawCard(ui, r, thumb, a.DisplayName, TypeBadge(a.Type), TypeIcon(a.Type), TypeColor(a.Type), selected, 0, ai => { });
            if (blocked || !r.Contains(ui.Input.Mouse)) continue;
            if (ui.Input.LeftPressed) { st.ClearSelection(); st.SelectedAsset = aref; }
            if (ui.Input.DoubleClick) app.OpenAsset(aref);
            if (ui.Input.RightPressed) { st.ClearSelection(); st.SelectedAsset = aref; OpenAssetMenu(ui, a, aref); }
            else if (ui.Input.LeftDown && r.Contains(ui.Input.Mouse)) { }
        }
        if (folders.Count + assets.Count == 0)
        {
            var box = new RectF(grid.X + 24, grid.Y + 30 - _scrollY, grid.W - 48, 110);
            ui.Renderer.DrawStroke(box.X + 0.5f, box.Y + 0.5f, box.W - 1, box.H - 1, t.Border, 1f, t.CornerRadius);
            ui.Label(searching ? "No assets match your search" : "This folder is empty", box.X, box.Y + 26, box.W, t.TextDim, t.BaseFontSize, false, false, 1);
            ui.Label("Use the + button or Asset menu to create Materials, Shader Graphs, Controllers or Folders.", box.X, box.Y + 54, box.W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
        }
        if (blocked && ui.Input.LeftPressed && grid.Contains(ui.Input.Mouse) && !ui.HasPopup) { /* click-through prevented by tooltip anchor */ }
        ui.PopScroll(ref _scrollY);
        // drop-hint for grid miss: clicking empty space clears asset selection
        bool overAnyCard = false;
        if (!blocked && grid.Contains(ui.Input.Mouse) && ui.Input.LeftPressed)
        {
            // handled per card above; clicking blank area should clear selection. Only clear when no card processed it: use simple hit test
            int total = folders.Count + assets.Count;
            for (int i = 0; i < total; i++)
            {
                int col = i % cols, row = i / cols; var r = new RectF(grid.X + gridPad + col * (tileW + 12), grid.Y + 12 - _scrollY + row * (tileH + 12), tileW, tileH);
                if (r.Contains(ui.Input.Mouse)) { overAnyCard = true; break; }
            }
            if (!overAnyCard) st.SelectedAsset = AssetRef.None;
        }
        // ---------------- footer
        ui.Renderer.DrawRect(bottom.X, bottom.Y, bottom.W, bottom.H, t.PanelAlt); ui.Renderer.DrawRect(bottom.X, bottom.Y, bottom.W, 1, t.Border);
        var selInfo = db.GetInfo(st.HasLocatedAsset ? st.LocatedAsset : st.SelectedAsset);
        float fy = bottom.Y + (bottom.H - ui.Fonts.Get(t.SmallFontSize).LineHeight) * 0.5f;
        if (selInfo != null)
        {
            ui.DrawIcon(TypeIcon(selInfo.Type), bottom.X + 8, bottom.Y + 4, 15, TypeColor(selInfo.Type));
            ui.Label(selInfo.RelativePath + (selInfo.IsSubAsset ? " : " + selInfo.SubKey : ""), bottom.X + 29, fy, bottom.W * 0.52f, t.Text, t.SmallFontSize, false, true);
            string extra = selInfo.Type + (selInfo.IsSubAsset ? " (sub-asset)" : "") + $"   {cols} columns";
            ui.Label(extra, bottom.X + bottom.W * 0.55f, fy, bottom.W * 0.43f, t.TextDim, t.SmallFontSize, false, false, 2);
        }
        else ui.Label($"{assets.Count} asset(s), {folders.Count} folder(s)", bottom.X + 10, fy, bottom.W - 20, t.TextDim, t.SmallFontSize);
    }

    private void DrawCard(UiContext ui, RectF r, int thumbnail, string name, string badge, string fallbackIcon, Color4 badgeColor, bool selected, int depth, Action<RectF> onClick)
    {
        var t = ui.Theme; bool hover = r.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
        if (selected) { ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.Selection, 7f); ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.Accent, 1.5f, 7f); }
        else if (hover) { ui.Renderer.DrawRect(r.X, r.Y, r.W, r.H, t.Hover, 7f); ui.Renderer.DrawStroke(r.X + 0.5f, r.Y + 0.5f, r.W - 1, r.H - 1, t.BorderStrong, 1f, 7f); }
        float th = 72f; var tr = new RectF(r.X + (r.W - th) * 0.5f, r.Y + 8, th, th);
        if (thumbnail != 0)
        {
            ui.Renderer.DrawShadow(tr.X + 2, tr.Y + 3, th - 4, th - 4, 6f, 5f, hover ? 0.8f : 0.4f);
            ui.Texture(thumbnail, tr, false, null, 6f);
            ui.Renderer.DrawStroke(tr.X + 0.5f, tr.Y + 0.5f, th - 1, th - 1, selected ? t.Accent.WithAlpha(0.8f) : t.Border, 1f, 6f);
        }
        else
        {
            ui.Renderer.DrawRect(tr.X, tr.Y, th, th, t.PanelAlt, 6f); ui.Renderer.DrawStroke(tr.X + 0.5f, tr.Y + 0.5f, th - 1, th - 1, t.Border, 1f, 6f);
            ui.DrawIcon(badge == "DIR" ? "folder" : fallbackIcon, tr.X + 19, tr.Y + 19, 34, badgeColor);
        }
        // type badge strip bottom-left of thumbnail
        if (badge != "DIR")
        {
            float bw = ui.TextWidth(badge, 10f, true) + 10; var br = new RectF(tr.X + 4, tr.Bottom - 17, bw, 14);
            ui.Renderer.DrawRect(br.X, br.Y, br.W, br.H, badgeColor.WithAlpha(0.92f), 3.5f);
            ui.Label(badge, br.X, br.Y + 1, br.W, Color4.White, 10f, true, false, 1, false);
        }
        // file name (up to 2 lines, ellipsis)
        string text = name; var font = ui.Fonts.Get(t.SmallFontSize, false);
        string line1 = ui.Ellipsis(text, r.W - 10, t.SmallFontSize);
        string rest = line1.Length < text.Length && line1.EndsWith("…") ? "" : (text.Length > 0 ? "" : "");
        ui.Label(line1, r.X + 4, r.Y + 86, r.W - 8, selected ? t.Text : t.Text, t.SmallFontSize, selected, false, 1);
        if (hover && text.Length > 0 && ui.TextWidth(text, t.SmallFontSize) > r.W - 8) ui.Tooltip(text + "\nDouble-click to open");
    }

    private void DrawFolderTree(UiContext ui, AssetDatabase db, RectF treeRect)
    {
        var app = _app; var t = app.State.Theme;
        string assetsRoot = Path.Combine(app.State.ProjectRoot, "Assets");
        if (!Directory.Exists(assetsRoot)) return;
        // build folder list visible per expansion
        var rows = new List<(string rel, string name, int depth)>();
        void Walk(string full, string rel, int depth)
        {
            rows.Add((rel, Path.GetFileName(full) is { Length: > 0 } n ? n : "Assets", depth));
            if (!_expandedFolders.Contains(rel)) return;
            try { foreach (var d in Directory.EnumerateDirectories(full).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) Walk(d, rel + "/" + Path.GetFileName(d), depth + 1); } catch { }
        }
        Walk(assetsRoot, "Assets", 0);
        float rowH = 24f, contentH = rows.Count * rowH + 12; _treeScroll = Math.Clamp(_treeScroll, 0, MathF.Max(0, contentH - treeRect.H));
        if (treeRect.Contains(ui.Input.Mouse) && ui.Input.Scroll.Y != 0 && !ui.IsPointerBlockedNow(0, ui.CurrentOwner)) _treeScroll = Math.Clamp(_treeScroll - ui.Input.Scroll.Y * 40f, 0, MathF.Max(0, contentH - treeRect.H));
        ui.PushClip(treeRect);
        float y = treeRect.Y + 6 - _treeScroll; var font = ui.Fonts.Get(t.BaseFontSize - 1f);
        foreach (var (rel, name, depth) in rows)
        {
            var row = new RectF(treeRect.X + 4, y, treeRect.W - 8, rowH);
            ui.RegisterRect("proj.tree." + rel, row);
            bool current = _query.Length == 0 && string.Equals(rel, CurrentFolder, StringComparison.OrdinalIgnoreCase);
            bool hover = row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner) && !ui.HasPopup;
            if (current) { ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Selection, 4f); ui.Renderer.DrawRect(row.X, row.Y, 2.5f, row.H, t.Accent); }
            else if (hover) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover, 4f);
            float ix = row.X + 6 + depth * 14f; bool hasSub = depth == 0 || Directory.EnumerateDirectories(Path.Combine(app.State.ProjectRoot, rel)).Any();
            bool expanded = _expandedFolders.Contains(rel);
            if (hasSub) ui.DrawIcon(expanded ? "chevron-down" : "chevron-right", ix, row.Center.Y - 6, 12, t.TextDim);
            ui.DrawIcon(expanded && hasSub ? "folder-open" : "folder", ix + 15, row.Center.Y - 7, 15, current ? t.Accent : Color4.FromHex("#E7B04B"));
            ui.Label(name, ix + 35, row.Center.Y - font.LineHeight * 0.5f, row.W - (ix - row.X) - 38, current ? t.Text : t.Text, font.LogicalSize, current);
            if (hover && ui.Input.LeftPressed)
            {
                if (hasSub && ui.Input.Mouse.X < ix + 16) { if (!_expandedFolders.Add(rel)) _expandedFolders.Remove(rel); }
                else { CurrentFolder = rel; _query = ""; _scrollY = 0; _expandedFolders.Add(rel); }
            }
            if (hover && ui.Input.RightPressed) OpenFolderMenu(ui, rel);
            y += rowH;
        }
        ui.PopClip();
    }

    private void OpenCreateMenu(UiContext ui, float x, float y)
    {
        var app = _app;
        var items = new List<UiMenuItem>
        {
            new("Material", app.CreateMaterialAsset) { Icon = "material" },
            new("Shader Graph", app.CreateShaderGraphAsset) { Icon = "shader" },
            new("Animator Controller", app.CreateAnimatorAsset) { Icon = "animator" },
            new("Folder", app.CreateFolderAsset) { Icon = "folder-plus" },
            UiMenuItem.Sep(),
            new("Refresh", () => { app.Db.Scan(); app.State.Hint("Assets refreshed"); }) { Icon = "refresh", Shortcut = "Ctrl+R" },
        };
        ui.OpenMenu(x, y, items, 220);
    }

    private void OpenFolderMenu(UiContext ui, string rel)
    {
        var app = _app; string full = Path.Combine(app.State.ProjectRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        ui.OpenMenu(ui.Input.Mouse.X, ui.Input.Mouse.Y, new List<UiMenuItem>
        {
            new("Open in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", full) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" },
            new("Set as Current Folder", () => { CurrentFolder = rel; _query = ""; }) { Icon = "folder" },
        }, 210);
    }

    private void OpenAssetMenu(UiContext ui, AssetInfo info, AssetRef aref)
    {
        var app = _app; var db = app.Db;
        var items = new List<UiMenuItem>
        {
            new("Open", () => app.OpenAsset(aref)) { Icon = "folder-open" },
            new("Show in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + info.FullPath + "\"") { UseShellExecute = true }); } catch { } }) { Icon = "locate" },
        };
        if (info.Type == AssetType.Model && !info.IsSubAsset)
            items.Add(new("Instantiate in Scene", () => app.InstantiateModel(new AssetRef(info.Guid))) { Icon = "plus" });
        items.AddRange(new[]
        {
            UiMenuItem.Sep(),
            new("Reimport", () => { db.Reimport(aref); app.State.Hint("Reimported " + info.DisplayName); }) { Icon = "refresh" },
            new("Rename…", () => OpenRenamePopup(ui, info)) { Icon = "script" },
            UiMenuItem.Sep(),
            new("Delete", () => { string name = info.DisplayName; if (db.DeleteAsset(aref.Guid)) { app.State.SelectedAsset = AssetRef.None; app.State.Hint($"Deleted '{name}'"); } }) { Icon = "trash" },
        });
        ui.OpenMenu(ui.Input.Mouse.X, ui.Input.Mouse.Y, items, 220);
    }

    private void OpenRenamePopup(UiContext ui, AssetInfo info)
    {
        var app = _app; string current = info.Name; float x = ui.Input.Mouse.X, y = ui.Input.Mouse.Y;
        ui.OpenPopupAt(ui.Id("proj_rename"), x, y, 280, 92, r =>
        {
            ui.Label("Rename asset", r.X + 12, r.Y + 8, r.W - 24, app.State.Theme.Text, 14, true);
            current = ui.TextInput("proj_rename_field", new RectF(r.X + 12, r.Y + 32, r.W - 24, 28), current, "New name", false, true, null, s => { if (!string.IsNullOrWhiteSpace(s) && app.Db.RenameAsset(info.Guid, s.Trim())) { app.State.Hint("Renamed asset to " + s.Trim()); app.State.SelectedAsset = new AssetRef(info.Guid); } ui.ClosePopup(); });
            if (ui.Input.KeyPressed(Key.Escape)) ui.ClosePopup();
        });
    }
}

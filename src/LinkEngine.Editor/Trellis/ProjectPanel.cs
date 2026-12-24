using System.Diagnostics;
using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Trellis Project panel: folder tree, breadcrumb + search header, asset card grid with thumbnails, footer info and context menus.</summary>
public sealed class ProjectPanel : EditorPanel
{
    private readonly TextField _searchField;
    private readonly TextField _renameField;
    private OverlayHandle _renameHandle;
    private string _query = "";
    private float _scrollY, _treeScroll;
    private readonly HashSet<string> _expandedFolders = new(StringComparer.OrdinalIgnoreCase) { "Assets" };
    private UiRect _size, _treeRect, _headRect, _gridRect, _footRect;
    private float _treeW;

    private sealed class CardHit { public bool IsFolder; public string Rel; public AssetInfo Info; public AssetRef Ref; public UiRect Rect; }
    private sealed class TreeHit { public string Rel; public string Name; public int Depth; public bool HasSub; public UiRect Row; public UiRect Arrow; }
    private readonly List<CardHit> _cardHits = new();
    private readonly List<TreeHit> _treeHits = new();
    private readonly List<(int index, string target, UiRect rect)> _crumbHits = new();
    private readonly List<(AssetInfo info, AssetRef aref)> _assets = new();
    private readonly List<(string rel, string name)> _folders = new();
    private UiRect _refreshRect, _addRect, _clearRect, _menuAnchor;
    private float _contentH, _cols;

    public string CurrentFolder { get; private set; } = "Assets";
    public void Invalidate() => InvalidateLayout();

    public ProjectPanel(EditorApplication app) : base(app)
    {
        Name = "project.root";
        _searchField = new TextField { Name = "proj_search", Placeholder = "Search assets…" };
        _searchField.Changed = v => { _query = v ?? ""; _scrollY = 0f; InvalidateLayout(); };
        _renameField = new TextField { Name = "proj_rename_field", Placeholder = "New name" };
        _renameField.Submitted = CommitRename;
        Add(_searchField);
        _expandedFolders.Add("Assets/Scenes"); _expandedFolders.Add("Assets/Models"); _expandedFolders.Add("Assets/Materials"); _expandedFolders.Add("Assets/Shaders"); _expandedFolders.Add("Assets/Animation");
    }

    public void Locate(AssetRef r)
    {
        var info = App.Db.GetInfo(r); if (info == null) return;
        _query = ""; _searchField.Text = ""; CurrentFolder = string.IsNullOrEmpty(info.RelativeFolder) ? "Assets" : info.RelativeFolder;
        ExpandAncestors(CurrentFolder);
        App.State.LocatedAsset = r;
        App.State.Hint("Located asset: " + info.RelativePath);
        InvalidateLayout();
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

    protected override void OnLayout(UiRect s)
    {
        _size = s;
        float W = s.W, H = s.H;
        _treeW = Math.Clamp(W * 0.26f, 168f, 246f);
        _treeRect = new UiRect(0, 0, _treeW, H - 24f);
        float rx = _treeW + 1f, rw = W - _treeW - 1f;
        _headRect = new UiRect(rx, 0, rw, 36f);
        _gridRect = new UiRect(rx, 36f, rw, MathF.Max(1f, H - 36f - 24f));
        _footRect = new UiRect(rx, H - 24f, rw, 24f);
        Place(_searchField, rx + rw - 228f, 5f, 146f, 26f);
        _clearRect = new UiRect(rx + rw - 82f + 1f, 8f, 20f, 20f);
        _refreshRect = new UiRect(rx + rw - 54f, 5f, 24f, 26f);
        _addRect = new UiRect(rx + rw - 29f, 5f, 24f, 26f);

        BuildTree();
        BuildGrid();
        _scrollY = Math.Clamp(_scrollY, 0f, MathF.Max(0f, _contentH - _gridRect.H));
        _treeScroll = Math.Clamp(_treeScroll, 0f, MaxTreeScroll);
    }

    private const float TreeRowH = 24f;

    private void BuildTree()
    {
        _treeHits.Clear();
        string assetsRoot = Path.Combine(St.ProjectRoot, "Assets");
        if (!Directory.Exists(assetsRoot)) return;
        float fs = MathF.Max(1f, T.BaseFontSize - 1f);
        float y = 6f - _treeScroll;
        int idx = 0;
        void Walk(string full, string rel, int depth)
        {
            string name = Path.GetFileName(full); if (string.IsNullOrEmpty(name)) name = "Assets";
            string[] subs = Array.Empty<string>(); try { subs = Directory.GetDirectories(full); } catch { }
            bool hasSub = subs.Length > 0; bool expanded = _expandedFolders.Contains(rel);
            var row = new UiRect(4f, y, MathF.Max(10f, _treeRect.W - 8f), TreeRowH);
            _treeHits.Add(new TreeHit { Rel = rel, Name = name, Depth = depth, HasSub = hasSub, Row = row, Arrow = new UiRect(row.X + 6f + depth * 14f, y, 16f, TreeRowH) });
            y += TreeRowH; idx++;
            if (!expanded) return;
            Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
            foreach (var d in subs) Walk(d, rel + "/" + Path.GetFileName(d), depth + 1);
        }
        Walk(assetsRoot, "Assets", 0);
        _treeRowsCount = idx;
    }

    private int _treeRowsCount;
    private float MaxTreeScroll => MathF.Max(0f, _treeRowsCount * TreeRowH + 12f - _treeRect.H);

    private void BuildGrid()
    {
        var db = App.Db; var st = St;
        _folders.Clear(); _assets.Clear(); _cardHits.Clear();
        bool searching = _query.Trim().Length > 0;
        if (searching)
        {
            string q = _query.Trim();
            foreach (var a in db.AllAssets) if ((a.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.DisplayName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) _assets.Add((a, new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null)));
        }
        else
        {
            string dir = Path.Combine(st.ProjectRoot, CurrentFolder.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (Directory.Exists(dir))
                    foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        _folders.Add((CurrentFolder + "/" + Path.GetFileName(d), Path.GetFileName(d)));
            }
            catch { }
            // rebuild the asset list (do not rely on layout invalidation for database changes)
            var list = new List<AssetInfo>();
            foreach (var a in db.MainAssets) if (!a.IsSubAsset && string.Equals(a.RelativeFolder, CurrentFolder, StringComparison.OrdinalIgnoreCase)) list.Add(a);
            list = list.OrderBy(a => a.IsSubAsset ? 1 : 0).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var a in list) _assets.Add((a, new AssetRef(a.Guid, a.IsSubAsset ? a.SubKey : null)));
        }
        // de-duplicate assets that are attached to a folder grid (search list already has refs)
        if (searching)
        {
            var ordered = _assets.OrderBy(t => t.info.IsSubAsset ? 1 : 0).ThenBy(t => t.info.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _assets.Clear(); _assets.AddRange(ordered);
        }
        const float tileW = 104f, tileH = 118f, gap = 12f, pad = 12f;
        _cols = Math.Max(1, (int)((_gridRect.W - pad * 2 + gap) / (tileW + gap)));
        int total = _folders.Count + _assets.Count;
        int rows = (int)MathF.Ceiling(total / _cols);
        _contentH = MathF.Max(_gridRect.H, rows * (tileH + gap) + 20f);
        int idx = 0;
        float gx = _gridRect.X + pad, gy = _gridRect.Y + 12f - _scrollY;
        foreach (var (rel, name) in _folders)
        {
            int col = idx % (int)_cols, row = idx / (int)_cols;
            _cardHits.Add(new CardHit { IsFolder = true, Rel = rel, Rect = new UiRect(gx + col * (tileW + gap), gy + row * (tileH + gap), tileW, tileH) });
            idx++;
        }
        foreach (var (a, aref) in _assets)
        {
            int col = idx % (int)_cols, row = idx / (int)_cols;
            _cardHits.Add(new CardHit { IsFolder = false, Info = a, Ref = aref, Rect = new UiRect(gx + col * (tileW + gap), gy + row * (tileH + gap), tileW, tileH) });
            idx++;
        }
    }

    private float _fs => T.SmallFontSize;

    private void DrawCard(UiPainter p, CardHit card, bool selected, bool hover, bool pinged)
    {
        var t = T; var r = card.Rect.Offset(Bounds.X, Bounds.Y);
        p.PushClip(r);
        if (selected) { p.FillRect(r, t.Selection, 7f); p.StrokeRect(r.Inset(0.5f), t.Accent, 1.5f, 7f); }
        else if (hover) { p.FillRect(r, t.Hover, 7f); p.StrokeRect(r.Inset(0.5f), t.BorderStrong, 1f, 7f); }
        float th = 72f; var tr = new RectF(r.X + (r.W - th) * 0.5f, r.Y + 8f, th, th);
        string name; string badge; string icon; UiColor tint;
        int thumb = 0;
        if (card.IsFolder) { name = card.Rel[(card.Rel.LastIndexOf('/') + 1)..]; badge = "DIR"; icon = "folder"; tint = UiColor.FromHex("#E7B04B"); }
        else
        {
            var a = card.Info; name = a.DisplayName; badge = TypeBadge(a.Type); icon = TypeIcon(a.Type); tint = TypeColor(a.Type);
            try { thumb = App.Textures.Get(a.ThumbnailPath); } catch { thumb = 0; }
        }
        if (thumb != 0)
        {
            p.Shadow(new RectF(tr.X + 2f, tr.Y + 3f, th - 4f, th - 4f), 6f, 5f, hover ? 0.8f : 0.4f);
            p.Texture(thumb, tr, null, 6f);
            p.StrokeRect(tr.Inset(0.5f), selected ? t.Accent.WithAlpha(0.8f) : t.Border, 1f, 6f);
        }
        else
        {
            p.FillRect(tr, t.PanelAlt, 6f); p.StrokeRect(tr.Inset(0.5f), t.Border, 1f, 6f);
            p.DrawIcon(card.IsFolder ? "folder" : icon, tr.X + 19f, tr.Y + 19f, 34f, tint);
        }
        if (badge != "DIR")
        {
            float bw = p.TextWidth(badge, 10f, true) + 10f; var br = new RectF(tr.X + 4f, tr.Bottom - 17f, bw, 14f);
            p.FillRect(br, tint.WithAlpha(0.92f), 3.5f);
            p.Label(badge, br.X, br.Y + 1f, br.W, t.InkOn(tint), 10f, true, false, 1, false);
        }
        string line1 = p.Ellipsis(name ?? "", r.W - 8f, _fs);
        p.Label(line1, r.X + 4f, r.Y + 86f, r.W - 8f, t.Text, _fs, selected, false, 1);
        p.PopClip();
    }

    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; var st = St; float W = _size.W, H = _size.H;
        var lm = LocalMouse; bool blocked = Ui.HasBlockingOverlay;
        // ---- folder tree
        var tree = _treeRect.Offset(Bounds.X, Bounds.Y);
        p.PushClip(tree);
        float fs = MathF.Max(1f, t.BaseFontSize - 1f);
        for (int i = 0; i < _treeHits.Count; i++)
        {
            var th = _treeHits[i];
            if (th.Row.Bottom < _treeRect.Y || th.Row.Y > _treeRect.Bottom) continue;
            bool current = _query.Length == 0 && string.Equals(th.Rel, CurrentFolder, StringComparison.OrdinalIgnoreCase);
            var wr = th.Row.Offset(Bounds.X, Bounds.Y);
            bool hover = !blocked && th.Row.Contains(lm);
            if (current) p.FillRect(wr, t.Selection, 4f);
            else if (hover) p.FillRect(wr, t.Hover, 4f);
            if (current) p.FillRect(new RectF(wr.X, wr.Y, 2.5f, wr.H), t.Accent);
            float ix = wr.X + 6f + th.Depth * 14f;
            bool expanded = _expandedFolders.Contains(th.Rel);
            if (th.HasSub) p.DrawIcon(expanded ? "chevron-down" : "chevron-right", ix, wr.Center.Y - 6f, 12f, t.TextDim);
            p.DrawIcon(expanded && th.HasSub ? "folder-open" : "folder", ix + 15f, wr.Center.Y - 7f, 15f, current ? t.Accent : UiColor.FromHex("#E7B04B"));
            p.Label(th.Name, ix + 35f, CY(wr.Center.Y, fs, current), MathF.Max(10f, wr.Right - ix - 38f), t.Text, fs, current);
            PublishRegion("proj.tree." + th.Rel, wr);
            PublishRegion("proj.tree.row." + i, wr);
        }
        p.PopClip();
        p.FillRect(new RectF(Bounds.X + _treeW, Bounds.Y, 1f, H - 24f), t.Border);
        // ---- header
        var head = _headRect.Offset(Bounds.X, Bounds.Y);
        p.FillRect(head, t.PanelAlt);
        p.FillRect(new RectF(head.X, head.Bottom - 1f, head.W, 1f), t.Border);
        _crumbHits.Clear();
        float cy = head.Center.Y;
        if (_query.Length == 0)
        {
            var parts = CurrentFolder.Split('/', StringSplitOptions.RemoveEmptyEntries); string accum = "";
            float bx = head.X + 8f;
            for (int i = 0; i < parts.Length; i++)
            {
                accum = i == 0 ? parts[i] : accum + "/" + parts[i];
                string label = parts[i]; bool last = i == parts.Length - 1; string target = accum;
                float tw = TW(label, 13.5f, last) + 12f; var cr = new RectF(bx, cy - 12f, tw, 24f);
                bool hover = HoverLocal(new RectF(cr.X - Bounds.X, cr.Y - Bounds.Y, cr.W, cr.H));
                if (hover) p.FillRect(cr, t.Hover, 4f);
                p.Label(label, cr.X, CY(cy, 13.5f, last), cr.W, last ? t.Text : t.TextDim, 13.5f, last, false, 1);
                _crumbHits.Add((i, target, new RectF(cr.X - Bounds.X, cr.Y - Bounds.Y, cr.W, cr.H)));
                PublishRegion("crumb_" + i, cr);
                bx += tw + 2f;
                if (!last) { p.DrawIcon("chevron-right", bx, cy - 6f, 12f, t.TextDisabled); bx += 14f; }
            }
        }
        else
        {
            int matches = 0; string q = _query.Trim();
            try { foreach (var a in App.Db.AllAssets) if ((a.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.DisplayName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) matches++; } catch { }
            p.Label($"Search: \"{_query}\" — {matches} results", head.X + 10f, CY(cy, 13.5f, true), MathF.Max(60f, head.W - 290f), t.Text, 13.5f, true);
        }
        void IconBtn(UiRect local, string icon, string name, UiColor? tint = null)
        {
            var wr = local.Offset(Bounds.X, Bounds.Y);
            bool hover = HoverLocal(local);
            if (hover) p.FillRect(wr, t.Hover, 4f);
            p.DrawIcon(icon, wr.X + (wr.W - 14f) * 0.5f, wr.Center.Y - 7f, 14f, tint ?? (hover ? t.Text : t.TextDim));
            PublishRegion(name, wr);
        }
        if (_query.Length > 0) IconBtn(_clearRect, "close", "proj_search_clear", t.TextDim);
        IconBtn(_refreshRect, "refresh", "proj_refresh");
        IconBtn(_addRect, "plus", "proj_add");
        // ---- grid
        var grid = _gridRect.Offset(Bounds.X, Bounds.Y);
        p.PushClip(grid);
        bool searching = _query.Trim().Length > 0;
        foreach (var card in _cardHits)
        {
            var wr = card.Rect.Offset(Bounds.X, Bounds.Y);
            if (wr.Bottom < grid.Y || wr.Y > grid.Bottom) continue;
            bool pinged = !st.LocatedAsset.IsEmpty && !card.IsFolder && card.Ref.Guid.Equals(st.LocatedAsset.Guid, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(card.Ref.SubAsset);
            bool selected = card.IsFolder ? false : (st.SelectedAsset == card.Ref || pinged);
            bool hover = !blocked && card.Rect.Contains(lm);
            DrawCard(p, card, selected, hover, pinged);
            string id = card.IsFolder ? $"proj.folder.{card.Rel}" : $"proj.card.{card.Info.Guid}" + (card.Info.IsSubAsset ? "." + card.Info.SubKey : "");
            PublishRegion(id, wr);
            PublishRegion((card.IsFolder ? "proj.folder.card." : "proj.asset.card.") + _cardHits.IndexOf(card), wr);
        }
        if (_cardHits.Count == 0)
        {
            var box = new RectF(grid.X + 24f, grid.Y + 30f, MathF.Max(40f, grid.W - 48f), 110f);
            p.StrokeRect(box, t.Border, 1f, t.CornerRadius);
            p.Label(searching ? "No assets match your search" : "This folder is empty", box.X, box.Y + 26f, box.W, t.TextDim, t.BaseFontSize, false, false, 1);
            p.Label("Use the + button or Asset menu to create Materials, Shader Graphs, Controllers or Folders.", box.X, box.Y + 54f, box.W, t.TextDisabled, t.SmallFontSize + 1, false, false, 1);
        }
        p.PopClip();
        if (_contentH > _gridRect.H + 0.5f)
        {
            float vh = grid.H;
            float thumbH = MathF.Max(24f, vh * (vh / _contentH));
            float ty = grid.Y + (vh - thumbH) * (_scrollY / MathF.Max(1f, _contentH - vh));
            p.FillRect(new RectF(grid.Right - 7f, grid.Y, 5f, vh), t.ScrollTrack, 2.5f);
            p.FillRect(new RectF(grid.Right - 7f, ty, 5f, thumbH), t.ScrollThumb, 2.5f);
        }
        // ---- footer
        var foot = _footRect.Offset(Bounds.X, Bounds.Y);
        p.FillRect(foot, t.PanelAlt);
        p.FillRect(new RectF(foot.X, foot.Y, foot.W, 1f), t.Border);
        var selInfo = App.Db.GetInfo(st.HasLocatedAsset ? st.LocatedAsset : st.SelectedAsset);
        float fy = CY(foot.Center.Y, _fs);
        if (selInfo != null)
        {
            p.DrawIcon(TypeIcon(selInfo.Type), foot.X + 8f, foot.Y + 4f, 15f, TypeColor(selInfo.Type));
            p.Label(selInfo.RelativePath + (selInfo.IsSubAsset ? " : " + selInfo.SubKey : ""), foot.X + 29f, fy, foot.W * 0.52f, t.Text, _fs, false, true);
            string extra = selInfo.Type + (selInfo.IsSubAsset ? " (sub-asset)" : "") + $"   {(int)_cols} columns";
            p.Label(extra, foot.X + foot.W * 0.55f, fy, foot.W * 0.43f, t.TextDim, _fs, false, false, 2);
        }
        else p.Label($"{_assets.Count} asset(s), {_folders.Count} folder(s)", foot.X + 10f, fy, foot.W - 20f, t.TextDim, _fs);
        PublishRegion("project.footer", foot);
        PublishRegion("project.root", Bounds);
    }

    private CardHit CardAt(Vector2 lm)
    {
        if (!_gridRect.Contains(lm)) return null;
        foreach (var c in _cardHits) if (c.Rect.Contains(lm)) return c;
        return null;
    }

    private TreeHit TreeAt(Vector2 lm)
    {
        if (!_treeRect.Contains(lm)) return null;
        foreach (var th in _treeHits) if (th.Row.Contains(lm)) return th;
        return null;
    }

    public override void OnClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        if (lm.Y < 36f && lm.X > _treeW + 1f)
        {
            if (_addRect.Contains(lm)) { OpenCreateMenu(); e.Handle(); return; }
            if (_refreshRect.Contains(lm)) { App.Db.Scan(); St.Hint("Assets refreshed"); InvalidateLayout(); e.Handle(); return; }
            if (_query.Length > 0 && _clearRect.Contains(lm)) { _query = ""; _searchField.Text = ""; _scrollY = 0f; InvalidateLayout(); e.Handle(); return; }
            foreach (var (i, target, rect) in _crumbHits) if (rect.Contains(lm) && i < CurrentFolder.Split('/').Length - 1) { CurrentFolder = target; _scrollY = 0f; InvalidateLayout(); e.Handle(); return; }
            return;
        }
        var th = TreeAt(lm);
        if (th != null)
        {
            if (th.HasSub && th.Arrow.Contains(lm)) { if (!_expandedFolders.Add(th.Rel)) _expandedFolders.Remove(th.Rel); InvalidateLayout(); e.Handle(); return; }
            CurrentFolder = th.Rel; _query = ""; _scrollY = 0f; _expandedFolders.Add(th.Rel); InvalidateLayout(); e.Handle(); return;
        }
        var card = CardAt(lm);
        if (card != null)
        {
            if (card.IsFolder) { CurrentFolder = card.Rel; _query = ""; _scrollY = 0f; InvalidateLayout(); }
            else { St.ClearSelection(); St.SelectedAsset = card.Ref; }
            e.Handle(); return;
        }
        if (_gridRect.Contains(lm)) { St.SelectedAsset = AssetRef.None; }
    }

    public override void OnDoubleClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        var card = CardAt(lm);
        if (card == null) return;
        if (card.IsFolder) { CurrentFolder = card.Rel; _query = ""; _scrollY = 0f; InvalidateLayout(); }
        else { App.OpenAsset(card.Ref); }
        e.Handle();
    }

    public override void OnRightClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        var card = CardAt(lm);
        if (card == null) return;
        if (card.IsFolder) OpenFolderMenu(e.Position, card.Rel); else OpenAssetMenu(e.Position, card.Info, card.Ref);
        e.Handle();
    }

    // ================================================================ menus & rename
    private void OpenCreateMenu()
    {
        var app = App;
        var items = new List<MenuItemModel>
        {
            new("Material", () => CreateAsset(app.CreateMaterialAsset)) { Icon = "material" },
            new("Shader Graph", () => CreateAsset(app.CreateShaderGraphAsset)) { Icon = "shader" },
            new("Animator Controller", () => CreateAsset(app.CreateAnimatorAsset)) { Icon = "animator" },
            new("Animation Clip", () => CreateAsset(app.CreateAnimationClipAsset)) { Icon = "animator" },
            new("Folder", () => CreateAsset(app.CreateFolderAsset)) { Icon = "folder-plus" },
            MenuItemModel.Sep(),
            new("Refresh", () => { app.Db.Scan(); St.Hint("Assets refreshed"); InvalidateLayout(); }) { Icon = "refresh", Shortcut = "Ctrl+R" },
        };
        MenuPopup.Show(Ui, new RectF(Bounds.X + _addRect.Right - 220f, Bounds.Y + 34f, 0, 0), items, 220f, "menuitem.");
    }

    private void CreateAsset(Action action)
    {
        CurrentFolder = App.CurrentProjectFolder();
        ExpandAncestors(CurrentFolder);
        action();
        InvalidateLayout();
    }

    private void OpenFolderMenu(Vector2 pos, string rel)
    {
        string full = Path.Combine(St.ProjectRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        MenuPopup.ShowAtPointer(Ui, new List<MenuItemModel>
        {
            new("Open in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", full) { UseShellExecute = true }); } catch { } }) { Icon = "folder-open" },
            new("Set as Current Folder", () => { CurrentFolder = rel; _query = ""; InvalidateLayout(); }) { Icon = "folder" },
        }, 210f, "menuitem.");
    }

    private void OpenAssetMenu(Vector2 pos, AssetInfo info, AssetRef aref)
    {
        var app = App; var db = app.Db;
        var items = new List<MenuItemModel>
        {
            new("Open", () => app.OpenAsset(aref)) { Icon = "folder-open" },
            new("Show in Explorer", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + info.FullPath + "\"") { UseShellExecute = true }); } catch { } }) { Icon = "locate" },
        };
        if (info.Type == AssetType.Model && !info.IsSubAsset) items.Add(new("Instantiate in Scene", () => app.InstantiateModel(new AssetRef(info.Guid))) { Icon = "plus" });
        items.Add(MenuItemModel.Sep());
        items.Add(new("Reimport", () => { db.Reimport(aref); St.Hint("Reimported " + info.DisplayName); InvalidateLayout(); }) { Icon = "refresh" });
        items.Add(new("Rename…", () => OpenRenamePopup(pos, info)) { Icon = "script" });
        items.Add(MenuItemModel.Sep());
        items.Add(new("Delete", () =>
        {
            string name = info.DisplayName;
            if (db.DeleteAsset(aref.Guid)) { St.SelectedAsset = AssetRef.None; St.Hint($"Deleted '{name}'"); }
            InvalidateLayout();
        }) { Icon = "trash" });
        MenuPopup.ShowAtPointer(Ui, items, 220f, "menuitem.");
    }

    private void OpenRenamePopup(Vector2 pos, AssetInfo info)
    {
        _renameField.Text = info.Name;
        _renamePending = info;
        var panel = new StackPanel(UiOrientation.Vertical, 8) { Padding = 12f, Background = T.PopupBg, BorderColor = T.BorderStrong, BorderThickness = 1f, CornerRadius = T.CornerRadius + 1f, Width = 280f };
        panel.Add(new Label("Rename asset", 14f, T.Text, bold: true));
        panel.Add(_renameField);
        _renameHandle = Ui.Overlay.Show(panel, new OverlayOptions { Kind = OverlayKind.Dismissable, AnchorRect = new RectF(pos.X, pos.Y, 0, 0), Gap = 0f, Flip = true, ClampToViewport = true, CloseOnOutsidePress = true, Closed = () => { _renameHandle = null; _renamePending = null; } });
        _renameField.Focus(); _renameField.FocusAndSelectAll();
    }

    private AssetInfo _renamePending;

    private void CommitRename(string newName)
    {
        var info = _renamePending;
        _renameHandle?.Close(); _renameHandle = null; _renamePending = null;
        if (info == null) return;
        string n = (newName ?? "").Trim();
        if (n.Length == 0) return;
        if (App.Db.RenameAsset(info.Guid, n)) { St.Hint("Renamed asset to " + n); St.SelectedAsset = new AssetRef(info.Guid); InvalidateLayout(); }
    }

    // ================================================================ wheel
    public override void OnPointerWheel(WheelEvent e)
    {
        var lm = e.Position - new Vector2(Bounds.X, Bounds.Y);
        if (_gridRect.Contains(lm))
        {
            float max = MathF.Max(0f, _contentH - _gridRect.H);
            if (max <= 0.01f) return;
            _scrollY = Math.Clamp(_scrollY - e.DeltaY * 42f, 0f, max);
            InvalidateLayout(); e.Handle();
        }
        else if (_treeRect.Contains(lm))
        {
            float max = MaxTreeScroll; if (max <= 0.01f) return;
            _treeScroll = Math.Clamp(_treeScroll - e.DeltaY * 40f, 0f, max);
            InvalidateLayout(); e.Handle();
        }
    }
}

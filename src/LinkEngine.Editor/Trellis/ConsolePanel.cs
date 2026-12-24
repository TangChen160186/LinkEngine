using LinkEngine.Core;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>Trellis Console panel: filterable, scrollable log history with severity chips and a search field.</summary>
public sealed class ConsolePanel : EditorPanel
{
    private readonly TextField _search;
    private string _query = "";
    private float _scrollY;
    private bool _showInfo = true, _showWarnings = true, _showErrors = true;
    private int _lastCount;
    private UiRect _size, _listLocal;
    private readonly List<(LogEntry entry, string key)> _filtered = new();

    private const float TbH = 38f;
    private UiRect _clearRect, _infoRect, _warnRect, _errRect;

    public ConsolePanel(EditorApplication app) : base(app)
    {
        Name = "console.root";
        _search = new TextField { Name = "con_search", Placeholder = "Filter console…" };
        _search.Changed = v => { _query = v ?? ""; };
        Add(_search);
    }

    protected override void OnLayout(UiRect s)
    {
        _size = s; _listLocal = new UiRect(0, TbH, s.W, MathF.Max(1f, s.H - TbH));
        Place(_search, s.W - 230f, TbH * 0.5f - 13f, 222f, 26f);
        // toolbar chip geometry (computed from current log counts so the hit rects stay stable)
        int info = 0, warn = 0, err = 0;
        foreach (var e in Logger.History) { if (e.Level == LogLevel.Warning) warn++; else if (e.Level == LogLevel.Error) err++; else info++; }
        float x = 8f, cy = TbH * 0.5f;
        _clearRect = new UiRect(x, cy - 13f, 28f, 26f); x += 34f;
        _infoRect = new UiRect(x, cy - 12f, ChipWidth(info), 24f); x = _infoRect.Right + 4f;
        _warnRect = new UiRect(x, cy - 12f, ChipWidth(warn), 24f); x = _warnRect.Right + 4f;
        _errRect = new UiRect(x, cy - 12f, ChipWidth(err), 24f);
    }

    private float ChipWidth(int count) => MathF.Max(48f, TW(count.ToString(), 13f) + 42f);

    private void RebuildFiltered()
    {
        _filtered.Clear();
        int n = 0;
        foreach (var e in Logger.History)
        {
            if (e.Level == LogLevel.Warning && !_showWarnings) continue;
            if (e.Level == LogLevel.Error && !_showErrors) continue;
            if ((e.Level == LogLevel.Info || e.Level == LogLevel.Success) && !_showInfo) continue;
            if (_query.Length > 0 && e.Message.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0 && (e.Source ?? "").IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _filtered.Add((e, n.ToString()));
            n++;
        }
    }

    private float RowH => MathF.Max(22f, LH(T.SmallFontSize + 1f) + 5f);
    private float ContentH => MathF.Max(_listLocal.H, _filtered.Count * RowH + 8f);

    protected override void OnPaintPanel(UiPainter p)
    {
        RebuildFiltered();
        var t = T; float W = _size.W, H = _size.H;
        var hist = Logger.History;
        // toolbar background
        p.FillRect(new UiRect(Bounds.X, Bounds.Y, W, TbH), t.PanelAlt);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + TbH - 1f, W, 1f), t.Border);

        int infoCount = 0, warnCount = 0, errCount = 0;
        foreach (var e in hist) { if (e.Level == LogLevel.Warning) warnCount++; else if (e.Level == LogLevel.Error) errCount++; else infoCount++; }

        void Chip(UiRect local, int count, string icon, UiColor tint, bool on, string name)
        {
            var r = local.Offset(Bounds.X, Bounds.Y);
            bool hover = HoverLocal(local);
            p.FillRect(r, on ? t.AccentSoft : (hover ? t.ButtonHover : t.ButtonBg), MathF.Max(2f, t.CornerRadius - 1f));
            p.StrokeRect(r, on ? tint : t.Border, 1f, MathF.Max(2f, t.CornerRadius - 1f));
            p.DrawIcon(icon, r.X + 8f, r.Center.Y - 7f, 14f, tint);
            p.Label(count.ToString(), r.X + 26f, CY(r.Center.Y, 13f), r.W - 30f, t.Text, 13f);
            PublishRegion(name, r);
        }

        // clear button
        {
            var r = _clearRect.Offset(Bounds.X, Bounds.Y);
            bool en = hist.Count > 0; bool hover = HoverLocal(_clearRect) && en;
            if (hover) p.FillRect(r, t.Hover, 4f);
            p.DrawIcon("trash", r.X + 6f, r.Center.Y - 7.5f, 15f, en ? (hover ? t.Text : t.TextDim) : t.TextDisabled);
            PublishRegion("con_clear", r);
        }
        Chip(_infoRect, infoCount, "info", t.Accent, _showInfo, "con_info");
        Chip(_warnRect, warnCount, "warning", t.Warning, _showWarnings, "con_warn");
        Chip(_errRect, errCount, "error", t.Danger, _showErrors, "con_err");

        // list
        float listH = MathF.Max(1f, H - TbH);
        float small = t.SmallFontSize + 1f;
        float rowH = RowH;
        float contentH = MathF.Max(listH, _filtered.Count * rowH + 8f);
        float maxScroll = MathF.Max(0f, contentH - listH);
        if (_filtered.Count != _lastCount && _scrollY >= MathF.Max(0f, contentH - listH - 40f)) _scrollY = maxScroll;
        _lastCount = _filtered.Count;
        _scrollY = Math.Clamp(_scrollY, 0f, maxScroll);

        float listX = Bounds.X, listY = Bounds.Y + TbH;
        p.PushClip(new UiRect(listX, listY, W, listH));
        PublishRegion("console", new UiRect(listX, listY, W, listH));
        float y = listY + 4f - _scrollY;
        for (int i = 0; i < _filtered.Count; i++)
        {
            var entry = _filtered[i].entry;
            if (y + rowH >= listY - 2f && y <= listY + listH + 2f)
            {
                var r = new UiRect(listX, y, MathF.Max(40f, W - 10f), rowH);
                if (r.Contains(Ui.PointerPosition)) p.FillRect(new UiRect(r.X, r.Y, r.W, r.H), t.Hover.WithAlpha(0.45f), 0f);
                UiColor col; string icon;
                switch (entry.Level) { case LogLevel.Warning: col = t.Warning; icon = "warning"; break; case LogLevel.Error: col = t.Danger; icon = "error"; break; case LogLevel.Success: col = t.Success; icon = "success"; break; default: col = t.Accent; icon = "info"; break; }
                p.DrawIcon(icon, r.X + 8f, r.Center.Y - 7f, 14f, col);
                float ty = CY(r.Center.Y, small - 1f, false, true);
                p.Label(entry.TimeText ?? "", r.X + 30f, ty, 62f, t.TextDisabled, small - 1f, false, true);
                p.Label(entry.Source ?? "", r.X + 96f, ty, 74f, t.TextDim, small);
                float msgX = r.X + 176f, msgW = MathF.Max(40f, r.Right - msgX - 8f);
                UiColor mc = entry.Level == LogLevel.Error ? t.Danger : entry.Level == LogLevel.Warning ? t.Warning : t.Text;
                p.Label((entry.Message ?? "").Replace('\n', ' '), msgX, ty, msgW, mc, small);
            }
            y += rowH;
        }
        p.PopClip();
        if (_filtered.Count == 0) Text(p, "No messages", Bounds.X + 16f, Bounds.Y + TbH + 14f, 0f, t.TextDisabled, small);
        // scrollbar
        if (maxScroll > 0.5f)
        {
            float thumbH = MathF.Max(24f, listH * (listH / contentH));
            float ty0 = listY + (listH - thumbH) * (_scrollY / maxScroll);
            p.FillRect(new UiRect(Bounds.Right - 7f, listY, 5f, listH), t.ScrollTrack, 2.5f);
            p.FillRect(new UiRect(Bounds.Right - 7f, ty0, 5f, thumbH), t.ScrollThumb, 2.5f);
        }
    }

    public override void OnClick(PointerEvent e)
    {
        var lm = LocalPoint(e);
        if (lm.Y <= TbH)
        {
            if (_clearRect.Contains(lm)) { Logger.Clear(); e.Handle(); }
            else if (_infoRect.Contains(lm)) { _showInfo = !_showInfo; e.Handle(); }
            else if (_warnRect.Contains(lm)) { _showWarnings = !_showWarnings; e.Handle(); }
            else if (_errRect.Contains(lm)) { _showErrors = !_showErrors; e.Handle(); }
        }
    }

    public override void OnPointerWheel(WheelEvent e)
    {
        var lm = e.Position - new Vector2(Bounds.X, Bounds.Y);
        if (!_listLocal.Contains(lm)) return;
        RebuildFiltered();
        float maxScroll = MathF.Max(0f, ContentH - _listLocal.H);
        if (maxScroll <= 0.01f) return;
        _scrollY = Math.Clamp(_scrollY - e.DeltaY * 42f, 0f, maxScroll);
        e.Handle();
    }
}

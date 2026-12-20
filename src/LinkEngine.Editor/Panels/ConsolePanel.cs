using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor;

public sealed class ConsolePanel
{
    private readonly EditorApplication _app;
    private string _query = "";
    private float _scrollY;
    private bool _showInfo = true, _showWarnings = true, _showErrors = true;
    private int _lastCount;

    public ConsolePanel(EditorApplication app) { _app = app; }

    public void Draw(UiContext ui, RectF rect)
    {
        var t = ui.Theme; var hist = Logger.History;
        ui.Renderer.DrawRect(rect.X, rect.Y, rect.W, rect.H, t.PanelBg);
        // toolbar
        float tbH = 38f; var tb = new RectF(rect.X, rect.Y, rect.W, tbH);
        ui.Renderer.DrawRect(tb.X, tb.Y, tb.W, tb.H, t.PanelAlt); ui.Renderer.DrawRect(tb.X, tb.Bottom - 1, tb.W, 1, t.Border);
        int infoCount = 0, warnCount = 0, errCount = 0;
        foreach (var e in hist) { if (e.Level == LogLevel.Warning) warnCount++; else if (e.Level == LogLevel.Error) errCount++; else infoCount++; }
        float x = tb.X + 8; float cy = tb.Center.Y;
        if (ui.IconButton("con_clear", new RectF(x, cy - 13, 28, 26), "trash", false, hist.Count > 0, null, 15, "Clear console")) Logger.Clear();
        x += 34;
        // filter chips
        if (ui.Button("con_info", new RectF(x, cy - 12, MathF.Max(48, ui.TextWidth(infoCount.ToString(), 13f) + 42), 24), infoCount.ToString(), null, false, true, _showInfo, true)) _showInfo = !_showInfo;
        x += MathF.Max(48, ui.TextWidth(infoCount.ToString(), 13f) + 42) + 4;
        if (ui.Button("con_warn", new RectF(x, cy - 12, MathF.Max(48, ui.TextWidth(warnCount.ToString(), 13f) + 42), 24), warnCount.ToString(), "warning", false, true, _showWarnings, true)) _showWarnings = !_showWarnings;
        x += MathF.Max(48, ui.TextWidth(warnCount.ToString(), 13f) + 42) + 4;
        if (ui.Button("con_err", new RectF(x, cy - 12, MathF.Max(48, ui.TextWidth(errCount.ToString(), 13f) + 42), 24), errCount.ToString(), "error", false, true, _showErrors, true)) _showErrors = !_showErrors;
        var searchRect = new RectF(tb.Right - 230, cy - 13, 222, 26);
        ui.SearchField("con_search", searchRect, ref _query, "Filter console…");

        var filtered = new List<LogEntry>();
        foreach (var e in hist)
        {
            if (e.Level == LogLevel.Warning && !_showWarnings) continue;
            if (e.Level == LogLevel.Error && !_showErrors) continue;
            if ((e.Level == LogLevel.Info || e.Level == LogLevel.Success) && !_showInfo) continue;
            if (_query.Length > 0 && e.Message.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0 && e.Source.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            filtered.Add(e);
        }
        var list = new RectF(rect.X, tb.Bottom, rect.W, rect.H - tbH);
        float rowH = MathF.Max(22f, ui.Fonts.Get(t.SmallFontSize + 1).LineHeight + 5f);
        float contentH = MathF.Max(list.H, filtered.Count * rowH + 8);
        // auto-scroll to bottom when new messages arrive and we're near the bottom
        if (filtered.Count != _lastCount && _scrollY >= MathF.Max(0, contentH - list.H - 40)) _scrollY = MathF.Max(0, contentH - list.H);
        _lastCount = filtered.Count;
        ui.PushScroll("console", list, contentH, ref _scrollY);
        float y = list.Y + 4 - _scrollY; var small = ui.Fonts.Get(t.SmallFontSize + 1);
        foreach (var e in filtered)
        {
            var row = new RectF(list.X, y, list.W - 10, rowH);
            if (row.Bottom >= list.Y && row.Y <= list.Bottom)
            {
                if (row.Contains(ui.Input.Mouse) && !ui.IsPointerBlockedNow(0, ui.CurrentOwner)) ui.Renderer.DrawRect(row.X, row.Y, row.W, row.H, t.Hover.WithAlpha(0.45f));
                Color4 col; string icon;
                switch (e.Level) { case LogLevel.Warning: col = t.Warning; icon = "warning"; break; case LogLevel.Error: col = t.Danger; icon = "error"; break; case LogLevel.Success: col = t.Success; icon = "success"; break; default: col = t.Accent; icon = "info"; break; }
                ui.DrawIcon(icon, row.X + 8, row.Center.Y - 7, 14, col);
                ui.DrawText(e.TimeText, row.X + 30, row.Center.Y - small.LineHeight * 0.5f, t.TextDisabled, small.LogicalSize, false, true);
                ui.Label(e.Source, row.X + 96, row.Center.Y - small.LineHeight * 0.5f, 74, t.TextDim, small.LogicalSize);
                float msgX = row.X + 176, msgW = MathF.Max(40, row.Right - msgX - 8);
                ui.Label(e.Message.Replace('\n', ' '), msgX, row.Center.Y - small.LineHeight * 0.5f, msgW, e.Level == LogLevel.Error ? t.Danger : e.Level == LogLevel.Warning ? t.Warning : t.Text, small.LogicalSize);
                if (row.Contains(ui.Input.Mouse) && e.Message.Length > 60) ui.Tooltip(e.Message);
            }
            y += rowH;
        }
        ui.PopScroll(ref _scrollY);
        if (filtered.Count == 0) ui.Label("No messages", list.X + 16, list.Y + 14, 0, t.TextDisabled, t.SmallFontSize + 1);
    }
}

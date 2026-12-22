using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>Paper console panel: filterable, scrollable log history with severity chips and a search field.</summary>
public sealed class PaperConsolePanel
{
    private readonly EditorApplication _app;
    private string _query = "";
    private float _scrollY;
    private bool _showInfo = true, _showWarnings = true, _showErrors = true;
    private int _lastCount;
    private RectF _rect;

    public PaperConsolePanel(EditorApplication app) { _app = app; }

    public void Build(PaperUi ui)
    {
        var t = ui.Theme; var hist = Logger.History;
        var root = ui.Box("console.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) return;
            const float tbH = 38f;
            var tb = ui.Box("console.toolbar").Position(0, 0).Size(W, tbH).BackgroundColor(t.PanelAlt)
                .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1, r.W, 1, t.Border));
            using (tb.Enter())
            {
                int infoCount = 0, warnCount = 0, errCount = 0;
                foreach (var e in hist) { if (e.Level == LogLevel.Warning) warnCount++; else if (e.Level == LogLevel.Error) errCount++; else infoCount++; }
                float x = 8f; float cy = tbH * 0.5f;
                Eui.IconButtonAt(ui, "con_clear", new RectF(x, cy - 13f, 28f, 26f), "trash", () => Logger.Clear(), false, hist.Count > 0, null, 15f, "Clear console");
                x += 34f;
                // filter chips: [icon] count, toggled = accent soft pill
                x = Chip(ui, "con_info", x, cy, infoCount, "info", t.Accent, _showInfo, () => _showInfo = !_showInfo);
                x = Chip(ui, "con_warn", x, cy, warnCount, "warning", t.Warning, _showWarnings, () => _showWarnings = !_showWarnings);
                x = Chip(ui, "con_err", x, cy, errCount, "error", t.Danger, _showErrors, () => _showErrors = !_showErrors);
                ui.TextField("con_search", () => _query, v => _query = v, "Filter console…").Position(W - 230f, cy - 13f).Size(222f, 26f);
            }

            var filtered = new List<LogEntry>();
            foreach (var e in hist)
            {
                if (e.Level == LogLevel.Warning && !_showWarnings) continue;
                if (e.Level == LogLevel.Error && !_showErrors) continue;
                if ((e.Level == LogLevel.Info || e.Level == LogLevel.Success) && !_showInfo) continue;
                if (_query.Length > 0 && e.Message.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0 && e.Source.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                filtered.Add(e);
            }
            float listH = MathF.Max(1f, H - tbH);
            var small = ui.Fonts.Get(t.SmallFontSize + 1);
            float rowH = MathF.Max(22f, small.LineHeight + 5f);
            float contentH = MathF.Max(listH, filtered.Count * rowH + 8f);
            if (filtered.Count != _lastCount && _scrollY >= MathF.Max(0f, contentH - listH - 40f)) _scrollY = MathF.Max(0f, contentH - listH);
            _lastCount = filtered.Count;
            float maxScroll = MathF.Max(0f, contentH - listH);
            _scrollY = Math.Clamp(_scrollY, 0f, maxScroll);

            var list = ui.Column("console.list").Name("console").Position(0, tbH).Size(W, listH).Clip()
                .Scrollable(() => _scrollY, v => _scrollY = v, 42f);
            using (list.Enter())
            {
                ui.Box("console.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                float y = 4f;
                for (int i = 0; i < filtered.Count; i++)
                {
                    var e = filtered[i];
                    if (y + rowH >= _scrollY - 2f && y <= _scrollY + listH + 2f)
                    {
                        var entry = e;
                        float rowW = MathF.Max(40f, W - 10f);
                        var row = ui.Box("console.row", i).Position(0, y).Size(rowW, rowH)
                            .BackgroundColor(UiColor.Transparent).Hovered.BackgroundColor(t.Hover.WithAlpha(0.45f)).End();
                        if (entry.Message.Length > 60) row.Tooltip(entry.Message.Replace('\n', ' '));
                        row.Draw((dl, r) =>
                        {
                            dl.PushClip(r);
                            UiColor col; string icon;
                            switch (entry.Level) { case LogLevel.Warning: col = t.Warning; icon = "warning"; break; case LogLevel.Error: col = t.Danger; icon = "error"; break; case LogLevel.Success: col = t.Success; icon = "success"; break; default: col = t.Accent; icon = "info"; break; }
                            ui.DrawIcon(icon, r.X + 8f, r.Center.Y - 7f, 14f, col);
                            Canvas.Text(ui, entry.TimeText, r.X + 30f, r.Center.Y - small.LineHeight * 0.5f, t.TextDisabled, small.LogicalSize, false, true);
                            Canvas.Label(ui, entry.Source, r.X + 96f, r.Center.Y - small.LineHeight * 0.5f, 74f, t.TextDim, small.LogicalSize);
                            float msgX = r.X + 176f, msgW = MathF.Max(40f, r.Right - msgX - 8f);
                            UiColor mc = entry.Level == LogLevel.Error ? t.Danger : entry.Level == LogLevel.Warning ? t.Warning : t.Text;
                            Canvas.Label(ui, entry.Message.Replace('\n', ' '), msgX, r.Center.Y - small.LineHeight * 0.5f, msgW, mc, small.LogicalSize);
                            dl.PopClip();
                        });
                    }
                    y += rowH;
                }
            }
            if (filtered.Count == 0) ui.TextAt("console.empty", "No messages", 16f, tbH + 14f, 0f, t.TextDisabled, t.SmallFontSize + 1);
        }
    }

    private static float Chip(PaperUi ui, string id, float x, float cy, int count, string icon, UiColor tint, bool on, Action onClick)
    {
        var t = ui.Theme;
        string label = count.ToString();
        float w = MathF.Max(48f, ui.TextWidth(label, 13f) + 42f);
        var r = new RectF(x, cy - 12f, w, 24f);
        var b = ui.Box(id).Position(r.X, r.Y).Size(r.W, r.H).Rounded(t.CornerRadius - 1f)
            .BackgroundColor(on ? t.AccentSoft : t.ButtonBg).Border(on ? tint : t.Border, 1f)
            .Hovered.BackgroundColor(on ? t.AccentSoft : t.ButtonHover).End();
        b.OnClick(onClick);
        using (b.Enter())
        {
            ui.IconAt("ic", icon, 8f, r.H * 0.5f - 7f, 14f, tint);
            ui.TextAt("lbl", label, 26f, r.H * 0.5f - ui.FontLineHeight(13f) * 0.5f, r.W - 30f, t.Text, 13f);
        }
        return r.Right + 4f;
    }
}

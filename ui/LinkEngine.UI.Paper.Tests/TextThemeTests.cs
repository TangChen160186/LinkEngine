using System.Numerics;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.UI.Paper.Tests;

internal static partial class Program
{
    private static void TestTextAndTheme()
    {
        // ---- text layout engine (TestFont at 10px: 5px advance, 13px line height)
        var font = TestFonts.Instance.Get(10f);
        {
            var l = UiTextLayoutEngine.Layout(font, "hello", 0f, false);
            Check("text single line metrics", l.Lines.Count == 1 && Near(l.Width, 25f) && Near(l.Height, 13f), $"{l.Lines.Count} {l.Width} {l.Height}");

            var w = UiTextLayoutEngine.Layout(font, "aa bb cc", 20f, true);
            Check("text wraps at words", w.Lines.Count == 3 && w.Lines[0].Text == "aa" && w.Lines[1].Text == "bb" && w.Lines[2].Text == "cc", string.Join("|", w.Lines.ConvertAll(x => x.Text)));
            Check("text wrapped height", Near(w.Height, 39f), $"{w.Height}");

            var h = UiTextLayoutEngine.Layout(font, "abcdef", 12f, true);
            Check("text hard-breaks long words", h.Lines.Count == 3 && h.Lines[0].Text == "ab" && h.Lines[1].Text == "cd" && h.Lines[2].Text == "ef", string.Join("|", h.Lines.ConvertAll(x => x.Text)));

            var n = UiTextLayoutEngine.Layout(font, "a\nbb", 0f, false);
            Check("text honours newlines", n.Lines.Count == 2 && Near(n.Width, 10f) && Near(n.Height, 26f), $"{n.Lines.Count} {n.Width} {n.Height}");

            Check("text ellipsis", UiTextLayoutEngine.Ellipsize(font, "abcdef", 20f) == "abc…", UiTextLayoutEngine.Ellipsize(font, "abcdef", 20f));
            Check("text ellipsis no-op when it fits", UiTextLayoutEngine.Ellipsize(font, "abc", 20f) == "abc");
        }

        // ---- framework text: alignment, colour, truncation, wrap sizing
        {
            var theme = PaperTheme.Dark();
            var sim = new Sim(300, 100, theme);
            var red = new UiColor(1f, 0f, 0f, 1f);
            var blue = new UiColor(0f, 0f, 1f, 1f);
            void Build()
            {
                var ui = sim.Ui;
                ui.Box("t").Position(10, 10).Width(100).Height(40).Text("ab").FontSize(10f).Alignment(UiTextAlignment.CenterRight).TextColor(red);
                ui.Box("trunc").Position(10, 60).Width(20).Text("abcdef").FontSize(10f).TextTruncate().TextColor(blue);
                ui.Box("wrap").Position(130, 10).Width(20).Text("aa bb cc").FontSize(10f).TextWrap();
            }
            sim.Frame(Build);
            var glyphs = new List<UiDrawCommand>();
            foreach (var c in sim.Ui.DrawList.Commands) if (c.Kind == UiDrawCommandKind.Glyph && c.Color == red) glyphs.Add(c);
            Check("text draws glyphs", glyphs.Count == 2, $"count={glyphs.Count}");
            Check("text right aligned", glyphs.Count == 2 && Near(glyphs[0].Rect.X, 100f) && Near(glyphs[1].Rect.X, 105f), glyphs.Count == 2 ? $"{glyphs[0].Rect.X} {glyphs[1].Rect.X}" : "");
            Check("text vertically centered", glyphs.Count == 2 && Near(glyphs[0].Rect.Y, 23.5f), glyphs.Count == 2 ? $"{glyphs[0].Rect.Y}" : "");
            Check("wrapped text sizes box height", Near(sim.Rect("wrap").H, 39f), Fmt(sim.Rect("wrap")));
            // truncated text: "abc…" = 4 glyphs at font size 10 (colour defaults to theme text)
            int trunc = 0;
            foreach (var c in sim.Ui.DrawList.Commands) if (c.Kind == UiDrawCommandKind.Glyph && c.Color == blue) trunc++;
            Check("text truncate draws ellipsis form", trunc == 4, $"glyphs={trunc}");
        }

        // ---- theme tokens, presets and bridging
        {
            var dark = PaperTheme.Dark();
            Check("theme dark tokens", dark.IsLight == false && dark.Accent.A > 0.9f && dark.PanelBg.A == 1f && dark.Text != dark.TextDim);
            Check("theme ink contrast", dark.InkOn(dark.Accent) != UiColor.White && PaperTheme.Light().InkOn(UiColor.White) == UiColor.White);
            Check("theme presets selectable", PaperTheme.Preset("Light").IsLight && PaperTheme.Preset("Midnight").Name == "Midnight" && PaperTheme.Preset("HighContrast").Name == "HighContrast" && PaperTheme.Preset("Graphite").Name == "Graphite" && PaperTheme.Preset(null).Name == "Graphite");
            Check("theme presets define dock surfaces", PaperTheme.Graphite().TabBarBg != PaperTheme.Graphite().PanelBg && PaperTheme.Midnight().FloatingTitleBg != PaperTheme.Midnight().FloatingBg && PaperTheme.HighContrast().Splitter != UiColor.Transparent);
            var accented = PaperTheme.Graphite().WithAccent(new UiColor(0.9f, 0.3f, 0.2f, 1f));
            Check("theme with accent updates derived colours", accented.Accent.R == 0.9f && accented.InputFocus == accented.Accent && accented.SelectionSoft.R == 0.9f && accented.SplitterHover == accented.Accent);

            var custom = new PaperTheme { Accent = new UiColor(0.9f, 0.2f, 0.1f, 1f), ButtonBg = new UiColor(0.3f, 0.3f, 0.3f, 1f), PanelBg = new UiColor(0.11f, 0.12f, 0.13f, 1f) };
            Check("theme direct property override", custom.Accent.R == 0.9f && custom.ButtonBg.R == 0.3f && custom.PanelBg.R == 0.11f && custom.WindowBg.R > 0.05f);

            var sim = new Sim(300, 120, custom);
            int btnId = 0;
            void Build() { var b = sim.Ui.Button("b", "X").Position(10, 10); btnId = b.ElementId; }
            sim.Frame(Build);
            Check("widgets read custom theme", sim.Ui.GetElementStyle(btnId).BackgroundColor == custom.ButtonBg);
            Check("unknown element style is null", sim.Ui.GetElementStyle(12345) == null);
        }

        // ---- pruning: element count and rect registry reflect only the current frame
        {
            var sim = new Sim(300, 120);
            bool second = true;
            void Build()
            {
                sim.Ui.Box("a").Position(10, 10).Size(20, 20);
                if (second) sim.Ui.Box("b").Position(40, 10).Size(20, 20);
            }
            sim.Frame(Build);
            int countWith = sim.Ui.ElementCount;
            Check("rect registry has both", sim.HasRect("a") && sim.HasRect("b"));
            second = false; sim.Frame(Build);
            Check("element count prunes removed element", sim.Ui.ElementCount == countWith - 1, $"{countWith} → {sim.Ui.ElementCount}");
            Check("rect registry drops removed element", sim.HasRect("a") && !sim.HasRect("b"));
            // named lookup returns the published bounds; an explicitly named element wins over string ids
            var found = sim.Ui.Find("a");
            Check("named lookup returns bounds", found.Found && found.Name == "a" && Near(found.Bounds.X, 10f) && Near(found.Bounds.W, 20f));
            Check("named lookup of a removed element is not found", !sim.Ui.Find("b").Found);
        }
    }
}

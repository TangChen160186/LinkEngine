using System.Numerics;
using LinkEngine.Rendering;
using LinkEngine.UI.Core;
using Color4 = LinkEngine.UI.Core.UiColor;

namespace LinkEngine.Editor;

/// <summary>
/// Shared first-person HUD renderer used by the editor Game view and the standalone Player.
/// Draws a dynamic crosshair, hit markers, score/target cards, ammo/reload panel and capture prompts
/// using only the batched SDF UI renderer + dynamic TTF atlas, so it stays crisp at any resolution.
/// </summary>
public static class FpsHudRenderer
{
    private static readonly Color4 Ink = new(0.035f, 0.055f, 0.085f, 0.66f);
    private static readonly Color4 InkStrong = new(0.02f, 0.035f, 0.055f, 0.82f);
    private static readonly Color4 White = new(0.94f, 0.97f, 1f, 0.96f);
    private static readonly Color4 Dim = new(0.70f, 0.79f, 0.90f, 0.80f);
    private static readonly Color4 Faint = new(0.58f, 0.68f, 0.80f, 0.55f);
    private static readonly Color4 Cyan = new(0.25f, 0.85f, 1f, 1f);
    private static readonly Color4 Amber = new(1f, 0.68f, 0.28f, 1f);
    private static readonly Color4 Red = new(1f, 0.36f, 0.28f, 1f);
    private static readonly Color4 Border = new(0.55f, 0.84f, 1f, 0.18f);

    public static void Draw(UiDrawList r, IUiFontProvider fonts, UiRect view, FpsHudState hud)
    {
        if (r == null || fonts == null || hud == null || !hud.Active || view.W < 8 || view.H < 8) return;
        fonts.SetPixelRatio(r.PixelRatio);
        float s = Math.Clamp(view.H / 720f, 0.72f, 1.35f);
        float cx = view.Center.X, cy = view.Center.Y;

        DrawAnnouncement(r, fonts, view, hud, s);
        DrawScoreCards(r, fonts, view, hud, s);
        DrawAmmoCard(r, fonts, view, hud, s);
        DrawControlsHint(r, fonts, view, s);
        DrawCrosshair(r, view, hud, cx, cy, s);
        DrawHitMarker(r, view, hud, cx, cy, s);
        if (hud.Paused) DrawPausedBadge(r, fonts, view, s);
        else if (!hud.PointerCaptured) DrawCapturePrompt(r, fonts, view, s);
    }

    // ------------------------------------------------------------------ primitives
    private static Color4 A(Color4 c, float alpha) => new(c.R, c.G, c.B, c.A * Math.Clamp(alpha, 0f, 1f));

    private static void Card(UiDrawList r, UiRect rect, float s)
    {
        r.DrawShadow(rect.X, rect.Y, rect.W, rect.H, 8f * s, 12f * s, 0.55f);
        r.DrawRect(rect, Ink, 8f * s);
        r.DrawStroke(rect, Border, 1f, 8f * s);
        // small accent tick at the top-left edge
        r.DrawRect(rect.X + 12f * s, rect.Y, 26f * s, 2f * s, Cyan, 1f * s);
    }

    private static float TextWidth(IUiFontProvider fonts, string text, float size, bool bold = false, bool mono = false)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        return fonts.Get(size, bold, mono).Measure(text);
    }

    private static float DrawText(UiDrawList r, IUiFontProvider fonts, string text, float x, float y, Color4 color, float size, bool bold = false, bool mono = false, int align = 0)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var font = fonts.Get(size, bold, mono);
        float width = font.Measure(text);
        if (align == 1) x -= width * 0.5f; else if (align == 2) x -= width;
        float pen = x; int prev = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            bool surrogate = char.IsHighSurrogate(text[i]) && i + 1 < text.Length;
            if (prev != 0) pen += font.GetKerning(prev, cp);
            var g = font.GetGlyph(cp);
            if (g.HasBitmap)
                r.DrawGlyph(font.AtlasTexture, pen + g.X0, y + g.Y0, g.X1 - g.X0, g.Y1 - g.Y0, g.U0, g.V0, g.U1, g.V1, color);
            pen += g.Advance; prev = cp;
            if (surrogate) i++;
        }
        return width;
    }

    // ------------------------------------------------------------------ cards
    private static void DrawScoreCards(UiDrawList r, IUiFontProvider fonts, UiRect view, FpsHudState hud, float s)
    {
        float x = view.X + 22f * s, y = view.Y + 22f * s;
        float scoreW = 206f * s, h = 64f * s;
        var scoreRect = new UiRect(x, y, scoreW, h);
        Card(r, scoreRect, s);
        DrawText(r, fonts, "SCORE", x + 14f * s, y + 10f * s, Dim, 10.5f * s, true);
        DrawText(r, fonts, hud.Score.ToString("D5"), x + 14f * s, y + 24f * s, White, 27f * s, true, true);
        DrawText(r, fonts, $"ACC {hud.Accuracy * 100f:F0}%", x + scoreW - 14f * s, y + 14f * s, Cyan, 11f * s, true, true, 2);
        DrawText(r, fonts, $"{hud.ShotsHit}/{hud.ShotsFired} HITS", x + scoreW - 14f * s, y + 32f * s, Faint, 9.5f * s, false, true, 2);

        float tx = scoreRect.Right + 10f * s, tw = 166f * s;
        var targetRect = new UiRect(tx, y, tw, h);
        Card(r, targetRect, s);
        DrawText(r, fonts, "TARGETS", tx + 14f * s, y + 10f * s, Dim, 10.5f * s, true);
        bool clear = hud.TargetsTotal > 0 && hud.TargetsAlive == 0;
        Color4 targetColor = clear ? Amber : (hud.TargetsAlive <= 2 && hud.TargetsTotal > 2 ? Amber : White);
        DrawText(r, fonts, $"{hud.TargetsAlive}/{hud.TargetsTotal}", tx + 14f * s, y + 24f * s, targetColor, 24f * s, true, true);
        DrawText(r, fonts, clear ? "CLEAR" : "ONLINE", tx + tw - 14f * s, y + 12f * s, clear ? Amber : Cyan, 10f * s, true, true, 2);
        int shown = Math.Clamp(hud.TargetsTotal, 0, 10);
        float pipX = tx + 15f * s, pipY = y + h - 12f * s;
        for (int i = 0; i < shown; i++)
        {
            bool alive = i < hud.TargetsAlive;
            r.DrawCircle(pipX + i * 12f * s, pipY, 3.1f * s, alive ? Cyan : new Color4(0.4f, 0.5f, 0.62f, 0.35f));
        }
    }

    private static void DrawAmmoCard(UiDrawList r, IUiFontProvider fonts, UiRect view, FpsHudState hud, float s)
    {
        float w = 204f * s, h = 78f * s;
        var rect = new UiRect(view.Right - 22f * s - w, view.Bottom - 22f * s - h, w, h);
        Card(r, rect, s);
        float x = rect.X + 14f * s, y = rect.Y;
        DrawText(r, fonts, hud.WeaponName, x, y + 10f * s, Dim, 10.5f * s, true);
        bool empty = hud.Ammo <= 0;
        bool low = !empty && hud.Ammo <= Math.Max(2, hud.MagazineSize / 4);
        Color4 ammoColor = empty ? Red : (low ? Amber : White);
        string ammo = hud.Ammo.ToString("D2");
        float aw = DrawText(r, fonts, ammo, x, y + 24f * s, ammoColor, 34f * s, true, true);
        DrawText(r, fonts, $"/ {hud.MagazineSize:D2}", x + aw + 8f * s, y + 42f * s, Dim, 15f * s, false, true);

        if (hud.Reloading)
        {
            DrawText(r, fonts, "RELOADING", rect.Right - 14f * s, y + 14f * s, Amber, 11f * s, true, true, 2);
            float barW = 96f * s, barH = 4f * s;
            float bx = rect.Right - 14f * s - barW, by = y + 34f * s;
            r.DrawRect(bx, by, barW, barH, new Color4(1f, 1f, 1f, 0.10f), barH * 0.5f);
            r.DrawRect(bx, by, barW * Math.Clamp(hud.ReloadProgress, 0f, 1f), barH, Amber, barH * 0.5f);
        }
        else if (empty)
        {
            DrawText(r, fonts, "PRESS R", rect.Right - 14f * s, y + 14f * s, Red, 11f * s, true, true, 2);
            DrawText(r, fonts, "TO RELOAD", rect.Right - 14f * s, y + 29f * s, A(Red, 0.8f), 9.5f * s, true, true, 2);
        }
        else
        {
            DrawText(r, fonts, "READY", rect.Right - 14f * s, y + 14f * s, Cyan, 11f * s, true, true, 2);
            DrawText(r, fonts, "AUTO", rect.Right - 14f * s, y + 29f * s, Faint, 9.5f * s, false, true, 2);
        }
        // bottom readiness line
        float lineY = rect.Bottom - 10f * s;
        r.DrawRect(x, lineY, rect.W - 28f * s, 2f * s, new Color4(1f, 1f, 1f, 0.08f), 1f * s);
        if (hud.Reloading) r.DrawRect(x, lineY, (rect.W - 28f * s) * Math.Clamp(hud.ReloadProgress, 0f, 1f), 2f * s, Amber, 1f * s);
        else r.DrawRect(x, lineY, (rect.W - 28f * s) * Math.Clamp(hud.Ammo / (float)Math.Max(1, hud.MagazineSize), 0f, 1f), 2f * s, ammoColor, 1f * s);
    }

    private static void DrawControlsHint(UiDrawList r, IUiFontProvider fonts, UiRect view, float s)
    {
        const string hint = "WASD MOVE   SHIFT SPRINT   SPACE JUMP   LMB FIRE   R RELOAD";
        float size = 10.5f * s;
        float tw = TextWidth(fonts, hint, size, true);
        float w = tw + 24f * s, h = 26f * s;
        var rect = new UiRect(view.X + 22f * s, view.Bottom - 22f * s - h, w, h);
        r.DrawRect(rect, Ink, 6f * s);
        r.DrawStroke(rect, new Color4(1f, 1f, 1f, 0.08f), 1f, 6f * s);
        DrawText(r, fonts, hint, rect.X + 12f * s, rect.Y + (h - fonts.Get(size, true).LineHeight) * 0.5f, Dim, size, true);
    }

    // ------------------------------------------------------------------ crosshair / hit feedback
    private static void DrawCrosshair(UiDrawList r, UiRect view, FpsHudState hud, float cx, float cy, float s)
    {
        Color4 col = hud.OnTarget ? Cyan : White;
        float spread = Math.Clamp(hud.CrosshairSpread, 1f, 2.2f);
        float gap = (4.5f + (spread - 1f) * 7.5f) * s;
        float len = 8.5f * s, thick = 2.1f * s, under = thick + 2.6f * s;
        void Line(float x0, float y0, float x1, float y1, float t, Color4 c)
        {
            r.DrawLine(x0, y0, x1, y1, c, t);
        }
        // dark underlay keeps the reticle readable on bright surfaces
        Line(cx - gap - len, cy, cx - gap, cy, under, InkStrong);
        Line(cx + gap, cy, cx + gap + len, cy, under, InkStrong);
        Line(cx, cy - gap - len, cx, cy - gap, under, InkStrong);
        Line(cx, cy + gap, cx, cy + gap + len, under, InkStrong);
        r.DrawCircle(cx, cy, 2.6f * s, InkStrong);
        // colored reticle
        Line(cx - gap - len, cy, cx - gap, cy, thick, A(col, 0.95f));
        Line(cx + gap, cy, cx + gap + len, cy, thick, A(col, 0.95f));
        Line(cx, cy - gap - len, cx, cy - gap, thick, A(col, 0.95f));
        Line(cx, cy + gap, cx, cy + gap + len, thick, A(col, 0.95f));
        r.DrawCircle(cx, cy, 1.7f * s, col);
        if (hud.OnTarget)
        {
            // corner brackets when the ray hits a live target
            float d = gap + len + 3.5f * s, b = 4.5f * s;
            float l = 1.5f * s;
            Line(cx - d, cy - d, cx - d + b, cy - d, l, A(Cyan, 0.9f)); Line(cx - d, cy - d, cx - d, cy - d + b, l, A(Cyan, 0.9f));
            Line(cx + d, cy - d, cx + d - b, cy - d, l, A(Cyan, 0.9f)); Line(cx + d, cy - d, cx + d, cy - d + b, l, A(Cyan, 0.9f));
            Line(cx - d, cy + d, cx - d + b, cy + d, l, A(Cyan, 0.9f)); Line(cx - d, cy + d, cx - d, cy + d - b, l, A(Cyan, 0.9f));
            Line(cx + d, cy + d, cx + d - b, cy + d, l, A(Cyan, 0.9f)); Line(cx + d, cy + d, cx + d, cy + d - b, l, A(Cyan, 0.9f));
        }
    }

    private static void DrawHitMarker(UiDrawList r, UiRect view, FpsHudState hud, float cx, float cy, float s)
    {
        float alpha = Math.Max(hud.HitMarker, hud.KillMarker);
        if (alpha <= 0.01f) return;
        bool kill = hud.KillMarker > 0.01f;
        Color4 col = kill ? Red : White;
        float age = 1f - alpha;
        float inner = (10f + age * 5f) * s, outer = inner + (10f - age * 2f) * s;
        float thick = (kill ? 3.0f : 2.4f) * s;
        void Tick(float sx, float sy)
        {
            float x0 = cx + sx * inner * 0.72f, y0 = cy + sy * inner * 0.72f;
            float x1 = cx + sx * outer * 0.72f, y1 = cy + sy * outer * 0.72f;
            r.DrawLine(x0, y0, x1, y1, InkStrong, thick + 2.4f * s);
            r.DrawLine(x0, y0, x1, y1, A(col, alpha), thick);
        }
        Tick(-1, -1); Tick(1, -1); Tick(-1, 1); Tick(1, 1);
        if (kill) r.DrawCircle(cx, cy, (3f + age * 3f) * s, A(Red, alpha * 0.85f));
    }

    // ------------------------------------------------------------------ overlays
    private static void DrawAnnouncement(UiDrawList r, IUiFontProvider fonts, UiRect view, FpsHudState hud, float s)
    {
        if (string.IsNullOrWhiteSpace(hud.Announcement) || hud.AnnouncementTimer <= 0f) return;
        float life = Math.Clamp(hud.AnnouncementTimer / MathF.Max(0.01f, hud.AnnouncementDuration), 0f, 1f);
        float alpha = Math.Clamp(hud.AnnouncementTimer / 0.35f, 0f, 1f);
        float rise = (1f - Math.Clamp((1f - life) * 6f, 0f, 1f)) * -8f * s;
        float size = 15f * s;
        bool clear = hud.Announcement.StartsWith("RANGE", StringComparison.OrdinalIgnoreCase);
        Color4 col = clear ? Amber : White;
        float tw = TextWidth(fonts, hud.Announcement, size, true);
        float w = tw + 46f * s, h = 38f * s;
        var rect = new UiRect(view.Center.X - w * 0.5f, view.Y + 26f * s + rise, w, h);
        r.DrawShadow(rect.X, rect.Y, rect.W, rect.H, 8f * s, 12f * s, 0.6f * alpha);
        r.DrawRect(rect, A(InkStrong, alpha), 8f * s);
        r.DrawStroke(rect, A(clear ? Amber : Cyan, 0.45f * alpha), 1.2f, 8f * s);
        r.DrawRect(rect.X + 12f * s, rect.Y + h * 0.5f - 2f * s, 4f * s, 4f * s, A(clear ? Amber : Cyan, alpha), 2f * s);
        DrawText(r, fonts, hud.Announcement, view.Center.X, rect.Y + (h - fonts.Get(size, true).LineHeight) * 0.5f, A(col, alpha), size, true, false, 1);
    }

    private static void DrawCapturePrompt(UiDrawList r, IUiFontProvider fonts, UiRect view, float s)
    {
        float w = 288f * s, h = 50f * s;
        var rect = new UiRect(view.Center.X - w * 0.5f, view.Center.Y + view.H * 0.17f, w, h);
        r.DrawShadow(rect.X, rect.Y, rect.W, rect.H, 9f * s, 14f * s, 0.6f);
        r.DrawRect(rect, InkStrong, 9f * s);
        r.DrawStroke(rect, A(Cyan, 0.42f), 1.2f, 9f * s);
        float t1 = 13f * s, t2 = 10.5f * s;
        DrawText(r, fonts, "CLICK TO LOCK CURSOR", view.Center.X, rect.Y + 8f * s, White, t1, true, false, 1);
        DrawText(r, fonts, "Mouse look + LMB fire  ·  Esc releases", view.Center.X, rect.Y + 28f * s, Dim, t2, false, false, 1);
    }

    private static void DrawPausedBadge(UiDrawList r, IUiFontProvider fonts, UiRect view, float s)
    {
        float size = 15f * s;
        string text = "PAUSED";
        float tw = TextWidth(fonts, text, size, true);
        float w = tw + 40f * s, h = 36f * s;
        var rect = new UiRect(view.Center.X - w * 0.5f, view.Y + 74f * s, w, h);
        r.DrawRect(rect, InkStrong, 8f * s);
        r.DrawStroke(rect, A(Amber, 0.5f), 1.2f, 8f * s);
        DrawText(r, fonts, text, view.Center.X, rect.Y + (h - fonts.Get(size, true).LineHeight) * 0.5f, Amber, size, true, false, 1);
    }
}

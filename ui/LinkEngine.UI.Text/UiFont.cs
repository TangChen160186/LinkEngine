using System.Runtime.InteropServices;
using LinkEngine.UI.Core;
using StbTrueTypeSharp;

namespace LinkEngine.UI.Text;

/// <summary>Pinned TrueType font file shared by all rasterized sizes of one family/weight.</summary>
public sealed class FontFace
{
    private readonly GCHandle _pin;
    private readonly byte[] _data;
    public StbTrueType.stbtt_fontinfo Info { get; } = new();
    public bool Valid { get; }

    public FontFace(string path)
    {
        try
        {
            _data = File.ReadAllBytes(path);
            _pin = GCHandle.Alloc(_data, GCHandleType.Pinned);
            unsafe
            {
                byte* ptr = (byte*)_pin.AddrOfPinnedObject();
                int offset = StbTrueType.stbtt_GetFontOffsetForIndex(ptr, 0);
                if (offset < 0) offset = 0;
                Valid = StbTrueType.stbtt_InitFont(Info, ptr, offset) != 0;
            }
        }
        catch { Valid = false; }
    }
}

/// <summary>
/// Rasterizes glyphs on demand into a single-channel atlas texture. Atlas allocation/upload goes through the generic
/// <see cref="IUiTextureService"/>, so the text layer has no graphics-API dependency. Metrics are logical pixels.
/// </summary>
public sealed class UiFont : IUiFont, IDisposable
{
    public FontFace Face { get; }
    public int PixelSize { get; }
    public float PixelRatio { get; }
    public float LogicalSize { get; }
    public int AtlasTexture { get; private set; }
    public float Ascent { get; private set; }
    public float Descent { get; private set; }
    public float LineHeight { get; private set; }
    public float Size { get; private set; }
    public float IntAscent { get; private set; }
    public float IntDescent { get; private set; }

    private const int AtlasSize = 1024;
    private readonly IUiTextureService _textures;
    private readonly byte[] _atlas = new byte[AtlasSize * AtlasSize];
    private byte[] _uploadScratch = new byte[64 * 64];
    private readonly Dictionary<int, UiGlyph> _glyphs = new();
    private int _penX, _penY, _rowHeight;
    private float _scale;
    private int _ascentUnits, _descentUnits, _lineGapUnits;

    public UiFont(FontFace face, float logicalSize, float pixelRatio, IUiTextureService textures)
    {
        Face = face; LogicalSize = logicalSize; PixelRatio = pixelRatio; _textures = textures;
        PixelSize = Math.Max(6, (int)MathF.Round(logicalSize * pixelRatio));
        unsafe
        {
            var info = Face.Info;
            _scale = StbTrueType.stbtt_ScaleForPixelHeight(info, PixelSize);
            fixed (int* a = &_ascentUnits, d = &_descentUnits, l = &_lineGapUnits)
                StbTrueType.stbtt_GetFontVMetrics(info, a, d, l);
            Ascent = _ascentUnits * _scale / PixelRatio;
            Descent = _descentUnits * _scale / PixelRatio;
            LineHeight = (_ascentUnits - _descentUnits + _lineGapUnits) * _scale / PixelRatio;
        }
        Size = LineHeight;
        IntAscent = MathF.Ceiling(Ascent); IntDescent = MathF.Ceiling(-Descent);
        if (_textures != null) AtlasTexture = _textures.CreateTexture(AtlasSize, AtlasSize, _atlas, UiTextureFormat.R8, linearFilter: true, clamp: true);
    }

    public UiGlyph GetGlyph(int codepoint)
    {
        if (_glyphs.TryGetValue(codepoint, out var g)) return g;
        g = new UiGlyph { Codepoint = codepoint };
        _glyphs[codepoint] = g;
        unsafe
        {
            var info = Face.Info;
            int advance = 0, lsb = 0;
            StbTrueType.stbtt_GetCodepointHMetrics(info, codepoint, &advance, &lsb);
            g.Advance = advance * _scale / PixelRatio;
            int w = 0, h = 0, xoff = 0, yoff = 0;
            byte* bmp = StbTrueType.stbtt_GetCodepointBitmap(info, 0, _scale, codepoint, &w, &h, &xoff, &yoff);
            if (bmp == null || w <= 0 || h <= 0) return g;
            g.HasBitmap = true;
            if (_penX + w + 2 > AtlasSize) { _penX = 0; _penY += _rowHeight + 2; _rowHeight = 0; }
            if (_penY + h + 2 > AtlasSize) { g.HasBitmap = false; return g; } // atlas full: keep advance, draw nothing
            int ax = _penX, ay = _penY;
            _penX += w + 2; _rowHeight = Math.Max(_rowHeight, h);
            // stb returns tightly packed rows with stride w; stage a contiguous copy before uploading to the atlas.
            if (_uploadScratch.Length < w * h) _uploadScratch = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                byte* src = bmp + y * w;
                int dst = y * w;
                int atlasRow = (ay + y) * AtlasSize + ax;
                for (int x = 0; x < w; x++) { _uploadScratch[dst + x] = src[x]; _atlas[atlasRow + x] = src[x]; }
            }
            _textures?.UpdateTexture(AtlasTexture, ax, ay, w, h, _uploadScratch.AsSpan(0, w * h));
            StbTrueType.stbtt_FreeBitmap(bmp, null);
            g.X0 = xoff / PixelRatio;
            g.Y0 = (Ascent * PixelRatio + yoff) / PixelRatio;
            g.X1 = (xoff + w) / PixelRatio;
            g.Y1 = (Ascent * PixelRatio + yoff + h) / PixelRatio;
            g.U0 = ax / (float)AtlasSize; g.V0 = ay / (float)AtlasSize;
            g.U1 = (ax + w) / (float)AtlasSize; g.V1 = (ay + h) / (float)AtlasSize;
        }
        return g;
    }

    public float GetKerning(int a, int b)
    {
        if (a <= 0 || b <= 0) return 0f;
        return StbTrueType.stbtt_GetCodepointKernAdvance(Face.Info, a, b) * _scale / PixelRatio;
    }

    public float Measure(string text, int start = 0, int count = -1)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (count < 0) count = text.Length - start;
        float width = 0f; int prev = 0;
        for (int i = 0; i < count; i++)
        {
            int cp = char.ConvertToUtf32(text, start + i);
            if (char.IsHighSurrogate(text[start + i]) && i + 1 < count) i++;
            var g = GetGlyph(cp); width += g.Advance; if (prev != 0) width += GetKerning(prev, cp); prev = cp;
        }
        return width;
    }

    public void Dispose()
    {
        if (AtlasTexture != 0) { _textures?.DestroyTexture(AtlasTexture); AtlasTexture = 0; }
    }
}

/// <summary>Creates and caches fonts for the regular, bold, mono and mono-bold families at logical sizes.</summary>
public sealed class FontManager : IUiFontProvider, IDisposable
{
    private readonly IUiTextureService _textures;
    private FontFace _regular, _bold, _mono, _monoBold;
    private readonly Dictionary<(bool bold, bool mono, int size), UiFont> _fonts = new();
    private readonly Dictionary<(float size, float ratio), UiFont> _cache = new();
    public float PixelRatio { get; private set; } = 1f;

    public FontManager(IUiTextureService textures, string regularPath, string boldPath, string monoPath = null, string monoBoldPath = null)
    {
        _textures = textures;
        _regular = new FontFace(File.Exists(regularPath) ? regularPath : FallbackFont(false));
        _bold = new FontFace(File.Exists(boldPath) ? boldPath : (_regular.Valid ? regularPath : FallbackFont(true)));
        string mono = File.Exists(monoPath) ? monoPath : regularPath;
        _mono = new FontFace(File.Exists(mono) ? mono : FallbackFont(false));
        _monoBold = new FontFace(File.Exists(monoBoldPath) ? monoBoldPath : mono);
    }

    public static string FallbackFont(bool bold)
    {
        string[] candidates = bold
            ? new[] { @"C:\Windows\Fonts\segoeuib.ttf", @"C:\Windows\Fonts\arialbd.ttf", @"C:\Windows\Fonts\consolab.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", "/System/Library/Fonts/Helvetica.ttc" }
            : new[] { @"C:\Windows\Fonts\segoeui.ttf", @"C:\Windows\Fonts\arial.ttf", @"C:\Windows\Fonts\consola.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/System/Library/Fonts/Helvetica.ttc" };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        return candidates[0];
    }

    public void SetPixelRatio(float ratio)
    {
        if (MathF.Abs(ratio - PixelRatio) > 0.001f) { PixelRatio = ratio; ClearFonts(); }
    }

    public void SetFontPaths(string regular, string bold, string mono, string monoBold)
    {
        _regular = new FontFace(File.Exists(regular) ? regular : FallbackFont(false));
        _bold = new FontFace(File.Exists(bold) ? bold : (_regular.Valid ? regular : FallbackFont(true)));
        _mono = new FontFace(File.Exists(mono) ? mono : (_regular.Valid ? regular : FallbackFont(false)));
        _monoBold = new FontFace(File.Exists(monoBold) ? monoBold : (_bold.Valid ? bold : _regular.Valid ? regular : FallbackFont(true)));
        ClearFonts();
    }

    private void ClearFonts()
    {
        foreach (var f in _cache.Values) f.Dispose();
        _cache.Clear();
    }

    public IUiFont Get(float logicalSize, bool bold = false, bool mono = false)
    {
        var face = mono ? (bold ? _monoBold : _mono) : (bold ? _bold : _regular);
        if (face == null || !face.Valid) face = _regular;
        float key = MathF.Round(logicalSize * 2f) / 2f;
        var ck = (key + (bold ? 1000f : 0f) + (mono ? 2000f : 0f), PixelRatio);
        if (_cache.TryGetValue(ck, out var f)) return f;
        f = new UiFont(face, key, PixelRatio, _textures);
        _cache[ck] = f;
        return f;
    }

    public void Dispose() { ClearFonts(); _fonts.Clear(); }
}

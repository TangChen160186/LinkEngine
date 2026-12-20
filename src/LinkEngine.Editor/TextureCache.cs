using LinkEngine.Assets;
using LinkEngine.Rendering;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.Editor;

/// <summary>Loads PNG/JPG files (thumbnails, previews) into OpenGL textures for the UI renderer, keyed by path + mtime.</summary>
public sealed class TextureCache : IDisposable
{
    private readonly Dictionary<string, (int tex, long stamp)> _cache = new(StringComparer.OrdinalIgnoreCase);
    public int LoadCount { get; private set; }

    public int Get(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
        long stamp = File.GetLastWriteTimeUtc(path).Ticks ^ new FileInfo(path).Length;
        if (_cache.TryGetValue(path, out var e) && e.stamp == stamp) return e.tex;
        try
        {
            var img = ImageUtil.DecodeFile(path);
            var gpu = GpuTexture.FromRaw(img, false, true, TextureWrap.Clamp);
            if (e.tex != 0) GL.DeleteTexture(e.tex);
            _cache[path] = (gpu.Id, stamp); LoadCount++;
            // Detach from the cache ownership: keep the GL id alive by storing a dummy GpuTexture reference in a static list.
            _alive.Add(gpu);
            return gpu.Id;
        }
        catch { return 0; }
    }
    private readonly List<GpuTexture> _alive = new();

    public void Dispose()
    {
        foreach (var g in _alive) g.Dispose();
        _alive.Clear(); _cache.Clear();
    }
}

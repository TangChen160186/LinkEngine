using LinkEngine.Core;
using OpenTK.Graphics.OpenGL4;

namespace LinkEngine.Rendering;

public enum RenderTextureFormat { RGBA16F, RGBA8, RGBA8SRGB, Depth32F, R32F }

public readonly struct RenderGraphTexture
{
    public int Index { get; }
    public RenderGraphTexture(int index) { Index = index; }
    public static RenderGraphTexture Invalid => new(-1);
    public bool IsValid => Index >= 0;
}

public readonly struct RenderGraphBuffer
{
    public int Index { get; }
    public RenderGraphBuffer(int index) { Index = index; }
    public static RenderGraphBuffer Invalid => new(-1);
    public bool IsValid => Index >= 0;
}

public sealed class TextureResourceDesc
{
    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public RenderTextureFormat Format { get; set; }
    public bool IsDepth => Format == RenderTextureFormat.Depth32F;
    public bool IsImported { get; set; }
    public int ImportedTextureId { get; set; }
}

public sealed class BufferResourceDesc
{
    public string Name { get; set; } = "";
    public int Size { get; set; }
    public bool IsImported { get; set; }
    public int ImportedBufferId { get; set; }
}

public sealed class RenderGraphPass
{
    public string Name { get; init; } = "";
    public int Order { get; init; }
    public List<RenderGraphTexture> Reads { get; } = new();
    public List<RenderGraphTexture> Writes { get; } = new();
    public List<RenderGraphBuffer> ReadBuffers { get; } = new();
    public List<RenderGraphBuffer> WriteBuffers { get; } = new();
    public bool SideEffect { get; set; }
    public Action<RenderGraphContext> Execute { get; set; }
    public bool Culled { get; set; }
}

public sealed class RenderGraphPassBuilder
{
    internal readonly RenderGraphPass Pass;
    private readonly RenderGraph _graph;
    internal RenderGraphPassBuilder(RenderGraph graph, RenderGraphPass pass) { _graph = graph; Pass = pass; }

    public void ReadTexture(RenderGraphTexture t) { if (t.IsValid && !Pass.Reads.Contains(t)) Pass.Reads.Add(t); }
    public void WriteTexture(RenderGraphTexture t) { if (t.IsValid && !Pass.Writes.Contains(t)) Pass.Writes.Add(t); }
    public void ReadWriteTexture(RenderGraphTexture t) { ReadTexture(t); WriteTexture(t); }
    public void ReadBuffer(RenderGraphBuffer b) { if (b.IsValid && !Pass.ReadBuffers.Contains(b)) Pass.ReadBuffers.Add(b); }
    public void WriteBuffer(RenderGraphBuffer b) { if (b.IsValid && !Pass.WriteBuffers.Contains(b)) Pass.WriteBuffers.Add(b); }
    public void ReadWriteBuffer(RenderGraphBuffer b) { ReadBuffer(b); WriteBuffer(b); }
    public void SetSideEffect() => Pass.SideEffect = true;
    public void Execute(Action<RenderGraphContext> action) => Pass.Execute = action;
}

public sealed class RenderGraphPassDebug
{
    public string Name { get; set; } = "";
    public bool Culled { get; set; }
    public bool SideEffect { get; set; }
    public int Order { get; set; }
    public List<string> Reads { get; set; } = new();
    public List<string> Writes { get; set; } = new();
    public double GpuMilliseconds { get; set; }
}

/// <summary>GPU resource wrapper owned by the transient pool or imported from the pipeline output.</summary>
public sealed class PooledRenderTexture
{
    public int GlTexture { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public RenderTextureFormat Format { get; set; }
    public bool IsDepth => Format == RenderTextureFormat.Depth32F;
    public void Dispose() { if (GlTexture != 0) { GL.DeleteTexture(GlTexture); GlTexture = 0; } }
}

public sealed class PooledRenderBuffer
{
    public int GlBuffer { get; set; }
    public int Size { get; set; }
    public void Dispose() { if (GlBuffer != 0) { GL.DeleteBuffer(GlBuffer); GlBuffer = 0; } }
}

internal sealed class PassExecution
{
    public RenderGraphPass Pass;
    public int FirstUseResourceIndex; public List<(int resIndex, bool isBuffer, bool isWrite)> Uses = new();
}

/// <summary>
/// Frame render graph with explicit read/write resource declarations, pass culling, dependency topological ordering,
/// transient GPU resource pooling with in-frame aliasing, and per-pass GPU timer queries.
/// </summary>
public sealed class RenderGraph
{
    public string Name { get; set; } = "RenderGraph";
    private readonly List<TextureResourceDesc> _textures = new();
    private readonly List<BufferResourceDesc> _buffers = new();
    private readonly List<RenderGraphPass> _passes = new();
    private readonly HashSet<int> _outputs = new();
    private readonly List<RenderGraphPassDebug> _debug = new();
    private readonly Dictionary<int, List<int>> _dependents = new();
    private readonly List<int> _topoOrder = new();
    private readonly HashSet<int> _kept = new();
    public IReadOnlyList<RenderGraphPassDebug> DebugPasses => _debug;
    public bool IsCompiled { get; private set; }

    public RenderGraphTexture CreateTexture(int width, int height, RenderTextureFormat format, string name)
    {
        _textures.Add(new TextureResourceDesc { Width = Math.Max(1, width), Height = Math.Max(1, height), Format = format, Name = name });
        return new RenderGraphTexture(_textures.Count - 1);
    }

    public RenderGraphTexture ImportTexture(int width, int height, RenderTextureFormat format, int glTexture, string name)
    {
        _textures.Add(new TextureResourceDesc { Width = Math.Max(1, width), Height = Math.Max(1, height), Format = format, Name = name, IsImported = true, ImportedTextureId = glTexture });
        return new RenderGraphTexture(_textures.Count - 1);
    }

    public RenderGraphBuffer CreateBuffer(int size, string name)
    {
        _buffers.Add(new BufferResourceDesc { Size = Math.Max(4, size), Name = name });
        return new RenderGraphBuffer(_buffers.Count - 1);
    }

    public RenderGraphBuffer ImportBuffer(int glBuffer, int size, string name)
    {
        _buffers.Add(new BufferResourceDesc { Size = size, Name = name, IsImported = true, ImportedBufferId = glBuffer });
        return new RenderGraphBuffer(_buffers.Count - 1);
    }

    public RenderGraphPassBuilder AddPass(string name, Action<RenderGraphPassBuilder> declare, Action<RenderGraphContext> execute = null)
    {
        var pass = new RenderGraphPass { Name = name, Order = _passes.Count, Execute = execute };
        var builder = new RenderGraphPassBuilder(this, pass);
        declare?.Invoke(builder);
        _passes.Add(pass);
        IsCompiled = false;
        return builder;
    }

    public void MarkOutput(RenderGraphTexture texture)
    {
        if (texture.IsValid) { _outputs.Add(texture.Index); IsCompiled = false; }
    }

    public TextureResourceDesc GetTextureDesc(RenderGraphTexture t) => _textures[t.Index];
    public BufferResourceDesc GetBufferDesc(RenderGraphBuffer b) => _buffers[b.Index];

    public void Compile()
    {
        _debug.Clear();
        if (_passes.Count == 0) { IsCompiled = true; return; }
        // ---- pass culling: trace from outputs and side-effect passes back through earlier producers of every read resource.
        var writers = new Dictionary<int, List<int>>();
        void AddWriter(int key, int pass) { if (!writers.TryGetValue(key, out var list)) { list = new List<int>(); writers[key] = list; } list.Add(pass); }
        for (int i = 0; i < _passes.Count; i++)
        {
            foreach (var t in _passes[i].Writes) AddWriter(t.Index, i);
            foreach (var b in _passes[i].WriteBuffers) AddWriter(_textures.Count + b.Index, i);
        }
        int ProducerBefore(int key, int order)
        {
            if (!writers.TryGetValue(key, out var list)) return -1;
            int best = -1; foreach (var w in list) if (w < order && w > best) best = w;
            return best;
        }
        var needed = new HashSet<int>();
        var stack = new Stack<int>();
        foreach (var o in _outputs) if (writers.TryGetValue(o, out var wl) && wl.Count > 0) { int p = wl[^1]; if (needed.Add(p)) stack.Push(p); }
        for (int i = 0; i < _passes.Count; i++) if (_passes[i].SideEffect) { if (needed.Add(i)) stack.Push(i); }
        while (stack.Count > 0)
        {
            int p = stack.Pop(); var pass = _passes[p];
            foreach (var t in pass.Reads) { int pp = ProducerBefore(t.Index, p); if (pp >= 0 && needed.Add(pp)) stack.Push(pp); }
            foreach (var b in pass.ReadBuffers) { int pb = ProducerBefore(_textures.Count + b.Index, p); if (pb >= 0 && needed.Add(pb)) stack.Push(pb); }
        }
        // Keep side-effect passes and anything that writes an output; passes with no Execute are debug-only and culled.
        foreach (var p in _passes) p.Culled = !needed.Contains(p.Order);
        // ---- dependency graph edges (RAW / WAR / WAW) among kept passes.
        _dependents.Clear();
        for (int i = 0; i < _passes.Count; i++) _dependents[i] = new List<int>();
        var lastWriter = new Dictionary<int, int>();
        var readers = new Dictionary<int, HashSet<int>>();
        void AddEdge(int from, int to) { if (from != to && !_dependents[from].Contains(to)) _dependents[from].Add(to); }
        void Process(int p, int key, bool isWrite)
        {
            if (isWrite)
            {
                if (lastWriter.TryGetValue(key, out int lw)) AddEdge(lw, p);
                if (readers.TryGetValue(key, out var rs)) foreach (var r in rs) if (r != p) AddEdge(r, p);
                readers[key] = new HashSet<int>();
                lastWriter[key] = p;
            }
            else
            {
                if (lastWriter.TryGetValue(key, out int lw)) AddEdge(lw, p);
                if (!readers.TryGetValue(key, out var rs)) { rs = new HashSet<int>(); readers[key] = rs; }
                rs.Add(p);
            }
        }
        for (int i = 0; i < _passes.Count; i++)
        {
            if (_passes[i].Culled) continue;
            var pass = _passes[i];
            foreach (var t in pass.Reads) Process(i, t.Index, false);
            foreach (var t in pass.Writes) Process(i, t.Index, true);
            foreach (var b in pass.ReadBuffers) Process(i, _textures.Count + b.Index, false);
            foreach (var b in pass.WriteBuffers) Process(i, _textures.Count + b.Index, true);
        }
        // ---- Kahn topological sort with deterministic original-order tie break.
        var indegree = new int[_passes.Count];
        for (int i = 0; i < _passes.Count; i++)
        {
            if (_passes[i].Culled) continue;
            foreach (var d in _dependents[i]) if (!_passes[d].Culled) indegree[d]++;
        }
        var ready = new SortedSet<int>();
        for (int i = 0; i < _passes.Count; i++) if (!_passes[i].Culled && indegree[i] == 0) ready.Add(i);
        _topoOrder.Clear();
        while (ready.Count > 0)
        {
            int p = ready.Min; ready.Remove(p); _topoOrder.Add(p);
            foreach (var d in _dependents[p]) { if (_passes[d].Culled) continue; if (--indegree[d] == 0) ready.Add(d); }
        }
        // cycle guard (should never happen with valid graph)
        if (_topoOrder.Count < _passes.Count(p => !p.Culled))
            for (int i = 0; i < _passes.Count; i++) if (!_passes[i].Culled && !_topoOrder.Contains(i)) _topoOrder.Add(i);
        // ---- debug info
        foreach (var p in _passes.OrderBy(p => p.Order))
        {
            var d = new RenderGraphPassDebug { Name = p.Name, Culled = p.Culled, SideEffect = p.SideEffect, Order = p.Order };
            foreach (var t in p.Reads) d.Reads.Add("T:" + _textures[t.Index].Name);
            foreach (var b in p.ReadBuffers) d.Reads.Add("B:" + _buffers[b.Index].Name);
            foreach (var t in p.Writes) d.Writes.Add("T:" + _textures[t.Index].Name);
            foreach (var b in p.WriteBuffers) d.Writes.Add("B:" + _buffers[b.Index].Name);
            _debug.Add(d);
        }
        IsCompiled = true;
    }

    internal IReadOnlyList<int> TopoOrder { get { if (!IsCompiled) Compile(); return _topoOrder; } }
    internal RenderGraphPass GetPass(int index) => _passes[index];
    internal TextureResourceDesc TextureDesc(int index) => _textures[index];
    internal BufferResourceDesc BufferDesc(int index) => _buffers[index];

}

public sealed class GpuQueryTimer
{
    private int _queryBegin, _queryEnd; private bool _pending; private bool _running;
    public double LastMilliseconds { get; private set; }
    public void Begin()
    {
        if (_queryBegin == 0) { _queryBegin = GL.GenQuery(); _queryEnd = GL.GenQuery(); }
        GL.QueryCounter(_queryBegin, QueryCounterTarget.Timestamp);
        _running = true;
    }
    public void End()
    {
        if (!_running) return;
        GL.QueryCounter(_queryEnd, QueryCounterTarget.Timestamp);
        _running = false; _pending = true;
    }
    public void Dispose() { if (_queryBegin != 0) { GL.DeleteQuery(_queryBegin); GL.DeleteQuery(_queryEnd); _queryBegin = _queryEnd = 0; } _pending = false; }
    public void Poll()
    {
        if (!_pending) return;
        // Both timestamps belong to the same or previous frame; available check on the end query is sufficient.
        int available = 0;
        GL.GetQueryObject(_queryEnd, GetQueryObjectParam.QueryResultAvailable, out available);
        if (available != 0)
        {
            GL.GetQueryObject(_queryBegin, GetQueryObjectParam.QueryResult, out long start);
            GL.GetQueryObject(_queryEnd, GetQueryObjectParam.QueryResult, out long end);
            if (end >= start) LastMilliseconds = (end - start) / 1_000_000.0;
            _pending = false;
        }
    }
}

/// <summary>Transient texture/buffer pools reused across frames. Supports same-frame aliasing.</summary>
public sealed class RenderGraphPool
{
    private readonly Dictionary<(int w, int h, RenderTextureFormat f), Stack<PooledRenderTexture>> _textures = new();
    private readonly Dictionary<int, Stack<PooledRenderBuffer>> _buffers = new();
    private readonly List<PooledRenderTexture> _allTextures = new();
    private readonly List<PooledRenderBuffer> _allBuffers = new();
    public int TextureAllocationCount { get; private set; }
    public int TextureReuseCount { get; private set; }
    public int PooledTextureCount => _allTextures.Count;

    public PooledRenderTexture AcquireTexture(int w, int h, RenderTextureFormat format)
    {
        var key = (w, h, format);
        if (_textures.TryGetValue(key, out var stack) && stack.Count > 0) { TextureReuseCount++; return stack.Pop(); }
        var tex = CreateTexture(w, h, format); _allTextures.Add(tex); TextureAllocationCount++; return tex;
    }
    public void ReleaseTexture(PooledRenderTexture tex)
    {
        var key = (tex.Width, tex.Height, tex.Format);
        if (!_textures.TryGetValue(key, out var stack)) { stack = new Stack<PooledRenderTexture>(); _textures[key] = stack; }
        stack.Push(tex);
    }
    public PooledRenderBuffer AcquireBuffer(int size)
    {
        if (_buffers.TryGetValue(size, out var stack) && stack.Count > 0) return stack.Pop();
        int id = GL.GenBuffer(); GL.BindBuffer(BufferTarget.ShaderStorageBuffer, id); GL.BufferData(BufferTarget.ShaderStorageBuffer, size, IntPtr.Zero, BufferUsageHint.DynamicCopy);
        var buf = new PooledRenderBuffer { GlBuffer = id, Size = size }; _allBuffers.Add(buf); return buf;
    }
    public void ReleaseBuffer(PooledRenderBuffer buf)
    {
        if (!_buffers.TryGetValue(buf.Size, out var stack)) { stack = new Stack<PooledRenderBuffer>(); _buffers[buf.Size] = stack; }
        stack.Push(buf);
    }
    public void DisposeAll()
    {
        foreach (var t in _allTextures) t.Dispose(); foreach (var b in _allBuffers) b.Dispose();
        _allTextures.Clear(); _allBuffers.Clear(); _textures.Clear(); _buffers.Clear();
    }

    public static PooledRenderTexture CreateTexture(int w, int h, RenderTextureFormat format)
    {
        int id = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, id);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        switch (format)
        {
            case RenderTextureFormat.RGBA16F:
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)(int)All.Rgba16f, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero); break;
            case RenderTextureFormat.RGBA8:
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)(int)All.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero); break;
            case RenderTextureFormat.RGBA8SRGB:
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)(int)All.Srgb8Alpha8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero); break;
            case RenderTextureFormat.Depth32F:
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)(int)All.DepthComponent32f, w, h, 0, PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
                break;
            case RenderTextureFormat.R32F:
                GL.TexImage2D(TextureTarget.Texture2D, 0, (PixelInternalFormat)(int)All.R32f, w, h, 0, PixelFormat.Red, PixelType.Float, IntPtr.Zero); break;
        }
        GL.BindTexture(TextureTarget.Texture2D, 0);
        return new PooledRenderTexture { GlTexture = id, Width = w, Height = h, Format = format };
    }
}

/// <summary>Execution context passed to graph pass callbacks. Owns FBOs created for this frame.</summary>
public sealed class RenderGraphContext : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    private readonly Dictionary<int, PooledRenderTexture> _textures = new();
    private readonly Dictionary<int, PooledRenderBuffer> _buffers = new();
    private readonly List<int> _framebuffers = new();
    private readonly Dictionary<(int color, int depth, bool depthOnly), int> _fboCache = new();
    public RenderGraphContext(int width, int height) { Width = width; Height = height; }
    internal void SetTexture(int handleIndex, PooledRenderTexture tex) => _textures[handleIndex] = tex;
    internal void SetBuffer(int handleIndex, PooledRenderBuffer buf) => _buffers[handleIndex] = buf;
    public PooledRenderTexture GetTexture(RenderGraphTexture handle) => _textures.TryGetValue(handle.Index, out var t) ? t : null;
    public int GetTextureId(RenderGraphTexture handle) => _textures.TryGetValue(handle.Index, out var t) ? t.GlTexture : 0;
    public int GetBufferId(RenderGraphBuffer handle) => _buffers.TryGetValue(handle.Index, out var b) ? b.GlBuffer : 0;

    /// <summary>Builds/returns a framebuffer for the given color/depth attachments. Pass null color for depth-only FBOs.</summary>
    public int GetFramebuffer(PooledRenderTexture color, PooledRenderTexture depth, bool depthOnly = false)
    {
        int cid = depthOnly || color == null ? 0 : color.GlTexture; int did = depth?.GlTexture ?? 0;
        var key = (cid, did, depthOnly || color == null);
        if (_fboCache.TryGetValue(key, out int existing)) return existing;
        int fbo = GL.GenFramebuffer(); _framebuffers.Add(fbo);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        if (depthOnly || color == null)
        {
            GL.DrawBuffer(DrawBufferMode.None); GL.ReadBuffer(ReadBufferMode.None);
            if (depth != null) GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, depth.GlTexture, 0);
        }
        else
        {
            GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, color.GlTexture, 0);
            if (depth != null) GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, depth.GlTexture, 0);
            GL.DrawBuffers(1, new[] { DrawBuffersEnum.ColorAttachment0 });
        }
        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != FramebufferErrorCode.FramebufferComplete) Logger.Error($"Framebuffer incomplete: {status}", "RenderGraph");
        _fboCache[key] = fbo; return fbo;
    }

    public void Dispose()
    {
        foreach (var f in _framebuffers) GL.DeleteFramebuffer(f);
        _framebuffers.Clear(); _fboCache.Clear();
    }
}

/// <summary>Holds persistent GPU timestamp queries per pass across frames.</summary>
public sealed class GpuTimerSet
{
    private readonly Dictionary<string, GpuQueryTimer> _timers = new();
    public void Record(string passName, Action action)
    {
        if (!_timers.TryGetValue(passName, out var timer)) { timer = new GpuQueryTimer(); _timers[passName] = timer; }
        timer.Poll(); // collect the previous frame's result before reusing the query objects
        timer.Begin();
        try { action(); }
        finally { timer.End(); }
    }
    public void PollAll() { foreach (var t in _timers.Values) t.Poll(); }
    public double GetMs(string passName) => _timers.TryGetValue(passName, out var t) ? t.LastMilliseconds : 0.0;
    public double TotalMs => _timers.Values.Sum(t => t.LastMilliseconds);
    public IReadOnlyDictionary<string, double> Snapshot() { var d = new Dictionary<string, double>(); foreach (var kv in _timers) d[kv.Key] = kv.Value.LastMilliseconds; return d; }
    public void Reset() { foreach (var t in _timers.Values) t.Dispose(); _timers.Clear(); }
}

/// <summary>Executes a compiled RenderGraph, managing transient resources, timers and debug groups.</summary>
public sealed class RenderGraphExecutor : IDisposable
{
    public RenderGraphPool Pool { get; } = new();
    public GpuTimerSet Timers { get; } = new();
    public double LastCpuMilliseconds { get; private set; }
    public int LastPassCount { get; private set; }

    public void Execute(RenderGraph graph, int width, int height)
    {
        if (!graph.IsCompiled) graph.Compile();
        var order = graph.TopoOrder;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // determine first/last usage pass index per resource (in topological execution order)
        int tc = 0, bc = 0;
        var lastUseT = new Dictionary<int, int>(); var lastUseB = new Dictionary<int, int>();
        for (int i = 0; i < order.Count; i++)
        {
            var p = graph.GetPass(order[i]);
            foreach (var t in p.Reads) lastUseT[t.Index] = i; foreach (var t in p.Writes) lastUseT[t.Index] = i;
            foreach (var b in p.ReadBuffers) lastUseB[b.Index] = i; foreach (var b in p.WriteBuffers) lastUseB[b.Index] = i;
        }
        var activeT = new Dictionary<int, PooledRenderTexture>(); var activeB = new Dictionary<int, PooledRenderBuffer>();
        using var ctx = new RenderGraphContext(width, height);
        GL.PushDebugGroup(DebugSourceExternal.DebugSourceApplication, 0, graph.Name.Length, graph.Name);
        try
        {
            for (int step = 0; step < order.Count; step++)
            {
                int pi = order[step]; var pass = graph.GetPass(pi);
                // acquire all resources used by this pass
                foreach (var t in pass.Reads.Concat(pass.Writes).Distinct())
                {
                    if (activeT.ContainsKey(t.Index)) continue;
                    var desc = graph.TextureDesc(t.Index);
                    PooledRenderTexture tex;
                    if (desc.IsImported) tex = new PooledRenderTexture { GlTexture = desc.ImportedTextureId, Width = desc.Width, Height = desc.Height, Format = desc.Format };
                    else tex = Pool.AcquireTexture(desc.Width, desc.Height, desc.Format);
                    activeT[t.Index] = tex; ctx.SetTexture(t.Index, tex);
                }
                foreach (var b in pass.ReadBuffers.Concat(pass.WriteBuffers).Distinct())
                {
                    if (activeB.ContainsKey(b.Index)) continue;
                    var desc = graph.BufferDesc(b.Index);
                    PooledRenderBuffer buf = desc.IsImported ? new PooledRenderBuffer { GlBuffer = desc.ImportedBufferId, Size = desc.Size } : Pool.AcquireBuffer(desc.Size);
                    activeB[b.Index] = buf; ctx.SetBuffer(b.Index, buf);
                }
                var capturedPass = pass;
                Timers.Record(pass.Name, () =>
                {
                    GL.PushDebugGroup(DebugSourceExternal.DebugSourceApplication, 0, pass.Name.Length, pass.Name);
                    try { pass.Execute?.Invoke(ctx); }
                    catch (Exception ex) { Logger.Error($"RenderGraph pass '{pass.Name}' failed: {ex.Message}", "RenderGraph"); }
                    finally { GL.PopDebugGroup(); }
                });
                // release transient resources after their last use
                foreach (var t in pass.Reads.Concat(pass.Writes).Distinct())
                {
                    if (!activeT.TryGetValue(t.Index, out var tex)) continue;
                    if (lastUseT.TryGetValue(t.Index, out int last) && last == step)
                    {
                        activeT.Remove(t.Index);
                        var desc = graph.TextureDesc(t.Index);
                        if (!desc.IsImported) Pool.ReleaseTexture(tex);
                    }
                }
                foreach (var b in pass.ReadBuffers.Concat(pass.WriteBuffers).Distinct())
                {
                    if (!activeB.TryGetValue(b.Index, out var buf)) continue;
                    if (lastUseB.TryGetValue(b.Index, out int last) && last == step)
                    {
                        activeB.Remove(b.Index);
                        if (!graph.BufferDesc(b.Index).IsImported) Pool.ReleaseBuffer(buf);
                    }
                }
            }
        }
        finally { GL.PopDebugGroup(); }
        GL.UseProgram(0); GL.BindVertexArray(0);
        Timers.PollAll();
        LastPassCount = order.Count;
        LastCpuMilliseconds = sw.Elapsed.TotalMilliseconds;
    }

    public void Dispose() => Pool.DisposeAll();
}

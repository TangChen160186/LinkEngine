namespace LinkEngine.UI.Core;

/// <summary>
/// Graphics-backend contract: one method that consumes a frame's <see cref="UiDrawList"/>. Everything the toolkit
/// knows about drawing lives in the draw list (pure data), so a backend only translates commands to its API — it never
/// has to implement a growing set of per-primitive draw methods, and the toolkit never touches a graphics API.
/// <para>
/// Backends can consume the draw list directly (using native rounded rects, text and images) or reuse
/// <see cref="UiSdfBatcher"/> to obtain the batched SDF vertex stream expected by the shipped shader
/// (see LinkEngine.UI.OpenGL.UiRenderer for a complete backend).
/// </para>
/// </summary>
public interface IUiRenderer
{
    /// <summary>Renders a complete frame described by <paramref name="drawList"/> onto the surface described by <paramref name="surface"/>.</summary>
    void Render(UiDrawList drawList, in UiSurfaceInfo surface);
}

/// <summary>Optional diagnostics a renderer may expose after <see cref="IUiRenderer.Render"/> (draw calls / vertices of the last frame).</summary>
public interface IUiRendererDiagnostics
{
    int DrawCallCount { get; }
    int VertexCount { get; }
}

public enum UiTextureFormat
{
    /// <summary>Single-channel 8-bit coverage/alpha texture (font atlases).</summary>
    R8,
    /// <summary>Four-channel 8-bit sRGB/RGBA texture.</summary>
    RGBA8
}

/// <summary>Texture lifetime service used by text atlases and user images. Implemented by the graphics backend.</summary>
public interface IUiTextureService
{
    int CreateTexture(int width, int height, ReadOnlySpan<byte> pixels, UiTextureFormat format, bool linearFilter = true, bool clamp = true);
    void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels);
    void DestroyTexture(int texture);
}

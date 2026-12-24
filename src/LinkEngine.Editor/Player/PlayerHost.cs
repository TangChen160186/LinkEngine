using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Editor;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.OpenGL;
using LinkEngine.UI.Text;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using LScene = LinkEngine.Scene.Scene;
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;

namespace LinkEngine.Player;

/// <summary>
/// Standalone runtime player, absorbed into the single executable (--player): loads a project scene and runs it with
/// the Forward+ pipeline and BEPU physics.
/// </summary>
public static class PlayerHost
{
    public static int Run(CliOptions cli)
    {
        string project = cli.ProjectRoot, sceneName = cli.Scene, screenshot = cli.CapturePath;
        int width = cli.Width, height = cli.Height, frames = cli.Frames;
        bool fullscreen = cli.Fullscreen, vsync = !cli.NoVsync, stats = cli.Stats;
        if (string.IsNullOrEmpty(project))
        {
            string cwd = Directory.GetCurrentDirectory();
            string[] candidates = { cwd, Path.Combine(cwd, "samples", "StarterProject"), Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples", "StarterProject"), @"E:/LinkEngine/samples/StarterProject" };
            foreach (var c in candidates) if (Directory.Exists(Path.Combine(c, "Assets"))) { project = Path.GetFullPath(c); break; }
            if (string.IsNullOrEmpty(project)) project = Path.Combine(cwd, "StarterProject");
        }
        if (!Directory.Exists(Path.Combine(project, "Assets"))) { Console.Error.WriteLine($"No Assets folder found in project '{project}'."); return 1; }
        Logger.OnLog += e => { if (e.Level >= LogLevel.Warning) Console.WriteLine($"[{e.Level}] {e.Source}: {e.Message}"); };
        try { return RunWindow(project, sceneName, width, height, fullscreen, vsync, stats, screenshot, frames); }
        catch (Exception ex) { Console.Error.WriteLine("Player failed: " + ex); return 1; }
    }

    private static int RunWindow(string project, string sceneName, int width, int height, bool fullscreen, bool vsync, bool stats, string screenshot, int frames)
    {
        var db = AssetDatabase.Open(project);
        var scenes = db.MainAssets.Where(a => a.Type == AssetType.Scene).ToList();
        if (scenes.Count == 0) { Console.Error.WriteLine("Project has no scenes to play."); return 1; }
        AssetInfo chosen;
        if (!string.IsNullOrEmpty(sceneName))
        {
            if (Path.IsPathRooted(sceneName) && File.Exists(sceneName)) chosen = scenes.FirstOrDefault(s => string.Equals(Path.GetFullPath(s.FullPath), Path.GetFullPath(sceneName), StringComparison.OrdinalIgnoreCase));
            else chosen = scenes.FirstOrDefault(s => s.Name.Equals(sceneName, StringComparison.OrdinalIgnoreCase) || string.Equals(s.RelativePath.Replace('\\', '/'), sceneName.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) || s.FullPath.EndsWith(Path.GetFileName(sceneName), StringComparison.OrdinalIgnoreCase));
            if (chosen == null) { Console.Error.WriteLine($"Scene '{sceneName}' not found. Available: {string.Join(", ", scenes.Select(s => s.Name))}"); return 1; }
        }
        else chosen = scenes.FirstOrDefault(s => s.Name.Equals("Playground", StringComparison.OrdinalIgnoreCase)) ?? scenes.FirstOrDefault(s => s.Name.Equals("Main", StringComparison.OrdinalIgnoreCase)) ?? scenes[0];

        var scene = SceneSerializer.Load(chosen.FullPath);
        Console.WriteLine($"LinkEngine Player — project '{project}', scene '{scene.Name}' ({scene.AllObjects().Count()} objects)");

        var settings = LoadRenderSettings(project);
        var native = new NativeWindowSettings
        {
            ClientSize = new OpenTK.Mathematics.Vector2i(width, height), API = ContextAPI.OpenGL, APIVersion = new Version(4, 5), Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible, Title = $"LinkEngine Player — {scene.Name}", Vsync = vsync ? VSyncMode.On : VSyncMode.Off,
            WindowState = fullscreen ? WindowState.Fullscreen : WindowState.Normal
        };
        using var window = new GameWindow(new GameWindowSettings { UpdateFrequency = 0.0 }, native);
        window.MakeCurrent();
        GL.ClipControl(ClipOrigin.LowerLeft, ClipDepthMode.ZeroToOne);

        var resources = new RenderResourceManager(db);
        if (resources.Shaders.LastInitError.Length > 0) Console.Error.WriteLine("Built-in shader error: " + resources.Shaders.LastInitError);
        using var pipeline = new RenderPipeline(resources);
        var world = new RuntimeWorld(scene, db) { FixedDeltaTime = EngineTime.FixedDeltaTime };
        var blit = new ScreenBlit();
        using var hudBackend = new UiBackend();
        using var hudFonts = new FontManager(hudBackend, FontManager.FallbackFont(false), FontManager.FallbackFont(true), @"C:\Windows\Fonts\consola.ttf", @"C:\Windows\Fonts\consolab.ttf");
        var hudBuffer = new UiFrameBuffer(); var hudPainter = new UiPainter();

        InputState.Reset(); InputState.Enabled = true; InputState.MouseCaptured = false;
        window.MouseDown += e => InputState.OnMouseDown(ConvertMouseButton(e.Button));
        window.MouseUp += e => InputState.OnMouseUp(ConvertMouseButton(e.Button));
        window.MouseWheel += e => InputState.OnScroll(e.Offset.X, e.Offset.Y);
        window.KeyDown += e => InputState.OnKeyDown(ConvertKey(e.Key));
        window.KeyUp += e => InputState.OnKeyUp(ConvertKey(e.Key));

        int frame = 0; double statTimer = 0; double elapsed = 0; double fpsTimer = 0; int fpsFrames = 0; float lastFps = 0;
        int shotFrame = screenshot.Length > 0 ? Math.Max(3, frames > 0 ? frames : 90) : -1;
        window.UpdateFrame += args =>
        {
            float dt = (float)Math.Min(args.Time, 0.1);
            EngineTime.Advance(dt);
            InputState.NewFrame();
            MouseState ms = window.MouseState;
            InputState.OnMouseMove(ms.X, ms.Y);
            if (InputState.IsKeyPressed(Key.Escape))
            {
                if (InputState.MouseCaptured) InputState.MouseCaptured = false;
                else window.Close();
            }
            if (world.HasFirstPerson && !InputState.MouseCaptured && window.IsFocused && InputState.IsMousePressed(LinkEngine.Core.MouseButton.Left))
                InputState.MouseCaptured = true;
            var desiredCursor = InputState.MouseCaptured ? CursorState.Grabbed : CursorState.Normal;
            if (window.CursorState != desiredCursor) window.CursorState = desiredCursor;
            world.Update(dt);
            elapsed += dt; fpsTimer += dt; fpsFrames++;
            if (fpsTimer >= 1.0) { lastFps = (float)(fpsFrames / fpsTimer); fpsTimer = 0; fpsFrames = 0; }
        };
        window.Resize += args => { GL.Viewport(0, 0, window.FramebufferSize.X, window.FramebufferSize.Y); };
        window.RenderFrame += args =>
        {
            frame++;
            var fb = window.FramebufferSize;
            int fw = Math.Max(1, fb.X), fh = Math.Max(1, fb.Y);
            float aspect = fw / (float)fh;
            var snapshot = SceneRenderExtractor.Extract(scene, db, aspect, null);
            var result = pipeline.Render(snapshot, settings, fw, fh, false, (float)EngineTime.TotalTime);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0); GL.Viewport(0, 0, fw, fh);
            GL.Disable(EnableCap.DepthTest); GL.Disable(EnableCap.Blend); GL.Disable(EnableCap.CullFace);
            blit.Draw(result.OutputTextureId, fw, fh);
            if (world.HasFirstPerson)
            {
                var hudSurface = new UiSurface(fw, fh, fw, fh);
                hudBuffer.Begin(hudSurface);
                hudPainter.Begin(hudBuffer, hudFonts, BuiltInIcons.EnsureDefault());
                FpsHudRenderer.Draw(hudPainter, new RectF(0, 0, fw, fh), world.Hud);
                hudBackend.Render(hudBuffer, hudSurface);
            }

            statTimer += args.Time;
            if (stats && statTimer >= 1.0)
            {
                statTimer = 0; var st = result.Stats;
                float fpsShown = lastFps > 0 ? lastFps : (float)(frame / Math.Max(elapsed, 0.001));
                Console.WriteLine($"[Player] {fpsShown:F1} FPS | {st.DrawCalls} calls | {st.Triangles:N0} tris | {st.LocalLights} local lights | GPU {st.GpuTotalMs:F2} ms | CPU {st.CpuRenderMs:F2} ms | passes {result.LastPassCount} | {fw}x{fh}");
            }
            if (shotFrame > 0 && frame >= shotFrame)
            {
                SaveFramebuffer(screenshot, fw, fh);
                Console.WriteLine($"CAPTURE_SAVED {screenshot} ({fw}x{fh}) frame={frame} fps={lastFps:F1}");
                shotFrame = -1; window.Close();
            }
            window.SwapBuffers();
        };
        window.Run();
        blit.Dispose();
        world.Dispose();
        return 0;
    }

    private static RenderSettings LoadRenderSettings(string project)
    {
        try
        {
            string path = Path.Combine(project, "ProjectSettings", "RenderSettings.json");
            if (File.Exists(path)) return JsonUtil.LoadFile<RenderSettings>(path) ?? new RenderSettings();
        }
        catch (Exception ex) { Logger.Warn("Could not read RenderSettings.json: " + ex.Message, "Player"); }
        return new RenderSettings();
    }

    public static void SaveFramebuffer(string path, int w, int h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var data = new byte[w * h * 4];
        GL.PixelStore(PixelStoreParameter.PackAlignment, 1);
        GL.ReadPixels(0, 0, w, h, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        var img = new RawImage(w, h, data); ImageUtil.FlipY(img); ImageUtil.SavePng(path, img);
    }

    private static LinkEngine.Core.MouseButton ConvertMouseButton(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton b) => b switch
    {
        OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Left => LinkEngine.Core.MouseButton.Left,
        OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle => LinkEngine.Core.MouseButton.Middle,
        _ => LinkEngine.Core.MouseButton.Right
    };

    private static Key ConvertKey(Keys k) => EditorApplication.ConvertKey(k);
}

/// <summary>Fullscreen-triangle blit from the pipeline's output texture to the default framebuffer.</summary>
internal sealed class ScreenBlit : IDisposable
{
    private readonly GlProgram _program; private readonly int _vao;
    private const string VS = """
#version 450 core
out vec2 vUV;
void main()
{
    vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
    vUV = p; gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}
""";
    private const string FS = """
#version 450 core
in vec2 vUV; out vec4 FragColor;
layout(binding = 0) uniform sampler2D uTex;
void main() { FragColor = vec4(texture(uTex, vUV).rgb, 1.0); }
""";
    public ScreenBlit()
    {
        _program = GlProgram.CreateGraphics("PlayerBlit", VS, FS, out string err);
        if (!_program.Valid) Logger.Error("Player blit shader failed: " + err, "Player");
        _vao = GL.GenVertexArray();
    }
    public void Draw(int texture, int w, int h)
    {
        _program.Use(); _program.SetInt("uTex", 0);
        GL.ActiveTexture(TextureUnit.Texture0); GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.BindVertexArray(_vao); GL.DrawArrays(PrimitiveType.Triangles, 0, 3); GL.BindVertexArray(0);
        GL.BindTexture(TextureTarget.Texture2D, 0); GL.UseProgram(0);
    }
    public void Dispose() { _program?.Dispose(); if (_vao != 0) GL.DeleteVertexArray(_vao); }
}

using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Input state-machine regression (--input-test), headless. Simulates frames explicitly (advance, latch, promote) so the
/// edge semantics the whole UI and gameplay rely on stay pinned: press/release edges latched between frames, promoted
/// exactly once, same-frame press+release, delta accumulation, wheel reset, PaperUi device edges and double-click timing.
/// </summary>
public static class InputTestSuite
{
    private sealed class StubFont : IUiFont
    {
        public float LogicalSize => 14f;
        public float Ascent => 11f;
        public float Descent => 3f;
        public float LineHeight => 16f;
        public float Size => 14f;
        public int AtlasTexture => 0;
        public UiGlyph GetGlyph(int codepoint) => new();
        public float GetKerning(int a, int b) => 0f;
        public float Measure(string text, int start = 0, int count = -1) => (text?.Length ?? 0) * 8f;
    }

    private sealed class StubFontProvider : IUiFontProvider
    {
        public void SetPixelRatio(float ratio) { }
        public IUiFont Get(float logicalSize, bool bold = false, bool mono = false) => new StubFont();
    }

    private static PaperUi NewPaperUi() => new(new StubFontProvider(), PaperTheme.Dark(), new UiIconRegistry());

    public static int Run(bool verbose)
    {
        var report = new TestReporter("INPUT") { Quiet = !verbose };

        void Frame(float dt = 1f / 60f)
        {
            EngineTime.Advance(dt);
            InputState.NewFrame();
        }

        // ------------------------------------------------------------------ InputState key edges
        InputState.Reset(); InputState.Enabled = true; EngineTime.Reset();
        InputState.OnKeyDown(Key.A);
        Frame();
        report.Check("key-press-edge-latched-into-frame", InputState.IsKeyPressed(Key.A) && InputState.IsKeyDown(Key.A) && !InputState.IsKeyReleased(Key.A));
        Frame();
        report.Check("key-press-edge-lasts-one-frame", !InputState.IsKeyPressed(Key.A) && InputState.IsKeyDown(Key.A));
        InputState.OnKeyUp(Key.A);
        Frame();
        report.Check("key-release-edge-latched-into-frame", InputState.IsKeyReleased(Key.A) && !InputState.IsKeyDown(Key.A) && !InputState.IsKeyPressed(Key.A));
        Frame();
        report.Check("key-release-edge-lasts-one-frame", !InputState.IsKeyReleased(Key.A));

        InputState.Enabled = false;
        InputState.OnKeyDown(Key.B);
        Frame();
        report.Check("disabled-input-hides-edges", !InputState.IsKeyPressed(Key.B));
        InputState.Enabled = true;
        Frame();
        // The edge lived for exactly one frame; re-enabling must not replay it, the key is only visible as held.
        report.Check("edge-not-replayed-after-reenable", !InputState.IsKeyPressed(Key.B) && InputState.IsKeyDown(Key.B));
        InputState.OnKeyUp(Key.B); Frame();

        // ------------------------------------------------------------------ InputState mouse buttons
        InputState.Reset(); InputState.Enabled = true;
        InputState.OnMouseDown(MouseButton.Left);
        Frame();
        report.Check("mouse-press-edge-mid-click", InputState.IsMousePressed(MouseButton.Left) && InputState.IsMouseDown(MouseButton.Left) && !InputState.IsMouseReleased(MouseButton.Left));
        InputState.OnMouseUp(MouseButton.Left);
        Frame();
        report.Check("mouse-release-edge-mid-click", InputState.IsMouseReleased(MouseButton.Left) && !InputState.IsMouseDown(MouseButton.Left));

        InputState.Reset(); InputState.Enabled = true;
        InputState.OnMouseDown(MouseButton.Left); InputState.OnMouseUp(MouseButton.Left);
        Frame();
        report.Check("mouse-press-and-release-same-frame", InputState.IsMousePressed(MouseButton.Left) && InputState.IsMouseReleased(MouseButton.Left) && !InputState.IsMouseDown(MouseButton.Left));
        Frame();
        report.Check("same-frame-edges-clear-next-frame", !InputState.IsMousePressed(MouseButton.Left) && !InputState.IsMouseReleased(MouseButton.Left));

        // ------------------------------------------------------------------ mouse delta + wheel
        InputState.Reset(); InputState.Enabled = true;
        InputState.OnMouseMove(10, 10); Frame();
        report.Check("mouse-delta-first-frame", InputState.MouseDelta == new Vector2(10, 10));
        InputState.OnMouseMove(25, 14); Frame();
        report.Check("mouse-delta-between-frames", InputState.MouseDelta == new Vector2(15, 4));
        Frame();
        report.Check("mouse-delta-zero-when-idle", InputState.MouseDelta == Vector2.Zero);

        InputState.OnScroll(0, 3); InputState.OnScroll(0, -1);
        Frame();
        report.Check("scroll-accumulates-into-frame", InputState.ScrollDelta == new Vector2(0, 2));
        Frame();
        report.Check("scroll-clears-next-frame", InputState.ScrollDelta == Vector2.Zero);

        InputState.Reset();
        report.Check("reset-clears-state", !InputState.IsKeyDown(Key.A) && InputState.MousePosition == Vector2.Zero && !InputState.MouseCaptured);

        // ------------------------------------------------------------------ PaperUi input device edges
        EngineTime.Reset();
        var ui = NewPaperUi();
        ui.SetResolution(800, 600, 1f);

        ui.SetPointerPosition(100, 100);
        ui.SetPointerButton(UiMouseButton.Left, true);
        ui.BeginFrame(0f);
        report.Check("ui-press-edge-mid-click", ui.LeftPressed && ui.LeftDown && !ui.LeftReleased);
        ui.EndFrame();
        ui.BeginFrame(0f);
        report.Check("ui-press-edge-lasts-one-frame", !ui.LeftPressed && ui.LeftDown);
        ui.EndFrame();
        ui.SetPointerButton(UiMouseButton.Left, false);
        ui.BeginFrame(0f);
        report.Check("ui-release-edge-mid-click", ui.LeftReleased && !ui.LeftPressed && !ui.LeftDown);
        ui.EndFrame();
        ui.BeginFrame(0f);
        report.Check("ui-release-edge-lasts-one-frame", !ui.LeftReleased);
        ui.EndFrame();

        // A real click whose press and release land between two frames: both edges must be visible in one frame.
        ui.SetPointerPosition(200, 200);
        ui.SetPointerButton(UiMouseButton.Left, true); ui.SetPointerButton(UiMouseButton.Left, false);
        ui.BeginFrame(0f);
        report.Check("ui-same-frame-press-release", ui.LeftPressed && ui.LeftReleased && !ui.LeftDown);
        ui.EndFrame();
        ui.BeginFrame(0f);
        report.Check("ui-same-frame-edges-clear", !ui.LeftPressed && !ui.LeftReleased);
        ui.EndFrame();

        // Double click detection is driven by the framework's own frame clock + cursor proximity, never by the wall clock.
        EngineTime.Reset();
        ui = NewPaperUi();
        ui.SetResolution(800, 600, 1f);
        ui.SetPointerPosition(300, 300);
        ui.SetPointerButton(UiMouseButton.Left, true); ui.SetPointerButton(UiMouseButton.Left, false);
        ui.BeginFrame(1f / 60f); report.Check("ui-first-click-is-not-double", !ui.DoubleClick); ui.EndFrame();
        ui.SetPointerButton(UiMouseButton.Left, true); ui.SetPointerButton(UiMouseButton.Left, false);
        ui.BeginFrame(1f / 60f); report.Check("ui-second-click-within-window-is-double", ui.DoubleClick); ui.EndFrame();

        // ------------------------------------------------------------------ end
        bool ok = report.Finish();
        return ok ? 0 : 1;
    }
}

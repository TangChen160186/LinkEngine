using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Input state-machine regression (--input-test), headless. Simulates frames explicitly (advance, latch, promote) so the
/// edge semantics the whole UI and gameplay rely on stay pinned: press/release edges latched between frames, promoted
/// exactly once, same-frame press+release, delta accumulation and wheel reset.
/// </summary>
public static class InputTestSuite
{
    public static int Run(bool verbose)
    {
        var report = new TestReporter("INPUT") { Quiet = !verbose };
        var ui = new UiInputState();

        void Frame(float dt = 1f / 60f)
        {
            EngineTime.Advance(dt);
            InputState.NewFrame();
            ui.BeginFrame();
        }
        void EndFrame()
        {
            ui.EndFrame();
            EngineTime.Advance(0f);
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

        // ------------------------------------------------------------------ UiInputState (UI layer) edges
        EngineTime.Reset();
        ui = new UiInputState();
        ui.OnMouseMove(100, 100);
        ui.OnMouseDown(MouseButton.Left);
        Frame(0f);
        report.Check("ui-press-edge-mid-click", ui.LeftPressed && ui.LeftDown && !ui.LeftReleased);
        ui.EndFrame();
        Frame(0f);
        report.Check("ui-press-edge-lasts-one-frame", !ui.LeftPressed && ui.LeftDown);
        ui.EndFrame();
        ui.OnMouseUp(MouseButton.Left);
        Frame(0f);
        report.Check("ui-release-edge-mid-click", ui.LeftReleased && !ui.LeftPressed && !ui.LeftDown);
        ui.EndFrame();
        Frame(0f);
        report.Check("ui-release-edge-lasts-one-frame", !ui.LeftReleased);
        ui.EndFrame();

        // A real click whose press and release land between two frames: both edges must be visible in one frame.
        EngineTime.Advance(1f); ui.OnMouseMove(200, 200);
        ui.OnMouseDown(MouseButton.Left); ui.OnMouseUp(MouseButton.Left);
        Frame(0f);
        report.Check("ui-same-frame-press-release", ui.LeftPressed && ui.LeftReleased && !ui.LeftDown);
        ui.EndFrame();
        Frame(0f);
        report.Check("ui-same-frame-edges-clear", !ui.LeftPressed && !ui.LeftReleased);
        ui.EndFrame();

        // Double click detection is driven by engine time + cursor proximity, never by the wall clock.
        EngineTime.Reset(); ui = new UiInputState();
        ui.OnMouseMove(300, 300);
        EngineTime.Advance(1f); ui.OnMouseDown(MouseButton.Left); ui.OnMouseUp(MouseButton.Left); Frame(0f); report.Check("ui-first-click-is-not-double", !ui.DoubleClick); ui.EndFrame();
        EngineTime.Advance(1f / 60f);
        Frame(0f); ui.OnMouseDown(MouseButton.Left); ui.OnMouseUp(MouseButton.Left); report.Check("ui-second-click-within-window-is-double", ui.DoubleClick); ui.EndFrame();

        // ------------------------------------------------------------------ end
        bool ok = report.Finish();
        return ok ? 0 : 1;
    }
}

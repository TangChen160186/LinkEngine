namespace LinkEngine.Editor.Automation;

/// <summary>
/// Frame-indexed automation script. The editor render loop calls <see cref="Invoke"/> once per rendered frame with the
/// frame number; every step runs exactly once, on its own frame. Tests and demos are written as these per-frame state
/// machines: no sleeps, no dependency on the wall clock, fully repeatable.
/// </summary>
public sealed class FrameScript
{
    private readonly Dictionary<int, List<(string name, Action action)>> _steps = new();

    /// <summary>Highest frame number that has a step scheduled.</summary>
    public int LastFrame { get; private set; }
    public int StepCount { get; private set; }
    public bool Completed { get; private set; }

    /// <summary>Invoked when a step throws; the step name and exception are passed through.</summary>
    public Action<string, Exception> OnStepError { get; set; }

    public FrameScript At(int frame, string name, Action action)
    {
        if (!_steps.TryGetValue(frame, out var list)) _steps[frame] = list = new List<(string, Action)>();
        list.Add((name, action));
        if (frame > LastFrame) LastFrame = frame;
        StepCount++;
        return this;
    }

    /// <summary>
    /// Called by the render loop once per frame. Runs (and removes) every step due on or before that frame, so a dropped
    /// frame can never stall a script.
    /// </summary>
    public void Invoke(int frame)
    {
        if (_steps.Count == 0) return;
        List<int> due = null;
        foreach (int k in _steps.Keys) if (k <= frame) (due ??= new List<int>()).Add(k);
        if (due == null) return;
        due.Sort();
        foreach (int k in due)
        {
            var list = _steps[k]; _steps.Remove(k);
            foreach (var (name, action) in list)
            {
                try { action(); }
                catch (Exception ex) { OnStepError?.Invoke(name, ex); }
            }
        }
        if (_steps.Count == 0) Completed = true;
    }

    public bool HasStepsAt(int frame) => _steps.ContainsKey(frame);
    public IEnumerable<int> PendingFrames => _steps.Keys.OrderBy(k => k);
}

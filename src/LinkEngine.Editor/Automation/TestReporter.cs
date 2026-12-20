namespace LinkEngine.Editor.Automation;

/// <summary>
/// Result collector for the interactive regression modules. Failures are printed as "XXX FAIL: &lt;name&gt;" and the
/// run ends with a single "RESULT: PASS" / "RESULT: FAIL" line that the process exit code mirrors.
/// </summary>
public sealed class TestReporter
{
    private readonly List<string> _failures = new();

    public TestReporter(string module) { Module = module.ToUpperInvariant(); }

    /// <summary>Upper-case module tag printed in front of FAIL/PASS lines (UI, INPUT, PLAYER, …).</summary>
    public string Module { get; }
    public int Passed { get; private set; }
    public int Failed => _failures.Count;
    public IReadOnlyList<string> Failures => _failures;
    public bool Quiet { get; set; }

    public bool Check(string name, bool ok, string detail = null)
    {
        if (ok) { Passed++; if (!Quiet) Console.WriteLine($"{Module} PASS: {name}"); return true; }
        Fail(name, detail);
        return false;
    }

    public void Fail(string name, string detail = null)
    {
        _failures.Add(name);
        Console.WriteLine($"{Module} FAIL: {name}" + (string.IsNullOrEmpty(detail) ? "" : $"  ({detail})"));
    }

    /// <summary>Prints the summary/RESULT line. Returns true when nothing failed.</summary>
    public bool Finish()
    {
        bool ok = _failures.Count == 0;
        Console.WriteLine($"{Module} SUMMARY: {Passed} passed, {Failed} failed");
        Console.WriteLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
        return ok;
    }
}

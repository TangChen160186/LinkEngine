namespace LinkEngine.Editor.Automation;

/// <summary>
/// Keeps regression runs from leaving the sample project modified: files under ProjectSettings/ (render settings,
/// editor style) are captured before a module test and written back afterwards. Scene files are never saved by tests.
/// </summary>
public sealed class ProjectSnapshot
{
    private readonly string _root;
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _added = new(StringComparer.OrdinalIgnoreCase);

    public ProjectSnapshot(string projectRoot)
    {
        _root = Path.Combine(projectRoot, "ProjectSettings");
        if (!Directory.Exists(_root)) return;
        foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) _files[f] = File.ReadAllBytes(f);
    }

    public void Restore()
    {
        if (!Directory.Exists(_root)) return;
        foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            if (!_files.ContainsKey(f)) _added.Add(f);
        foreach (var f in _added) { try { File.Delete(f); } catch { } }
        foreach (var (path, bytes) in _files)
        {
            try
            {
                if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            }
            catch { }
        }
    }
}

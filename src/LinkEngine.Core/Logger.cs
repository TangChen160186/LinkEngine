using System.Collections.Concurrent;

namespace LinkEngine.Core;

public enum LogLevel { Info, Warning, Error, Success }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message, string Source = "Engine")
{
    public string TimeText => Time.ToString("HH:mm:ss");
}

/// <summary>Thread-safe engine log. The editor Console panel subscribes to <see cref="OnLog"/>.</summary>
public static class Logger
{
    private static readonly ConcurrentQueue<LogEntry> s_entries = new();
    private static readonly List<LogEntry> s_history = new();
    private const int MaxHistory = 2000;
    public static event Action<LogEntry> OnLog;
    public static IReadOnlyList<LogEntry> History { get { lock (s_history) return s_history.ToArray(); } }

    public static void Info(string message, string source = "Engine") => Write(LogLevel.Info, message, source);
    public static void Warn(string message, string source = "Engine") => Write(LogLevel.Warning, message, source);
    public static void Error(string message, string source = "Engine") => Write(LogLevel.Error, message, source);
    public static void Success(string message, string source = "Engine") => Write(LogLevel.Success, message, source);

    private static void Write(LogLevel level, string message, string source)
    {
        var e = new LogEntry(DateTime.Now, level, message, source);
        s_entries.Enqueue(e);
        lock (s_history)
        {
            s_history.Add(e);
            if (s_history.Count > MaxHistory) s_history.RemoveRange(0, s_history.Count - MaxHistory);
        }
        try { OnLog?.Invoke(e); } catch { }
    }

    public static void Clear()
    {
        lock (s_history) s_history.Clear();
        while (s_entries.TryDequeue(out _)) { }
    }
}

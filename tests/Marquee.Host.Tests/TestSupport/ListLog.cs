using Marquee.Core.Logging;

namespace Marquee.Host.Tests.TestSupport;

/// Collects log lines as "info: …", "warn: …", "error: …".
sealed class ListLog : ILog
{
    readonly List<string> _entries = [];
    public Action<string>? BeforeWarn { get; set; }
    public Action<string>? AfterWarn { get; set; }

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_entries) return _entries.ToList();
        }
    }

    public void Info(string message) => Add("info", message);
    public void Warn(string message)
    {
        BeforeWarn?.Invoke(message);
        Add("warn", message);
        AfterWarn?.Invoke(message);
    }
    public void Error(string message) => Add("error", message);

    void Add(string level, string message)
    {
        lock (_entries) _entries.Add($"{level}: {message}");
    }
}

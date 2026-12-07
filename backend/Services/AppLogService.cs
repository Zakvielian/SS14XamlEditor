namespace SS14XamlEditor.Backend.Services;

public sealed record AppLogEntry(
    long Id,
    string Timestamp,
    string Level,
    string Source,
    string Message,
    string? Details
);

public sealed class AppLogService
{
    private const int MaxEntries = 300;
    private readonly object _lock = new();
    private readonly LinkedList<AppLogEntry> _entries = new();
    private long _nextId;

    public void Info(string source, string message, string? details = null)
        => Add("info", source, message, details);

    public void Warn(string source, string message, string? details = null)
        => Add("warn", source, message, details);

    public void Error(string source, string message, string? details = null)
        => Add("error", source, message, details);

    public List<AppLogEntry> GetAll()
    {
        lock (_lock)
        {
            return _entries.ToList();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private void Add(string level, string source, string message, string? details)
    {
        lock (_lock)
        {
            var entry = new AppLogEntry(
                ++_nextId,
                DateTime.Now.ToString("HH:mm:ss.fff"),
                level,
                source,
                message,
                details
            );

            _entries.AddLast(entry);
            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveFirst();
            }
        }
    }
}
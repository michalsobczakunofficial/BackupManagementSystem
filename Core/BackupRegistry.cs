using System.Collections.Concurrent;

namespace BackupTool.Core;

public sealed class BackupRegistry
{
    private readonly ConcurrentDictionary<string, BackupEntry> _map = new();

    private static string Key(string s, string t) => $"{s}||{t}";

    public bool TryAdd(BackupEntry entry) => _map.TryAdd(Key(entry.SourceReal, entry.TargetReal), entry);

    public bool Contains(string sourceReal, string targetReal) => _map.ContainsKey(Key(sourceReal, targetReal));

    public bool TryGet(string sourceReal, string targetReal, out BackupEntry? entry)
        => _map.TryGetValue(Key(sourceReal, targetReal), out entry);

    public IEnumerable<BackupEntry> All() => _map.Values;

    public IEnumerable<BackupEntry> BySource(string sourceReal)
        => _map.Values.Where(e => e.SourceReal == sourceReal);

    public void UpdateStatus(string sourceReal, string targetReal, BackupStatus status, string? err = null)
    {
        if (_map.TryGetValue(Key(sourceReal, targetReal), out var e))
        {
            e.Status = status;
            if (err != null) e.LastError = err;
        }
    }
}

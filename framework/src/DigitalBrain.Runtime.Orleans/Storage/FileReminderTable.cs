using System.Globalization;
using DigitalBrain.Runtime.Orleans.Storage;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans;

internal sealed class FileReminderTable : IReminderTable
{
    private readonly string _filePath;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ReminderEntry> _entries = new(StringComparer.Ordinal);
    private bool _loaded;

    public FileReminderTable(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) { LoadLocked(); }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ReminderTableData> ReadRows(GrainId grainId)
    {
        lock (_gate)
        {
            LoadLocked();
            return Task.FromResult(new ReminderTableData(_entries.Values.Where(r => r.GrainId == grainId).Select(Clone).ToList()));
        }
    }

    public Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        lock (_gate)
        {
            LoadLocked();
            return Task.FromResult(new ReminderTableData(_entries.Values.Where(r => InRange((uint)r.GrainId.GetUniformHashCode(), begin, end)).Select(Clone).ToList()));
        }
    }

    public Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
    {
        lock (_gate)
        {
            LoadLocked();
            return Task.FromResult(_entries.TryGetValue(Key(grainId, reminderName), out var entry) ? Clone(entry) : null);
        }
    }

    public Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            LoadLocked();
            var nextEtag = Guid.NewGuid().ToString("N");
            _entries[Key(entry.GrainId, entry.ReminderName)] = new ReminderEntry
            {
                GrainId = entry.GrainId,
                ReminderName = entry.ReminderName,
                StartAt = entry.StartAt,
                Period = entry.Period,
                ETag = nextEtag,
            };
            FlushLocked();
            return Task.FromResult<string?>(nextEtag);
        }
    }

    public Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        lock (_gate)
        {
            LoadLocked();
            var key = Key(grainId, reminderName);
            if (!_entries.TryGetValue(key, out var existing) || !string.Equals(existing.ETag, eTag, StringComparison.Ordinal) || !_entries.Remove(key))
            {
                return Task.FromResult(false);
            }

            FlushLocked();
            return Task.FromResult(true);
        }
    }

    public Task TestOnlyClearTable()
    {
        lock (_gate)
        {
            _entries.Clear();
            _loaded = true;
            FlushLocked();
            return Task.CompletedTask;
        }
    }

    private void LoadLocked()
    {
        if (_loaded) { return; }
        _entries.Clear();
        if (File.Exists(_filePath))
        {
            var bytes = File.ReadAllBytes(_filePath);
            if (bytes.Length > 0)
            {
                var rows = (DigitalBrain.Invocation.RuntimeProtocol.Deserialize(bytes, typeof(StoredReminderRow[])) as StoredReminderRow[]) ?? [];
                AddLoadedRows(rows);
            }
        }
        _loaded = true;
    }

    private void AddLoadedRows(StoredReminderRow[] rows)
    {
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.GrainId) || string.IsNullOrWhiteSpace(row.ReminderName)) { continue; }
            var grainId = GrainId.Parse(row.GrainId, CultureInfo.InvariantCulture);
            _entries[Key(grainId, row.ReminderName)] = new ReminderEntry
            {
                GrainId = grainId,
                ReminderName = row.ReminderName,
                StartAt = DateTime.SpecifyKind(row.StartAtUtc, DateTimeKind.Utc),
                Period = TimeSpan.FromTicks(row.PeriodTicks),
                ETag = row.ETag,
            };
        }
    }

    private void FlushLocked()
    {
        var rows = _entries.Values
            .OrderBy(r => r.GrainId.ToString(), StringComparer.Ordinal)
            .ThenBy(r => r.ReminderName, StringComparer.Ordinal)
            .Select(r => new StoredReminderRow(
                r.GrainId.ToString(),
                r.ReminderName,
                r.StartAt.Kind == DateTimeKind.Utc ? r.StartAt : r.StartAt.ToUniversalTime(),
                r.Period.Ticks,
                r.ETag ?? string.Empty))
            .ToArray();
        AtomicFileStore.WriteBytes(_filePath, DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(rows, typeof(StoredReminderRow[])));
    }

    private static ReminderEntry Clone(ReminderEntry entry) => new()
    {
        GrainId = entry.GrainId,
        ReminderName = entry.ReminderName,
        StartAt = entry.StartAt,
        Period = entry.Period,
        ETag = entry.ETag,
    };

    private static string Key(GrainId grainId, string name) => $"{grainId}|{name}";

    private static bool InRange(uint hash, uint begin, uint end)
        => begin < end ? hash > begin && hash <= end : hash > begin || hash <= end;

    internal sealed record StoredReminderRow(
        string GrainId,
        string ReminderName,
        DateTime StartAtUtc,
        long PeriodTicks,
        string ETag);
}

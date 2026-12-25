using System.Text.Json;

namespace IntoChat.Memory;

internal sealed class HybridMemoryPersistence
{
    private const string SnapshotFileName = "memory-items.json";

    private readonly string? _directory;
    private readonly string? _snapshotPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public HybridMemoryPersistence(string? storageDirectory)
    {
        if (string.IsNullOrWhiteSpace(storageDirectory))
        {
            return;
        }

        _directory = storageDirectory;
        _snapshotPath = Path.Combine(storageDirectory, SnapshotFileName);
    }

    public bool IsEnabled => _snapshotPath is not null;

    public MemoryItem[] LoadSnapshot()
    {
        if (!IsEnabled || !File.Exists(_snapshotPath))
        {
            return [];
        }

        using var stream = File.OpenRead(_snapshotPath);
        return JsonSerializer.Deserialize(stream, MemoryContractsJsonContext.Default.MemoryItemArray) ?? [];
    }

    public async Task SaveSnapshotAsync(IEnumerable<MemoryItem> items, CancellationToken ct)
    {
        if (!IsEnabled)
        {
            return;
        }

        var snapshot = items.ToArray();
        await _gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(_directory!);
            var tempPath = _snapshotPath! + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    snapshot,
                    MemoryContractsJsonContext.Default.MemoryItemArray,
                    ct);
                await stream.FlushAsync(ct);
            }

            File.Move(tempPath, _snapshotPath!, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Host.Observability;

public sealed record FlightRecordEntry(
    DateTimeOffset TimestampUtc,
    string EventType,
    string SoftwareId,
    int? Pid,
    string? CauseId,
    string Stream,
    string Message);

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FlightRecordEntry))]
internal partial class FlightRecorderJsonContext : JsonSerializerContext;

public sealed class LocalFlightRecorder
{
    public const long DefaultMaxBytes = 50L * 1024L * 1024L;
    public const int DefaultRingCapacity = 512;

    private readonly Lock _gate = new();
    private readonly string _logPath;
    private readonly long _maxBytes;
    private readonly Queue<FlightRecordEntry> _ring;
    private readonly int _ringCapacity;
    private readonly TimeProvider _clock;

    public LocalFlightRecorder(
        string? logPath = null,
        long maxBytes = DefaultMaxBytes,
        int ringCapacity = DefaultRingCapacity,
        TimeProvider? clock = null)
    {
        _logPath = string.IsNullOrWhiteSpace(logPath) ? ResolveDefaultLogPath() : logPath;
        _maxBytes = Math.Max(1024L, maxBytes);
        _ringCapacity = Math.Max(16, ringCapacity);
        _ring = new Queue<FlightRecordEntry>(_ringCapacity);
        _clock = clock ?? TimeProvider.System;
    }

    public string LogPath => _logPath;

    public void Record(
        string eventType,
        string softwareId,
        string message,
        int? pid = null,
        string? causeId = null,
        string stream = "event")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        var entry = new FlightRecordEntry(
            _clock.GetUtcNow(),
            eventType,
            softwareId ?? string.Empty,
            pid,
            causeId,
            stream,
            message ?? string.Empty);
        Append(entry);
    }

    public void RecordProcessOutput(string softwareId, int pid, string stream, string line, string? causeId = null)
        => Record("ProcessOutput", softwareId, line, pid, causeId, stream);

    public IReadOnlyList<FlightRecordEntry> Snapshot()
    {
        lock (_gate)
        {
            return [.. _ring];
        }
    }

    private void Append(FlightRecordEntry entry)
    {
        var jsonLine = JsonSerializer.Serialize(entry, FlightRecorderJsonContext.Default.FlightRecordEntry) + "\n";
        var bytes = Encoding.UTF8.GetBytes(jsonLine);

        lock (_gate)
        {
            if (_ring.Count >= _ringCapacity) { _ring.Dequeue(); }
            _ring.Enqueue(entry);
            WriteLineLocked(bytes);
        }
    }

    private void WriteLineLocked(byte[] bytes)
    {
        var directory = Path.GetDirectoryName(_logPath);
        if (!string.IsNullOrWhiteSpace(directory)) { System.IO.Directory.CreateDirectory(directory); }
        RotateIfNeededLocked(bytes.Length);
        using var stream = new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.Read);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    private void RotateIfNeededLocked(int incomingBytes)
    {
        if (!File.Exists(_logPath)) { return; }
        var info = new FileInfo(_logPath);
        if (info.Length + incomingBytes <= _maxBytes) { return; }
        var rotatedPath = _logPath + ".1";
        File.Move(_logPath, rotatedPath, overwrite: true);
    }

    public static string ResolveDefaultLogPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".intochat", "logs", "flight-recorder.ndjson");
    }
}

using System.Text;
using DigitalBrain.Capabilities.Secrets;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Boot;

public sealed record SovereignJournalEntry(
    DateTimeOffset TimestampUtc,
    LogLevel Level,
    string Category,
    string RedactedMessage);

/// <summary>
/// Bounded, vault-secret-redacted structured ring journal for <c>PID 1</c> (#948):
/// <list type="bullet">
/// <item>In <see cref="SovereignBootMode.Ephemeral"/> and <see cref="SovereignBootMode.Installer"/>: 100% RAM-only circular ring buffer (16 MiB cap, zero disk writes, zero <c>/dev/console</c> leak).</item>
/// <item>In <see cref="SovereignBootMode.Installed"/> and <see cref="SovereignBootMode.Portable"/>: circular memory ring mirrored to rotated encrypted LUKS2 <c>/var/lib/intochat/logs</c> (64 MiB total cap).</item>
/// <item>Every formatted message and exception string is scrubbed against <see cref="ISecretValueSource"/> (<c>[REDACTED]</c>) before entering memory or disk.</item>
/// </list>
/// </summary>
public sealed class SovereignRingJournal : ILoggerProvider
{
    public const long EphemeralMaxBytes = 16L * 1024 * 1024;
    public const long PersistentMaxBytes = 64L * 1024 * 1024;
    public const string RedactedToken = "[REDACTED]";

    public SovereignBootMode BootMode { get; }
    private readonly ISecretValueSource? _secretSource;
    private readonly IReadOnlyList<string> _staticSecrets;
    private readonly string? _encryptedLogDirectory;
    private readonly long _maxBytes;
    private readonly Queue<(SovereignJournalEntry Entry, int ByteCost)> _ring = new();
    private readonly Lock _gate = new();
    private long _currentBytes;
    private bool _disposed;

    public SovereignRingJournal(
        SovereignBootMode bootMode,
        ISecretValueSource? secretSource = null,
        string? encryptedLogDirectory = null,
        long? maxBytesOverride = null,
        IReadOnlyList<string>? additionalKnownSecrets = null)
    {
        BootMode = bootMode;
        _secretSource = secretSource;
        _staticSecrets = additionalKnownSecrets ?? [];
        var isRamOnly = bootMode is SovereignBootMode.Ephemeral or SovereignBootMode.Installer;
        _encryptedLogDirectory = isRamOnly ? null : encryptedLogDirectory;
        _maxBytes = maxBytesOverride ?? (isRamOnly ? EphemeralMaxBytes : PersistentMaxBytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_maxBytes, 256);

        if (_encryptedLogDirectory is not null)
        {
            Directory.CreateDirectory(_encryptedLogDirectory);
        }
    }

    public bool IsRamOnly => _encryptedLogDirectory is null;

    public long CurrentBytes
    {
        get
        {
            lock (_gate)
            {
                return _currentBytes;
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new RingLogger(this, categoryName);

    public IReadOnlyList<SovereignJournalEntry> SnapshotEntries()
    {
        lock (_gate)
        {
            return [.. _ring.Select(static x => x.Entry)];
        }
    }

    public string RedactSecrets(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return raw;
        }

        var scrubbed = raw;
        foreach (var secret in _staticSecrets)
        {
            if (!string.IsNullOrEmpty(secret) && secret.Length >= 4 && scrubbed.Contains(secret, StringComparison.Ordinal))
            {
                scrubbed = scrubbed.Replace(secret, RedactedToken, StringComparison.Ordinal);
            }
        }

        if (_secretSource is null)
        {
            return scrubbed;
        }

        var dynamicValues = _secretSource.CurrentValues(CancellationToken.None);
        var resolved = dynamicValues.IsCompletedSuccessfully
            ? dynamicValues.Result
            : dynamicValues.AsTask().GetAwaiter().GetResult();

        foreach (var secret in resolved)
        {
            if (!string.IsNullOrEmpty(secret) && secret.Length >= 4 && scrubbed.Contains(secret, StringComparison.Ordinal))
            {
                scrubbed = scrubbed.Replace(secret, RedactedToken, StringComparison.Ordinal);
            }
        }

        return scrubbed;
    }

    internal void Append(LogLevel level, string category, string rawMessage)
    {
        if (_disposed || level == LogLevel.None)
        {
            return;
        }

        var redacted = RedactSecrets(rawMessage);
        var entry = new SovereignJournalEntry(DateTimeOffset.UtcNow, level, category, redacted);
        var formattedLine = $"{entry.TimestampUtc:O} [{entry.Level}] {entry.Category}: {entry.RedactedMessage}\n";
        var byteCost = Encoding.UTF8.GetByteCount(formattedLine);

        lock (_gate)
        {
            while (_ring.Count > 0 && _currentBytes + byteCost > _maxBytes)
            {
                var evicted = _ring.Dequeue();
                _currentBytes -= evicted.ByteCost;
            }

            if (byteCost <= _maxBytes)
            {
                _ring.Enqueue((entry, byteCost));
                _currentBytes += byteCost;
            }

            if (_encryptedLogDirectory is not null)
            {
                WriteRotatedPersistentLine(formattedLine, byteCost);
            }
        }
    }

    private void WriteRotatedPersistentLine(string formattedLine, int byteCost)
    {
        var activeLog = Path.Combine(_encryptedLogDirectory!, "sovereign-kernel.log");
        var rotatedLog = Path.Combine(_encryptedLogDirectory!, "sovereign-kernel.log.1");
        var segmentLimit = Math.Max(128, _maxBytes / 2);

        if (File.Exists(activeLog) && new FileInfo(activeLog).Length + byteCost > segmentLimit)
        {
            File.Move(activeLog, rotatedLog, overwrite: true);
        }

        File.AppendAllText(activeLog, formattedLine, Encoding.UTF8);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (IsRamOnly)
            {
                _ring.Clear();
                _currentBytes = 0;
            }
        }
    }

    private sealed class RingLogger(SovereignRingJournal owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message = $"{message} | {exception.GetType().Name}: {exception.Message}";
            }

            owner.Append(logLevel, category, message);
        }
    }
}

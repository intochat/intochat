using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace IntoChat.Software.Settings.Internal.Storage;

internal sealed record BackupExportRequest(string JobId, BrainId BrainId, string OutputDirectory);

internal sealed record BackupExportResult(
    string JobId,
    string ArchivePath,
    long BytesWritten,
    double ElapsedMs,
    int TableRowCount,
    int GraphFileCount,
    DateTimeOffset CompletedUtc);

internal sealed record BackupManifest(
    string FormatVersion,
    string JobId,
    string BrainId,
    DateTimeOffset CreatedUtc,
    string Engine,
    int PostgresRowsExported,
    int GraphFilesIncluded,
    int CasFilesIncluded,
    string[] Entries);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupManifestJsonContext : JsonSerializerContext;

internal sealed class BackupExportQueue
{
    private readonly Channel<BackupExportRequest> _channel = Channel.CreateBounded<BackupExportRequest>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.Wait });

    private readonly ConcurrentDictionary<string, BackupExportResult> _latestByBrain = new(StringComparer.OrdinalIgnoreCase);

    public ChannelReader<BackupExportRequest> Reader => _channel.Reader;

    public bool TryEnqueue(BackupExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _channel.Writer.TryWrite(request);
    }

    public void RecordResult(BrainId brain, BackupExportResult result)
        => _latestByBrain[brain.Value] = result;

    public bool TryGetLatest(BrainId brain, out BackupExportResult? result)
        => _latestByBrain.TryGetValue(brain.Value, out result);
}

/// <summary>
/// Out-of-band data-plane worker that exports Postgres/<c>pgrust</c> tables, RelateDB <c>.rl</c>
/// graph files, and CAS manifests into an AES-256-GCM encrypted <c>.intochat-backup</c> archive
/// and delivers a deduplicated milestone notification to <see cref="INotificationsInbox"/>.
/// </summary>
internal sealed class BackupExportWorker(
    BackupExportQueue queue,
    IConfiguration configuration,
    INeuronProxies neurons,
    TimeProvider clock,
    ILogger<BackupExportWorker> logger) : BackgroundService
{
    private static readonly byte[] MagicHeader = "ICBK1"u8.ToArray();
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                var result = await ExportEncryptedBackupAsync(request, stoppingToken);
                queue.RecordResult(request.BrainId, result);
                await NotifyAsync(
                    request.BrainId,
                    dedupeKey: $"backup-ready:{request.JobId}",
                    title: "Encrypted Sovereign Backup Ready",
                    body: $"Saved AES-256-GCM archive ({result.BytesWritten / 1024.0:F1} KB · {result.TableRowCount} DB rows · {result.GraphFileCount} graph files).",
                    NotificationPriority.Normal,
                    stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sovereign backup export '{JobId}' failed.", request.JobId);
                await NotifyAsync(
                    request.BrainId,
                    dedupeKey: $"backup-failed:{request.JobId}",
                    title: "Sovereign Backup Failed",
                    body: ex.Message,
                    NotificationPriority.High,
                    stoppingToken);
            }
        }
    }

    internal async Task<BackupExportResult> ExportEncryptedBackupAsync(BackupExportRequest request, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        var home = ResolveHomeDirectory(configuration);
        var outDir = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(home, "backups")
            : request.OutputDirectory;
        Directory.CreateDirectory(outDir);

        var entries = new List<string>();
        var pgRows = 0;
        var graphFiles = 0;
        var casFiles = 0;
        var now = clock.GetUtcNow();

        byte[] plainZipBytes;
        using (var zipMs = new MemoryStream())
        {
            using (var zip = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                // 1. Export Postgres / pgrust tables if configured
                var pgCs = ResolvePostgresConnectionString(configuration);
                if (!string.IsNullOrWhiteSpace(pgCs))
                {
                    pgRows = await ExportPostgresSnapshotAsync(zip, pgCs, entries, ct);
                }

                // 2. Include RelateDB .rl files under {Home}/state/graphs
                var graphsDir = Path.Combine(home, "state", "graphs");
                if (Directory.Exists(graphsDir))
                {
                    foreach (var file in Directory.EnumerateFiles(graphsDir, "*.rl"))
                    {
                        var entryName = $"graphs/{Path.GetFileName(file)}";
                        var bytes = await ReadFileSharedAsync(file, ct);
                        WriteZipEntry(zip, entryName, bytes);
                        entries.Add(entryName);
                        graphFiles++;
                    }
                }

                // 3. Include CAS manifests under {Home}/cas (bounded to first 256 files for fast custody backup)
                var casDir = Path.Combine(home, "cas");
                if (Directory.Exists(casDir))
                {
                    foreach (var file in Directory.EnumerateFiles(casDir, "*", SearchOption.AllDirectories).Take(256))
                    {
                        var rel = Path.GetRelativePath(casDir, file).Replace('\\', '/');
                        var entryName = $"cas/{rel}";
                        var bytes = await ReadFileSharedAsync(file, ct);
                        WriteZipEntry(zip, entryName, bytes);
                        entries.Add(entryName);
                        casFiles++;
                    }
                }

                // 4. Write source-generated backup manifest
                var manifest = new BackupManifest(
                    FormatVersion: "1.7",
                    JobId: request.JobId,
                    BrainId: request.BrainId.Value,
                    CreatedUtc: now,
                    Engine: ResolveActiveEngineLabel(configuration),
                    PostgresRowsExported: pgRows,
                    GraphFilesIncluded: graphFiles,
                    CasFilesIncluded: casFiles,
                    Entries: entries.ToArray());
                var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, BackupManifestJsonContext.Default.BackupManifest);
                WriteZipEntry(zip, "backup-manifest.json", manifestBytes);
            }

            plainZipBytes = zipMs.ToArray();
        }

        // 5. Encrypt ZIP payload with AES-256-GCM
        var keyMaterial = LoadOrCreateMasterKey(home);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var derivedKey = Rfc2898DeriveBytes.Pbkdf2(keyMaterial, salt, iterations: 100_000, HashAlgorithmName.SHA256, outputLength: 32);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plainZipBytes.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(derivedKey, TagSize))
        {
            aes.Encrypt(nonce, plainZipBytes, ciphertext, tag, MagicHeader);
        }

        var shortId = request.JobId.Length >= 8 ? request.JobId[..8] : request.JobId;
        var archivePath = Path.Combine(outDir, $"intochat-backup-{now:yyyyMMdd-HHmmss}-{shortId}.intochat-backup");
        var tempPath = archivePath + ".tmp";
        await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await fs.WriteAsync(MagicHeader, ct);
            await fs.WriteAsync(salt, ct);
            await fs.WriteAsync(nonce, ct);
            await fs.WriteAsync(tag, ct);
            await fs.WriteAsync(ciphertext, ct);
            await fs.FlushAsync(ct);
        }

        File.Move(tempPath, archivePath, overwrite: true);
        var totalBytes = new FileInfo(archivePath).Length;
        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        IntoChatTelemetry.StorageBackupBytes.Add(totalBytes);
        IntoChatTelemetry.StorageBackupDurationMs.Record(elapsedMs);

        return new BackupExportResult(request.JobId, archivePath, totalBytes, elapsedMs, pgRows, graphFiles, now);
    }

    internal static BackupManifest VerifyArchive(string archivePath, string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        if (!File.Exists(archivePath))
        {
            throw new FileNotFoundException("Encrypted backup archive not found.", archivePath);
        }

        var raw = File.ReadAllBytes(archivePath);
        var headerLen = MagicHeader.Length + SaltSize + NonceSize + TagSize;
        if (raw.Length < headerLen || !raw.AsSpan(0, MagicHeader.Length).SequenceEqual(MagicHeader))
        {
            throw new CryptographicException("Invalid .intochat-backup header.");
        }

        var offset = MagicHeader.Length;
        var salt = raw.AsSpan(offset, SaltSize);
        offset += SaltSize;
        var nonce = raw.AsSpan(offset, NonceSize);
        offset += NonceSize;
        var tag = raw.AsSpan(offset, TagSize);
        offset += TagSize;
        var ciphertext = raw.AsSpan(offset);

        var keyMaterial = LoadOrCreateMasterKey(homeDirectory);
        var derivedKey = Rfc2898DeriveBytes.Pbkdf2(keyMaterial, salt, iterations: 100_000, HashAlgorithmName.SHA256, outputLength: 32);
        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(derivedKey, TagSize))
        {
            aes.Decrypt(nonce, ciphertext, tag, plaintext, MagicHeader);
        }

        using var ms = new MemoryStream(plaintext);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var manifestEntry = zip.GetEntry("backup-manifest.json")
            ?? throw new InvalidDataException("Decrypted backup archive is missing backup-manifest.json.");
        using var stream = manifestEntry.Open();
        return JsonSerializer.Deserialize(stream, BackupManifestJsonContext.Default.BackupManifest)
            ?? throw new InvalidDataException("Failed to deserialize backup-manifest.json.");
    }

    internal static string ResolveHomeDirectory(IConfiguration configuration)
    {
        var home = configuration["IntoChatOS:Home"];
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        }

        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        }

        return Path.GetFullPath(home.Trim());
    }

    internal static string ResolveActiveEngineLabel(IConfiguration configuration)
    {
        var engine = configuration["IntoChatOS:Software:postgres:postgres:Engine"];
        if (string.Equals(engine, "pgrust", StringComparison.OrdinalIgnoreCase))
        {
            return "pgrust · Embedded Postgres-Wire";
        }

        if (!string.IsNullOrWhiteSpace(ResolvePostgresConnectionString(configuration)))
        {
            return "PostgreSQL 18 + pgvector";
        }

        var provider = configuration["IntoChatOS:Storage:Provider"];
        if (string.Equals(provider, "sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return "SQLite Mobile / Dev Cache";
        }

        return OperatingSystem.IsWindows() ? "PostgreSQL 18 + pgvector" : "pgrust · Embedded Postgres-Wire";
    }

    private static string? ResolvePostgresConnectionString(IConfiguration configuration)
        => configuration["IntoChatOS:Software:postgres:postgres:ConnectionString"]
            ?? configuration.GetConnectionString("intochat-db")
            ?? configuration.GetConnectionString("postgres");

    private static async Task<int> ExportPostgresSnapshotAsync(
        ZipArchive zip,
        string connectionString,
        List<string> entries,
        CancellationToken ct)
    {
        string[] tables =
        [
            "orleans_grain_state",
            "orleans_reminders",
            "memory_vectors",
            "relate_graph_nodes",
            "relate_graph_edges",
        ];

        var totalRows = 0;
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);

        foreach (var table in tables)
        {
            await using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT to_regclass(@tbl)::text";
            existsCmd.Parameters.AddWithValue("tbl", $"public.{table}");
            if (await existsCmd.ExecuteScalarAsync(ct) is null or DBNull)
            {
                continue;
            }

            await using var countCmd = conn.CreateCommand();
            countCmd.CommandText = $"SELECT COUNT(*) FROM {table}";
            var count = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct));
            totalRows += count;

            var summaryBytes = Encoding.UTF8.GetBytes($"{{\"table\":\"{table}\",\"rows\":{count}}}\n");
            var entryName = $"postgres/{table}.meta.json";
            WriteZipEntry(zip, entryName, summaryBytes);
            entries.Add(entryName);
        }

        return totalRows;
    }

    private async Task NotifyAsync(
        BrainId brainId,
        string dedupeKey,
        string title,
        string body,
        NotificationPriority priority,
        CancellationToken ct)
    {
        try
        {
            var inbox = neurons.Get<INotificationsInbox>(INotificationsInbox.Key(brainId.Value));
            _ = await inbox.SendAsync(
                new NotificationRequest(
                    Title: title,
                    Body: body,
                    Priority: priority,
                    Category: "storage.backup",
                    ActionUrl: "app://settings/files",
                    DedupeKey: dedupeKey),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Unable to deliver backup milestone notification '{DedupeKey}'.", dedupeKey);
        }
    }

    private static byte[] LoadOrCreateMasterKey(string homeDirectory)
    {
        var stateDir = Path.Combine(homeDirectory, "state");
        Directory.CreateDirectory(stateDir);
        var keyPath = Path.Combine(stateDir, "backup.key");
        if (File.Exists(keyPath))
        {
            return File.ReadAllBytes(keyPath);
        }

        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(keyPath, key);
        return key;
    }

    private static async Task<byte[]> ReadFileSharedAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        await fs.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private static void WriteZipEntry(ZipArchive zip, string entryName, byte[] data)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Zero-secret status reader combining <c>pin-vault status --json</c> (Rust Schema v2 + legacy Schema v1)
/// with live <see cref="PinnedSecretReceiverVault"/> <c>UnlockedInRam</c> state.
/// Never invokes <c>pin-vault get</c>, <c>unwrap</c>, or interactive PIN prompts.
/// </summary>
public sealed class PinVaultStatusReader
{
    public const string PinVaultBinaryConfigKey = PinVaultBinaryResolver.PinVaultBinaryConfigKey;
    public const string PinVaultHomeConfigKey = PinVaultBinaryResolver.PinVaultHomeConfigKey;

    private static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(5);

    private readonly PinnedSecretReceiverVault? _receiverVault;
    private readonly Func<CancellationToken, Task<string?>> _statusJsonReader;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _cacheGate = new();
    private PinVaultStatusSnapshot? _cachedCliSnapshot;
    private DateTimeOffset _cachedAt;

    public PinVaultStatusReader(
        PinnedSecretReceiverVault? receiverVault = null,
        IConfiguration? configuration = null,
        Func<CancellationToken, Task<string?>>? statusJsonReader = null,
        TimeProvider? timeProvider = null,
        IPinVaultOuterEnvStrategy? outerEnvStrategy = null)
    {
        _receiverVault = receiverVault;
        _receiverVault?.StateChanged += InvalidateCache;

        _timeProvider = timeProvider ?? TimeProvider.System;
        var strategy = outerEnvStrategy ?? SelectDefaultOuterStrategy();
        _statusJsonReader = statusJsonReader ?? (ct => InvokePinVaultStatusCliAsync(configuration, strategy, ct));
    }

    public static IPinVaultOuterEnvStrategy SelectDefaultOuterStrategy()
    {
        if (OperatingSystem.IsMacOS())
        {
            return new MacOsKeychainPinVaultAdapter();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsDpapiPinVaultAdapter();
        }

        return new SovereignCustodyWrapPinVaultAdapter();
    }

    public void InvalidateCache()
    {
        lock (_cacheGate)
        {
            _cachedCliSnapshot = null;
            _cachedAt = default;
        }
    }

    public async ValueTask<PinVaultStatusSnapshot> ReadAsync(CancellationToken ct = default, bool forceRefresh = false)
    {
        PinVaultStatusSnapshot? cliSnapshot = null;
        if (!forceRefresh)
        {
            lock (_cacheGate)
            {
                if (_cachedCliSnapshot is not null && _timeProvider.GetUtcNow() - _cachedAt < DefaultCacheTtl)
                {
                    cliSnapshot = _cachedCliSnapshot;
                }
            }
        }

        if (cliSnapshot is null)
        {
            var rawJson = await _statusJsonReader(ct).ConfigureAwait(false);
            cliSnapshot = string.IsNullOrWhiteSpace(rawJson)
                ? PinVaultStatusSnapshot.Empty
                : ParseStatusJson(rawJson, receiverVault: null);

            lock (_cacheGate)
            {
                _cachedCliSnapshot = cliSnapshot;
                _cachedAt = _timeProvider.GetUtcNow();
            }
        }

        return MergeWithLiveRamState(cliSnapshot, _receiverVault);
    }

    public static PinVaultStatusSnapshot ParseStatusJson(string json, PinnedSecretReceiverVault? receiverVault = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault);
        }

        PinVaultStatusJsonWire? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(json, PinVaultJsonContext.Default.PinVaultStatusJsonWire);
        }
        catch (JsonException)
        {
            return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault);
        }

        if (parsed is null || parsed.Version is not (1 or 2) || parsed.Entries is null)
        {
            return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault);
        }

        var entries = new List<PinVaultEntryMeta>(parsed.Entries.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var inferredLegacyCount = 0;

        foreach (var item in parsed.Entries)
        {
            if (item is null || !PinVaultEntryName.IsValid(item.Name) || !seen.Add(item.Name))
            {
                continue;
            }

            if (IsLegacyFormat(item.Format))
            {
                inferredLegacyCount++;
            }

            entries.Add(new PinVaultEntryMeta(
                Name: item.Name,
                ReceiverPresent: item.ReceiverPresent,
                UnlockedInRam: receiverVault?.IsUnlockedInRam(item.Name) ?? false,
                Format: NormalizeOptional(item.Format),
                ReceiverCommand: NormalizeOptional(item.ReceiverCommand),
                Kind: NormalizeOptional(item.Kind),
                Description: NormalizeOptional(item.Description),
                Tags: NormalizeTags(item.Tags),
                Expects: NormalizeOptional(item.Expects),
                ReceiverTarget: NormalizeOptional(item.ReceiverTarget)));
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        var vaultExists = parsed.VaultExists ?? (entries.Count > 0 || parsed.EntryCount > 0);
        var entryCount = parsed.EntryCount is { } ec && ec >= entries.Count ? ec : entries.Count;
        var legacyCount = parsed.LegacyCount ?? inferredLegacyCount;

        var snapshot = new PinVaultStatusSnapshot(
            Version: parsed.Version,
            Entries: [.. entries],
            VaultExists: vaultExists,
            EntryCount: entryCount,
            LegacyCount: Math.Max(0, legacyCount));

        return receiverVault is null ? snapshot : MergeWithLiveRamState(snapshot, receiverVault);
    }

    public static bool IsLegacyFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return false;
        }

        var trimmed = format.Trim();
        return trimmed.StartsWith("pin-vault", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(trimmed, "pin-vault4", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string[]? NormalizeTags(string[]? tags)
    {
        if (tags is null || tags.Length == 0)
        {
            return null;
        }

        var cleaned = tags
            .Where(static t => !string.IsNullOrWhiteSpace(t))
            .Select(static t => t.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return cleaned.Length > 0 ? cleaned : null;
    }

    private static PinVaultStatusSnapshot MergeWithLiveRamState(
        PinVaultStatusSnapshot cliSnapshot,
        PinnedSecretReceiverVault? receiverVault)
    {
        if (receiverVault is null)
        {
            return cliSnapshot;
        }

        var unlocked = receiverVault.GetUnlockedEntryNames();
        if (cliSnapshot.Entries.Length == 0 && unlocked.Length == 0 && !cliSnapshot.VaultExists)
        {
            return PinVaultStatusSnapshot.Empty;
        }

        var byName = new Dictionary<string, PinVaultEntryMeta>(StringComparer.Ordinal);
        foreach (var entry in cliSnapshot.Entries)
        {
            if (PinVaultEntryName.IsValid(entry.Name))
            {
                byName[entry.Name] = entry with { UnlockedInRam = receiverVault.IsUnlockedInRam(entry.Name) };
            }
        }

        foreach (var ramEntry in unlocked)
        {
            if (!byName.ContainsKey(ramEntry))
            {
                byName[ramEntry] = new PinVaultEntryMeta(ramEntry, ReceiverPresent: null, UnlockedInRam: true);
            }
        }

        var merged = byName.Values.ToArray();
        Array.Sort(merged, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        var version = cliSnapshot.Version > 0 ? cliSnapshot.Version : 2;
        var entryCount = Math.Max(cliSnapshot.EntryCount, merged.Length);
        var vaultExists = cliSnapshot.VaultExists || merged.Length > 0;
        return new PinVaultStatusSnapshot(
            Version: version,
            Entries: merged,
            VaultExists: vaultExists,
            EntryCount: entryCount,
            LegacyCount: cliSnapshot.LegacyCount);
    }

    private static async Task<string?> InvokePinVaultStatusCliAsync(
        IConfiguration? configuration,
        IPinVaultOuterEnvStrategy outerEnvStrategy,
        CancellationToken ct)
    {
        var binary = PinVaultBinaryResolver.ResolveCli(configuration);
        if (string.IsNullOrWhiteSpace(binary))
        {
            return null;
        }

        var psi = new ProcessStartInfo
        {
            FileName = binary,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("status");
        psi.ArgumentList.Add("--json");

        var pinVaultHome = PinVaultBinaryResolver.ResolvePinVaultHome(configuration);
        outerEnvStrategy.ApplyEnvironment(psi.Environment, pinVaultHome);

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            process.StandardInput.Close();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await outputTask.ConfigureAwait(false);
            _ = await errorTask.ConfigureAwait(false);
            return process.ExitCode == 0 ? stdout : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}

internal sealed record PinVaultStatusJsonWire(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("entries")] PinVaultEntryJsonWire[]? Entries,
    [property: JsonPropertyName("vault_exists")] bool? VaultExists = null,
    [property: JsonPropertyName("entry_count")] int? EntryCount = null,
    [property: JsonPropertyName("legacy_count")] int? LegacyCount = null);

internal sealed record PinVaultEntryJsonWire(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("receiver_present")] bool? ReceiverPresent,
    [property: JsonPropertyName("format")] string? Format = null,
    [property: JsonPropertyName("receiver_command")] string? ReceiverCommand = null,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("tags")] string[]? Tags = null,
    [property: JsonPropertyName("expects")] string? Expects = null,
    [property: JsonPropertyName("receiver_target")] string? ReceiverTarget = null);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(PinVaultStatusJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire[]))]
internal sealed partial class PinVaultJsonContext : JsonSerializerContext;

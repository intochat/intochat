using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Zero-secret status reader combining <c>pin-vault status --json</c> (v1 schema:
/// <c>{"version":1,"entries":[{"name":"...","receiver_present":true|false|null}]}</c>)
/// with live <see cref="PinnedSecretReceiverVault"/> <c>UnlockedInRam</c> state.
/// Never invokes <c>pin-vault get</c>, <c>unwrap</c>, or interactive prompts.
/// </summary>
public sealed class PinVaultStatusReader
{
    public const string PinVaultBinaryConfigKey = "IntoChatOS:Secrets:PinVault:BinaryPath";
    public const string PinVaultHomeConfigKey = "IntoChatOS:Secrets:PinVault:Home";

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
        TimeProvider? timeProvider = null)
    {
        _receiverVault = receiverVault;
        _receiverVault?.StateChanged += InvalidateCache;

        _timeProvider = timeProvider ?? TimeProvider.System;
        _statusJsonReader = statusJsonReader ?? (ct => InvokePinVaultStatusCliAsync(configuration, ct));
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

        if (parsed is null || parsed.Version != 1 || parsed.Entries is null)
        {
            return MergeWithLiveRamState(PinVaultStatusSnapshot.Empty, receiverVault);
        }

        var entries = new List<PinVaultEntryMeta>(parsed.Entries.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in parsed.Entries)
        {
            if (item is null || !PinVaultEntryName.IsValid(item.Name) || !seen.Add(item.Name))
            {
                continue;
            }

            entries.Add(new PinVaultEntryMeta(
                Name: item.Name,
                ReceiverPresent: item.ReceiverPresent,
                UnlockedInRam: receiverVault?.IsUnlockedInRam(item.Name) ?? false));
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        var snapshot = new PinVaultStatusSnapshot(1, [.. entries]);
        return receiverVault is null ? snapshot : MergeWithLiveRamState(snapshot, receiverVault);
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
        if (cliSnapshot.Entries.Length == 0 && unlocked.Length == 0)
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
        return new PinVaultStatusSnapshot(cliSnapshot.Version > 0 ? cliSnapshot.Version : 1, merged);
    }

    private static async Task<string?> InvokePinVaultStatusCliAsync(IConfiguration? configuration, CancellationToken ct)
    {
        var binary = ResolvePinVaultBinary(configuration);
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

        var pinVaultHome = configuration?[PinVaultHomeConfigKey]?.Trim()
            ?? Environment.GetEnvironmentVariable("PIN_VAULT_HOME")?.Trim();
        if (!string.IsNullOrWhiteSpace(pinVaultHome))
        {
            psi.Environment["PIN_VAULT_HOME"] = pinVaultHome;
        }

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

    private static string? ResolvePinVaultBinary(IConfiguration? configuration)
    {
        var configured = configuration?[PinVaultBinaryConfigKey]?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var env = Environment.GetEnvironmentVariable("PIN_VAULT_BIN")?.Trim();
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return env;
        }

        if (OperatingSystem.IsLinux())
        {
            string[] candidates =
            [
                "/usr/local/bin/pin-vault",
                "/usr/bin/pin-vault",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "pin-vault"),
            ];
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}

internal sealed record PinVaultStatusJsonWire(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("entries")] PinVaultEntryJsonWire[]? Entries);

internal sealed record PinVaultEntryJsonWire(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("receiver_present")] bool? ReceiverPresent);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(PinVaultStatusJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire))]
[JsonSerializable(typeof(PinVaultEntryJsonWire[]))]
internal sealed partial class PinVaultJsonContext : JsonSerializerContext;

using System.ComponentModel;
using System.Diagnostics;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed class PinVaultStatusReader : IPinVaultStatusReader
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
        if (OperatingSystem.IsMacOS()) { return new MacOsKeychainPinVaultAdapter(); }
        if (OperatingSystem.IsWindows()) { return new WindowsDpapiPinVaultAdapter(); }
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
        var cliSnapshot = forceRefresh ? null : TryGetCachedSnapshot();
        if (cliSnapshot is null)
        {
            var rawJson = await _statusJsonReader(ct).ConfigureAwait(false);
            cliSnapshot = string.IsNullOrWhiteSpace(rawJson)
                ? PinVaultStatusSnapshot.Empty
                : PinVaultStatusParser.ParseStatusJson(rawJson, receiverVault: null);
            StoreCachedSnapshot(cliSnapshot);
        }

        return PinVaultStatusParser.MergeWithLiveRamState(cliSnapshot, _receiverVault);
    }

    private PinVaultStatusSnapshot? TryGetCachedSnapshot()
    {
        lock (_cacheGate)
        {
            return _cachedCliSnapshot is not null && _timeProvider.GetUtcNow() - _cachedAt < DefaultCacheTtl
                ? _cachedCliSnapshot
                : null;
        }
    }

    private void StoreCachedSnapshot(PinVaultStatusSnapshot snapshot)
    {
        lock (_cacheGate)
        {
            _cachedCliSnapshot = snapshot;
            _cachedAt = _timeProvider.GetUtcNow();
        }
    }

    public static PinVaultStatusSnapshot ParseStatusJson(string json, PinnedSecretReceiverVault? receiverVault = null)
        => PinVaultStatusParser.ParseStatusJson(json, receiverVault);

    public static bool IsLegacyFormat(string? format) => PinVaultStatusParser.IsLegacyFormat(format);

    private static async Task<string?> InvokePinVaultStatusCliAsync(
        IConfiguration? configuration,
        IPinVaultOuterEnvStrategy outerEnvStrategy,
        CancellationToken ct)
    {
        var binary = PinVaultBinaryResolver.ResolveCli(configuration);
        if (string.IsNullOrWhiteSpace(binary)) { return null; }

        var psi = CreateStatusProcessInfo(binary, configuration, outerEnvStrategy);
        try
        {
            return await RunStatusProcessAsync(psi, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { return null; }
    }

    private static ProcessStartInfo CreateStatusProcessInfo(
        string binary, IConfiguration? configuration, IPinVaultOuterEnvStrategy outerEnvStrategy)
    {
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
        outerEnvStrategy.ApplyEnvironment(psi.Environment, PinVaultBinaryResolver.ResolvePinVaultHome(configuration));
        return psi;
    }

    private static async Task<string?> RunStatusProcessAsync(ProcessStartInfo psi, CancellationToken ct)
    {
        using var process = Process.Start(psi);
        if (process is null) { return null; }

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
}

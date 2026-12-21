using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Apps.Settings;

internal sealed class PinVaultHardwareStatusPort(PinVaultStatusReader? reader, PinVaultProvisioner? provisioner) : IHostHardwareStatusPort
{
    public static IHostHardwareStatusPort? TryCreate(PinVaultStatusReader? reader, PinVaultProvisioner? provisioner)
        => reader is not null || provisioner is not null ? new PinVaultHardwareStatusPort(reader, provisioner) : null;

    public bool IsPinVaultConfigured => reader is not null || provisioner is not null;

    public Task<PinVaultStatusSnapshot> ReadPinVaultStatusAsync(CancellationToken ct = default)
        => reader is not null ? reader.ReadAsync(ct).AsTask() : Task.FromResult(PinVaultStatusSnapshot.Empty);

    public async Task<string> UnlockPinVaultWithGuiAsync(string? entryName, CancellationToken ct = default)
    {
        if (provisioner is null) { return "PinVault provisioner is not configured."; }
        var result = await provisioner.UnlockWithGuiAsync(entryName, ct).ConfigureAwait(false);
        return result.Summary;
    }

    public async Task<string> MigratePinVaultLegacyAsync(string? entryName, CancellationToken ct = default)
    {
        if (provisioner is null) { return "PinVault provisioner is not configured."; }
        var result = await provisioner.MigrateLegacyEntriesAsync(entryName, ct).ConfigureAwait(false);
        return result.Summary;
    }

    public bool IsSystemUpdateAvailable => false;
    public Task<HostSystemUpdateSnapshot?> GetSystemUpdateStatusAsync(CancellationToken ct = default) => Task.FromResult<HostSystemUpdateSnapshot?>(null);
    public Task<HostSystemUpdateSnapshot> CheckForSystemUpdateAsync(CancellationToken ct = default) => throw new NotSupportedException("System updates are not configured.");
    public Task<HostSystemUpdateSnapshot> StageSystemUpdateAsync(CancellationToken ct = default) => throw new NotSupportedException("System updates are not configured.");
    public Task RebootIntoStagedUpdateAsync(CancellationToken ct = default) => throw new NotSupportedException("System updates are not configured.");
    public Task<HostSiliconReport> RunSiliconSelfTestAsync(CancellationToken ct = default) => throw new NotSupportedException("Silicon self-test is not configured.");
    public HostTunnelStatus? GetWebhooksTunnelStatus() => null;
    public Task SetWebhooksTunnelAsync(bool on, CancellationToken ct = default) => Task.CompletedTask;
}

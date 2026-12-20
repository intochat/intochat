using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class DeviceLinkNeuron
{
    private async Task<LinkStatus> FinalizeJoinAsync(Uri server, string deviceName, string? thumbprint, string? circleId)
    {
        var now = Context.Time.GetUtcNow();
        var allowSandbox = ResolveAllowClientCodeSandbox(State);
        var next = new DeviceLinkRecord
        {
            State = LinkState.Connected,
            Server = server.ToString(),
            DeviceName = deviceName,
            JoinedAt = now,
            LastContactedAt = now,
            AllowClientCodeSandbox = allowSandbox,
            CircleId = circleId,
            AllowWindowsFolderGateway = State.AllowWindowsFolderGateway,
            AllowConsole = State.AllowConsole,
            AllowConnectedEngineering = State.AllowConnectedEngineering,
        };
        await Store(next);
        PushConsents(next, allowSandbox);
        await SyncLocalComputeRouterAsync(next, thumbprint, now).ConfigureAwait(true);
        services.GetService<DeviceWorker>()?.NotifyLinkChanged();
        return ToStatus(next);
    }

    private void PushConsents(DeviceLinkRecord record, bool allowClientCodeSandbox)
    {
        services.GetService<IClientCodeSandboxConsent>()?.Set(allowClientCodeSandbox);
        var resourceConsent = services.GetService<IClientResourceConsent>();
        resourceConsent?.SetAllowWindowsFolderGateway(record.AllowWindowsFolderGateway);
        resourceConsent?.SetAllowConsole(record.AllowConsole);
        services.GetService<IClientEngineeringConsent>()?.SetAllowConnectedEngineering(record.AllowConnectedEngineering);
    }

    private async Task<LinkStatus> UpdateConsentAsync(bool? allowCodeSandbox, bool? allowFolders, bool? allowConsole, bool? allowEngineering)
    {
        await RequireOwnerOrSettingsAsync();

        var effectiveSandbox = allowCodeSandbox ?? ResolveAllowClientCodeSandbox(State);
        var next = CreateConsentRecord(
            State.State,
            State.LastContactedAt,
            effectiveSandbox,
            allowFolders ?? State.AllowWindowsFolderGateway,
            allowConsole ?? State.AllowConsole,
            allowEngineering ?? State.AllowConnectedEngineering);
        await Store(next);
        PushConsents(next, effectiveSandbox);
        services.GetService<DeviceWorker>()?.NotifyLinkChanged();

        if (next.State != LinkState.Connected || await credentials.Read() is not { } secrets)
        {
            await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
            return ToStatus(next);
        }

        return await PushConsentToCloudAsync(next, secrets, effectiveSandbox).ConfigureAwait(true);
    }

    private async Task<LinkStatus> PushConsentToCloudAsync(DeviceLinkRecord next, LinkSecrets secrets, bool effectiveSandbox)
    {
        var now = Context.Time.GetUtcNow();
        var thumbprint = ComputeKeyThumbprint(secrets.PrivateKeyPkcs8);
        var advertisement = BuildComputeCapabilityAdvertisement(next, effectiveSandbox, thumbprint, now);

        try
        {
            await cloud.ReportComputeCapabilityAsync(advertisement);
            next = CreateConsentRecord(next.State, now, effectiveSandbox, next.AllowWindowsFolderGateway, next.AllowConsole, next.AllowConnectedEngineering);
            await Store(next);
        }
        catch (DeviceLinkRevokedException error) { return await HandleRevokedConsentPushAsync(error, next, effectiveSandbox).ConfigureAwait(true); }
        catch (HttpRequestException error) { logger.LogWarning(error, "Could not push capability update to cloud; local consent persisted and will reconcile on next heartbeat."); }
        catch (TaskCanceledException error) { logger.LogWarning(error, "Timed out pushing capability update to cloud; local consent persisted and will reconcile on next heartbeat."); }

        await SyncLocalComputeRouterAsync(next, thumbprint, now).ConfigureAwait(true);
        return ToStatus(next);
    }

    private async Task<LinkStatus> HandleRevokedConsentPushAsync(DeviceLinkRevokedException error, DeviceLinkRecord next, bool effectiveSandbox)
    {
        logger.LogInformation(error, "Device link was revoked while updating compute capabilities.");
        await credentials.Revoke();
        var revoked = CreateConsentRecord(LinkState.Revoked, next.LastContactedAt, effectiveSandbox, next.AllowWindowsFolderGateway, next.AllowConsole, next.AllowConnectedEngineering);
        await Store(revoked);
        await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
        return ToStatus(revoked);
    }

    private DeviceLinkRecord CreateConsentRecord(
        LinkState state,
        DateTimeOffset? lastContactedAt,
        bool effectiveSandbox,
        bool effectiveFolders,
        bool effectiveConsole,
        bool effectiveEngineering) => new()
        {
            State = state,
            Server = State.Server,
            DeviceName = string.IsNullOrEmpty(State.DeviceName) ? DefaultDeviceName() : State.DeviceName,
            JoinedAt = State.JoinedAt,
            LastContactedAt = lastContactedAt,
            AllowClientCodeSandbox = effectiveSandbox,
            CircleId = State.CircleId,
            AllowWindowsFolderGateway = effectiveFolders,
            AllowConsole = effectiveConsole,
            AllowConnectedEngineering = effectiveEngineering,
        };

    private ComputeCapabilityAdvertisement BuildComputeCapabilityAdvertisement(
        DeviceLinkRecord record,
        bool allowClientCodeSandbox,
        string? thumbprint,
        DateTimeOffset now)
    {
        var compute = ResolveComputeOptions();
        var sandboxReady = record.State == LinkState.Connected && compute.IsClientCodeSandboxConsentedWith(allowClientCodeSandbox);
        var advertiseFolders = record.State == LinkState.Connected && record.AllowWindowsFolderGateway;
        var advertiseConsole = record.State == LinkState.Connected && record.AllowConsole;
        var advertiseEngineering = record.State == LinkState.Connected && record.AllowConnectedEngineering;
        return new ComputeCapabilityAdvertisement(
            MachineId: thisMachine.Value,
            DeviceName: string.IsNullOrEmpty(record.DeviceName) ? DefaultDeviceName() : record.DeviceName,
            ConsentMode: compute.ConsentMode,
            SandboxReady: sandboxReady,
            SandboxRuntime: "unit-host",
            OsDescription: RuntimeInformation.OSDescription,
            MaxConcurrency: compute.MaxConcurrency,
            HeartbeatAt: now,
            KeyThumbprint: thumbprint,
            AllowClientCodeSandbox: allowClientCodeSandbox,
            AdvertisedCapabilities: ClientComputeConsentPolicy.CapabilitiesFor(sandboxReady, advertiseFolders, advertiseConsole, advertiseEngineering),
            AllowWindowsFolderGateway: advertiseFolders,
            AllowConsole: advertiseConsole,
            ConsentedFolderLabels: null,
            ConsoleRequiresPersonApproval: true,
            AllowConnectedEngineering: advertiseEngineering);
    }

    private async Task SyncLocalComputeRouterAsync(DeviceLinkRecord record, string? thumbprint, DateTimeOffset now)
    {
        if (services.GetService<IConnectedComputeRouter>() is not { } router) { return; }

        var advertisement = BuildComputeCapabilityAdvertisement(record, ResolveAllowClientCodeSandbox(record), thumbprint, now);
        await router.RecordHeartbeatAsync(Id.Brain, advertisement).ConfigureAwait(true);
        if (!advertisement.SandboxReady && !advertisement.AllowWindowsFolderGateway && !advertisement.AllowConsole && !advertisement.AllowConnectedEngineering)
        {
            await router.MarkOfflineAsync(Id.Brain, thisMachine.Value).ConfigureAwait(true);
        }
    }

    private async Task MarkComputeOfflineBestEffortAsync()
    {
        if (services.GetService<IConnectedComputeRouter>() is { } router)
        {
            await router.MarkOfflineAsync(Id.Brain, thisMachine.Value).ConfigureAwait(true);
        }
    }

    private ComputeCapabilityOptions ResolveComputeOptions()
        => services.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.Compute ?? new ComputeCapabilityOptions();

    private bool ResolveAllowClientCodeSandbox(DeviceLinkRecord record)
    {
        if (record.AllowClientCodeSandbox is { } persisted) { return persisted; }
        var compute = ResolveComputeOptions();
        var store = services.GetService<IClientCodeSandboxConsent>();
        return store is not null ? store.Resolve(compute.AllowClientCodeSandbox) : compute.AllowClientCodeSandbox;
    }

    private DeviceLinkRecord WithState(LinkState next, DateTimeOffset? lastContactedAt, string? circleId = null) => new()
    {
        State = next,
        Server = State.Server,
        DeviceName = string.IsNullOrEmpty(State.DeviceName) ? DefaultDeviceName() : State.DeviceName,
        JoinedAt = State.JoinedAt,
        LastContactedAt = lastContactedAt,
        AllowClientCodeSandbox = State.AllowClientCodeSandbox,
        CircleId = string.IsNullOrWhiteSpace(circleId) ? State.CircleId : circleId,
        AllowWindowsFolderGateway = State.AllowWindowsFolderGateway,
        AllowConsole = State.AllowConsole,
        AllowConnectedEngineering = State.AllowConnectedEngineering,
    };

    private LinkStatus ToStatus(DeviceLinkRecord record)
    {
        var allow = ResolveAllowClientCodeSandbox(record);
        var compute = ResolveComputeOptions();
        var sandbox = record.State == LinkState.Connected && compute.IsClientCodeSandboxConsentedWith(allow);
        var folders = record.State == LinkState.Connected && record.AllowWindowsFolderGateway;
        var console = record.State == LinkState.Connected && record.AllowConsole;
        var engineering = record.State == LinkState.Connected && record.AllowConnectedEngineering;
        return new(
            record.State,
            string.IsNullOrWhiteSpace(record.Server) ? null : new Uri(record.Server, UriKind.Absolute),
            string.IsNullOrEmpty(record.DeviceName) ? DefaultDeviceName() : record.DeviceName,
            record.LastContactedAt,
            allow,
            ClientComputeConsentPolicy.CapabilitiesFor(sandbox, folders, console, engineering),
            record.CircleId,
            record.AllowWindowsFolderGateway,
            record.AllowConsole,
            ConsentedFolderRoots: null,
            AllowConnectedEngineering: record.AllowConnectedEngineering);
    }

    private static string? ComputeKeyThumbprint(byte[]? pkcs8)
    {
        if (pkcs8 is not { Length: > 0 }) { return null; }
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(pkcs8, out _);
        return DeviceKeys.Thumbprint(key.ExportSubjectPublicKeyInfo());
    }

    private string DefaultDeviceName()
        => string.IsNullOrWhiteSpace(Environment.MachineName) ? thisMachine.Value : Environment.MachineName;
}

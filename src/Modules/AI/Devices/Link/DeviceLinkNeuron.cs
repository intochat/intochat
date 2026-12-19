using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

[ExportableState]
internal sealed class DeviceLinkRecord
{
    public LinkState State { get; set; } = LinkState.NotJoined;
    public string? Server { get; set; }
    public string DeviceName { get; set; } = "";
    public DateTimeOffset? JoinedAt { get; set; }
    public DateTimeOffset? LastContactedAt { get; set; }
    public bool? AllowClientCodeSandbox { get; set; }
    public string? CircleId { get; set; }
    public bool AllowWindowsFolderGateway { get; set; }
    public bool AllowConsole { get; set; }
    public bool AllowConnectedEngineering { get; set; }
}

[Neuron("devices.link")]
internal sealed partial class DeviceLinkNeuron(
    IServiceProvider services,
    MachineId thisMachine,
    DeviceCredentials credentials,
    CloudClient cloud,
    ILogger<DeviceLinkNeuron> logger) : Neuron<DeviceLinkRecord>, IDeviceLink
{
    public async Task<LinkStatus> Join(Uri server, Code code)
    {
        if (!server.IsAbsoluteUri
            || (server.Scheme != Uri.UriSchemeHttps && !(server.Scheme == Uri.UriSchemeHttp && server.IsLoopback)))
        {
            throw new ArgumentException("Server URL must be an absolute https:// URI (or loopback http://).", nameof(server));
        }

        await RequireOwnerAsPersonAsync();
        var deviceName = DefaultDeviceName();
        var enrollment = DeviceKeyEnrollment.Create(code, thisMachine.Value, deviceName);
        var enrolled = await cloud.EnrollAsync(server, enrollment.Request, enrollment.Pkcs8);
        return await FinalizeJoinAsync(server, deviceName, enrollment.Thumbprint, enrolled.Circle?.Id).ConfigureAwait(true);
    }

    public async Task<LinkStatus> Status()
    {
        if (State.State is LinkState.NotJoined or LinkState.Revoked) { return ToStatus(State); }
        if (await credentials.Read() is null) { return await HandleMissingSecretsStatusAsync().ConfigureAwait(true); }

        try
        {
            var remote = await cloud.StatusAsync();
            if (remote.Revoked) { return await MarkRevokedAsync().ConfigureAwait(true); }
            var connected = WithState(LinkState.Connected, Context.Time.GetUtcNow(), remote.CircleId);
            await Store(connected);
            return ToStatus(connected);
        }
        catch (DeviceLinkRevokedException error) { logger.LogInformation(error, "Device link was revoked by the cloud."); return await MarkRevokedAsync().ConfigureAwait(true); }
        catch (HttpRequestException error) { logger.LogWarning(error, "Device link status check failed; marking offline."); return await MarkOfflineAsync().ConfigureAwait(true); }
        catch (TaskCanceledException error) { logger.LogWarning(error, "Device link status check timed out; marking offline."); return await MarkOfflineAsync().ConfigureAwait(true); }
    }

    private async Task<LinkStatus> HandleMissingSecretsStatusAsync()
    {
        if (credentials.IsRevoked)
        {
            var revoked = WithState(LinkState.Revoked, State.LastContactedAt);
            await Store(revoked);
            await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
            return ToStatus(revoked);
        }

        var reset = new DeviceLinkRecord
        {
            State = LinkState.NotJoined,
            Server = null,
            DeviceName = string.IsNullOrEmpty(State.DeviceName) ? DefaultDeviceName() : State.DeviceName,
            JoinedAt = null,
            LastContactedAt = State.LastContactedAt,
            AllowClientCodeSandbox = State.AllowClientCodeSandbox,
        };
        await Store(reset);
        await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
        return ToStatus(reset);
    }

    private async Task<LinkStatus> MarkRevokedAsync()
    {
        await credentials.Revoke();
        var revoked = WithState(LinkState.Revoked, State.LastContactedAt);
        await Store(revoked);
        await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
        return ToStatus(revoked);
    }

    private async Task<LinkStatus> MarkOfflineAsync()
    {
        var offline = WithState(LinkState.Offline, State.LastContactedAt);
        await Store(offline);
        await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
        return ToStatus(offline);
    }

    public Task<LinkStatus> SetAllowClientCodeSandbox(bool allow)
        => UpdateConsentAsync(allow, null, null, null);

    public Task<LinkStatus> SetAllowWindowsFolderGateway(bool allow)
        => UpdateConsentAsync(null, allow, null, null);

    public Task<LinkStatus> SetAllowConsole(bool allow)
        => UpdateConsentAsync(null, null, allow, null);

    public Task<LinkStatus> SetAllowConnectedEngineering(bool allow)
        => UpdateConsentAsync(null, null, null, allow);

    public async Task Leave()
    {
        await RequireOwnerAsPersonAsync();
        await NotifyCloudLeaveBestEffortAsync().ConfigureAwait(true);
        await credentials.Delete();
        await MarkComputeOfflineBestEffortAsync().ConfigureAwait(true);
        await Store(new DeviceLinkRecord
        {
            State = LinkState.NotJoined,
            Server = null,
            DeviceName = string.IsNullOrEmpty(State.DeviceName) ? DefaultDeviceName() : State.DeviceName,
            JoinedAt = null,
            LastContactedAt = null,
            AllowClientCodeSandbox = State.AllowClientCodeSandbox,
            CircleId = null,
            AllowWindowsFolderGateway = State.AllowWindowsFolderGateway,
            AllowConsole = State.AllowConsole,
            AllowConnectedEngineering = State.AllowConnectedEngineering,
        });
        services.GetService<DeviceWorker>()?.NotifyLinkChanged();
    }

    private async Task NotifyCloudLeaveBestEffortAsync()
    {
        if (await credentials.Read() is null) { return; }
        try { await cloud.LeaveAsync(); }
        catch (DeviceLinkRevokedException error) { logger.LogInformation(error, "Device link was already revoked when leaving."); }
        catch (HttpRequestException error) { logger.LogWarning(error, "Could not reach cloud while leaving; clearing local credentials."); }
        catch (TaskCanceledException error) { logger.LogWarning(error, "Timed out notifying cloud while leaving; clearing local credentials."); }
    }

    private Task RequireOwnerAsPersonAsync()
    {
        var caller = Context.Caller;
        if (caller is not { Actor: Actor.Person { Account.Length: > 0 } } || caller.Brain != Id.Brain || !caller.IsOwnerPresent)
        {
            throw new UnauthorizedAccessException("Only the brain's owner, acting as a person, may manage the device link.");
        }

        return Task.CompletedTask;
    }

    private Task RequireOwnerOrSettingsAsync()
    {
        var caller = Context.Caller;
        if (caller is not { Actor: Actor.Person } || caller.Brain != Id.Brain || !caller.IsOwnerPresent)
        {
            throw new UnauthorizedAccessException("Only the brain's owner (or Settings acting for the owner) may change Connected Client Compute consent.");
        }

        return Task.CompletedTask;
    }
}

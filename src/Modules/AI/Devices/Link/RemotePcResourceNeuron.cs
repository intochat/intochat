using System.Text.Json;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Devices.Link;

[GenerateSerializer, Alias("devices.pc-resource.pending-console-plan")]
internal sealed record PendingConsolePlan(
    [property: Id(0)] string PlanId,
    [property: Id(1)] string MachineId,
    [property: Id(2)] string Command,
    [property: Id(3)] string? RootLabel,
    [property: Id(4)] bool Consumed,
    [property: Id(5)] DateTimeOffset CreatedAtUtc);

[GenerateSerializer, Alias("devices.pc-resource.state")]
internal sealed record RemotePcResourceState([property: Id(0)] PendingConsolePlan[] PendingPlans)
{
    public RemotePcResourceState() : this([]) { }
}

[Neuron("devices.pc-resource")]
internal sealed partial class RemotePcResourceNeuron(IServiceProvider services) : Neuron<RemotePcResourceState>, IRemotePcResource
{
    private const int MaxStoredPlans = 64;

    private IConnectedComputeRouter Router => services.GetRequiredService<IConnectedComputeRouter>();
    private IConfirmationRequests Confirmations() => Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain));

    public async Task<ConnectedPcResourceNode[]> ListConnectedPcsAsync(CancellationToken cancellationToken = default)
    {
        var nodes = await Router.ListNodesAsync(Id.Brain, cancellationToken).ConfigureAwait(true);
        return
        [
            .. nodes.Select(static n => new ConnectedPcResourceNode(
                n.MachineId,
                n.DeviceName,
                n.Status == ComputeNodeStatus.Online,
                n.IsEligibleForWindowsFolderGateway,
                n.IsEligibleForConsole,
                n.IsEligibleForSovereignCompute,
                n.ConsentedFolderLabels ?? [])),
        ];
    }

    public async Task<ConnectedResourceEntry[]> ListFolderAsync(string rootLabel, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default)
        => (await DispatchFolderAsync("list", new FolderResourcePayload(RootLabel: rootLabel, RelativePath: relativePath), machineId, cancellationToken).ConfigureAwait(true)).Entries ?? [];

    public async Task<string> ReadFileTextAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default)
        => (await DispatchFolderAsync("read-text", new FolderResourcePayload(RootLabel: rootLabel, RelativePath: relativePath), machineId, cancellationToken).ConfigureAwait(true)).TextContent ?? string.Empty;

    public async Task WriteFileTextAsync(string rootLabel, string relativePath, string content, string? machineId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        _ = await DispatchFolderAsync("write-text", new FolderResourcePayload(RootLabel: rootLabel, RelativePath: relativePath, Content: content), machineId, cancellationToken).ConfigureAwait(true);
    }

    public async Task<ConnectedResourceEntry[]> SearchFolderAsync(string rootLabel, string pattern, string relativePath = "", string? machineId = null, CancellationToken cancellationToken = default)
        => (await DispatchFolderAsync("search", new FolderResourcePayload(RootLabel: rootLabel, RelativePath: relativePath, SearchPattern: pattern), machineId, cancellationToken).ConfigureAwait(true)).Entries ?? [];

    public async Task<ConnectedResourceEntry?> StatPathAsync(string rootLabel, string relativePath, string? machineId = null, CancellationToken cancellationToken = default)
    {
        var result = await DispatchFolderAsync("stat", new FolderResourcePayload(RootLabel: rootLabel, RelativePath: relativePath), machineId, cancellationToken).ConfigureAwait(true);
        return result.Exists == true ? result.Entries?.FirstOrDefault() : null;
    }

    private async Task<FolderResourceResult> DispatchFolderAsync(
        string operation,
        FolderResourcePayload payload,
        string? machineId,
        CancellationToken ct)
    {
        var response = await Router.TryExecuteAsync(
            ComputeLanes.Folders,
            Id.Brain,
            new PcResourceRequest(NewJobId(), Id.Brain.Value, ClientComputeConsentPolicy.WindowsFolderGatewayCapability, operation, JsonSerializer.Serialize(payload, DeviceWireJson.Default.FolderResourcePayload)),
            preferredMachineId: machineId,
            ct: ct).ConfigureAwait(true);

        if (response is null) { throw new InvalidOperationException("No online connected PC with consented folder access (IWindowsFolderGateway) is available."); }
        if (!response.Ok || !string.IsNullOrWhiteSpace(response.Error)) { throw new UnauthorizedAccessException(response.Error ?? "Connected PC refused the folder operation."); }
        return string.IsNullOrWhiteSpace(response.ResultJson)
            ? new FolderResourceResult()
            : JsonSerializer.Deserialize(response.ResultJson, DeviceWireJson.Default.FolderResourceResult) ?? new FolderResourceResult();
    }

    public async Task<ActiveWindowCaptureResult> CaptureActiveWindowAsync(
        bool includeImage = true,
        bool ownerConsented = false,
        string? machineId = null,
        CancellationToken cancellationToken = default)
    {
        if (!ownerConsented)
        {
            return new ActiveWindowCaptureResult(Allowed: false, RefusalReason: "Active window vision capture requires explicit owner consent (enable in Settings > Devices or click 'Look at Screen').");
        }

        var nodes = await Router.ListNodesAsync(Id.Brain, cancellationToken).ConfigureAwait(true);
        var target = nodes.FirstOrDefault(n => string.IsNullOrWhiteSpace(machineId) || string.Equals(n.MachineId, machineId.Trim(), StringComparison.Ordinal));
        if (target is null)
        {
            return new ActiveWindowCaptureResult(Allowed: false, RefusalReason: "No online paired PC is currently available for active-window vision capture.");
        }

        return new ActiveWindowCaptureResult(true, $"{target.MachineId} — Active Window", "intochat-desktop", includeImage ? string.Empty : null, target.ConsentedFolderLabels?.FirstOrDefault());
    }

    private static string BuildApprovalSubject(string machineId, string command, string? rootLabel)
        => string.IsNullOrWhiteSpace(rootLabel) ? $"{machineId}:{command}" : $"{machineId}:{rootLabel}:{command}";

    private static string NewJobId() => "res-" + Guid.NewGuid().ToString("N")[..12];
}

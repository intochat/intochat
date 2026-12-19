using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxBackendRouter(IServiceProvider services)
{
    private readonly DevBoxOrchestratedRouter _orchestrated = new(services);

    public async Task<DevBoxPlacement> ResolveInitialPlacementAsync(BrainId brainId, DevBoxSpec? spec, CancellationToken ct)
    {
        var workspaceRoot = string.IsNullOrWhiteSpace(spec?.WorkspaceRoot) ? null : spec.WorkspaceRoot.Trim();
        var envEndpoint = Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_AGENT_URL")?.Trim();
        if (TryResolvePreferredPlacement(spec, workspaceRoot, envEndpoint, out var preferredImmediate)) { return preferredImmediate; }
        if (spec?.PreferredPlacement == DevBoxPlacementKind.PairedPc || !string.IsNullOrWhiteSpace(spec?.PreferredMachineId))
        {
            return await ResolvePairedPcPlacementAsync(brainId, spec?.PreferredMachineId?.Trim(), workspaceRoot, ct).ConfigureAwait(false);
        }
        return await ResolveAutoPlacementAsync(brainId, spec, workspaceRoot, envEndpoint, ct).ConfigureAwait(false);
    }

    private static bool TryResolvePreferredPlacement(DevBoxSpec? spec, string? workspaceRoot, string? envEndpoint, out DevBoxPlacement placement)
    {
        var preferred = spec?.PreferredPlacement;
        var containerEndpoint = spec?.ContainerEndpoint?.Trim();
        if (preferred == DevBoxPlacementKind.CloudContainer || !string.IsNullOrWhiteSpace(containerEndpoint))
        {
            placement = new DevBoxPlacement(DevBoxPlacementKind.CloudContainer, Endpoint: ValidateAgentEndpoint(containerEndpoint ?? envEndpoint), WorkspaceRoot: workspaceRoot);
            return true;
        }
        if (preferred == DevBoxPlacementKind.OrchestratedSlot)
        {
            placement = new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
            return true;
        }
        if (preferred == DevBoxPlacementKind.LocalDirect)
        {
            placement = new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: workspaceRoot);
            return true;
        }
        placement = default!;
        return false;
    }

    private async Task<DevBoxPlacement> ResolvePairedPcPlacementAsync(BrainId brainId, string? preferredMachine, string? workspaceRoot, CancellationToken ct)
    {
        var router = services.GetService<IConnectedComputeRouter>()
            ?? throw new InvalidOperationException("Connected compute router is not available for PairedPc DevBox placement.");
        var nodes = await router.ListNodesAsync(brainId, ct).ConfigureAwait(false);
        var target = nodes.FirstOrDefault(n => n.IsEligibleForConnectedEngineering && (string.IsNullOrWhiteSpace(preferredMachine) || string.Equals(n.MachineId, preferredMachine, StringComparison.Ordinal)))
            ?? throw new InvalidOperationException("No eligible online Paired PC is available for DevBox placement.");
        return new DevBoxPlacement(DevBoxPlacementKind.PairedPc, MachineId: target.MachineId, WorkspaceRoot: workspaceRoot);
    }

    private async Task<DevBoxPlacement> ResolveAutoPlacementAsync(
        BrainId brainId, DevBoxSpec? spec, string? workspaceRoot, string? envEndpoint, CancellationToken ct)
    {
        if (services.GetService<IConnectedComputeRouter>() is { } autoRouter)
        {
            var eligible = (await autoRouter.ListNodesAsync(brainId, ct).ConfigureAwait(false)).FirstOrDefault(static n => n.IsEligibleForConnectedEngineering);
            if (eligible is not null) { return new DevBoxPlacement(DevBoxPlacementKind.PairedPc, MachineId: eligible.MachineId, WorkspaceRoot: workspaceRoot); }
        }
        if (!string.IsNullOrWhiteSpace(envEndpoint))
        {
            return new DevBoxPlacement(DevBoxPlacementKind.CloudContainer, Endpoint: ValidateAgentEndpoint(envEndpoint), WorkspaceRoot: workspaceRoot);
        }
        return await ResolveConfiguredPoolOrLocalAsync(spec, workspaceRoot, ct).ConfigureAwait(false);
    }

    private async Task<DevBoxPlacement> ResolveConfiguredPoolOrLocalAsync(DevBoxSpec? spec, string? workspaceRoot, CancellationToken ct)
    {
        var config = services.GetService<IConfiguration>();
        var configured = (config?["IntoChatOS:DevContainers:DefaultPlacement"] ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_PLACEMENT"))?.Trim();
        if (!string.Equals(configured, nameof(DevBoxPlacementKind.LocalDirect), StringComparison.OrdinalIgnoreCase)
            && services.GetService<ICompartmentSlotPool>() is { } slotPool)
        {
            if (string.Equals(configured, nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase))
            {
                return new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
            }
            try
            {
                if ((await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false)).Connected)
                {
                    return new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                services.GetService<ILogger<DevBoxBackendRouter>>()?.LogDebug(ex, "OrchestratedSlot pool probe failed; falling back to LocalDirect.");
            }
        }
        return new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: workspaceRoot);
    }

    public async Task<bool> IsPlacementReachableAsync(BrainId brainId, DevBoxPlacement placement, CancellationToken ct)
        => placement.Kind switch
        {
            DevBoxPlacementKind.LocalDirect => true,
            DevBoxPlacementKind.PairedPc => await IsPairedPcReachableAsync(brainId, placement, ct).ConfigureAwait(false),
            DevBoxPlacementKind.CloudContainer => await IsCloudContainerReachableAsync(placement, ct).ConfigureAwait(false),
            DevBoxPlacementKind.OrchestratedSlot => services.GetService<ICompartmentSlotPool>() is { } pool && (await pool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false)).Connected,
            _ => false,
        };

    private async Task<bool> IsPairedPcReachableAsync(BrainId brainId, DevBoxPlacement placement, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(placement.MachineId) || services.GetService<IConnectedComputeRouter>() is not { } router) { return false; }
        var nodes = await router.ListNodesAsync(brainId, ct).ConfigureAwait(false);
        return nodes.Any(n => string.Equals(n.MachineId, placement.MachineId, StringComparison.Ordinal) && n.IsEligibleForConnectedEngineering);
    }

    private async Task<bool> IsCloudContainerReachableAsync(DevBoxPlacement placement, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(placement.Endpoint) || !Uri.TryCreate(placement.Endpoint, UriKind.Absolute, out var baseUri) || services.GetService<IEgress>() is not { } egress) { return false; }
        using var client = egress.Client("devbox.agent");
        using var resp = await client.GetAsync(new Uri(baseUri, "/health"), ct).ConfigureAwait(false);
        return resp.IsSuccessStatusCode;
    }

    public Task<DevBoxAgentResponse> DispatchAsync(BrainId brainId, DevBoxPlacement placement, DevBoxAgentRequest request, CancellationToken ct)
    {
        var bound = request with { BrainId = brainId.Value, WorkspaceRoot = string.IsNullOrWhiteSpace(request.WorkspaceRoot) ? placement.WorkspaceRoot : request.WorkspaceRoot };
        return placement.Kind switch
        {
            DevBoxPlacementKind.LocalDirect => services.GetRequiredService<ILocalDevBoxExecutor>().ExecuteAsync(bound, ct),
            DevBoxPlacementKind.PairedPc => DispatchPairedPcAsync(brainId, placement, bound, ct),
            DevBoxPlacementKind.CloudContainer => DispatchCloudContainerAsync(placement, bound, ct),
            DevBoxPlacementKind.OrchestratedSlot => _orchestrated.DispatchAsync(brainId, placement, bound, ct),
            _ => Task.FromResult(new DevBoxAgentResponse(Ok: false, Error: "DevBox placement is unassigned.")),
        };
    }

    private async Task<DevBoxAgentResponse> DispatchPairedPcAsync(BrainId brainId, DevBoxPlacement placement, DevBoxAgentRequest bound, CancellationToken ct)
    {
        var router = services.GetService<IConnectedComputeRouter>() ?? throw new InvalidOperationException("Connected compute router is not available.");
        var resp = await router.TryExecuteAsync(DevBoxComputeLanes.DevBox, brainId, bound, preferredMachineId: placement.MachineId, ct).ConfigureAwait(false);
        return resp ?? new DevBoxAgentResponse(Ok: false, Error: $"Sticky PairedPc '{placement.MachineId}' is offline or unreachable.");
    }

    private async Task<DevBoxAgentResponse> DispatchCloudContainerAsync(DevBoxPlacement placement, DevBoxAgentRequest bound, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(placement.Endpoint) || !Uri.TryCreate(placement.Endpoint, UriKind.Absolute, out var baseUri))
        {
            return new DevBoxAgentResponse(Ok: false, Error: "CloudContainer DevBox placement has no valid endpoint URL.");
        }
        var egress = services.GetRequiredService<IEgress>();
        using var client = egress.Client("devbox.agent");
        using var reqMsg = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "/devbox/v1/execute")) { Content = JsonContent.Create(bound, DevBoxWireJson.Default.DevBoxAgentRequest) };
        var config = services.GetService<IConfiguration>();
        var token = config?["INTOCHAT_DEVBOX_AGENT_TOKEN"] ?? config?["DEVBOX_AGENT_TOKEN"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_AGENT_TOKEN") ?? Environment.GetEnvironmentVariable("DEVBOX_AGENT_TOKEN");
        if (!string.IsNullOrWhiteSpace(token)) { reqMsg.Headers.TryAddWithoutValidation("X-DevBox-Token", token); }
        using var httpResp = await client.SendAsync(reqMsg, ct).ConfigureAwait(false);
        if (!httpResp.IsSuccessStatusCode) { return new DevBoxAgentResponse(Ok: false, Error: $"DevBox container returned HTTP {(int)httpResp.StatusCode}."); }
        var body = await httpResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(body, DevBoxWireJson.Default.DevBoxAgentResponse) ?? new DevBoxAgentResponse(Ok: false, Error: "DevBox container returned an empty response.");
    }

    private static string ValidateAgentEndpoint(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.ToString().TrimEnd('/')
            : throw new InvalidOperationException("CloudContainer DevBox placement requires an absolute http(s) ContainerEndpoint.");
}

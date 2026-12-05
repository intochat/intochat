using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxBackendRouter(IServiceProvider services)
{
    public async Task<DevBoxPlacement> ResolveInitialPlacementAsync(BrainId brainId, DevBoxSpec? spec, CancellationToken ct)
    {
        var preferred = spec?.PreferredPlacement;
        var preferredMachine = spec?.PreferredMachineId?.Trim();
        var containerEndpoint = spec?.ContainerEndpoint?.Trim();
        var workspaceRoot = string.IsNullOrWhiteSpace(spec?.WorkspaceRoot) ? null : spec.WorkspaceRoot.Trim();
        var envEndpoint = Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_AGENT_URL")?.Trim();

        if (preferred == DevBoxPlacementKind.PairedPc || !string.IsNullOrWhiteSpace(preferredMachine))
        {
            var router = services.GetService<IConnectedComputeRouter>()
                ?? throw new InvalidOperationException("Connected compute router is not available for PairedPc DevBox placement.");
            var nodes = await router.ListNodesAsync(brainId, ct).ConfigureAwait(false);
            var target = nodes.FirstOrDefault(n =>
                n.IsEligibleForConnectedEngineering
                && (string.IsNullOrWhiteSpace(preferredMachine) || string.Equals(n.MachineId, preferredMachine, StringComparison.Ordinal)));

            if (target is null)
            {
                throw new InvalidOperationException("No eligible online Paired PC is available for DevBox placement.");
            }

            return new DevBoxPlacement(DevBoxPlacementKind.PairedPc, MachineId: target.MachineId, WorkspaceRoot: workspaceRoot);
        }

        if (preferred == DevBoxPlacementKind.CloudContainer || !string.IsNullOrWhiteSpace(containerEndpoint))
        {
            var resolvedUrl = ValidateAgentEndpoint(containerEndpoint ?? envEndpoint);
            return new DevBoxPlacement(DevBoxPlacementKind.CloudContainer, Endpoint: resolvedUrl, WorkspaceRoot: workspaceRoot);
        }

        if (preferred == DevBoxPlacementKind.LocalDirect)
        {
            return new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: workspaceRoot);
        }

        // Auto-select once on first activation (sticky thereafter): PairedPc if online & eligible, else CloudContainer if configured, else LocalDirect.
        if (services.GetService<IConnectedComputeRouter>() is { } autoRouter)
        {
            var nodes = await autoRouter.ListNodesAsync(brainId, ct).ConfigureAwait(false);
            var eligible = nodes.FirstOrDefault(static n => n.IsEligibleForConnectedEngineering);
            if (eligible is not null)
            {
                return new DevBoxPlacement(DevBoxPlacementKind.PairedPc, MachineId: eligible.MachineId, WorkspaceRoot: workspaceRoot);
            }
        }

        if (!string.IsNullOrWhiteSpace(envEndpoint))
        {
            return new DevBoxPlacement(DevBoxPlacementKind.CloudContainer, Endpoint: ValidateAgentEndpoint(envEndpoint), WorkspaceRoot: workspaceRoot);
        }

        return new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: workspaceRoot);
    }

    public async Task<bool> IsPlacementReachableAsync(BrainId brainId, DevBoxPlacement placement, CancellationToken ct)
    {
        switch (placement.Kind)
        {
            case DevBoxPlacementKind.LocalDirect:
                return true;

            case DevBoxPlacementKind.PairedPc:
                if (string.IsNullOrWhiteSpace(placement.MachineId) || services.GetService<IConnectedComputeRouter>() is not { } router)
                {
                    return false;
                }

                var nodes = await router.ListNodesAsync(brainId, ct).ConfigureAwait(false);
                return nodes.Any(n => string.Equals(n.MachineId, placement.MachineId, StringComparison.Ordinal) && n.IsEligibleForConnectedEngineering);

            case DevBoxPlacementKind.CloudContainer:
                if (string.IsNullOrWhiteSpace(placement.Endpoint) || !Uri.TryCreate(placement.Endpoint, UriKind.Absolute, out var baseUri))
                {
                    return false;
                }

                var healthEgress = services.GetService<IEgress>();
                if (healthEgress is null)
                {
                    return false;
                }

                using (var client = healthEgress.Client("devbox.agent"))
                using (var resp = await client.GetAsync(new Uri(baseUri, "/health"), ct).ConfigureAwait(false))
                {
                    return resp.IsSuccessStatusCode;
                }

            default:
                return false;
        }
    }

    public async Task<DevBoxAgentResponse> DispatchAsync(
        BrainId brainId,
        DevBoxPlacement placement,
        DevBoxAgentRequest request,
        CancellationToken ct)
    {
        var boundRequest = request with
        {
            BrainId = brainId.Value,
            WorkspaceRoot = string.IsNullOrWhiteSpace(request.WorkspaceRoot) ? placement.WorkspaceRoot : request.WorkspaceRoot,
        };

        switch (placement.Kind)
        {
            case DevBoxPlacementKind.LocalDirect:
                var localExecutor = services.GetRequiredService<ILocalDevBoxExecutor>();
                return await localExecutor.ExecuteAsync(boundRequest, ct).ConfigureAwait(false);

            case DevBoxPlacementKind.PairedPc:
                var router = services.GetService<IConnectedComputeRouter>()
                    ?? throw new InvalidOperationException("Connected compute router is not available.");
                var tunnelResp = await router.TryExecuteAsync(
                    DevBoxComputeLanes.DevBox,
                    brainId,
                    boundRequest,
                    preferredMachineId: placement.MachineId,
                    ct).ConfigureAwait(false);
                return tunnelResp ?? new DevBoxAgentResponse(
                    Ok: false,
                    Error: $"Sticky PairedPc '{placement.MachineId}' is offline or unreachable.");

            case DevBoxPlacementKind.CloudContainer:
                if (string.IsNullOrWhiteSpace(placement.Endpoint) || !Uri.TryCreate(placement.Endpoint, UriKind.Absolute, out var baseUri))
                {
                    return new DevBoxAgentResponse(Ok: false, Error: "CloudContainer DevBox placement has no valid endpoint URL.");
                }

                var egress = services.GetRequiredService<IEgress>();
                var executeUri = new Uri(baseUri, "/devbox/v1/execute");
                using (var client = egress.Client("devbox.agent"))
                using (var reqMsg = new HttpRequestMessage(HttpMethod.Post, executeUri)
                {
                    Content = JsonContent.Create(boundRequest, DevBoxWireJson.Default.DevBoxAgentRequest),
                })
                {
                    var config = services.GetService<IConfiguration>();
                    var token = config?["INTOCHAT_DEVBOX_AGENT_TOKEN"]
                        ?? config?["DEVBOX_AGENT_TOKEN"]
                        ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_AGENT_TOKEN")
                        ?? Environment.GetEnvironmentVariable("DEVBOX_AGENT_TOKEN");
                    if (!string.IsNullOrWhiteSpace(token))
                    {
                        reqMsg.Headers.TryAddWithoutValidation("X-DevBox-Token", token);
                    }

                    using var httpResp = await client.SendAsync(reqMsg, ct).ConfigureAwait(false);
                    if (!httpResp.IsSuccessStatusCode)
                    {
                        return new DevBoxAgentResponse(
                            Ok: false,
                            Error: $"DevBox container returned HTTP {(int)httpResp.StatusCode}.");
                    }

                    var body = await httpResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    return JsonSerializer.Deserialize(body, DevBoxWireJson.Default.DevBoxAgentResponse)
                        ?? new DevBoxAgentResponse(Ok: false, Error: "DevBox container returned an empty response.");
                }

            default:
                return new DevBoxAgentResponse(Ok: false, Error: "DevBox placement is unassigned.");
        }
    }

    private static string ValidateAgentEndpoint(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)
            || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("CloudContainer DevBox placement requires an absolute http(s) ContainerEndpoint.");
        }

        return uri.ToString().TrimEnd('/');
    }
}

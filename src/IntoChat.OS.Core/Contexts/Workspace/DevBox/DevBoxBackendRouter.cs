using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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

        if (preferred == DevBoxPlacementKind.OrchestratedSlot)
        {
            return new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
        }

        if (preferred == DevBoxPlacementKind.LocalDirect)
        {
            return new DevBoxPlacement(DevBoxPlacementKind.LocalDirect, WorkspaceRoot: workspaceRoot);
        }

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

        var config = services.GetService<IConfiguration>();
        var configuredPlacement = (config?["IntoChatOS:DevContainers:DefaultPlacement"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_PLACEMENT"))?.Trim();
        if (!string.Equals(configuredPlacement, nameof(DevBoxPlacementKind.LocalDirect), StringComparison.OrdinalIgnoreCase)
            && services.GetService<ICompartmentSlotPool>() is { } slotPool)
        {
            if (string.Equals(configuredPlacement, nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase))
            {
                return new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
            }

            try
            {
                var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false);
                if (snapshot.Connected)
                {
                    return new DevBoxPlacement(DevBoxPlacementKind.OrchestratedSlot, WorkspaceRoot: workspaceRoot ?? spec?.RepoSlugOrUrl);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var logger = (ILogger?)services.GetService<ILogger<DevBoxBackendRouter>>() ?? NullLogger.Instance;
                logger.LogDebug(ex, "OrchestratedSlot compartment pool probe failed; falling back to LocalDirect placement.");
            }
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

            case DevBoxPlacementKind.OrchestratedSlot:
                var pool = services.GetService<ICompartmentSlotPool>();
                if (pool is null)
                {
                    return false;
                }

                var snapshot = await pool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false);
                return snapshot.Connected;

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

            case DevBoxPlacementKind.OrchestratedSlot:
                return await DispatchOrchestratedSlotAsync(brainId, placement, boundRequest, ct).ConfigureAwait(false);

            default:
                return new DevBoxAgentResponse(Ok: false, Error: "DevBox placement is unassigned.");
        }
    }

    private async Task<DevBoxAgentResponse> DispatchOrchestratedSlotAsync(
        BrainId brainId,
        DevBoxPlacement placement,
        DevBoxAgentRequest request,
        CancellationToken ct)
    {
        var pool = services.GetService<ICompartmentSlotPool>();
        if (pool is null)
        {
            return new DevBoxAgentResponse(Ok: false, Error: "OrchestratedSlot compartment pool (ICompartmentSlotPool) is not registered.");
        }

        var slotOps = services.GetService<IOrchestratorSlotOperations>();
        var proxyBridge = services.GetService<SlotProxyAuthBridge>();
        var idleTracker = services.GetService<OrchestratedSlotIdleTracker>()
            ?? new OrchestratedSlotIdleTracker(pool, services.GetService<IConfiguration>(), proxyBridge: proxyBridge);

        var holder = FormatBrainHolder(brainId);
        var scopeKey = string.IsNullOrWhiteSpace(request.WorktreeId) ? request.DevBoxKey : request.WorktreeId.Trim();
        var project = !string.IsNullOrWhiteSpace(request.RepoSlugOrUrl)
            ? request.RepoSlugOrUrl.Trim()
            : !string.IsNullOrWhiteSpace(request.WorkspaceRoot)
                ? request.WorkspaceRoot.Trim()
                : DevContainerSlotPoolClient.DefaultWorkspacePath;

        if (string.Equals(request.Operation, "hibernate", StringComparison.OrdinalIgnoreCase))
        {
            var explicitId = !string.IsNullOrWhiteSpace(request.WorktreeId) ? request.WorktreeId.Trim() : placement.MachineId;
            var parked = await idleTracker.ParkSlotAsync(holder, scopeKey, explicitId, ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(
                Ok: true,
                ExecutedByMachineId: parked?.SlotId ?? explicitId,
                WorkspaceRoot: parked?.WorkspacePath ?? placement.WorkspaceRoot ?? DevContainerSlotPoolClient.DefaultWorkspacePath);
        }

        if (string.Equals(request.Operation, "read-file", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(request.WorktreeId))
        {
            if (string.IsNullOrWhiteSpace(request.RelativePath))
            {
                return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for read-file.");
            }

            var content = await pool.ReadReadOnlyMainFileAsync(project, request.RelativePath, ct: ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(
                Ok: true,
                ExecutedByMachineId: "@main",
                WorkspaceRoot: DevContainerSlotPoolClient.DefaultWorkspacePath,
                Content: content);
        }

        if (string.Equals(request.Operation, "list-files", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(request.WorktreeId)
            && slotOps is not null)
        {
            var listResp = await slotOps.SlotFsAsync(
                new OrchestratorSlotFsRequest("list", "@main", Project: project, Subdir: request.RelativeDir),
                ct).ConfigureAwait(false);
            return new DevBoxAgentResponse(
                Ok: true,
                ExecutedByMachineId: "@main",
                WorkspaceRoot: DevContainerSlotPoolClient.DefaultWorkspacePath,
                Files: listResp.Matches ?? []);
        }

        if (string.Equals(request.Operation, "fork-worktree", StringComparison.OrdinalIgnoreCase))
        {
            var forked = await pool.AcquireAsync(holder, project, request.Branch, extraAllowedHosts: null, ct).ConfigureAwait(false);
            if (proxyBridge is not null)
            {
                _ = await proxyBridge.PrepareSlotOnAcquireAsync(forked.SlotId, project, ct).ConfigureAwait(false);
            }
            return new DevBoxAgentResponse(
                Ok: true,
                ExecutedByMachineId: forked.SlotId,
                WorkspaceRoot: forked.WorkspacePath,
                CreatedWorktree: new WorktreeLease(
                    WorktreeId: forked.SlotId,
                    BranchName: request.Branch ?? "HEAD",
                    BaseRef: request.BaseRef ?? "main",
                    BaseSha: string.Empty,
                    RelativePath: forked.WorkspacePath,
                    CreatedAt: forked.AcquiredAt));
        }

        var slot = await idleTracker.EnsureActiveSlotAsync(
            holder,
            scopeKey,
            project,
            branchName: request.Branch,
            explicitSlotId: !string.IsNullOrWhiteSpace(request.WorktreeId) ? request.WorktreeId.Trim() : placement.MachineId,
            ct).ConfigureAwait(false);

        switch (request.Operation.ToLowerInvariant())
        {
            case "ensure-ready":
            case "status":
                return new DevBoxAgentResponse(
                    Ok: true,
                    ExecutedByMachineId: slot.SlotId,
                    WorkspaceRoot: slot.WorkspacePath,
                    ActiveBranch: request.Branch);

            case "read-file":
                {
                    if (string.IsNullOrWhiteSpace(request.RelativePath))
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for read-file.");
                    }

                    if (slotOps is not null)
                    {
                        var fsRead = await slotOps.SlotFsAsync(
                            new OrchestratorSlotFsRequest("read", slot.SlotId, Path: request.RelativePath),
                            ct).ConfigureAwait(false);
                        return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Content: fsRead.Content ?? string.Empty);
                    }

                    var catRes = await pool.ExecAsync(holder, slot.SlotId, ["cat", request.RelativePath], slot.WorkspacePath, ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(Ok: catRes.Ok, Error: catRes.Ok ? null : catRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Content: catRes.Stdout);
                }

            case "write-file":
                {
                    if (string.IsNullOrWhiteSpace(request.RelativePath))
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: "RelativePath is required for write-file.");
                    }

                    if (slotOps is not null)
                    {
                        _ = await slotOps.SlotFsAsync(
                            new OrchestratorSlotFsRequest("write", slot.SlotId, Path: request.RelativePath, Content: request.Content ?? string.Empty),
                            ct).ConfigureAwait(false);
                        return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
                    }

                    var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(request.Content ?? string.Empty));
                    var writeRes = await pool.ExecAsync(
                        holder,
                        slot.SlotId,
                        ["sh", "-c", $"mkdir -p \"$(dirname \"$1\")\" && printf '%s' \"$2\" | base64 -d > \"$1\"", "sh", request.RelativePath, encoded],
                        slot.WorkspacePath,
                        ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(Ok: writeRes.Ok, Error: writeRes.Ok ? null : writeRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
                }

            case "list-files":
                {
                    if (slotOps is not null)
                    {
                        var fsList = await slotOps.SlotFsAsync(
                            new OrchestratorSlotFsRequest("list", slot.SlotId, Subdir: request.RelativeDir),
                            ct).ConfigureAwait(false);
                        return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Files: fsList.Matches ?? []);
                    }

                    var dir = string.IsNullOrWhiteSpace(request.RelativeDir) ? "." : request.RelativeDir;
                    var findRes = await pool.ExecAsync(holder, slot.SlotId, ["find", dir, "-maxdepth", "4", "-type", "f"], slot.WorkspacePath, ct).ConfigureAwait(false);
                    var files = findRes.Ok
                        ? findRes.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        : [];
                    return new DevBoxAgentResponse(Ok: findRes.Ok, Error: findRes.Ok ? null : findRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Files: files);
                }

            case "exec":
                {
                    if (string.IsNullOrWhiteSpace(request.Executable))
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: "Executable is required for exec.");
                    }

                    var cmd = new List<string>(1 + (request.Args?.Length ?? 0)) { request.Executable };
                    if (request.Args is { Length: > 0 })
                    {
                        cmd.AddRange(request.Args);
                    }

                    var cwd = string.IsNullOrWhiteSpace(request.WorkingSubdir)
                        ? slot.WorkspacePath
                        : $"{slot.WorkspacePath.TrimEnd('/')}/{request.WorkingSubdir.TrimStart('/')}";
                    var execRes = await pool.ExecAsync(holder, slot.SlotId, cmd, cwd, ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(
                        Ok: execRes.Ok,
                        Error: execRes.Ok ? null : execRes.Stderr,
                        ExecutedByMachineId: slot.SlotId,
                        WorkspaceRoot: slot.WorkspacePath,
                        CommandResult: new DevBoxCommandResult(execRes.ExitCode, execRes.Stdout, execRes.Stderr, 0));
                }

            case "git-clone":
                {
                    if (string.IsNullOrWhiteSpace(request.RepoSlugOrUrl))
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: "RepoSlugOrUrl is required for git-clone.");
                    }

                    var cloneCmd = new List<string> { "git", "clone" };
                    if (!string.IsNullOrWhiteSpace(request.Branch))
                    {
                        cloneCmd.Add("-b");
                        cloneCmd.Add(request.Branch);
                    }

                    cloneCmd.Add(request.RepoSlugOrUrl);
                    cloneCmd.Add(".");
                    var res = await pool.ExecAsync(holder, slot.SlotId, cloneCmd, slot.WorkspacePath, ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(Ok: res.Ok, Error: res.Ok ? null : res.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, ActiveBranch: request.Branch);
                }

            case "git-diff":
                {
                    var res = await pool.ExecAsync(holder, slot.SlotId, ["git", "diff"], slot.WorkspacePath, ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(Ok: res.Ok, Error: res.Ok ? null : res.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, Diff: res.Stdout);
                }

            case "git-commit":
                {
                    var addRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "add", "-A"], slot.WorkspacePath, ct).ConfigureAwait(false);
                    if (!addRes.Ok)
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: addRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
                    }

                    var commitRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "commit", "-m", request.CommitMessage ?? "chore: slot commit"], slot.WorkspacePath, ct).ConfigureAwait(false);
                    if (!commitRes.Ok)
                    {
                        return new DevBoxAgentResponse(Ok: false, Error: commitRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
                    }

                    var shaRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "rev-parse", "HEAD"], slot.WorkspacePath, ct).ConfigureAwait(false);
                    var sha = shaRes.Stdout.Trim();
                    return new DevBoxAgentResponse(Ok: true, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath, CommitSha: sha, HeadSha: sha);
                }

            case "git-push":
                {
                    var branch = request.Branch ?? "HEAD";
                    var pushRes = await pool.ExecAsync(holder, slot.SlotId, ["git", "push", "origin", branch], slot.WorkspacePath, ct).ConfigureAwait(false);
                    return new DevBoxAgentResponse(Ok: pushRes.Ok, Error: pushRes.Ok ? null : pushRes.Stderr, ExecutedByMachineId: slot.SlotId, WorkspaceRoot: slot.WorkspacePath);
                }

            default:
                return new DevBoxAgentResponse(
                    Ok: false,
                    Error: $"Operation '{request.Operation}' is not supported on OrchestratedSlot placement.");
        }
    }

    private static string FormatBrainHolder(BrainId brainId)
        => brainId.Value.StartsWith("brain/", StringComparison.Ordinal)
            ? brainId.Value
            : $"brain/{brainId.Value}";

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

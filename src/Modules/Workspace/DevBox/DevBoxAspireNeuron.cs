using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("devbox.aspire.state")]
internal sealed record DevBoxAspireNeuronState
{
    [Id(0)] public bool Running { get; init; }
    [Id(1)] public string? AppHostPath { get; init; }
    [Id(2)] public string[] KnownResourceStates { get; init; } = [];
    [Id(3)] public string[] SeenErrorSpanIds { get; init; } = [];
    [Id(4)] public DateTimeOffset UpdatedAt { get; init; }
}

[Neuron("devbox.aspire")]
internal sealed class DevBoxAspireNeuron(DevBoxBackendRouter router) : Neuron<DevBoxAspireNeuronState>, IAspireHost
{
    public async Task<DevBoxAspireStatus> Start(string? appHostRelativePath = null, string[]? extraArgs = null, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.start", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, RelativePath: appHostRelativePath, ExtraArgs: extraArgs),
            ct).ConfigureAwait(true);
        var status = resp.AspireStatus ?? new DevBoxAspireStatus(resp.Ok, appHostRelativePath, null, null, [], 0, resp.Error, Context.Time.GetUtcNow());
        var tracesResp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.traces", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, Limit: 100, ErrorsOnly: true),
            ct).ConfigureAwait(true);
        await PersistAndEmitTelemetryAsync(devBoxKey, worktreeId, status, tracesResp.AspireSpans ?? []).ConfigureAwait(true);
        return status;
    }

    public async Task<DevBoxAspireStatus> Stop(CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.stop", WorktreeId: worktreeId, WorkspaceRoot: info.Placement.WorkspaceRoot),
            ct).ConfigureAwait(true);
        var status = resp.AspireStatus ?? new DevBoxAspireStatus(false, State.AppHostPath, null, null, [], 0, null, Context.Time.GetUtcNow());
        var tracesResp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.traces", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, Limit: 100, ErrorsOnly: true),
            ct).ConfigureAwait(true);
        await PersistAndEmitTelemetryAsync(devBoxKey, worktreeId, status, tracesResp.AspireSpans ?? []).ConfigureAwait(true);
        return status;
    }

    [ReadOnlyCall]
    public async Task<DevBoxAspireResource[]> Resources(CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.resources", WorktreeId: worktreeId, WorkspaceRoot: info.Placement.WorkspaceRoot),
            ct).ConfigureAwait(true);
        return resp.AspireResources ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxAspireSpan[]> Traces(int limit = 100, bool errorsOnly = false, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.traces", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, Limit: limit, ErrorsOnly: errorsOnly),
            ct).ConfigureAwait(true);
        return resp.AspireSpans ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxAspireLogLine[]> Logs(string? resource = null, int tail = 200, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "aspire.logs", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, ResourceName: resource, Limit: tail),
            ct).ConfigureAwait(true);
        return resp.AspireLogs ?? [];
    }

    private async Task PersistAndEmitTelemetryAsync(string devBoxKey, string? worktreeId, DevBoxAspireStatus status, DevBoxAspireSpan[] errorSpans)
    {
        var now = Context.Time.GetUtcNow();
        var prior = (State.KnownResourceStates ?? []).ToHashSet(StringComparer.Ordinal);
        var priorSpans = (State.SeenErrorSpanIds ?? []).ToHashSet(StringComparer.Ordinal);
        var currentEntries = new List<string>(status.Resources.Length);
        var signals = new List<Signal> { new AspireHostLifecycleChanged(devBoxKey, worktreeId, status.Running, status.AppHostPath ?? State.AppHostPath, status.LastError, now) };
        foreach (var r in status.Resources)
        {
            var token = $"{r.Name}={r.State}";
            currentEntries.Add(token);
            if (!prior.Contains(token)) { signals.Add(new AspireResourceStateChanged(devBoxKey, worktreeId, r.Name, r.State, r.Endpoints.FirstOrDefault(), now)); }
        }
        foreach (var span in errorSpans)
        {
            if (span.IsError && priorSpans.Add(span.SpanId)) { signals.Add(new AspireSpanErrored(devBoxKey, worktreeId, span.TraceId, span.SpanId, span.ServiceName, span.Name, span.HttpStatusCode, span.StatusMessage, now)); }
        }
        var next = State with
        {
            Running = status.Running,
            AppHostPath = status.AppHostPath ?? State.AppHostPath,
            KnownResourceStates = [.. currentEntries],
            SeenErrorSpanIds = priorSpans.Count > 200 ? [.. priorSpans.Skip(priorSpans.Count - 200)] : [.. priorSpans],
            UpdatedAt = now,
        };
        if (signals.Count > 0) { await Save(next, signals).ConfigureAwait(true); }
        else { await Store(next).ConfigureAwait(true); }
    }

    private async Task<(string DevBoxKey, string? WorktreeId, DevBoxInfo Info)> ResolveParentAsync(CancellationToken ct)
    {
        var (devBoxKey, worktreeId) = DevBoxKeyCodec.ParseSubTwinKey(Id.Key);
        var info = await Brain.DevBox(devBoxKey).Status(ct).ConfigureAwait(true);
        await Check("devbox.aspire", new DevBoxReadyRule(info.Placement, info.Lifecycle)).ConfigureAwait(true);
        return (devBoxKey, worktreeId, info);
    }

    private async Task<DevBoxAgentResponse> DispatchOrThrowAsync(DevBoxPlacement placement, DevBoxAgentRequest req, CancellationToken ct)
    {
        var resp = await router.DispatchAsync(Id.Brain, placement, req, ct).ConfigureAwait(true);
        return resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? $"DevBox Aspire operation '{req.Operation}' failed.");
    }

    private static string NewJobId() => "dbxa-" + Guid.NewGuid().ToString("N")[..12];
}

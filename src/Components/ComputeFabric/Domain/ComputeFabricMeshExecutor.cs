using System.Runtime.CompilerServices;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.ComputeFabric.Domain;

public sealed class MonthlyComputeBudgetExceededException(long spentMicros, long monthlyBudgetMicros)
    : InvalidOperationException($"Paid Tier-2 Confidential Cloud budget exceeded (${spentMicros / 1_000_000.0:F2} / ${monthlyBudgetMicros / 1_000_000.0:F2}); Tier-0 local GPU and Tier-1 Sovereign PAIR/Mesh GPUs remain available at $0.")
{
    public long SpentMicros { get; } = spentMicros;
    public long MonthlyBudgetMicros { get; } = monthlyBudgetMicros;
}

public sealed class ComputeFabricMeshExecutor(
    LocalPriorityScheduler scheduler,
    ThermalBatteryGate thermalGate,
    IComputeBackend localGpuBackend,
    Func<GpuSharePolicy>? policyProvider = null) : IMeshComputeExecutor, IStreamingMeshComputeExecutor
{
    public const int MaxAllowedMeshTokens = 4096;

    private readonly LocalPriorityScheduler _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
    private readonly ThermalBatteryGate _thermalGate = thermalGate ?? throw new ArgumentNullException(nameof(thermalGate));
    private readonly IComputeBackend _localGpu = localGpuBackend ?? throw new ArgumentNullException(nameof(localGpuBackend));
    private readonly Func<GpuSharePolicy> _policyProvider = policyProvider ?? (() => scheduler.ActivePolicy);

    public async Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInboundRequest(request);
        EnsureCanAdmitOrThrow();

        var work = BuildWorkItem(request, request.Scope);
        var result = await _localGpu.ExecuteAsync(work, ct).ConfigureAwait(false);
        return new MeshComputeResponse(
            RequestId: request.RequestId,
            OutputText: result.OutputText,
            Embeddings: result.Embeddings,
            TokensUsed: result.PromptTokens + result.CompletionTokens,
            PromptTokens: result.PromptTokens,
            CompletionTokens: result.CompletionTokens);
    }

    public async IAsyncEnumerable<MeshComputeStreamDelta> StreamAsync(
        MeshComputeRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInboundRequest(request);
        if (!CanAdmitStream())
        {
            yield return new MeshComputeStreamDelta(request.RequestId, null, Done: true, PreemptedByOwner: true);
            yield break;
        }

        var (completionTokens, preempted) = (0, false);
        await using var enumerator = _localGpu.StreamTextAsync(BuildWorkItem(request, MeshScopes.ComputeLlm), ct).GetAsyncEnumerator(ct);
        while (true)
        {
            var (hasNext, chunk, wasPreempted) = await TryReadNextDeltaAsync(enumerator, ct).ConfigureAwait(false);
            if (wasPreempted) { preempted = true; break; }
            if (!hasNext) { break; }
            if (!string.IsNullOrEmpty(chunk)) { completionTokens++; yield return new MeshComputeStreamDelta(request.RequestId, chunk, Done: false); }
        }

        yield return new MeshComputeStreamDelta(request.RequestId, null, Done: true, CompletionTokens: completionTokens, PreemptedByOwner: preempted);
    }

    private void EnsureCanAdmitOrThrow()
    {
        var policy = _policyProvider();
        _scheduler.ActivePolicy = policy;
        if (_scheduler.IsOwnerVoiceCallActive && policy.PauseDuringOwnerVoiceCall)
        {
            throw new ComputePreemptedException("Paused during active owner Ino live voice call.");
        }

        if (!_thermalGate.CanAdmit(ComputePriority.ExternalMeshGrant, policy, out _, out var reason))
        {
            throw new ComputePreemptedException(reason ?? "Host GPU thermal/battery policy refused Mesh compute.");
        }
    }

    private bool CanAdmitStream()
    {
        var policy = _policyProvider();
        _scheduler.ActivePolicy = policy;
        return !(_scheduler.IsOwnerVoiceCallActive && policy.PauseDuringOwnerVoiceCall)
            && _thermalGate.CanAdmit(ComputePriority.ExternalMeshGrant, policy, out _, out _);
    }

    private static ComputeWorkItem BuildWorkItem(MeshComputeRequest request, string scope)
        => new(
            RequestId: request.RequestId,
            Priority: ComputePriority.ExternalMeshGrant,
            Scope: scope,
            ModelId: request.ModelHint,
            Inputs: request.Inputs,
            MaxTokens: Math.Clamp(request.MaxTokens, 1, MaxAllowedMeshTokens));

    private static async ValueTask<(bool HasNext, string? Chunk, bool Preempted)> TryReadNextDeltaAsync(
        IAsyncEnumerator<string> enumerator,
        CancellationToken ct)
    {
        try
        {
            if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                return (false, null, false);
            }

            return (true, enumerator.Current, false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, null, true);
        }
    }

    private static void ValidateInboundRequest(MeshComputeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.RequestId))
        {
            throw new ArgumentException("MeshComputeRequest.RequestId is required.", nameof(request));
        }

        if (request.Scope is not (MeshScopes.ComputeLlm or MeshScopes.ComputeEmbed))
        {
            throw new ArgumentException($"Unsupported Mesh compute scope '{request.Scope}'.", nameof(request));
        }

        if (request.Inputs is null || request.Inputs.Length == 0 || request.Inputs.Length > 128)
        {
            throw new ArgumentException("MeshComputeRequest.Inputs must contain between 1 and 128 items.", nameof(request));
        }
    }
}

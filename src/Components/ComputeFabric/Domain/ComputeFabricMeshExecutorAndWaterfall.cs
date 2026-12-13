using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain;

public sealed class MonthlyComputeBudgetExceededException(long spentMicros, long monthlyBudgetMicros)
    : InvalidOperationException($"Paid Tier-2 Confidential Cloud budget exceeded (${spentMicros / 1_000_000.0:F2} / ${monthlyBudgetMicros / 1_000_000.0:F2}); Tier-0 local GPU and Tier-1 Sovereign PAIR/Mesh GPUs remain available at $0.")
{
    public long SpentMicros { get; } = spentMicros;
    public long MonthlyBudgetMicros { get; } = monthlyBudgetMicros;
}

/// <summary>
/// Inbound <c>:7443 /mesh/v1/compute/execute</c> and <c>POST /mesh/v1/compute/stream</c> executor:
/// <list type="bullet">
/// <item>Enforces <see cref="GpuSharePolicy.AllowMeshFriendLending"/>, <see cref="ThermalBatteryGate"/>, bounded <c>MaxTokens &lt;= 4096</c>, and <see cref="LocalPriorityScheduler"/> (<c>P3 ExternalMeshGrant</c>).</item>
/// <item>Executes pure stateless inference inside <see cref="JailedLocalGpuBackend"/> (<c>intochat-gpu-ns</c>) with ZERO access to any local brain's <c>RelateDB</c>, vault secrets, tools, or <c>NeuronSurface</c>.</item>
/// <item>Emits <c>{ "done": true, "preemptedByOwner": true }</c> cleanly when the host owner starts an Ino live voice call mid-stream.</item>
/// </list>
/// </summary>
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

        var work = new ComputeWorkItem(
            RequestId: request.RequestId,
            Priority: ComputePriority.ExternalMeshGrant,
            Scope: request.Scope,
            ModelId: request.ModelHint,
            Inputs: request.Inputs,
            MaxTokens: Math.Clamp(request.MaxTokens, 1, MaxAllowedMeshTokens));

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
        MeshComputeRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInboundRequest(request);

        var policy = _policyProvider();
        _scheduler.ActivePolicy = policy;
        if ((_scheduler.IsOwnerVoiceCallActive && policy.PauseDuringOwnerVoiceCall)
            || !_thermalGate.CanAdmit(ComputePriority.ExternalMeshGrant, policy, out _, out _))
        {
            yield return new MeshComputeStreamDelta(request.RequestId, null, Done: true, PreemptedByOwner: true);
            yield break;
        }

        var work = new ComputeWorkItem(
            RequestId: request.RequestId,
            Priority: ComputePriority.ExternalMeshGrant,
            Scope: MeshScopes.ComputeLlm,
            ModelId: request.ModelHint,
            Inputs: request.Inputs,
            MaxTokens: Math.Clamp(request.MaxTokens, 1, MaxAllowedMeshTokens));

        var completionTokens = 0;
        var preempted = false;

        await using var enumerator = _localGpu.StreamTextAsync(work, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            string? chunk;
            try
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }

                chunk = enumerator.Current;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                preempted = true;
                break;
            }

            if (!string.IsNullOrEmpty(chunk))
            {
                completionTokens++;
                yield return new MeshComputeStreamDelta(request.RequestId, chunk, Done: false);
            }
        }

        yield return new MeshComputeStreamDelta(
            RequestId: request.RequestId,
            TextDelta: null,
            Done: true,
            CompletionTokens: completionTokens,
            PreemptedByOwner: preempted);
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

/// <summary>
/// Unified 3-Tier Sovereign Compute Waterfall implementing <see cref="IDeviceChatRoute"/>:
/// <list type="number">
/// <item><b>Tier 0 ($0, 0ms network)</b>: Local Jailed GPU / On-Device NPU (<see cref="JailedLocalGpuBackend"/>).</item>
/// <item><b>Tier 1 ($0, WireGuard P2P)</b>: Personal NVIDIA PAIR Cluster (<c>wg-personal0</c>) &amp; granted <c>:7443</c> Sovereign Mesh peers.</item>
/// <item><b>Tier 2 (Metered)</b>: Attested Confidential Cloud Enclave / Optional Cloud Relay (<see cref="CloudRelayBackend"/>), subject to <see cref="ComputeState.BudgetExceeded"/> while Tier 0 &amp; Tier 1 remain 100% uncapped at $0!</item>
/// </list>
/// </summary>
public sealed class ComputeWaterfallRouter : IDeviceChatRoute
{
    public const string PairDeviceAlias = "nvidia-pair";
    public const string MeshDeviceAlias = "sovereign-mesh";
    public const string ConfidentialEnclaveAlias = "confidential-tee";

    private readonly IComputeBackend? _tier0LocalGpu;
    private readonly IComputeBackend? _tier1PersonalPair;
    private readonly IComputeBackend? _tier1SovereignMesh;
    private readonly IComputeBackend? _tier2ConfidentialEnclave;
    private readonly IDeviceChatRoute? _tier2CloudRelayRoute;
    private readonly Func<BrainId, CancellationToken, ValueTask<ComputeState?>>? _budgetReader;

    public ComputeWaterfallRouter(
        IComputeBackend? tier0LocalGpu = null,
        IComputeBackend? tier1PersonalPair = null,
        IComputeBackend? tier1SovereignMesh = null,
        IDeviceChatRoute? tier2CloudRelayRoute = null,
        Func<BrainId, CancellationToken, ValueTask<ComputeState?>>? budgetReader = null,
        IComputeBackend? tier2ConfidentialEnclave = null)
    {
        _tier0LocalGpu = tier0LocalGpu;
        _tier1PersonalPair = tier1PersonalPair;
        _tier1SovereignMesh = tier1SovereignMesh;
        _tier2ConfidentialEnclave = tier2ConfidentialEnclave;
        _tier2CloudRelayRoute = tier2CloudRelayRoute;
        _budgetReader = budgetReader;
    }

    public async Task<ModelCard[]> Models(BrainId owner, CancellationToken ct = default)
    {
        var cards = new List<ModelCard>();

        if (_tier1PersonalPair is not null)
        {
            var pairHealth = await _tier1PersonalPair.ProbeAsync(ct).ConfigureAwait(false);
            if (pairHealth.Reachable)
            {
                foreach (var modelId in pairHealth.AvailableModels)
                {
                    var id = new DeviceModelRef(PairDeviceAlias, new ModelId(modelId)).ToModelId();
                    if (DeviceModelRef.TryParse(id, out _))
                    {
                        cards.Add(new ModelCard(id, AiProvider.Device, "nvidia-pair", $"PAIR · {modelId}", Where.Device, Abilities.Text, Tier.Balanced));
                    }
                }
            }
        }

        if (_tier1SovereignMesh is not null)
        {
            var meshHealth = await _tier1SovereignMesh.ProbeAsync(ct).ConfigureAwait(false);
            if (meshHealth.Reachable)
            {
                var models = meshHealth.AvailableModels.Length > 0 ? meshHealth.AvailableModels : ["default"];
                foreach (var modelId in models)
                {
                    var id = new DeviceModelRef(MeshDeviceAlias, new ModelId(modelId)).ToModelId();
                    if (DeviceModelRef.TryParse(id, out _))
                    {
                        cards.Add(new ModelCard(id, AiProvider.Device, "sovereign-mesh", $"Mesh · {modelId}", Where.Device, Abilities.Text, Tier.Balanced));
                    }
                }
            }
        }

        if (_tier2CloudRelayRoute is not null && !await IsPaidTier2BudgetExceededAsync(owner, ct).ConfigureAwait(false))
        {
            var relayCards = await _tier2CloudRelayRoute.Models(owner, ct).ConfigureAwait(false);
            cards.AddRange(relayCards);
        }

        return [.. cards];
    }

    public async Task<IChatClient?> Chat(BrainId owner, DeviceModelRef model, CancellationToken ct = default)
    {
        if (string.Equals(model.Device, PairDeviceAlias, StringComparison.OrdinalIgnoreCase) && _tier1PersonalPair is not null)
        {
            return new WaterfallChatClient(owner, model.Model.Value, [_tier1PersonalPair], fallbackConfidentialEnclave: null, fallbackCloudRoute: null, modelRef: model, budgetCheck: null);
        }

        if (string.Equals(model.Device, MeshDeviceAlias, StringComparison.OrdinalIgnoreCase) && _tier1SovereignMesh is not null)
        {
            return new WaterfallChatClient(owner, model.Model.Value, [_tier1SovereignMesh], fallbackConfidentialEnclave: null, fallbackCloudRoute: null, modelRef: model, budgetCheck: null);
        }

        if (string.Equals(model.Device, ConfidentialEnclaveAlias, StringComparison.OrdinalIgnoreCase) && _tier2ConfidentialEnclave is not null)
        {
            if (await IsPaidTier2BudgetExceededAsync(owner, ct).ConfigureAwait(false))
            {
                var state = await _budgetReader!(owner, ct).ConfigureAwait(false);
                throw new MonthlyComputeBudgetExceededException(state!.SpentMicros, state.MonthlyBudgetMicros);
            }

            return new WaterfallChatClient(owner, model.Model.Value, [], fallbackConfidentialEnclave: _tier2ConfidentialEnclave, fallbackCloudRoute: null, modelRef: model, budgetCheck: _budgetReader);
        }

        if (_tier2CloudRelayRoute is not null)
        {
            if (await IsPaidTier2BudgetExceededAsync(owner, ct).ConfigureAwait(false))
            {
                var state = await _budgetReader!(owner, ct).ConfigureAwait(false);
                throw new MonthlyComputeBudgetExceededException(state!.SpentMicros, state.MonthlyBudgetMicros);
            }

            return await _tier2CloudRelayRoute.Chat(owner, model, ct).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Executes a full step-0 waterfall turn across Tier 0 (Local GPU) -&gt; Tier 1 (Personal PAIR / Sovereign Mesh) -&gt; Tier 2 (Metered Cloud),
    /// enforcing <see cref="MonthlyComputeBudgetExceededException"/> ONLY on Tier 2 while keeping Tier 0 &amp; Tier 1 100% free ($0)!
    /// </summary>
    public IChatClient CreateUnifiedWaterfallClient(BrainId owner, string modelId)
    {
        var freeTiers = new List<IComputeBackend>(3);
        if (_tier0LocalGpu is not null) { freeTiers.Add(_tier0LocalGpu); }
        if (_tier1PersonalPair is not null) { freeTiers.Add(_tier1PersonalPair); }
        if (_tier1SovereignMesh is not null) { freeTiers.Add(_tier1SovereignMesh); }

        return new WaterfallChatClient(
            owner,
            modelId,
            freeTiers,
            _tier2ConfidentialEnclave,
            _tier2CloudRelayRoute,
            new DeviceModelRef("cloud", new ModelId(modelId)),
            _budgetReader);
    }

    private async ValueTask<bool> IsPaidTier2BudgetExceededAsync(BrainId owner, CancellationToken ct)
    {
        if (_budgetReader is null)
        {
            return false;
        }

        var state = await _budgetReader(owner, ct).ConfigureAwait(false);
        return state is { BudgetExceeded: true };
    }

    private sealed class WaterfallChatClient(
        BrainId owner,
        string modelId,
        IReadOnlyList<IComputeBackend> freeSovereignTiers,
        IComputeBackend? fallbackConfidentialEnclave,
        IDeviceChatRoute? fallbackCloudRoute,
        DeviceModelRef modelRef,
        Func<BrainId, CancellationToken, ValueTask<ComputeState?>>? budgetCheck) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                updates.Add(update);
            }

            var resp = updates.ToChatResponse();
            resp.ModelId ??= modelId;
            return resp;
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(messages);
            var inputs = messages
                .Select(static m => m.Text)
                .Where(static t => !string.IsNullOrEmpty(t))
                .Select(static t => t!)
                .ToArray();
            if (inputs.Length == 0)
            {
                inputs = [string.Empty];
            }

            var work = new ComputeWorkItem(
                RequestId: Guid.NewGuid().ToString("N"),
                Priority: ComputePriority.OwnerInteractiveVoice,
                Scope: MeshScopes.ComputeLlm,
                ModelId: options?.ModelId ?? modelId,
                Inputs: inputs,
                MaxTokens: options?.MaxOutputTokens ?? 1024,
                Temperature: options?.Temperature);

            Exception? lastFreeTierError = null;

            // Step-0 failover across free $0 Sovereign tiers (Tier 0 Local -> Tier 1 Personal PAIR -> Tier 1 Sovereign Mesh)
            foreach (var backend in freeSovereignTiers)
            {
                var emittedFirstDelta = false;
                var streamCompleted = false;
                await using var enumerator = backend.StreamTextAsync(work, cancellationToken).GetAsyncEnumerator(cancellationToken);
                while (true)
                {
                    string? delta;
                    try
                    {
                        if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                        {
                            streamCompleted = emittedFirstDelta;
                            break;
                        }

                        delta = enumerator.Current;
                    }
                    catch (Exception ex) when (!emittedFirstDelta && !cancellationToken.IsCancellationRequested
                        && ex is DeviceUnavailableException or HttpRequestException or ComputePreemptedException or OperationCanceledException)
                    {
                        // Never fail over mid-sentence once emittedFirstDelta == true!
                        lastFreeTierError = ex;
                        break;
                    }

                    if (!string.IsNullOrEmpty(delta))
                    {
                        emittedFirstDelta = true;
                        yield return new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = work.ModelId };
                    }
                }

                if (streamCompleted)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, string.Empty)
                    {
                        FinishReason = ChatFinishReason.Stop,
                        ModelId = work.ModelId,
                    };
                    yield break;
                }

                if (emittedFirstDelta)
                {
                    yield break;
                }
            }

            // Tier 2 (Metered Cloud): enforce MonthlyBudgetMicros spend cap strictly here!
            if (budgetCheck is not null)
            {
                var computeState = await budgetCheck(owner, cancellationToken).ConfigureAwait(false);
                if (computeState is { BudgetExceeded: true })
                {
                    throw new MonthlyComputeBudgetExceededException(computeState.SpentMicros, computeState.MonthlyBudgetMicros);
                }
            }

            if (fallbackConfidentialEnclave is not null)
            {
                var emittedTeeDelta = false;
                await foreach (var teeDelta in fallbackConfidentialEnclave.StreamTextAsync(work, cancellationToken).ConfigureAwait(false))
                {
                    if (!string.IsNullOrEmpty(teeDelta))
                    {
                        emittedTeeDelta = true;
                        yield return new ChatResponseUpdate(ChatRole.Assistant, teeDelta) { ModelId = work.ModelId };
                    }
                }

                if (emittedTeeDelta)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, string.Empty)
                    {
                        FinishReason = ChatFinishReason.Stop,
                        ModelId = work.ModelId,
                    };
                    yield break;
                }
            }

            if (fallbackCloudRoute is not null)
            {
                using var cloudClient = await fallbackCloudRoute.Chat(owner, modelRef, cancellationToken).ConfigureAwait(false);
                if (cloudClient is not null)
                {
                    await foreach (var update in cloudClient.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
                    {
                        yield return update;
                    }

                    yield break;
                }
            }

            throw new DeviceUnavailableException(lastFreeTierError?.Message ?? "No Sovereign GPU or Cloud compute tier is reachable.");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

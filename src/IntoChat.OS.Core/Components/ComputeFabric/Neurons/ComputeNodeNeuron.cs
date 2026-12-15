using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Backends;

namespace IntoChat.ComputeFabric;

[ExportableState]
internal sealed record ComputeNodeState(
    GpuSharePolicy SharePolicy,
    PairedPersonalGpuNode[] PairNodes,
    long TotalLendedTokens)
{
    public ComputeNodeState()
        : this(new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: false), [], 0)
    {
    }
}

[Neuron(ComputeFabricModule.ManifestName)]
internal sealed class ComputeNodeNeuron(
    LocalPriorityScheduler? scheduler = null,
    ThermalBatteryGate? thermalGate = null,
    NvidiaPairClusterBackend? pairBackend = null,
    ConfidentialCloudEnclaveBackend? confidentialEnclaveBackend = null) : Neuron<ComputeNodeState>, IComputeNode
{
    private readonly LocalPriorityScheduler _scheduler = scheduler ?? new LocalPriorityScheduler();
    private readonly ThermalBatteryGate _thermalGate = thermalGate ?? new ThermalBatteryGate();

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _scheduler.ActivePolicy = State.SharePolicy;
        return Task.CompletedTask;
    }

    public Task<ComputeFabricSnapshot> Read()
    {
        _scheduler.ActivePolicy = State.SharePolicy;
        return Task.FromResult(BuildSnapshot(State));
    }

    public async Task<ComputeFabricSnapshot> UpdateSharePolicy(GpuSharePolicy policy)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(policy);

        var clamped = policy with
        {
            MinBatteryPercentOnUnplugged = Math.Clamp(policy.MinBatteryPercentOnUnplugged, 5, 100),
            MaxGpuTemperatureCelsius = Math.Clamp(policy.MaxGpuTemperatureCelsius, 50, 100),
            ReservedOwnerVramBytes = Math.Max(0L, policy.ReservedOwnerVramBytes),
        };

        var next = State with { SharePolicy = clamped };
        await Save(next, new ComputeSharePolicyUpdated(clamped));
        _scheduler.ActivePolicy = clamped;
        return BuildSnapshot(next);
    }

    public Task<NvidiaPairPinTicket> StartNvidiaPairPinPairing(string clusterLabel)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(clusterLabel);
        if (pairBackend is null)
        {
            throw new InvalidOperationException("NvidiaPairClusterBackend is not registered in this host.");
        }

        return Task.FromResult(pairBackend.BeginPinPairing(clusterLabel));
    }

    public async Task<ComputeFabricSnapshot> CompleteNvidiaPairPinPairing(
        string peerEndpoint,
        string sixDigitPin,
        string[]? advertisedModels = null)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerEndpoint);
        if (!Uri.TryCreate(peerEndpoint.Trim(), UriKind.Absolute, out var peerUri))
        {
            throw new ArgumentException("NVIDIA PAIR peerEndpoint must be an absolute URI.", nameof(peerEndpoint));
        }

        if (pairBackend is null)
        {
            throw new InvalidOperationException("NvidiaPairClusterBackend is not registered in this host.");
        }

        var pairedNode = pairBackend.VerifyAndConsumePinPairing(peerUri, sixDigitPin, advertisedModels);
        var nextNodes = State.PairNodes
            .Where(existing => !string.Equals(existing.WireGuardEndpoint, pairedNode.WireGuardEndpoint, StringComparison.OrdinalIgnoreCase))
            .Append(pairedNode)
            .ToArray();

        var next = State with { PairNodes = nextNodes };
        await Save(next, new NvidiaPairNodeAdded(pairedNode.NodeId, pairedNode.ClusterLabel, pairedNode.WireGuardEndpoint));
        return BuildSnapshot(next);
    }

    public async Task<ComputeFabricSnapshot> RemovePairedNode(string nodeId)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        var nextNodes = State.PairNodes
            .Where(existing => !string.Equals(existing.NodeId, nodeId, StringComparison.Ordinal))
            .ToArray();
        if (nextNodes.Length == State.PairNodes.Length)
        {
            return BuildSnapshot(State);
        }

        var next = State with { PairNodes = nextNodes };
        await Save(next, new NvidiaPairNodeRemoved(nodeId));
        return BuildSnapshot(next);
    }

    public async Task RecordLendedTokens(long tokens)
    {
        RequireOwnerOrModule();
        if (tokens <= 0)
        {
            return;
        }

        var next = State with { TotalLendedTokens = State.TotalLendedTokens + tokens };
        await Save(next, new ComputeTokensLended(tokens, next.TotalLendedTokens));
    }

    private ComputeFabricSnapshot BuildSnapshot(ComputeNodeState state)
    {
        var admitted = _thermalGate.CanAdmit(ComputePriority.ExternalMeshGrant, state.SharePolicy, out var telemetry, out var reason);
        var voiceActive = _scheduler.IsOwnerVoiceCallActive;
        if (voiceActive && state.SharePolicy.PauseDuringOwnerVoiceCall)
        {
            admitted = false;
            reason = "Paused during active owner Ino live voice call.";
        }

        return new ComputeFabricSnapshot(
            SharePolicy: state.SharePolicy,
            Telemetry: telemetry,
            PairNodes: state.PairNodes,
            OwnerVoiceCallActive: voiceActive,
            ExternalLendingAdmitted: admitted,
            LendingPauseReason: reason,
            TotalLendedTokens: state.TotalLendedTokens,
            LastVerifiedEnclaveReceipt: confidentialEnclaveBackend?.LastVerifiedReceipt);
    }

    private void RequireOwnerOrModule()
    {
        var caller = Context.Caller;
        if (caller is null)
        {
            throw new UnauthorizedAccessException("ComputeFabric mutations require an authenticated owner or module caller.");
        }

        if (caller.Actor is Actor.Kernel or Actor.Module { Id: ComputeFabricModule.ManifestName })
        {
            return;
        }

        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate GPU sharing policies or NVIDIA PAIR cluster trust.");
        }
    }
}

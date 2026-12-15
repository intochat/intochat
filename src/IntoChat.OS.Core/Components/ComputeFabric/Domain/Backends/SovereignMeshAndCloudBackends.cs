using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain.Backends;

/// <summary>
/// Outbound Tier-1/Tier-2 Sovereign Mesh peer compute backend over <c>:7443 /mesh/v1/compute/execute</c>
/// and <c>POST /mesh/v1/compute/stream</c> using pinned NIST P-256 mTLS + <see cref="PeerCapabilityGrant"/>.
/// </summary>
public sealed class SovereignMeshPeerBackend(
    MeshPeerClient peerClient,
    Func<CancellationToken, ValueTask<(Uri PeerEndpoint, PeerCapabilityGrant Grant)?>> resolveActivePeerGrant) : IComputeBackend
{
    private readonly MeshPeerClient _peerClient = peerClient ?? throw new ArgumentNullException(nameof(peerClient));
    private readonly Func<CancellationToken, ValueTask<(Uri PeerEndpoint, PeerCapabilityGrant Grant)?>> _resolveGrant =
        resolveActivePeerGrant ?? throw new ArgumentNullException(nameof(resolveActivePeerGrant));

    public ComputeBackendKind Kind => ComputeBackendKind.SovereignMeshPeer;

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        var target = await _resolveGrant(ct).ConfigureAwait(false);
        return target is { } t
            ? new ComputeBackendHealth(Kind, Reachable: true, t.PeerEndpoint.AbsoluteUri, [])
            : new ComputeBackendHealth(Kind, Reachable: false, "mesh://unconfigured", [], "No granted Mesh compute peer configured.");
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await _resolveGrant(ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("No granted Sovereign Mesh compute peer is available.");

        var request = new MeshComputeRequest(
            RequestId: item.RequestId,
            Scope: item.Scope,
            ModelHint: item.ModelId,
            Inputs: item.Inputs,
            MaxTokens: Math.Clamp(item.MaxTokens, 1, 4096));

        var reply = await _peerClient.ExecuteComputeAsync(target.PeerEndpoint, target.Grant, request, ct).ConfigureAwait(false);
        return new ComputeExecutionResult(
            RequestId: reply.RequestId,
            ExecutedBy: Kind,
            OutputText: reply.OutputText,
            Embeddings: reply.Embeddings,
            PromptTokens: 0,
            CompletionTokens: reply.TokensUsed);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var target = await _resolveGrant(ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("No granted Sovereign Mesh compute peer is available.");

        var request = new MeshComputeRequest(
            RequestId: item.RequestId,
            Scope: MeshScopes.ComputeLlm,
            ModelHint: item.ModelId,
            Inputs: item.Inputs,
            MaxTokens: Math.Clamp(item.MaxTokens, 1, 4096));

        await foreach (var delta in _peerClient.StreamComputeAsync(target.PeerEndpoint, target.Grant, request, ct).ConfigureAwait(false))
        {
            if (delta.PreemptedByOwner)
            {
                throw new DeviceUnavailableException("mesh-peer-preempted-by-owner");
            }

            if (!string.IsNullOrEmpty(delta.TextDelta))
            {
                yield return delta.TextDelta;
            }
        }
    }
}

/// <summary>
/// Optional cloud-relay device link backend wrapping <see cref="IDeviceChatRoute"/> (<c>RelayDeviceChatRoute</c>)
/// inside the single unified <c>ComputeFabric</c> waterfall ("New in, old out": zero competing split-brain routers).
/// </summary>
public sealed class CloudRelayBackend(IDeviceChatRoute innerCloudRelay, Func<BrainId?>? activeBrainResolver = null) : IComputeBackend
{
    private readonly IDeviceChatRoute _inner = innerCloudRelay ?? throw new ArgumentNullException(nameof(innerCloudRelay));

    public ComputeBackendKind Kind => ComputeBackendKind.CloudEnclave;

    public IDeviceChatRoute InnerRoute => _inner;

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        var brain = activeBrainResolver?.Invoke();
        if (brain is not { Value.Length: > 0 } owner)
        {
            return new ComputeBackendHealth(Kind, Reachable: false, "cloud-relay://unlinked", [], "No active brain scope.");
        }

        var cards = await _inner.Models(owner, ct).ConfigureAwait(false);
        return new ComputeBackendHealth(
            Kind,
            Reachable: cards.Length > 0,
            "cloud-relay://circle/v1",
            [.. cards.Select(static c => c.Id.Value)]);
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var brain = activeBrainResolver?.Invoke()
            ?? throw new DeviceUnavailableException("CloudRelayBackend requires an active BrainId.");

        if (!DeviceModelRef.TryParse(new ModelId(item.ModelId), out var modelRef))
        {
            var cards = await _inner.Models(brain, ct).ConfigureAwait(false);
            var first = cards.FirstOrDefault() ?? throw new DeviceUnavailableException("No cloud-linked device models online.");
            _ = DeviceModelRef.TryParse(first.Id, out modelRef);
        }

        using var chat = await _inner.Chat(brain, modelRef, ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("Cloud-linked device is offline.");
        var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
        var resp = await chat.GetResponseAsync(msgs, new ChatOptions { MaxOutputTokens = item.MaxTokens }, ct).ConfigureAwait(false);
        return new ComputeExecutionResult(
            item.RequestId,
            Kind,
            resp.Text ?? string.Empty,
            Embeddings: null,
            PromptTokens: (int)(resp.Usage?.InputTokenCount ?? 0),
            CompletionTokens: (int)(resp.Usage?.OutputTokenCount ?? 0));
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var brain = activeBrainResolver?.Invoke()
            ?? throw new DeviceUnavailableException("CloudRelayBackend requires an active BrainId.");

        if (!DeviceModelRef.TryParse(new ModelId(item.ModelId), out var modelRef))
        {
            var cards = await _inner.Models(brain, ct).ConfigureAwait(false);
            var first = cards.FirstOrDefault() ?? throw new DeviceUnavailableException("No cloud-linked device models online.");
            _ = DeviceModelRef.TryParse(first.Id, out modelRef);
        }

        using var chat = await _inner.Chat(brain, modelRef, ct).ConfigureAwait(false)
            ?? throw new DeviceUnavailableException("Cloud-linked device is offline.");
        var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
        await foreach (var update in chat.GetStreamingResponseAsync(msgs, new ChatOptions { MaxOutputTokens = item.MaxTokens }, ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return update.Text;
            }
        }
    }
}

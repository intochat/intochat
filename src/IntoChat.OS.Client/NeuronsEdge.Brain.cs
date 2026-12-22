using System.Runtime.CompilerServices;
using Grpc.Core;
using IntoChat.OS.Kernel.Platform.Proto;

namespace IntoChat.OS.Client;

public sealed partial class NeuronsEdge
{
    internal async ValueTask<IReadOnlyList<SynapseProto>> GetSynapsesAsync(CancellationToken ct = default)
    {
        var reply = await _client.GetSynapsesAsync(new BrainScopeRequest { BrainId = _brain }, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
        return reply.Synapses;
    }

    internal async ValueTask<SynapseProto> ConnectSynapseAsync(SynapseProto synapse, CancellationToken ct = default)
    {
        var request = new ConnectSynapseRequest { BrainId = _brain, Synapse = synapse };
        return await _client.ConnectSynapseAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
    }

    internal async ValueTask DisconnectSynapseAsync(string synapseId, CancellationToken ct = default)
    {
        var request = new DisconnectSynapseRequest { BrainId = _brain, SynapseId = synapseId };
        _ = await _client.DisconnectSynapseAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
    }

    internal async ValueTask<string> SendSignalAsync(string signalName, string payloadJson, CancellationToken ct = default)
    {
        var request = new SendSignalRequest { BrainId = _brain, SignalName = signalName, PayloadJson = payloadJson };
        var reply = await _client.SendSignalAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
        return reply.CauseId;
    }

    internal async ValueTask<BrainImpulseProto> AskSignalAsync(string requestSignalName, string requestPayloadJson, string expectedReplySignalName, CancellationToken ct = default)
    {
        var request = new AskSignalRequest
        {
            BrainId = _brain,
            RequestSignalName = requestSignalName,
            RequestPayloadJson = requestPayloadJson,
            ExpectedReplySignalName = expectedReplySignalName,
        };
        return await _client.AskSignalAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
    }

    internal async IAsyncEnumerable<BrainImpulseProto> PropagateSignalAsync(string signalName, string payloadJson, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var request = new SendSignalRequest { BrainId = _brain, SignalName = signalName, PayloadJson = payloadJson };
        using var call = _client.PropagateSignal(request, new CallOptions(_headers, cancellationToken: ct));
        while (await call.ResponseStream.MoveNext(ct).ConfigureAwait(false))
        {
            yield return call.ResponseStream.Current;
        }
    }

    internal async ValueTask LearnOutcomeAsync(string causeId, float valence, CancellationToken ct = default)
    {
        var request = new LearnOutcomeRequest { BrainId = _brain, CauseId = causeId, Valence = valence };
        _ = await _client.LearnOutcomeAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
    }
}

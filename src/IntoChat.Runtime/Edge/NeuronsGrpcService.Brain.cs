using System.Globalization;
using DigitalBrain;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using Grpc.Core;
using IntoChat.Access;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Kernel.Platform.Proto;
using IntoChat.Kernel.Sandbox;

namespace IntoChat.Kernel.Platform;

internal sealed partial class NeuronsGrpcService
{
    public override async Task<SynapsesReply> GetSynapses(BrainScopeRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        var synapses = await brain.GetSynapsesAsync(context.CancellationToken);
        var reply = new SynapsesReply();
        reply.Synapses.AddRange(synapses.Select(ToSynapseProto));
        return reply;
    }

    public override async Task<SynapseProto> ConnectSynapse(ConnectSynapseRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        if (request.Synapse is null)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "synapse is required."));
        }

        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        var synapse = FromSynapseProto(brain.Id, request.Synapse);
        await brain.ConnectAsync(synapse, context.CancellationToken);
        return ToSynapseProto(synapse);
    }

    public override async Task<DisconnectSynapseReply> DisconnectSynapse(DisconnectSynapseRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        await brain.DisconnectAsync(new SynapseId(request.SynapseId), context.CancellationToken);
        return new DisconnectSynapseReply { Disconnected = true };
    }

    public override async Task<SendSignalReply> SendSignal(SendSignalRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        if (!SandboxEdgeEndpoints.TryDecodeSignal(request.SignalName, request.PayloadJson, out var signal))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown signal '{request.SignalName}'."));
        }

        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        var cause = await brain.SendAsync(signal, context.CancellationToken);
        return new SendSignalReply { CauseId = cause.ToString() };
    }

    public override async Task<BrainImpulseProto> AskSignal(AskSignalRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        if (!SandboxEdgeEndpoints.TryDecodeSignal(request.RequestSignalName, request.RequestPayloadJson, out var signal))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown signal '{request.RequestSignalName}'."));
        }

        var replyType = SandboxEdgeEndpoints.ResolveSignalType(request.ExpectedReplySignalName)
            ?? throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown reply signal '{request.ExpectedReplySignalName}'."));
        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        await foreach (var impulse in brain.PropagateAsync(signal, context.CancellationToken).WithCancellation(context.CancellationToken))
        {
            if (replyType.IsInstanceOfType(impulse.Signal))
            {
                return ToImpulseProto(impulse);
            }
        }

        throw new RpcException(new Status(StatusCode.NotFound, $"No reply of type '{request.ExpectedReplySignalName}' was produced."));
    }

    public override async Task PropagateSignal(SendSignalRequest request, IServerStreamWriter<BrainImpulseProto> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        if (!SandboxEdgeEndpoints.TryDecodeSignal(request.SignalName, request.PayloadJson, out var signal))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown signal '{request.SignalName}'."));
        }

        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        await foreach (var impulse in brain.PropagateAsync(signal, context.CancellationToken).WithCancellation(context.CancellationToken))
        {
            await responseStream.WriteAsync(ToImpulseProto(impulse), context.CancellationToken);
        }
    }

    public override async Task<LearnOutcomeReply> LearnOutcome(LearnOutcomeRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<CallerAuthority>().Enter(caller);
        var brain = await OpenEngineBrainAsync(request.BrainId, context.CancellationToken);
        var cause = CauseId.Parse(request.CauseId, CultureInfo.InvariantCulture);
        await brain.LearnAsync(cause, new Outcome(request.Valence), context.CancellationToken);
        return new LearnOutcomeReply { Learned = true };
    }

    private async ValueTask<IBrain> OpenEngineBrainAsync(string brainId, CancellationToken ct)
    {
        var parsed = BrainEngineToolHelpers.ParseBrainId(brainId);
        var factory = services.GetRequiredService<OrleansBrainFactory>();
        if (services.GetService<IntoChat.Host.Runtime.DefaultBrainTopologyInitializer>() is { } initializer)
        {
            return await initializer.OpenAndWireOrleansBrainAsync(factory, parsed, ct);
        }

        return await factory.OpenBrainAsync(parsed, options: null, ct);
    }

    private static SynapseProto ToSynapseProto(ISynapse synapse)
    {
        var wire = SandboxEdgeEndpoints.ToSynapseWire(synapse);
        return new SynapseProto
        {
            Id = wire.Id,
            SourceType = wire.SourceType,
            SourceKey = wire.SourceKey ?? string.Empty,
            TargetType = wire.TargetType,
            TargetKey = wire.TargetKey ?? string.Empty,
            BaseWeight = wire.BaseWeight,
            PersonalDelta = wire.PersonalDelta,
            IsPlastic = wire.IsPlastic,
            SignalType = wire.SignalType ?? string.Empty,
            KnowledgeId = wire.KnowledgeId ?? string.Empty,
        };
    }

    private static WeightedSynapse FromSynapseProto(BrainId brainId, SynapseProto proto)
    {
        var source = BrainEngineToolHelpers.BuildTarget(brainId, proto.SourceType, string.IsNullOrWhiteSpace(proto.SourceKey) ? null : proto.SourceKey);
        var target = BrainEngineToolHelpers.BuildTarget(brainId, proto.TargetType, string.IsNullOrWhiteSpace(proto.TargetKey) ? null : proto.TargetKey);
        var signalType = string.IsNullOrWhiteSpace(proto.SignalType) ? null : proto.SignalType;
        var knowledge = string.IsNullOrWhiteSpace(proto.KnowledgeId) ? (KnowledgeId?)null : new KnowledgeId(proto.KnowledgeId);
        return new WeightedSynapse(new SynapseId(proto.Id), source, target, proto.BaseWeight, proto.PersonalDelta, proto.IsPlastic, signalType, knowledge);
    }

    private static BrainImpulseProto ToImpulseProto(Impulse<Signal> impulse)
    {
        var wire = SandboxEdgeEndpoints.ToImpulseWire(impulse);
        return new BrainImpulseProto
        {
            CauseId = wire.CauseId,
            SourceNeuronId = wire.SourceNeuronId ?? string.Empty,
            SignalName = wire.SignalName,
            PayloadJson = wire.PayloadJson,
        };
    }
}

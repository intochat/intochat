using System.Threading.Channels;
using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Identity;
using IntoChat.Kernel;
using IntoChat.Host.Http.Surface;
using Google.Protobuf;
using Grpc.Core;
using IntoChat.Kernel.Platform.Proto;
using CallRequest = IntoChat.Kernel.Platform.Proto.CallRequest;
using ProtoSignalEnvelope = IntoChat.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.Kernel.Platform;

internal sealed partial class NeuronsGrpcService(
    NeuronSurface surface,
    IBrainObserver kernel,
    ICallerAmbient ambient,
    ILogger<NeuronsGrpcService> logger,
    IServiceProvider services,
    TimeProvider? clock = null)
    : Proto.Neurons.NeuronsBase
{
    internal const int BufferedEnvelopes = 256;
    internal const int MaximumWatches = 64;
    private const int FollowPage = 256;
    private static readonly TimeSpan FollowIdle = TimeSpan.FromSeconds(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public override async Task<CallReply> Call(CallRequest request, ServerCallContext context)
    {
        await EnsurePublicContractAsync(request.Contract, context.CancellationToken);
        var arguments = request.Arguments.IsEmpty ? "{}" : request.Arguments.ToStringUtf8();
        var result = await surface.Call(request.Contract, request.Key, request.Method, arguments, context.CancellationToken);
        return new CallReply { Result = result is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty };
    }

    public override async Task<NeuronStateReply> ReadState(NeuronStateRequest request, ServerCallContext context)
    {
        await EnsurePublicContractAsync(request.Contract, context.CancellationToken);
        var id = await surface.PlainId(request.Contract, request.Key, context.CancellationToken);
        if (id is null) { return new NeuronStateReply { StateJson = ByteString.Empty }; }
        var state = await kernel.State(id.Value, context.CancellationToken).ConfigureAwait(false);
        return new NeuronStateReply { StateJson = state is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty };
    }

    public override async Task Watch(WatchRequest request, IServerStreamWriter<ProtoSignalEnvelope> responseStream, ServerCallContext context)
    {
        ValidateWatchRequest(request);
        var ct = context.CancellationToken;
        var channel = Channel.CreateBounded<ProtoSignalEnvelope>(new BoundedChannelOptions(BufferedEnvelopes) { FullMode = BoundedChannelFullMode.DropOldest });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumps = await StartWatchPumpsAsync(request, channel.Writer, stop, ct);
        _ = Task.WhenAll(pumps).ContinueWith(_ => channel.Writer.TryComplete(), CancellationToken.None);
        await StreamChannelEnvelopesAsync(channel.Reader, responseStream, pumps, stop, ct);
    }

    public override async Task Follow(FollowRequest request, IServerStreamWriter<ProtoSignalEnvelope> responseStream, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Script) || request.SignalAliases.Count == 0)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Name the script and at least one signal alias."));
        }

        await PumpFollowedSignalsAsync(request, responseStream, context.CancellationToken);
    }

    private async Task EnsurePublicContractAsync(string? contractOrType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contractOrType)) { return; }
        if (string.Equals(contractOrType, "identity.brain-keys", StringComparison.OrdinalIgnoreCase))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Internal neuron contracts cannot be accessed."));
        }

        var resolved = await surface.TryResolveContract(contractOrType, ct).ConfigureAwait(false);
        if (resolved is null) { return; }
        if (resolved.IsDefined(typeof(InternalAttribute), inherit: false))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"Internal neuron contract '{resolved.Name}' cannot be accessed."));
        }

        if (ambient.Current is { } caller && GuestSurface.Is(caller) && resolved.IsDefined(typeof(GuestDeniedAttribute), inherit: true))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "An ephemeral guest session cannot access administrative identity neurons."));
        }
    }
}

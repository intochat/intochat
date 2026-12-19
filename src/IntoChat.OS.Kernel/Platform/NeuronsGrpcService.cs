using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Signals.Watch;
using Google.Protobuf;
using Grpc.Core;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Platform.BrainTelemetry;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CallRequest = IntoChat.OS.Kernel.Platform.Proto.CallRequest;
using ProtoSignalEnvelope = IntoChat.OS.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.OS.Kernel.Platform;

internal sealed partial class NeuronsGrpcService(
    NeuronSurface surface,
    IBrainObserver kernel,
    ILogger<NeuronsGrpcService> logger,
    IServiceProvider services,
    WholeBrainGraphService? graphService = null,
    ILogger<WholeBrainGraphService>? graphLogger = null)
    : Proto.Neurons.NeuronsBase
{
    internal const int BufferedEnvelopes = 256;
    internal const int MaximumWatches = 64;
    private const int FollowPage = 256;
    private static readonly TimeSpan FollowIdle = TimeSpan.FromSeconds(5);

    public override async Task<CallReply> Call(CallRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        try
        {
            await EnsureNotInternalContractAsync(request.Contract, context.CancellationToken);
            await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, request.Contract, request.Key, surface, context.CancellationToken);
            var arguments = request.Arguments.IsEmpty ? "{}" : request.Arguments.ToStringUtf8();
            var result = await surface.Call(request.Contract, request.Key, request.Method, arguments, context.CancellationToken);
            return new CallReply { Result = result is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty };
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    public override async Task<NeuronStateReply> ReadState(NeuronStateRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        try
        {
            await EnsureNotInternalContractAsync(request.Contract, context.CancellationToken);
            await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, request.Contract, request.Key, surface, context.CancellationToken);
            var id = await surface.PlainId(request.Contract, request.Key, context.CancellationToken);
            if (id is null) { return new NeuronStateReply { StateJson = ByteString.Empty }; }
            var state = await kernel.State(id.Value, context.CancellationToken).ConfigureAwait(false);
            return new NeuronStateReply { StateJson = state is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty };
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    public override async Task Watch(WatchRequest request, IServerStreamWriter<ProtoSignalEnvelope> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        ValidateWatchRequest(request);
        var ct = context.CancellationToken;
        var channel = Channel.CreateBounded<ProtoSignalEnvelope>(new BoundedChannelOptions(BufferedEnvelopes) { FullMode = BoundedChannelFullMode.DropOldest });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumps = await StartWatchPumpsAsync(request, caller, channel.Writer, stop, ct);
        _ = Task.WhenAll(pumps).ContinueWith(_ => channel.Writer.TryComplete(), CancellationToken.None);
        await StreamChannelEnvelopesAsync(channel.Reader, responseStream, pumps, stop, ct);
    }

    public override async Task Follow(FollowRequest request, IServerStreamWriter<ProtoSignalEnvelope> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        if (string.IsNullOrWhiteSpace(request.Script) || request.SignalAliases.Count == 0)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Name the script and at least one signal alias."));
        }

        try
        {
            await PumpFollowedSignalsAsync(request, responseStream, context.CancellationToken);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    public override async Task StreamBrainActivity(StreamBrainActivityRequest request, IServerStreamWriter<BrainActivityFrameProto> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        try
        {
            await ResolveGraphService().StreamAsync(request, responseStream, context.CancellationToken);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    public override async Task<InspectBrainElementReply> InspectBrainElement(InspectBrainElementRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<EdgeAuthority>().Enter(caller);
        if (string.IsNullOrWhiteSpace(request.ElementId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "element_id is required."));
        }

        try
        {
            if (NeuronId.TryParse(request.ElementId, out var neuronId))
            {
                if (!string.Equals(neuronId.Brain.Value, request.BrainId, StringComparison.Ordinal))
                {
                    throw new RpcException(new Status(StatusCode.PermissionDenied, "Element belongs to another brain."));
                }

                await EnsureNotInternalContractAsync(neuronId.Type, context.CancellationToken);
                await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, neuronId.Type, request.ElementId, surface, context.CancellationToken);
            }

            return await ResolveGraphService().InspectElementAsync(request, context.CancellationToken);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
    }

    private async Task EnsureNotInternalContractAsync(string? contractOrType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contractOrType)) { return; }
        if (string.Equals(contractOrType, "identity.brain-keys", StringComparison.OrdinalIgnoreCase))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Internal neuron contracts cannot be accessed."));
        }

        var resolved = await surface.TryResolveContract(contractOrType, ct).ConfigureAwait(false);
        if (resolved is not null && resolved.IsDefined(typeof(InternalAttribute), inherit: false))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"Internal neuron contract '{resolved.Name}' cannot be accessed."));
        }
    }

    private WholeBrainGraphService ResolveGraphService()
        => graphService
            ?? services.GetService<WholeBrainGraphService>()
            ?? new WholeBrainGraphService(
                kernel,
                services,
                graphLogger ?? services.GetRequiredService<ILogger<WholeBrainGraphService>>(),
                services.GetService<BrainActivityHub>() ?? services.GetService<IBrainActivityTap>() as BrainActivityHub,
                services.GetService<TimeProvider>());
}

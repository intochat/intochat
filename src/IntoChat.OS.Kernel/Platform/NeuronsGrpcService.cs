using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Signals.Watch;
using Google.Protobuf;
using Grpc.Core;
using IntoChat.OS.Kernel.Platform.BrainTelemetry;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CallRequest = IntoChat.OS.Kernel.Platform.Proto.CallRequest;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Kernel.Platform;

// The gRPC edge of the operations every caller has: neurons_call, brain.On<T>, and neuron state inspection. The brain
// rides in the message, so each call decides access the way a /brains/{brainId} route does.
internal sealed class NeuronsGrpcService(
    NeuronSurface surface,
    IBrainObserver kernel,
    ILogger<NeuronsGrpcService> logger,
    IServiceProvider services,
    WholeBrainGraphService? graphService = null,
    ILogger<WholeBrainGraphService>? graphLogger = null)
    : Proto.Neurons.NeuronsBase
{
    // A watcher that stops reading (a backgrounded tab) keeps this many envelopes; older ones are
    // dropped, which loses nothing because a change signal only tells the view to read again.
    internal const int BufferedEnvelopes = 256;

    // One screen watches its nodes; more than this in one call is a mistake, not a screen.
    internal const int MaximumWatches = 64;

    public override async Task<CallReply> Call(CallRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        try
        {
            await EnsureNotInternalContractAsync(request.Contract, context.CancellationToken);
            await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, request.Contract, request.Key, surface, context.CancellationToken);
            var arguments = request.Arguments.IsEmpty ? "{}" : request.Arguments.ToStringUtf8();
            var result = await surface.Call(request.Contract, request.Key, request.Method, arguments, context.CancellationToken);
            return new CallReply { Result = result is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty };
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
    }

    public override async Task<NeuronStateReply> ReadState(NeuronStateRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        try
        {
            await EnsureNotInternalContractAsync(request.Contract, context.CancellationToken);
            await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, request.Contract, request.Key, surface, context.CancellationToken);
            var id = await surface.PlainId(request.Contract, request.Key, context.CancellationToken);
            if (id is null)
            {
                return new NeuronStateReply { StateJson = ByteString.Empty };
            }

            System.Text.Json.JsonElement? state = kernel is IntoChat.OS.Kernel.Composition.Kernel.OsKernel osKernel
                ? await osKernel.State(id.Value, context.CancellationToken).ConfigureAwait(false)
                : await TryReadKernelStateFallbackAsync(kernel, id.Value, context.CancellationToken).ConfigureAwait(false);
            return new NeuronStateReply
            {
                StateJson = state is { } json ? ByteString.CopyFromUtf8(json.GetRawText()) : ByteString.Empty
            };
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
    }

    // Retained last signal per source and type first, then live ones, until the client goes away.
    public override async Task Watch(WatchRequest request, IServerStreamWriter<SignalEnvelope> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        if (request.Sources.Count == 0) { throw new RpcException(new Status(StatusCode.InvalidArgument, "Name at least one source.")); }
        if (request.Sources.Sum(source => Math.Max(1, source.SignalTypes.Count)) > MaximumWatches)
        { throw new RpcException(new Status(StatusCode.InvalidArgument, $"At most {MaximumWatches} source signals per watch.")); }
        var ct = context.CancellationToken;
        var channel = Channel.CreateBounded<SignalEnvelope>(new BoundedChannelOptions(BufferedEnvelopes) { FullMode = BoundedChannelFullMode.DropOldest });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumps = new List<Task>();
        try
        {
            var types = await kernel.Types(ct);
            foreach (var source in request.Sources)
            {
                await EnsureNotInternalContractAsync(source.Contract, ct);
                await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, source.Contract, source.Key, surface, ct);
                // One session on the session synapse neuron for the source's types.
                var id = await surface.PlainId(source.Contract, source.Key, ct)
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, $"{source.Contract} is not a neuron contract this brain can watch."));
                var wanted = source.SignalTypes
                    .Distinct(StringComparer.Ordinal)
                    .Select(name => (RequestedName: name, Type: SignalTypes.Find(name, types)))
                    .ToArray();
                pumps.Add(Task.Run(() => PlainPump(id, source.Key, wanted, channel.Writer, stop.Token), CancellationToken.None));
            }
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            await stop.CancelAsync();
            throw BrainCall.Translate(error, logger);
        }
        _ = Task.WhenAll(pumps).ContinueWith(_ => channel.Writer.TryComplete(), CancellationToken.None);
        try
        {
            await foreach (var envelope in channel.Reader.ReadAllAsync(ct)) { await responseStream.WriteAsync(envelope, ct); }
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
        finally
        {
            await stop.CancelAsync();
            // Pumps end on the cancel; waiting keeps a late failure observed instead of lost.
            try { await Task.WhenAll(pumps); } catch (Exception error) when (error is not OperationCanceledException) { logger.LogDebug(error, "A watch pump ended with an error after the stream closed"); }
        }
    }

    // A named script's signals: the held stream of exactly these aliases the brain keeps for this follow (IHeldSynapses), brain-wide or
    // from one publisher, after the position the stream acknowledged. Each stream of a script has its own cursor, so this stream's
    // acks and skips never pass a signal another stream of the script has not read.
    // The journal is the buffer and the synapse pins it: the stream waits on the client (gRPC flow control) instead of dropping,
    // and a reconnect continues from the cursor. Opening goes through the gate, so a script the person has not granted its cursor
    // is refused before any signal; the synapse hears a publisher only when its AdmitSynapse and the gate admit the script.
    public override async Task Follow(FollowRequest request, IServerStreamWriter<SignalEnvelope> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        if (string.IsNullOrWhiteSpace(request.Script) || request.SignalAliases.Count == 0)
        { throw new RpcException(new Status(StatusCode.InvalidArgument, "Name the script and at least one signal alias.")); }
        var ct = context.CancellationToken;
        try
        {
            var source = IScriptCursor.Publisher(request.Publisher);
            var stream = new HeldStream(IScriptCursor.Subscriber(request.BrainId, request.Script, source), request.SignalAliases.ToArray(), source);
            var aliases = JsonSerializer.Serialize(
                new IntoChat.OS.Kernel.Mcp.ScriptCursorOpenWire(request.SignalAliases.ToArray(), source?.ToString()),
                IntoChat.OS.Kernel.Mcp.KernelMcpJsonContext.Default.ScriptCursorOpenWire);
            await surface.Call(typeof(IScriptCursor).FullName!, IScriptCursor.Key(request.BrainId, request.Script), nameof(IScriptCursor.Open), aliases, ct);
            var held = services.GetRequiredService<IHeldSynapses>();
            long read = 0, sent = 0;
            while (true)
            {
                var page = await held.Read(stream, read, FollowPage, ct);
                if (page.Trimmed) { throw new RpcException(new Status(StatusCode.DataLoss, $"The signals after {page.From} were trimmed; the journal holds from {page.Floor}.")); }
                foreach (var signal in page.Signals)
                {
                    await responseStream.WriteAsync(new SignalEnvelope
                    {
                        Source = request.Script,
                        Type = signal.Alias,
                        Publisher = signal.Publisher.ToString(),
                        Sequence = signal.Position,
                        Payload = ByteString.CopyFrom(signal.Json.Span),
                        ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    }, ct);
                    sent = signal.Position;
                }
                read = page.Read;
                // Everything sent is acknowledged and only signals this stream does not hear follow: its cursor (this stream's
                // alone) passes them, so the stream stops pinning history it will never read.
                if (page.Cursor >= sent && read - page.Cursor >= FollowPage) { await held.Advance(stream, read, ct); }
                if (!page.More) { await held.Arrival(stream, read, FollowIdle, ct); }
            }
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
    }

    public override async Task StreamBrainActivity(StreamBrainActivityRequest request, IServerStreamWriter<BrainActivityFrameProto> responseStream, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        try
        {
            var graph = ResolveGraphService();
            await graph.StreamAsync(request, responseStream, context.CancellationToken);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
    }

    public override async Task<InspectBrainElementReply> InspectBrainElement(InspectBrainElementRequest request, ServerCallContext context)
    {
        var caller = await BrainCall.Enter(context, request.BrainId);
        using var entered = services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>().Enter(caller);
        if (string.IsNullOrWhiteSpace(request.ElementId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "element_id is required."));
        }

        try
        {
            if (DigitalBrain.NeuronId.TryParse(request.ElementId, out var neuronId))
            {
                if (!string.Equals(neuronId.Brain.Value, request.BrainId, StringComparison.Ordinal))
                {
                    throw new RpcException(new Status(StatusCode.PermissionDenied, "Element belongs to another brain."));
                }

                await EnsureNotInternalContractAsync(neuronId.Type, context.CancellationToken);

                await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, neuronId.Type, request.ElementId, surface, context.CancellationToken);
            }

            var graph = ResolveGraphService();
            return await graph.InspectElementAsync(request, context.CancellationToken);
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException) { throw BrainCall.Translate(error, logger); }
    }

    private async Task EnsureNotInternalContractAsync(string? contractOrType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contractOrType))
        {
            return;
        }

        if (string.Equals(contractOrType, "identity.brain-keys", StringComparison.OrdinalIgnoreCase))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Internal neuron contracts cannot be accessed."));
        }

        var resolved = await surface.TryResolveContract(contractOrType, ct).ConfigureAwait(false);
        if (resolved is not null && resolved.IsDefined(typeof(DigitalBrain.Access.InternalAttribute), inherit: false))
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"Internal neuron contract '{resolved.Name}' cannot be accessed."));
        }
    }

    private WholeBrainGraphService ResolveGraphService()
    {
        if (graphService is not null)
        {
            return graphService;
        }

        if (services.GetService<WholeBrainGraphService>() is { } registered)
        {
            return registered;
        }

        return new WholeBrainGraphService(
            kernel,
            services,
            graphLogger ?? services.GetRequiredService<ILogger<WholeBrainGraphService>>(),
            services.GetService<BrainActivityHub>() ?? services.GetService<IBrainActivityTap>() as BrainActivityHub,
            services.GetService<TimeProvider>());
    }

    private const int FollowPage = 256;
    // A missed wake costs at most this long; a held synapse is woken by every append it hears. Each pass reads, and a read
    // keeps the synapse live, so a quiet script that is still following keeps its history pinned.
    private static readonly TimeSpan FollowIdle = TimeSpan.FromSeconds(5);

    // The retained last signal of each type first, then live ones. Only [Signal] records are
    // published by a plain neuron; a gap is sent as nothing, because a change signal only tells the view to read again.
    private async Task PlainPump(DigitalBrain.NeuronId id, string key, (string RequestedName, Type Type)[] wanted, ChannelWriter<SignalEnvelope> writer, CancellationToken ct)
    {
        try
        {
            var journal = services.GetService<IBrainJournalWriter>()
                ?? throw new NotSupportedException("This host cannot watch plain neurons: it registers no brain journal.");
            var byAlias = new Dictionary<string, List<(string RequestedName, Type Type)>>(StringComparer.Ordinal);
            var validCount = 0;
            foreach (var item in wanted)
            {
                if (!typeof(DigitalBrain.Signal).IsAssignableFrom(item.Type))
                {
                    continue;
                }
                validCount++;
                var alias = SignalLog.Alias(item.Type);
                if (!byAlias.TryGetValue(alias, out var list))
                {
                    list = [];
                    byAlias[alias] = list;
                }
                list.Add(item);
            }
            if (validCount != wanted.Length) { throw new RpcException(new Status(StatusCode.InvalidArgument, $"{key} is a plain neuron: watch its [Signal] types.")); }
            async Task Replay()
            {
                foreach (var (alias, items) in byAlias)
                {
                    if (await SignalLog.Newest(journal, id, alias, ct) is { } retained)
                    {
                        foreach (var (requestedName, type) in items)
                        {
                            await writer.WriteAsync(PlainEnvelope(key, id, type, requestedName, retained), ct);
                        }
                    }
                }
            }
            await foreach (var entry in SignalLog.Live(services, id, [.. byAlias.Keys], "watch/" + Guid.NewGuid().ToString("N"), Replay, ct))
            {
                if (!SignalLog.IsGap(entry) && byAlias.TryGetValue(entry.Alias, out var items))
                {
                    foreach (var (requestedName, type) in items)
                    {
                        await writer.WriteAsync(PlainEnvelope(key, id, type, requestedName, entry), ct);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            logger.LogDebug(error, "A plain watch of {Source} ended with an error", key);
            writer.TryComplete(error);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Fallback only used for non-OsKernel test doubles of IBrainObserver.")]
    private static async Task<System.Text.Json.JsonElement?> TryReadKernelStateFallbackAsync(IBrainObserver observer, DigitalBrain.NeuronId id, CancellationToken ct)
    {
        if (observer.GetType().GetMethod("State", [typeof(DigitalBrain.NeuronId), typeof(CancellationToken)]) is { } inspectState)
        {
            var stateTask = (Task<System.Text.Json.JsonElement?>)inspectState.Invoke(observer, [id, ct])!;
            return await stateTask.ConfigureAwait(false);
        }

        return null;
    }

    // The payload re-encoded with RuntimeProtocol so a plain signal reads as its grain predecessor did.
    private static SignalEnvelope PlainEnvelope(string key, DigitalBrain.NeuronId id, Type type, string requestedName, SessionSignal entry)
    {
        var decoded = DigitalBrain.Invocation.RuntimeProtocol.Deserialize(entry.Payload, type);
        var encoded = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(decoded, type);
        return new()
        {
            Source = key,
            Type = string.IsNullOrWhiteSpace(requestedName) ? type.Name : requestedName,
            Publisher = id.ToString(),
            Sequence = entry.Sequence,
            Payload = ByteString.CopyFrom(encoded),
            ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }
}

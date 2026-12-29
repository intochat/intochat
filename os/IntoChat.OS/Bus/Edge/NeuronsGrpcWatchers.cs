using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain.Engine;
using Google.Protobuf;
using Grpc.Core;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Kernel.Platform.Proto;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox;
using ProtoSignalEnvelope = IntoChat.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.Kernel.Platform;

internal sealed partial class NeuronsGrpcService
{
    private static void ValidateWatchRequest(WatchRequest request)
    {
        if (request.Sources.Count == 0)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Name at least one source."));
        }

        if (request.Sources.Sum(static source => Math.Max(1, source.SignalTypes.Count)) > MaximumWatches)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"At most {MaximumWatches} source signals per watch."));
        }
    }

    private async Task<List<Task>> StartWatchPumpsAsync(
        WatchRequest request,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationTokenSource stop,
        CancellationToken ct)
    {
        var pumps = new List<Task>();
        try
        {
            var types = await kernel.Types(ct);
            foreach (var source in request.Sources)
            {
                await EnsurePublicContractAsync(source.Contract, ct);
                var id = await ResolveWatchedNeuronIdAsync(request.BrainId, source.Contract, source.Key, ct)
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, $"{source.Contract} is not a neuron contract this brain can watch."));
                var wanted = source.SignalTypes.Distinct(StringComparer.Ordinal).Select(name => (name, SignalTypes.Find(name, types))).ToArray();
                pumps.Add(Task.Run(() => PlainPump(id, source.Key, wanted, writer, stop.Token), CancellationToken.None));
            }

            return pumps;
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            await stop.CancelAsync();
            throw BrainCall.Translate(error, logger);
        }
    }

    private async Task<NeuronId?> ResolveWatchedNeuronIdAsync(string brainId, string contractOrType, string key, CancellationToken ct)
    {
        try
        {
            if (await surface.PlainId(contractOrType, key, ct) is { } plain) { return plain; }
        }
        catch (ArgumentException)
        {
        }

        if (!ContractGrainBridge.IsRegistered(contractOrType)
            || IntoChat.Contracts.ContractCatalog.IsAuthority(contractOrType))
        {
            return null;
        }

        var cleanKey = string.IsNullOrWhiteSpace(key) ? "default" : key.Trim();
        var prefix = brainId + "/";
        var localKey = cleanKey.StartsWith(prefix, StringComparison.Ordinal) && cleanKey.Length > prefix.Length
            ? cleanKey[prefix.Length..]
            : cleanKey;
        return new NeuronId(new BrainId(brainId), contractOrType, localKey);
    }

    private async Task StreamChannelEnvelopesAsync(
        ChannelReader<ProtoSignalEnvelope> reader,
        IServerStreamWriter<ProtoSignalEnvelope> responseStream,
        List<Task> pumps,
        CancellationTokenSource stop,
        CancellationToken ct)
    {
        try
        {
            await foreach (var envelope in reader.ReadAllAsync(ct))
            {
                await responseStream.WriteAsync(envelope, ct);
            }
        }
        catch (Exception error) when (error is not RpcException and not OperationCanceledException)
        {
            throw BrainCall.Translate(error, logger);
        }
        finally
        {
            await stop.CancelAsync();
            try { await Task.WhenAll(pumps); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "A watch pump ended with an error after the stream closed");
            }
        }
    }

    private async Task PumpFollowedSignalsAsync(FollowRequest request, IServerStreamWriter<ProtoSignalEnvelope> responseStream, CancellationToken ct)
    {
        var source = IScriptCursor.Publisher(request.Publisher);
        var stream = new HeldStream(IScriptCursor.Subscriber(request.BrainId, request.Script, source), [.. request.SignalAliases], source);
        var aliases = JsonSerializer.Serialize(new EdgeScriptCursorOpenWire([.. request.SignalAliases], source?.ToString()), EdgeWatcherJsonContext.Default.EdgeScriptCursorOpenWire);
        _ = await surface.Call(typeof(IScriptCursor).FullName!, IScriptCursor.Key(request.BrainId, request.Script), nameof(IScriptCursor.Open), aliases, ct);
        var held = services.GetRequiredService<IHeldSynapses>();
        long read = 0, sent = 0;
        while (true)
        {
            var page = await held.Read(stream, read, FollowPage, ct);
            if (page.Trimmed) { throw new RpcException(new Status(StatusCode.DataLoss, $"The signals after {page.From} were trimmed; the journal holds from {page.Floor}.")); }
            sent = await WriteFollowedPageAsync(request.Script, page, responseStream, sent, _clock, ct);
            read = page.Read;
            if (page.Cursor >= sent && read - page.Cursor >= FollowPage) { await held.Advance(stream, read, ct); }
            if (!page.More) { await held.Arrival(stream, read, FollowIdle, ct); }
        }
    }

    private static async Task<long> WriteFollowedPageAsync(
        string script,
        HeldPage page,
        IServerStreamWriter<ProtoSignalEnvelope> responseStream,
        long sent,
        TimeProvider clock,
        CancellationToken ct)
    {
        foreach (var signal in page.Signals)
        {
            await responseStream.WriteAsync(new ProtoSignalEnvelope
            {
                Source = script,
                Type = signal.Alias,
                Publisher = signal.Publisher.ToString(),
                Sequence = signal.Position,
                Payload = ByteString.CopyFrom(signal.Json.Span),
                ServerTimeMs = clock.GetUtcNow().ToUnixTimeMilliseconds(),
            }, ct);
            sent = signal.Position;
        }

        return sent;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Forwards watch stream failure to gRPC ChannelWriter consumer.")]
    private async Task PlainPump(NeuronId id, string key, (string RequestedName, Type Type)[] wanted, ChannelWriter<ProtoSignalEnvelope> writer, CancellationToken ct)
    {
        try
        {
            var signalStream = services.GetService<ISignalStream>();
            if (signalStream is null || wanted.Length == 0) { return; }
            long seq = 0;
            var pumps = wanted.Select(w => PumpTypedSignalAsync(signalStream, id, key, w.RequestedName, w.Type, () => Interlocked.Increment(ref seq), _clock, writer, ct)).ToArray();
            await Task.WhenAll(pumps);
        }
        catch (OperationCanceledException ex) { _ = ex; }
        catch (Exception error)
        {
            logger.LogDebug(error, "A plain watch of {Source} ended with an error", key);
            _ = writer.TryComplete(error);
        }
    }

    private sealed class PumpTypedSignalAction(
        ISignalStream signalStream,
        NeuronId id,
        string key,
        string requestedName,
        Func<long> nextSeq,
        TimeProvider clock,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationToken ct) : ISignalTypeAction<Task>
    {
        public Task Invoke<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All)] TSignal>()
            where TSignal : Signal
            => PumpTypedCoreAsync<TSignal>(signalStream, id, key, requestedName, nextSeq, clock, writer, ct);
    }

    private static Task PumpTypedSignalAsync(
        ISignalStream signalStream,
        NeuronId id,
        string key,
        string requestedName,
        Type signalType,
        Func<long> nextSeq,
        TimeProvider clock,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationToken ct)
    {
        var action = new PumpTypedSignalAction(signalStream, id, key, requestedName, nextSeq, clock, writer, ct);
        return SignalRegistry.TryInvoke(signalType, action, out var task) ? task : Task.CompletedTask;
    }

    private static async Task PumpTypedCoreAsync<TSignal>(
        ISignalStream signalStream,
        NeuronId id,
        string key,
        string requestedName,
        Func<long> nextSeq,
        TimeProvider clock,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationToken ct) where TSignal : Signal
    {
        await foreach (var impulse in signalStream.SubscribeAsync<TSignal>(id.Brain, (NeuronTarget)id, ct))
        {
            if (impulse.Source != id) { continue; }
            var encoded = RuntimeProtocol.SerializeToUtf8Bytes(impulse.Signal, typeof(TSignal));
            await writer.WriteAsync(new ProtoSignalEnvelope
            {
                Source = key,
                Type = string.IsNullOrWhiteSpace(requestedName) ? typeof(TSignal).Name : requestedName,
                Publisher = id.ToString(),
                Sequence = nextSeq(),
                Payload = ByteString.CopyFrom(encoded),
                ServerTimeMs = clock.GetUtcNow().ToUnixTimeMilliseconds(),
            }, ct);
        }
    }
}

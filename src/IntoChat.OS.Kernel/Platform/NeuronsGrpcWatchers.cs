using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Signals.Watch;
using Google.Protobuf;
using Grpc.Core;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProtoSignalEnvelope = IntoChat.OS.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.OS.Kernel.Platform;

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
        Caller caller,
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
                await EnsureNotInternalContractAsync(source.Contract, ct);
                await BrainCall.EnforceCapabilityAsync(services, caller, request.BrainId, source.Contract, source.Key, surface, ct);
                var id = await surface.PlainId(source.Contract, source.Key, ct)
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
        var aliases = JsonSerializer.Serialize(new ScriptCursorOpenWire([.. request.SignalAliases], source?.ToString()), KernelMcpJsonContext.Default.ScriptCursorOpenWire);
        _ = await surface.Call(typeof(IScriptCursor).FullName!, IScriptCursor.Key(request.BrainId, request.Script), nameof(IScriptCursor.Open), aliases, ct);
        var held = services.GetRequiredService<IHeldSynapses>();
        long read = 0, sent = 0;
        while (true)
        {
            var page = await held.Read(stream, read, FollowPage, ct);
            if (page.Trimmed) { throw new RpcException(new Status(StatusCode.DataLoss, $"The signals after {page.From} were trimmed; the journal holds from {page.Floor}.")); }
            sent = await WriteFollowedPageAsync(request.Script, page, responseStream, sent, ct);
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
                ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            }, ct);
            sent = signal.Position;
        }

        return sent;
    }

    private async Task PlainPump(NeuronId id, string key, (string RequestedName, Type Type)[] wanted, ChannelWriter<ProtoSignalEnvelope> writer, CancellationToken ct)
    {
        try
        {
            var journal = services.GetService<IBrainJournalWriter>()
                ?? throw new NotSupportedException("This host cannot watch plain neurons: it registers no brain journal.");
            var byAlias = GroupWantedSignals(key, wanted);
            await foreach (var entry in SignalLog.Live(services, id, [.. byAlias.Keys], "watch/" + Guid.NewGuid().ToString("N"), () => ReplaySignalsAsync(journal, id, key, byAlias, writer, ct), ct))
            {
                if (!SignalLog.IsGap(entry) && byAlias.TryGetValue(entry.Alias, out var items))
                {
                    await WritePlainItemsAsync(key, id, items, entry, writer, ct);
                }
            }
        }
        catch (OperationCanceledException ex) { _ = ex; }
        catch (Exception error)
        {
            logger.LogDebug(error, "A plain watch of {Source} ended with an error", key);
            _ = writer.TryComplete(error);
        }
    }

    private static Dictionary<string, List<(string RequestedName, Type Type)>> GroupWantedSignals(string key, (string RequestedName, Type Type)[] wanted)
    {
        var byAlias = new Dictionary<string, List<(string RequestedName, Type Type)>>(StringComparer.Ordinal);
        var validCount = 0;
        foreach (var item in wanted)
        {
            if (!typeof(Signal).IsAssignableFrom(item.Type)) { continue; }
            validCount++;
            var alias = SignalLog.Alias(item.Type);
            if (!byAlias.TryGetValue(alias, out var list)) { byAlias[alias] = list = []; }
            list.Add(item);
        }

        if (validCount != wanted.Length)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"{key} is a plain neuron: watch its [Signal] types."));
        }

        return byAlias;
    }

    private static async Task ReplaySignalsAsync(
        IBrainJournalWriter journal,
        NeuronId id,
        string key,
        Dictionary<string, List<(string RequestedName, Type Type)>> byAlias,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationToken ct)
    {
        foreach (var (alias, items) in byAlias)
        {
            if (await SignalLog.Newest(journal, id, alias, ct) is { } retained)
            {
                await WritePlainItemsAsync(key, id, items, retained, writer, ct);
            }
        }
    }

    private static async Task WritePlainItemsAsync(
        string key,
        NeuronId id,
        List<(string RequestedName, Type Type)> items,
        SessionSignal entry,
        ChannelWriter<ProtoSignalEnvelope> writer,
        CancellationToken ct)
    {
        foreach (var (requestedName, type) in items)
        {
            await writer.WriteAsync(PlainEnvelope(key, id, type, requestedName, entry), ct);
        }
    }

    private static ProtoSignalEnvelope PlainEnvelope(string key, NeuronId id, Type type, string requestedName, SessionSignal entry)
    {
        var decoded = RuntimeProtocol.Deserialize(entry.Payload, type);
        var encoded = RuntimeProtocol.SerializeToUtf8Bytes(decoded, type);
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

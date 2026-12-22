using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Engine;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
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
            var signalStream = services.GetService<ISignalStream>();
            if (signalStream is null) { return; }
            var wantedByType = wanted.ToDictionary(static w => w.Type, static w => w.RequestedName);
            long seq = 0;
            await foreach (var impulse in signalStream.SubscribeAsync<Signal>(id.Brain, (NeuronTarget)id, ct))
            {
                if (impulse.Source != id) { continue; }
                var signalType = impulse.Signal.GetType();
                if (!wantedByType.TryGetValue(signalType, out var requestedName)) { continue; }
                var encoded = RuntimeProtocol.SerializeToUtf8Bytes(impulse.Signal, signalType);
                await writer.WriteAsync(new ProtoSignalEnvelope
                {
                    Source = key,
                    Type = string.IsNullOrWhiteSpace(requestedName) ? signalType.Name : requestedName,
                    Publisher = id.ToString(),
                    Sequence = ++seq,
                    Payload = ByteString.CopyFrom(encoded),
                    ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                }, ct);
            }
        }
        catch (OperationCanceledException ex) { _ = ex; }
        catch (Exception error)
        {
            logger.LogDebug(error, "A plain watch of {Source} ended with an error", key);
            _ = writer.TryComplete(error);
        }
    }
}

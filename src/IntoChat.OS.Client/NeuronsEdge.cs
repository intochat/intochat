using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Web;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using Polly;
using Polly.Retry;
using ProtoNeurons = IntoChat.OS.Kernel.Platform.Proto.Neurons;
using ProtoSignalEnvelope = IntoChat.OS.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.OS.Client;

public sealed partial class NeuronsEdge : IDisposable
{
    private readonly GrpcChannel _channel;
    private readonly ProtoNeurons.NeuronsClient _client;
    private readonly Metadata _headers;
    private readonly string _brain;

    public NeuronsEdge(Uri address, string brain, CliProof? proof, HttpMessageHandler? handler = null, string? app = CallerApps.Cli)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        CliProof.Refuse(proof, address);
        _brain = brain;
        _channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            HttpHandler = new GrpcWebHandler(GrpcWebMode.GrpcWeb, handler ?? new HttpClientHandler()),
            HttpVersion = HttpVersion.Version11,
            DisposeHttpClient = true,
        });
        _client = new ProtoNeurons.NeuronsClient(_channel.CreateCallInvoker());
        _headers = new Metadata();
        if (!string.IsNullOrEmpty(app)) { _headers.Add(ActingApp.HeaderName, app); }
        foreach (var (name, value) in proof?.Headers() ?? []) { _headers.Add(name, value); }
    }

    public async Task<TReply?> Call<TArgs, TReply>(
        Type contract,
        string key,
        string method,
        TArgs arguments,
        JsonTypeInfo<TArgs> argumentsTypeInfo,
        JsonTypeInfo<TReply> replyTypeInfo,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(argumentsTypeInfo);
        ArgumentNullException.ThrowIfNull(replyTypeInfo);
        var payload = JsonSerializer.SerializeToUtf8Bytes(arguments, argumentsTypeInfo);
        var reply = await Call(contract.FullName!, key, method, payload, ct).ConfigureAwait(false);
        return reply.Length == 0 ? default : JsonSerializer.Deserialize(reply, replyTypeInfo);
    }

    public async Task<byte[]> Call(string contract, string key, string method, byte[] arguments, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var request = new CallRequest
        {
            BrainId = _brain,
            Contract = contract,
            Key = key,
            Method = method,
            Arguments = ByteString.CopyFrom(arguments),
        };
        var reply = await _client.CallAsync(request, new CallOptions(_headers, cancellationToken: ct)).ConfigureAwait(false);
        return reply.Result.ToByteArray();
    }

    internal AsyncServerStreamingCall<ProtoSignalEnvelope> Follow(string script, string[] aliases, string? publisher, CancellationToken ct = default)
        => _client.Follow(CreateFollowRequest(_brain, script, aliases, publisher), new CallOptions(_headers, cancellationToken: ct));

    internal static FollowRequest CreateFollowRequest(string brainId, string script, string[] aliases, string? publisher = null)
    {
        var request = new FollowRequest { BrainId = brainId, Script = script };
        request.SignalAliases.AddRange(aliases);
        if (!string.IsNullOrWhiteSpace(publisher)) { request.Publisher = publisher; }
        return request;
    }

    internal ValueTask<(AsyncServerStreamingCall<ProtoSignalEnvelope> Stream, ProtoSignalEnvelope First)> OpenFollowStreamAsync(
        ResiliencePipeline reconnectPipeline,
        string script,
        string[] aliases,
        string? publisher,
        CancellationToken ct)
        => reconnectPipeline.ExecuteAsync(async token =>
        {
            var stream = Follow(script, aliases, publisher, token);
            try
            {
                if (await stream.ResponseStream.MoveNext(token)) { return (stream, stream.ResponseStream.Current); }
                stream.Dispose();
                throw new EndOfStreamException("Follow stream ended before yielding an envelope.");
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }, ct);

    internal static async ValueTask<ProtoSignalEnvelope?> TryMoveNextAsync(IAsyncStreamReader<ProtoSignalEnvelope> events, CancellationToken ct)
    {
        try { return await events.MoveNext(ct) ? events.Current : null; }
        catch (RpcException error) when (IsTransient(error) && !ct.IsCancellationRequested) { return null; }
    }

    internal static ResiliencePipeline CreateReconnectPipeline(TimeProvider timeProvider)
        => new ResiliencePipelineBuilder { TimeProvider = timeProvider }
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<EndOfStreamException>().Handle<RpcException>(static error => IsTransient(error)),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = TimeSpan.FromMilliseconds(250),
                MaxDelay = TimeSpan.FromSeconds(15),
                MaxRetryAttempts = int.MaxValue,
            })
            .Build();

    internal static Dictionary<string, Type> BuildAliasMap(Type[] signalTypes)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        if (signalTypes.Length == 0) { throw new ArgumentException("At least one signal type is required.", nameof(signalTypes)); }
        var typesByAlias = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in signalTypes)
        {
            if (type is null || !typeof(Signal).IsAssignableFrom(type)) { throw new ArgumentException($"{type?.Name ?? "null"} is not a Signal type.", nameof(signalTypes)); }
            var alias = type.GetCustomAttribute<SignalAttribute>()?.Alias ?? throw new ArgumentException($"{type.Name} is not a [Signal] record.");
            typesByAlias[alias] = type;
        }

        return typesByAlias;
    }

    internal static string? ResolvePublisherFilter(string? from, out string? clientFilter)
    {
        if (string.IsNullOrWhiteSpace(from)) { clientFilter = null; return null; }
        if (NeuronId.TryParse(from, out var id)) { clientFilter = null; return id.ToString(); }
        clientFilter = from;
        return null;
    }

    internal static bool IsTransient(RpcException error)
        => error.StatusCode is StatusCode.Unavailable or StatusCode.Internal or StatusCode.Unknown or StatusCode.Cancelled;

    public void Dispose() => _channel.Dispose();
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement[]))]
public sealed partial class CliReplyJsonContext : JsonSerializerContext;

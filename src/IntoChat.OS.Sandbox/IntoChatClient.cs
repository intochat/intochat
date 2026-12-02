using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

/// <summary>
/// <see cref="ISandboxBrain"/> and <see cref="IBrain"/> implementation backed by DigitalBrain <see cref="NeuronProxy"/>
/// and a single <see cref="IInvocationSink"/> mediating sandbox capability calls and signal streams through the
/// kernel edge gateway.
/// </summary>
public sealed class IntoChatClient : ISandboxBrain, IBrain
{
    internal const string DefaultSlotKey = "slot.default";
    internal static readonly JsonSerializerOptions JsonOptions = JsonSerializerOptions.Web;

    private readonly Uri _kernelBaseUri;
    private readonly string _appToken;
    private readonly HttpClient _httpClient;
    private readonly ILogger? _logger;
    private readonly BrainId _neuronBrainId;
    private readonly SandboxInvocationSink _sink;
    private readonly Lock _signalLock = new();
    private readonly List<SignalSubscription> _subscriptions = [];
    private long _nextSignalSequence;

    public IntoChatClient(
        string brainId,
        string appKey,
        Uri kernelBaseUri,
        string appToken,
        HttpClient httpClient,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(appKey);
        ArgumentNullException.ThrowIfNull(kernelBaseUri);
        ArgumentNullException.ThrowIfNull(httpClient);

        BrainId = brainId;
        AppKey = appKey;
        _kernelBaseUri = kernelBaseUri;
        _appToken = appToken ?? string.Empty;
        _httpClient = httpClient;
        _logger = logger;
        _neuronBrainId = DigitalBrain.BrainId.IsValid(brainId) ? new BrainId(brainId) : DigitalBrain.BrainId.Kernel;
        _sink = new SandboxInvocationSink(this);

        Notifications = NeuronProxy.Create<IBrainNotifications>(new NeuronId(_neuronBrainId, "notifications", DefaultSlotKey), _sink);
        Ai = new AiProxy(_sink, _neuronBrainId);
        Tables = new TablesProxy(_sink, _neuronBrainId);
    }

    public string BrainId { get; }
    public BrainId Id => _neuronBrainId;
    public string AppKey { get; }
    public IBrainNotifications Notifications { get; }
    public IAi Ai { get; }
    public ITables Tables { get; }

    public IFolder Folder(string slot = "folder")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);
        return NeuronProxy.Create<IFolder>(new NeuronId(_neuronBrainId, "folder", slot.Trim()), _sink);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user apps with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>() where T : class
    {
        var contractType = typeof(T);
        EnsureInterfaceContract(contractType);
        var defaultKey = ResolveDefaultNeuronKey(contractType);
        var neuronType = ResolveNeuronType(contractType);
        return NeuronProxy.Create<T>(new NeuronId(_neuronBrainId, neuronType, defaultKey), _sink);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user apps with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public TContract Get<TContract>(string key) where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (NeuronId.TryParse(key.Trim(), out var parsed) && parsed.Brain == _neuronBrainId)
        {
            return NeuronProxy.Create<TContract>(parsed, _sink);
        }

        return (TContract)Slot(typeof(TContract), key);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user apps with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>(NeuronId id) where T : class
    {
        EnsureInterfaceContract(typeof(T));
        return NeuronProxy.Create<T>(id, _sink);
    }

    public TContract Slot<TContract>(string? slot = null) where TContract : class
        => (TContract)Slot(typeof(TContract), slot);

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "Sandbox worker binds runtime synapse slot interfaces dynamically.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    internal object Slot(Type contractType, string? slot = null)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        if (!contractType.IsInterface)
        {
            throw new ArgumentException($"Slot contract '{contractType.FullName}' must be an interface.", nameof(contractType));
        }

        var neuronType = ResolveNeuronType(contractType);
        var slotKey = string.IsNullOrWhiteSpace(slot) ? DefaultSlotKey : slot.Trim();
        var targetId = new NeuronId(_neuronBrainId, neuronType, slotKey);
        return NeuronProxy.Create(contractType, targetId, _sink);
    }

    public async Task PublishAsync<TSignal>(TSignal signal, CancellationToken cancellationToken = default)
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);

        var signalName = SignalAliasOf(typeof(TSignal));
        var payloadJson = JsonSerializer.Serialize(signal, typeof(TSignal), RuntimeProtocol.OptionsFor(typeof(TSignal)));
        var requestBody = new SandboxSignalRequest(signalName, payloadJson);

        using var response = await SendKernelPostAsync("/edge/sandbox/signals", requestBody, SandboxWireJsonContext.Default.SandboxSignalRequest, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/signals", cancellationToken, _logger).ConfigureAwait(false);
    }

    async ValueTask IBrain.Publish<TSignal>(TSignal signal, CancellationToken ct)
        => await PublishAsync(signal, ct).ConfigureAwait(false);

    IAsyncEnumerable<BrainEvent<TSignal>> IBrain.On<TSignal>(string? from, CancellationToken ct)
        => StreamTypedSignalsAsync<TSignal>(from, ct);

    IAsyncEnumerable<BrainEvent<Signal>> IBrain.On(Type[] signalTypes, string? from, CancellationToken ct)
        => StreamSignalsAsync(signalTypes, from, ct);

    internal void EnqueueSignalEvent(
        string signalAlias,
        string? payloadJson,
        long sequence = 0,
        NeuronId? publisher = null,
        DateTimeOffset? timestamp = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);
        var resolvedSequence = sequence > 0 ? sequence : Interlocked.Increment(ref _nextSignalSequence);
        var resolvedPublisher = publisher ?? new NeuronId(_neuronBrainId, "brain", "main");
        var resolvedTimestamp = timestamp ?? DateTimeOffset.UtcNow;
        var entry = new QueuedSignalEvent(signalAlias, payloadJson ?? "{}", resolvedSequence, resolvedPublisher, resolvedTimestamp);

        List<SignalSubscription> targets;
        lock (_signalLock)
        {
            targets = [.. _subscriptions];
        }

        foreach (var subscription in targets)
        {
            if (subscription.Matches(entry))
            {
                subscription.Writer.TryWrite(entry);
            }
        }
    }

    private async IAsyncEnumerable<BrainEvent<TSignal>> StreamTypedSignalsAsync<TSignal>(
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
        where TSignal : Signal
    {
        await foreach (var ev in StreamSignalsAsync([typeof(TSignal)], from, ct).ConfigureAwait(false))
        {
            if (ev.Signal is TSignal typed)
            {
                yield return new BrainEvent<TSignal>(ev.Sequence, ev.Publisher, ev.TraceId, ev.Timestamp, typed);
            }
        }
    }

    private async IAsyncEnumerable<BrainEvent<Signal>> StreamSignalsAsync(
        Type[] signalTypes,
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        var typesByAlias = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in signalTypes)
        {
            if (type is not null && typeof(Signal).IsAssignableFrom(type))
            {
                typesByAlias[SignalAliasOf(type)] = type;
            }
        }

        var channel = Channel.CreateUnbounded<QueuedSignalEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });
        var subscription = new SignalSubscription(typesByAlias, from, channel.Writer);
        lock (_signalLock)
        {
            _subscriptions.Add(subscription);
        }

        try
        {
            await foreach (var entry in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!typesByAlias.TryGetValue(entry.Alias, out var signalType))
                {
                    continue;
                }

                var bytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(entry.PayloadJson) ? "{}" : entry.PayloadJson);
                if (RuntimeProtocol.Deserialize(bytes, signalType) is Signal decoded)
                {
                    yield return new BrainEvent<Signal>(
                        entry.Sequence,
                        entry.Publisher,
                        string.Empty,
                        entry.Timestamp,
                        decoded);
                }
            }
        }
        finally
        {
            lock (_signalLock)
            {
                _subscriptions.Remove(subscription);
            }

            channel.Writer.TryComplete();
        }
    }

    private static string SignalAliasOf(Type signalType)
        => signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signalType.Name;

    private static void EnsureInterfaceContract(Type contractType)
    {
        if (!contractType.IsInterface)
        {
            throw new ArgumentException($"Contract '{contractType.FullName}' must be an interface.", nameof(contractType));
        }
    }

    private static string ResolveDefaultNeuronKey(Type contractType)
    {
        var attr = contractType.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        var field = contractType.GetField("DefaultKey", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        if (field?.IsLiteral == true && field.GetRawConstantValue() is string literal && !string.IsNullOrWhiteSpace(literal))
        {
            return literal.Trim();
        }

        return "default";
    }

    public async Task LogAsync(string message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _logger?.LogInformation("Sandbox app {BrainId}/{AppKey}: {Message}", BrainId, AppKey, message);

        try
        {
            var payload = new SandboxLogRequest(message, DateTimeOffset.UtcNow);
            using var response = await SendKernelPostAsync("/edge/sandbox/logs", payload, SandboxWireJsonContext.Default.SandboxLogRequest, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger?.LogDebug(
                    "Kernel trace endpoint returned {StatusCode} for {BrainId}/{AppKey}.",
                    (int)response.StatusCode,
                    BrainId,
                    AppKey);
            }
        }
        catch (HttpRequestException ex)
        {
            _logger?.LogDebug(ex, "Optional kernel trace endpoint unavailable for {BrainId}/{AppKey}.", BrainId, AppKey);
        }
    }

    private static string ResolveNeuronType(Type contractType)
    {
        var candidate = contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
        if (!string.IsNullOrWhiteSpace(candidate)
            && !candidate.Contains('/', StringComparison.Ordinal)
            && !candidate.Any(char.IsControl))
        {
            return candidate!;
        }

        return "slot";
    }

    private Task<HttpResponseMessage> SendKernelPostAsync<TPayload>(
        string relativePath,
        TPayload payload,
        JsonTypeInfo<TPayload> payloadType,
        CancellationToken cancellationToken)
        => SendKernelPostAsync(
            relativePath,
            payload,
            payloadType,
            HttpCompletionOption.ResponseContentRead,
            acceptMediaType: null,
            cancellationToken);

    private Task<HttpResponseMessage> SendKernelPostAsync<TPayload>(
        string relativePath,
        TPayload payload,
        JsonTypeInfo<TPayload> payloadType,
        HttpCompletionOption completionOption,
        string? acceptMediaType,
        CancellationToken cancellationToken)
    {
        var endpoint = new Uri(_kernelBaseUri.ToString().TrimEnd('/') + relativePath, UriKind.Absolute);
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, payloadType), Encoding.UTF8, "application/json"),
        };

        if (!string.IsNullOrWhiteSpace(acceptMediaType))
        {
            request.Headers.Accept.TryParseAdd(acceptMediaType);
        }

        if (!string.IsNullOrEmpty(_appToken))
        {
            request.Headers.TryAddWithoutValidation("X-App-Token", _appToken);
        }

        request.Headers.TryAddWithoutValidation("X-Brain-Id", BrainId);
        request.Headers.TryAddWithoutValidation("X-App-Key", AppKey);

        return _httpClient.SendAsync(request, completionOption, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        string path,
        CancellationToken cancellationToken,
        ILogger? logger = null)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var errorMessage = ExtractErrorDetail(detail, logger);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException(errorMessage ?? $"Access denied by kernel sandbox endpoint '{path}'.");
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException(errorMessage ?? $"Resource not found at kernel sandbox endpoint '{path}'.");
        }

        throw new HttpRequestException(
            $"Kernel sandbox endpoint '{path}' failed with status {(int)response.StatusCode} ({response.ReasonPhrase}): {detail}",
            null,
            response.StatusCode);
    }

    private static string? ExtractErrorDetail(string body, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        if (!body.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            return body;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var errorElement)
                && errorElement.ValueKind == JsonValueKind.String)
            {
                return errorElement.GetString();
            }
        }
        catch (JsonException error)
        {
            var effectiveLogger = logger is not null && logger.IsEnabled(LogLevel.Warning)
                ? logger
                : SandboxConsoleLog.For<IntoChatClient>();
            effectiveLogger.LogSwallowed(error, "Parsing sandbox invoke error payload.");
        }

        return body;
    }

    internal sealed class SandboxInvocationSink(IntoChatClient client) : IInvocationSink
    {
        public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(call);
            var slot = string.Equals(target.Key, DefaultSlotKey, StringComparison.Ordinal) ? null : target.Key;
            var argsJson = JsonSerializer.Serialize(call.Arguments, JsonOptions);
            var payload = new SandboxInvokeRequest(call.Contract, call.Method, slot, argsJson);

            using var response = await client.SendKernelPostAsync("/edge/sandbox/invoke", payload, SandboxWireJsonContext.Default.SandboxInvokeRequest, cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "/edge/sandbox/invoke", cancellationToken, client._logger).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("error", out var errorElement)
                    && errorElement.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(errorElement.GetString()))
                {
                    throw new InvalidOperationException(errorElement.GetString());
                }

                if (doc.RootElement.TryGetProperty("resultJson", out var resultJsonElement))
                {
                    var resultJson = resultJsonElement.ValueKind == JsonValueKind.String
                        ? resultJsonElement.GetString()
                        : resultJsonElement.ValueKind == JsonValueKind.Null
                            ? null
                            : resultJsonElement.GetRawText();

                    if (string.IsNullOrWhiteSpace(resultJson))
                    {
                        return null;
                    }

                    using var resultDoc = JsonDocument.Parse(resultJson);
                    return resultDoc.RootElement.Clone();
                }
            }

            return doc.RootElement.Clone();
        }

        public Task Post(NeuronId target, RuntimeInvocation call)
            => Invoke(target, call, CancellationToken.None);

        public async IAsyncEnumerable<JsonElement> Stream(
            NeuronId target,
            RuntimeInvocation call,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(call);
            var slot = string.Equals(target.Key, DefaultSlotKey, StringComparison.Ordinal) ? null : target.Key;
            var argsJson = JsonSerializer.Serialize(call.Arguments, JsonOptions);
            var payload = new SandboxInvokeRequest(call.Contract, call.Method, slot, argsJson);

            using var response = await client.SendKernelPostAsync(
                "/edge/sandbox/invoke",
                payload,
                SandboxWireJsonContext.Default.SandboxInvokeRequest,
                HttpCompletionOption.ResponseHeadersRead,
                "application/x-ndjson",
                cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "/edge/sandbox/invoke", cancellationToken, client._logger).ConfigureAwait(false);

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (string.Equals(mediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (!cancellationToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    using var itemDoc = JsonDocument.Parse(line);
                    if (itemDoc.RootElement.ValueKind == JsonValueKind.Object
                        && itemDoc.RootElement.TryGetProperty("error", out var streamError)
                        && streamError.ValueKind == JsonValueKind.String
                        && itemDoc.RootElement.EnumerateObject().Count() == 1)
                    {
                        throw new InvalidOperationException(streamError.GetString());
                    }

                    yield return itemDoc.RootElement.Clone();
                }

                yield break;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                yield break;
            }

            JsonElement? parsed = null;
            using (var doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("error", out var errorElement)
                        && errorElement.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(errorElement.GetString()))
                    {
                        throw new InvalidOperationException(errorElement.GetString());
                    }

                    if (doc.RootElement.TryGetProperty("resultJson", out var resultJsonElement))
                    {
                        var resultJson = resultJsonElement.ValueKind == JsonValueKind.String
                            ? resultJsonElement.GetString()
                            : resultJsonElement.ValueKind == JsonValueKind.Null
                                ? null
                                : resultJsonElement.GetRawText();

                        if (!string.IsNullOrWhiteSpace(resultJson))
                        {
                            using var resultDoc = JsonDocument.Parse(resultJson);
                            parsed = resultDoc.RootElement.Clone();
                        }
                    }
                }
                else
                {
                    parsed = doc.RootElement.Clone();
                }
            }

            if (parsed is { } element)
            {
                if (element.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in element.EnumerateArray())
                    {
                        yield return item.Clone();
                    }
                }
                else
                {
                    yield return element;
                }
            }
        }
    }

    private sealed record QueuedSignalEvent(
        string Alias,
        string PayloadJson,
        long Sequence,
        NeuronId Publisher,
        DateTimeOffset Timestamp);

    private sealed class SignalSubscription(
        Dictionary<string, Type> aliases,
        string? from,
        ChannelWriter<QueuedSignalEvent> writer)
    {
        public ChannelWriter<QueuedSignalEvent> Writer => writer;

        public bool Matches(QueuedSignalEvent entry)
        {
            if (!aliases.ContainsKey(entry.Alias))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(from))
            {
                return true;
            }

            var publisher = entry.Publisher;
            if (string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
                || string.Equals(publisher.Key, from, StringComparison.Ordinal)
                || string.Equals(publisher.Type, from, StringComparison.Ordinal))
            {
                return true;
            }

            var slash = from.IndexOf('/');
            if (slash > 0)
            {
                var left = from.AsSpan(0, slash);
                var right = from.AsSpan(slash + 1);
                return right.Equals(publisher.Key, StringComparison.Ordinal)
                    && (left.Equals(publisher.Brain.Value, StringComparison.Ordinal)
                        || left.Equals(publisher.Type, StringComparison.Ordinal));
            }

            return false;
        }
    }

    private sealed class AiProxy(SandboxInvocationSink sink, BrainId brainId) : IAi
    {
        private static readonly string ContractName = typeof(IAi).FullName!;
        private readonly BrainId _brainId = brainId;
        private readonly NeuronId _defaultTarget = new(brainId, "ai", DefaultSlotKey);

        public async Task<string> AskAsync(string prompt, string? systemPrompt = null, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            var call = new RuntimeInvocation(
                Behavior: "sandbox",
                Contract: ContractName,
                Key: DefaultSlotKey,
                Method: nameof(AskAsync),
                Arguments:
                [
                    JsonSerializer.SerializeToElement(prompt, JsonOptions),
                    JsonSerializer.SerializeToElement(systemPrompt, JsonOptions),
                ]);

            var result = await sink.Invoke(_defaultTarget, call, cancellationToken).ConfigureAwait(false);
            return result is { } json ? json.Deserialize<string>(JsonOptions) ?? string.Empty : string.Empty;
        }

        public async Task<T> ExtractAsync<T>(string prompt, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            var targetTypeName = typeof(T).FullName ?? typeof(T).Name;
            var target = new NeuronId(_brainId, "ai", targetTypeName);
            var call = new RuntimeInvocation(
                Behavior: "sandbox",
                Contract: ContractName,
                Key: targetTypeName,
                Method: nameof(ExtractAsync),
                Arguments: [JsonSerializer.SerializeToElement(prompt, JsonOptions)]);

            var result = await sink.Invoke(target, call, cancellationToken).ConfigureAwait(false);
            return result is { } json ? json.Deserialize<T>(JsonOptions)! : default!;
        }
    }

    private sealed class TablesProxy(SandboxInvocationSink sink, BrainId brainId) : ITables
    {
        public ITableHandle Table(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return NeuronProxy.Create<ITableHandle>(new NeuronId(brainId, "table", name), sink);
        }
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

/// <summary>
/// Pure <see cref="IBrain"/> implementation backed by DigitalBrain <see cref="NeuronProxy"/>
/// and a single <see cref="IInvocationSink"/> mediating sandbox capability calls and signal streams
/// through the kernel edge gateway.
/// </summary>
public sealed class IntoChatClient : IBrain
{
    internal const string DefaultSlotKey = "slot.default";
    internal static readonly JsonSerializerOptions JsonOptions = JsonSerializerOptions.Web;

    private Uri _kernelBaseUri;
    private string _appToken;
    private readonly HttpClient _httpClient;
    private readonly ILogger? _logger;
    private readonly BrainId _neuronBrainId;
    private readonly SandboxInvocationSink _sink;
    private readonly Lock _signalLock = new();
    private readonly List<SignalSubscription> _subscriptions = [];
    private readonly HashSet<TaskCompletionSource> _inFlightCompletions = [];
    private readonly TaskCompletionSource _subscribedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Exception? _fault;
    private bool _completed;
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
    }

    public string BrainId { get; }
    public BrainId Id => _neuronBrainId;
    public string AppKey { get; }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user scripts with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>() where T : class
    {
        var contractType = typeof(T);
        EnsureInterfaceContract(contractType);
        var defaultKey = ResolveDefaultNeuronKey(contractType);
        var neuronType = ResolveNeuronType(contractType);
        return NeuronProxy.Create<T>(new NeuronId(_neuronBrainId, neuronType, defaultKey), _sink);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user scripts with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var contractType = typeof(T);
        EnsureInterfaceContract(contractType);
        var trimmed = key.Trim();
        if (NeuronId.TryParse(trimmed, out var parsed) && parsed.Brain == _neuronBrainId)
        {
            return NeuronProxy.Create<T>(parsed, _sink);
        }

        var neuronType = ResolveNeuronType(contractType);
        return NeuronProxy.Create<T>(new NeuronId(_neuronBrainId, neuronType, trimmed), _sink);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user scripts with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>(NeuronId id) where T : class
    {
        EnsureInterfaceContract(typeof(T));
        return NeuronProxy.Create<T>(id, _sink);
    }

    public async ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default)
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);

        var signalName = SignalAliasOf(typeof(TSignal));
        var payloadJson = JsonSerializer.Serialize(signal, typeof(TSignal), RuntimeProtocol.OptionsFor(typeof(TSignal)));
        var requestBody = new SandboxSignalRequest(signalName, payloadJson);

        using var response = await SendKernelPostAsync(
            "/edge/sandbox/signals",
            requestBody,
            SandboxWireJsonContext.Default.SandboxSignalRequest,
            HttpCompletionOption.ResponseContentRead,
            acceptMediaType: null,
            ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/signals", ct, _logger).ConfigureAwait(false);
    }

    public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal
        => StreamTypedSignalsAsync<TSignal>(from, ct);

    public IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default)
        => StreamSignalsAsync(signalTypes, from, ct);

    internal void UpdateBindings(Uri kernelBaseUri, string? appToken)
    {
        ArgumentNullException.ThrowIfNull(kernelBaseUri);
        Volatile.Write(ref _kernelBaseUri, kernelBaseUri);
        if (appToken is not null)
        {
            Volatile.Write(ref _appToken, appToken);
        }
    }

    internal async Task WaitForSubscriptionOrExitAsync(Task behaviorTask, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(timeout);
        try
        {
            await await Task.WhenAny(_subscribedTcs.Task, behaviorTask, Task.Delay(Timeout.InfiniteTimeSpan, delayCts.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal async Task<bool> EnqueueSignalEventAsync(
        string signalAlias,
        string? payloadJson,
        long sequence = 0,
        NeuronId? publisher = null,
        DateTimeOffset? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signalAlias);

        List<Task> pendingCompletions;
        lock (_signalLock)
        {
            if (_fault is { } fault)
            {
                ExceptionDispatchInfo.Throw(fault);
            }

            if (_completed)
            {
                return false;
            }

            var resolvedSequence = sequence > 0 ? sequence : Interlocked.Increment(ref _nextSignalSequence);
            var resolvedPublisher = publisher ?? new NeuronId(_neuronBrainId, "brain", "main");
            var resolvedTimestamp = timestamp ?? DateTimeOffset.UtcNow;

            pendingCompletions = [];
            foreach (var subscription in _subscriptions)
            {
                if (!subscription.Matches(signalAlias, resolvedPublisher))
                {
                    continue;
                }

                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var entry = new QueuedSignalEvent(signalAlias, payloadJson ?? "{}", resolvedSequence, resolvedPublisher, resolvedTimestamp, completion);
                if (subscription.Writer.TryWrite(entry))
                {
                    pendingCompletions.Add(completion.Task);
                }
            }
        }

        if (pendingCompletions.Count == 0)
        {
            return false;
        }

        await Task.WhenAll(pendingCompletions).WaitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    internal void MarkCompleted()
    {
        TaskCompletionSource[] completions;
        lock (_signalLock)
        {
            _completed = true;
            completions = [.. _inFlightCompletions];
            _inFlightCompletions.Clear();
        }

        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetResult();
        }
    }

    internal void MarkFaulted(Exception error)
    {
        TaskCompletionSource[] completions;
        lock (_signalLock)
        {
            _fault = error;
            completions = [.. _inFlightCompletions];
            _inFlightCompletions.Clear();
        }

        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetException(error);
        }
    }

    internal void MarkCanceled(CancellationToken ct)
    {
        TaskCompletionSource[] completions;
        lock (_signalLock)
        {
            _completed = true;
            completions = [.. _inFlightCompletions];
            _inFlightCompletions.Clear();
        }

        _subscribedTcs.TrySetResult();
        foreach (var completion in completions)
        {
            completion.TrySetCanceled(ct);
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

        _subscribedTcs.TrySetResult();

        try
        {
            await foreach (var entry in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!typesByAlias.TryGetValue(entry.Alias, out var signalType))
                {
                    entry.Completion.TrySetResult();
                    continue;
                }

                var bytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(entry.PayloadJson) ? "{}" : entry.PayloadJson);
                if (RuntimeProtocol.Deserialize(bytes, signalType) is not Signal decoded)
                {
                    entry.Completion.TrySetResult();
                    continue;
                }

                var bodyCompleted = false;
                lock (_signalLock)
                {
                    _inFlightCompletions.Add(entry.Completion);
                }

                try
                {
                    yield return new BrainEvent<Signal>(
                        entry.Sequence,
                        entry.Publisher,
                        string.Empty,
                        entry.Timestamp,
                        decoded);

                    // Resumes only when the caller's await foreach loop finishes the body and calls MoveNextAsync().
                    bodyCompleted = true;
                    lock (_signalLock)
                    {
                        _inFlightCompletions.Remove(entry.Completion);
                    }
                    entry.Completion.TrySetResult();
                }
                finally
                {
                    if (!bodyCompleted && ct.IsCancellationRequested)
                    {
                        lock (_signalLock)
                        {
                            _inFlightCompletions.Remove(entry.Completion);
                        }
                        entry.Completion.TrySetCanceled(ct);
                    }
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
            while (channel.Reader.TryRead(out var leftover))
            {
                if (ct.IsCancellationRequested)
                {
                    leftover.Completion.TrySetCanceled(ct);
                }
                else
                {
                    lock (_signalLock)
                    {
                        _inFlightCompletions.Add(leftover.Completion);
                    }
                }
            }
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
        HttpCompletionOption completionOption,
        string? acceptMediaType,
        CancellationToken cancellationToken)
    {
        var endpoint = new Uri(Volatile.Read(ref _kernelBaseUri).ToString().TrimEnd('/') + relativePath, UriKind.Absolute);
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, payloadType), Encoding.UTF8, "application/json"),
        };

        if (!string.IsNullOrWhiteSpace(acceptMediaType))
        {
            request.Headers.Accept.TryParseAdd(acceptMediaType);
        }

        var token = Volatile.Read(ref _appToken);
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.TryAddWithoutValidation("X-App-Token", token);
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

            using var response = await client.SendKernelPostAsync(
                "/edge/sandbox/invoke",
                payload,
                SandboxWireJsonContext.Default.SandboxInvokeRequest,
                HttpCompletionOption.ResponseContentRead,
                acceptMediaType: null,
                cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "/edge/sandbox/invoke", cancellationToken, client._logger).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseInvokeResponse(body);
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
            if (ParseInvokeResponse(body) is { } parsed)
            {
                if (parsed.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in parsed.EnumerateArray())
                    {
                        yield return item.Clone();
                    }
                }
                else
                {
                    yield return parsed;
                }
            }
        }

        private static JsonElement? ParseInvokeResponse(string body)
        {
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
    }

    private sealed record QueuedSignalEvent(
        string Alias,
        string PayloadJson,
        long Sequence,
        NeuronId Publisher,
        DateTimeOffset Timestamp,
        TaskCompletionSource Completion);

    private sealed class SignalSubscription(
        Dictionary<string, Type> aliases,
        string? from,
        ChannelWriter<QueuedSignalEvent> writer)
    {
        public ChannelWriter<QueuedSignalEvent> Writer => writer;

        public bool Matches(string alias, NeuronId publisher)
        {
            if (!aliases.ContainsKey(alias))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(from))
            {
                return true;
            }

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
}

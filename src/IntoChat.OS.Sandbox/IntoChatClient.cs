using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Sandbox;

public sealed partial class IntoChatClient : IBrain, IBrainContractBridge
{
    internal const string DefaultSlotKey = "slot.default";
    internal static readonly JsonSerializerOptions JsonOptions = JsonSerializerOptions.Web;

    private Uri _kernelBaseUri;
    private string _appToken;
    private readonly HttpClient _httpClient;
    private readonly ILogger? _logger;
    private readonly TimeProvider _timeProvider;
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
        ILogger? logger = null,
        TimeProvider? timeProvider = null)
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
        _timeProvider = timeProvider ?? TimeProvider.System;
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
        return NeuronProxy.Create<T>(new NeuronId(_neuronBrainId, ResolveNeuronType(contractType), ResolveDefaultNeuronKey(contractType)), _sink);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Sandbox worker executes dynamic user scripts with full reflection.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Sandbox worker requires dynamic DispatchProxy generation.")]
    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var contractType = typeof(T);
        EnsureInterfaceContract(contractType);
        var trimmed = key.Trim();
        return NeuronId.TryParse(trimmed, out var parsed) && parsed.Brain == _neuronBrainId
            ? NeuronProxy.Create<T>(parsed, _sink)
            : NeuronProxy.Create<T>(new NeuronId(_neuronBrainId, ResolveNeuronType(contractType), trimmed), _sink);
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
        using var response = await SendKernelPostAsync("/edge/sandbox/signals", requestBody, SandboxWireJsonContext.Default.SandboxSignalRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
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
        using var timeoutCts = new CancellationTokenSource(timeout, _timeProvider);
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        try
        {
            await await Task.WhenAny(_subscribedTcs.Task, behaviorTask, Task.Delay(Timeout.InfiniteTimeSpan, _timeProvider, delayCts.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger?.LogDebug(ex, "Subscription wait window elapsed for {BrainId}/{AppKey}.", BrainId, AppKey);
        }
        finally
        {
            await delayCts.CancelAsync().ConfigureAwait(false);
        }
    }

    internal Task<HttpResponseMessage> SendKernelPostAsync<TPayload>(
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

    internal static async Task EnsureSuccessAsync(HttpResponseMessage response, string path, CancellationToken ct, ILogger? logger = null)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var detail = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var errorMessage = ExtractErrorDetail(detail, logger);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException(errorMessage ?? $"Access denied by kernel sandbox endpoint '{path}'.");
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException(errorMessage ?? $"Resource not found at kernel sandbox endpoint '{path}'.");
        }

        throw new HttpRequestException($"Kernel sandbox endpoint '{path}' failed with status {(int)response.StatusCode} ({response.ReasonPhrase}): {detail}", null, response.StatusCode);
    }

    private static string? ExtractErrorDetail(string body, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            return string.IsNullOrWhiteSpace(body) ? null : body;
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
            var effectiveLogger = logger is not null && logger.IsEnabled(LogLevel.Warning) ? logger : SandboxConsoleLog.For<IntoChatClient>();
            Warn_Parsing_sandbox_invoke_error_payload(effectiveLogger, error);
        }

        return body;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Parsing sandbox invoke error payload.")]
    private static partial void Warn_Parsing_sandbox_invoke_error_payload(ILogger logger, Exception exception);
}

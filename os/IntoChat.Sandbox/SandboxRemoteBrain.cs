using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Sdk.Sandbox.Wire;

namespace IntoChat.Sandbox;

/// <summary>
/// Out-of-process <see cref="IBrain"/> implementation backed by Kernel <c>/edge/sandbox/*</c> callbacks.
/// Uses <see cref="DispatchProxy"/> strictly inside the JIT <c>IntoChat.OS.Sandbox</c> process.
/// </summary>
internal sealed class SandboxRemoteBrain(
    string brainId,
    string? kernelUrl,
    string? appToken,
    int hopCount,
    IHttpClientFactory httpClientFactory,
    Impulse<Signal>? incomingImpulse = null) : IBrain
{
    internal const string CallbackClientName = "KernelCallback";

    public BrainId Id { get; } = new(brainId);

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        _ = await GetJsonAsync("/edge/sandbox/brain/synapses", ct).ConfigureAwait(false);
        return [];
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => ValueTask.CompletedTask;

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) => ValueTask.CompletedTask;

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var req = new SandboxSignalRequest(
            signal.GetType().FullName ?? signal.GetType().Name,
            JsonSerializer.Serialize(signal, signal.GetType()),
            hopCount + 1);
        using var resp = await PostAsync("/edge/sandbox/brain/send", req, ct).ConfigureAwait(false);
        var ack = await resp.Content.ReadFromJsonAsync<SandboxSignalAckWire>(ct).ConfigureAwait(false);
        return ack is not null && CauseId.TryParse(ack.CauseId, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : CauseId.New();
    }

    public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => SendAsync(signal, ct);

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        var req = new SandboxAskWireRequest(
            request.GetType().FullName ?? request.GetType().Name,
            JsonSerializer.Serialize(request, request.GetType()),
            typeof(TReply).FullName ?? typeof(TReply).Name);
        using var resp = await PostAsync("/edge/sandbox/brain/ask", req, ct).ConfigureAwait(false);
        var wire = await resp.Content.ReadFromJsonAsync<SandboxImpulseWire>(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Sandbox brain ask returned an empty response.");
        var reply = JsonSerializer.Deserialize<TReply>(wire.PayloadJson)
            ?? throw new InvalidOperationException($"Failed to deserialize reply '{typeof(TReply).Name}'.");
        var cause = CauseId.TryParse(wire.CauseId, CultureInfo.InvariantCulture, out var parsed) ? parsed : CauseId.New();
        return new Impulse<TReply>(cause, new NeuronId(Id, "sandbox", "reply"), reply);
    }

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(NeuronId target, Signal request, CancellationToken ct = default) where TReply : Signal
        => AskAsync<TReply>(request, ct);

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, [EnumeratorCancellation] CancellationToken ct = default)
    {
        _ = await SendAsync(signal, ct).ConfigureAwait(false);
        yield break;
    }

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => PropagateAsync(signal, ct);

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>([EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        await Task.CompletedTask.ConfigureAwait(false);
        if (incomingImpulse is { } imp && imp.Signal is TSignal typed)
        {
            yield return new Impulse<TSignal>(imp.Cause, imp.Source, typed);
        }
    }

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal
        => On<TSignal>(ct);

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        var req = new SandboxLearnWireRequest(cause.ToString(), outcome.Valence);
        using var resp = await PostAsync("/edge/sandbox/brain/learn", req, ct).ConfigureAwait(false);
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (!typeof(T).IsInterface)
        {
            throw new InvalidOperationException($"Sandbox brain proxy requires an interface contract, got '{typeof(T).Name}'.");
        }

        var proxy = DispatchProxy.Create<T, SandboxContractProxy>();
        ((SandboxContractProxy)(object)proxy).Initialize(this, typeof(T), id.Key);
        return proxy;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    internal async Task<SandboxInvokeResponse> InvokeContractAsync(string contract, string method, string? slot, string argsJson, CancellationToken ct)
    {
        var req = new SandboxInvokeRequest(contract, method, slot, argsJson);
        using var resp = await PostAsync("/edge/sandbox/invoke", req, ct).ConfigureAwait(false);
        var result = await resp.Content.ReadFromJsonAsync<SandboxInvokeResponse>(ct).ConfigureAwait(false)
            ?? new SandboxInvokeResponse(null, "Empty response from Kernel sandbox invoke.");
        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            throw new InvalidOperationException(result.Error);
        }

        return result;
    }

    private async Task<HttpResponseMessage> PostAsync<TBody>(string path, TBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(kernelUrl))
        {
            throw new InvalidOperationException("KernelUrl is not configured for sandbox callback.");
        }

        var client = httpClientFactory.CreateClient(CallbackClientName);
        using var msg = new HttpRequestMessage(HttpMethod.Post, kernelUrl.TrimEnd('/') + path)
        {
            Content = JsonContent.Create(body),
        };
        if (!string.IsNullOrWhiteSpace(appToken))
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", appToken);
        }

        var resp = await client.SendAsync(msg, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            resp.Dispose();
            throw new InvalidOperationException($"Kernel callback '{path}' failed ({(int)resp.StatusCode}): {err}");
        }

        return resp;
    }

    private async Task<string> GetJsonAsync(string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(kernelUrl))
        {
            return "[]";
        }

        var client = httpClientFactory.CreateClient(CallbackClientName);
        using var msg = new HttpRequestMessage(HttpMethod.Get, kernelUrl.TrimEnd('/') + path);
        if (!string.IsNullOrWhiteSpace(appToken))
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", appToken);
        }

        using var resp = await client.SendAsync(msg, ct).ConfigureAwait(false);
        return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : "[]";
    }
}

internal class SandboxContractProxy : DispatchProxy
{
    private SandboxRemoteBrain _brain = null!;
    private Type _contract = null!;
    private string? _slot;

    internal void Initialize(SandboxRemoteBrain brain, Type contract, string? slot)
    {
        _brain = brain;
        _contract = contract;
        _slot = slot;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var ct = args?.OfType<CancellationToken>().FirstOrDefault() ?? CancellationToken.None;
        var filteredArgs = (args ?? []).Where(static a => a is not CancellationToken).ToArray();
        var argsJson = JsonSerializer.Serialize(filteredArgs);
        var contractName = _contract.FullName ?? _contract.Name;
        var returnType = targetMethod.ReturnType;

        if (returnType == typeof(Task))
        {
            return InvokeVoidAsync(contractName, targetMethod.Name, argsJson, ct);
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var innerType = returnType.GetGenericArguments()[0];
            var helper = typeof(SandboxContractProxy).GetMethod(nameof(InvokeTypedAsync), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(innerType);
            return helper.Invoke(this, [contractName, targetMethod.Name, argsJson, ct]);
        }

        var syncResult = _brain.InvokeContractAsync(contractName, targetMethod.Name, _slot, argsJson, ct).GetAwaiter().GetResult();
        return returnType == typeof(void) || string.IsNullOrWhiteSpace(syncResult.ResultJson)
            ? null
            : JsonSerializer.Deserialize(syncResult.ResultJson, returnType);
    }

    private async Task InvokeVoidAsync(string contract, string method, string argsJson, CancellationToken ct)
        => _ = await _brain.InvokeContractAsync(contract, method, _slot, argsJson, ct).ConfigureAwait(false);

    private async Task<TResult?> InvokeTypedAsync<TResult>(string contract, string method, string argsJson, CancellationToken ct)
    {
        var response = await _brain.InvokeContractAsync(contract, method, _slot, argsJson, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(response.ResultJson)
            ? default
            : JsonSerializer.Deserialize<TResult>(response.ResultJson);
    }
}

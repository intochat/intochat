using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain.Backends;

public sealed class JailedLocalGpuBackend : IComputeBackend
{
    public const string EgressClientName = "computefabric.gpu.jail";

    private readonly GpuNamespaceJailManager _jail;
    private readonly LocalPriorityScheduler _scheduler;
    private readonly IEgress _egress;
    private readonly GpuJailTopology _topology;
    private readonly IEnumerable<ILocalRuntime> _inProcessRuntimes;
    private readonly Uri _jailBaseUri;

    public JailedLocalGpuBackend(
        GpuNamespaceJailManager jail,
        LocalPriorityScheduler scheduler,
        IEgress egress,
        GpuJailTopology? topology = null,
        IEnumerable<ILocalRuntime>? inProcessRuntimes = null,
        Uri? endpointOverride = null)
    {
        _jail = jail ?? throw new ArgumentNullException(nameof(jail));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _egress = egress ?? throw new ArgumentNullException(nameof(egress));
        _topology = topology ?? new GpuJailTopology();
        _inProcessRuntimes = inProcessRuntimes ?? [];
        _jailBaseUri = endpointOverride ?? new Uri($"http://{_topology.JailHostIp}:{_topology.OllamaPort}");
    }

    public ComputeBackendKind Kind => ComputeBackendKind.JailedLocalGpu;

    public GpuJailProcessSpec BuildOllamaJailSpec(string executablePath = "/usr/bin/ollama")
        => new("ollama", executablePath, ["serve"], _topology.VerifiedModelsReadOnlyPath,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OLLAMA_HOST"] = $"{_topology.JailHostIp}:{_topology.OllamaPort}",
                ["OLLAMA_MODELS"] = Path.Combine(_topology.VerifiedModelsReadOnlyPath, "ollama"),
                ["OLLAMA_NOPRUNE"] = "1",
            });

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        var (discoveredModels, probeError) = await ProbeInProcessRuntimesAsync(ct).ConfigureAwait(false);
        return discoveredModels.Count > 0
            ? new ComputeBackendHealth(Kind, true, _jailBaseUri.AbsoluteUri, [.. discoveredModels.Distinct(StringComparer.OrdinalIgnoreCase)], probeError)
            : await ProbeVethEndpointAsync(ct).ConfigureAwait(false);
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _jail.EnsureNamespaceProvisionedAsync(_topology, ct).ConfigureAwait(false);
        using var lease = await _scheduler.AcquireAsync(item.Priority, item.EstimatedVramBytes, ct).ConfigureAwait(false);

        if (item.Scope == MeshScopes.ComputeEmbed)
        {
            return await ExecuteEmbeddingsOverVethAsync(item, lease.ExecutionToken).ConfigureAwait(false);
        }

        return await TryExecuteInProcessAsync(item, lease.ExecutionToken).ConfigureAwait(false)
            ?? await ExecuteChatOverVethAsync(item, lease.ExecutionToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _jail.EnsureNamespaceProvisionedAsync(_topology, ct).ConfigureAwait(false);
        using var lease = await _scheduler.AcquireAsync(item.Priority, item.EstimatedVramBytes, ct).ConfigureAwait(false);
        var execCt = lease.ExecutionToken;

        if (TryGetInProcessChatClient(item.ModelId) is { } chat)
        {
            var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
            await foreach (var update in chat.GetStreamingResponseAsync(msgs, BuildChatOptions(item), execCt).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.Text)) { yield return update.Text; }
            }

            yield break;
        }

        await foreach (var chunk in StreamChatOverVethAsync(item, execCt).ConfigureAwait(false)) { yield return chunk; }
    }

    private async Task<(List<string> Models, string? ProbeError)> ProbeInProcessRuntimesAsync(CancellationToken ct)
    {
        var discovered = new List<string>();
        string? probeError = null;
        foreach (var rt in _inProcessRuntimes)
        {
            try
            {
                var status = await rt.Probe(ct).ConfigureAwait(false);
                if (status.Reachable)
                {
                    await foreach (var card in rt.Installed(ct).ConfigureAwait(false))
                    {
                        discovered.Add(card.Id.Value);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                probeError = ex.Message;
            }
        }

        return (discovered, probeError);
    }

    private async Task<ComputeBackendHealth> ProbeVethEndpointAsync(CancellationToken ct)
    {
        try
        {
            using var client = _egress.Client(EgressClientName);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var resp = await client.GetAsync(new Uri(_jailBaseUri, "/v1/models"), cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ComputeBackendHealth(Kind, Reachable: false, _jailBaseUri.AbsoluteUri, [], $"HTTP {(int)resp.StatusCode}");
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            var list = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiModelsListResp);
            var ids = list?.Data?.Select(static m => m.Id).Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];
            return new ComputeBackendHealth(Kind, Reachable: true, _jailBaseUri.AbsoluteUri, ids);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return new ComputeBackendHealth(Kind, Reachable: false, _jailBaseUri.AbsoluteUri, [], ex.Message);
        }
    }

    private IChatClient? TryGetInProcessChatClient(string modelId)
    {
        var model = new ModelId(modelId);
        foreach (var rt in _inProcessRuntimes)
        {
            if (rt.Chat(model) is { } chat) { return chat; }
        }

        return null;
    }

    private async Task<ComputeExecutionResult?> TryExecuteInProcessAsync(ComputeWorkItem item, CancellationToken execCt)
    {
        if (TryGetInProcessChatClient(item.ModelId) is not { } chat) { return null; }
        var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
        var resp = await chat.GetResponseAsync(msgs, BuildChatOptions(item), execCt).ConfigureAwait(false);
        return new ComputeExecutionResult(
            item.RequestId,
            Kind,
            resp.Text ?? string.Empty,
            Embeddings: null,
            PromptTokens: (int)(resp.Usage?.InputTokenCount ?? 0),
            CompletionTokens: (int)(resp.Usage?.OutputTokenCount ?? 0));
    }

    private static string? ParseSseDelta(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) { return null; }
        var data = line["data:".Length..].Trim();
        if (data == "[DONE]") { return "\0"; }
        if (data.Length == 0) { return null; }
        var parsed = JsonSerializer.Deserialize(data, ComputeBackendOpenAiJsonContext.Default.OpenAiChatResp);
        return parsed?.Choices?.FirstOrDefault()?.Delta?.Content ?? parsed?.Choices?.FirstOrDefault()?.Message?.Content;
    }

    private async IAsyncEnumerable<string> StreamChatOverVethAsync(ComputeWorkItem item, [EnumeratorCancellation] CancellationToken execCt)
    {
        using var client = _egress.Client(EgressClientName);
        using var req = BuildChatRequest(item, stream: true);
        using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, execCt).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(execCt).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(execCt).ConfigureAwait(false) is { } line)
        {
            var delta = ParseSseDelta(line);
            if (delta == "\0") { yield break; }
            if (!string.IsNullOrEmpty(delta)) { yield return delta; }
        }
    }

    private async Task<ComputeExecutionResult> ExecuteChatOverVethAsync(ComputeWorkItem item, CancellationToken ct)
    {
        using var client = _egress.Client(EgressClientName);
        using var req = BuildChatRequest(item, stream: false);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiChatResp);
        var text = parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
        return new ComputeExecutionResult(item.RequestId, Kind, text, null, parsed?.Usage?.PromptTokens ?? 0, parsed?.Usage?.CompletionTokens ?? 0);
    }

    private HttpRequestMessage BuildJsonPost(string relativePath, byte[] body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, new Uri(_jailBaseUri, relativePath))
        {
            Content = new ByteArrayContent(body),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return req;
    }

    private async Task<ComputeExecutionResult> ExecuteEmbeddingsOverVethAsync(ComputeWorkItem item, CancellationToken ct)
    {
        using var client = _egress.Client(EgressClientName);
        var body = JsonSerializer.SerializeToUtf8Bytes(new OpenAiEmbedReq(item.ModelId, item.Inputs), ComputeBackendOpenAiJsonContext.Default.OpenAiEmbedReq);
        using var req = BuildJsonPost("/v1/embeddings", body);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiEmbedResp);
        var vectors = parsed?.Data?.Select(static d => d.Embedding).ToArray() ?? [];
        return new ComputeExecutionResult(item.RequestId, Kind, string.Empty, vectors, parsed?.Usage?.PromptTokens ?? 0, 0);
    }

    private HttpRequestMessage BuildChatRequest(ComputeWorkItem item, bool stream)
    {
        var payload = new OpenAiChatReq(item.ModelId, [.. item.Inputs.Select(static i => new OpenAiChatMsg("user", i))], item.MaxTokens, item.Temperature, stream);
        return BuildJsonPost("/v1/chat/completions", JsonSerializer.SerializeToUtf8Bytes(payload, ComputeBackendOpenAiJsonContext.Default.OpenAiChatReq));
    }

    private static ChatOptions BuildChatOptions(ComputeWorkItem item)
        => new() { MaxOutputTokens = item.MaxTokens, Temperature = item.Temperature };
}

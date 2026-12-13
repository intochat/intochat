using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain.Backends;

internal sealed record OpenAiChatMsg(string Role, string Content);

internal sealed record OpenAiChatReq(
    string Model,
    OpenAiChatMsg[] Messages,
    [property: JsonPropertyName("max_tokens")] int? MaxTokens = null,
    float? Temperature = null,
    bool Stream = false);

internal sealed record OpenAiChatChoiceDelta(string? Content);

internal sealed record OpenAiChatChoice(OpenAiChatMsg? Message, OpenAiChatChoiceDelta? Delta);

internal sealed record OpenAiChatUsage(
    [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
    [property: JsonPropertyName("completion_tokens")] int CompletionTokens);

internal sealed record OpenAiChatResp(OpenAiChatChoice[]? Choices, OpenAiChatUsage? Usage);

internal sealed record OpenAiEmbedReq(string Model, string[] Input);

internal sealed record OpenAiEmbedData(float[] Embedding);

internal sealed record OpenAiEmbedResp(OpenAiEmbedData[]? Data, OpenAiChatUsage? Usage);

internal sealed record OpenAiModelItem(string Id);

internal sealed record OpenAiModelsListResp(OpenAiModelItem[]? Data);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenAiChatReq))]
[JsonSerializable(typeof(OpenAiChatResp))]
[JsonSerializable(typeof(OpenAiEmbedReq))]
[JsonSerializable(typeof(OpenAiEmbedResp))]
[JsonSerializable(typeof(OpenAiModelsListResp))]
internal sealed partial class ComputeBackendOpenAiJsonContext : JsonSerializerContext;

/// <summary>
/// Tier-0 local GPU / NPU backend running inside offline <c>intochat-gpu-ns</c> (<c>10.254.0.2:11435</c> on Sovereign Linux,
/// or <see cref="ILocalRuntime"/> / loopback on Desktop dev hosts), scheduled through <see cref="LocalPriorityScheduler"/>.
/// Uses <see cref="IEgress"/> exclusively (<c>EgressFacts</c>: zero raw <c>HttpClient</c> allocations).
/// </summary>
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
        => new(
            WorkerName: "ollama",
            ExecutablePath: executablePath,
            Arguments: ["serve"],
            WorkingDirectory: _topology.VerifiedModelsReadOnlyPath,
            EnvironmentVariables: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OLLAMA_HOST"] = $"{_topology.JailHostIp}:{_topology.OllamaPort}",
                ["OLLAMA_MODELS"] = Path.Combine(_topology.VerifiedModelsReadOnlyPath, "ollama"),
                ["OLLAMA_NOPRUNE"] = "1",
            });

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        // Check registered local runtimes first (OllamaRuntime / LlamaCppRuntime / SherpaOnnxRuntime)
        var discoveredModels = new List<string>();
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
                        discoveredModels.Add(card.Id.Value);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                probeError = ex.Message;
            }
        }

        if (discoveredModels.Count > 0)
        {
            return new ComputeBackendHealth(Kind, Reachable: true, _jailBaseUri.AbsoluteUri, [.. discoveredModels.Distinct(StringComparer.OrdinalIgnoreCase)], probeError);
        }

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

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _jail.EnsureNamespaceProvisionedAsync(_topology, ct).ConfigureAwait(false);
        using var lease = await _scheduler.AcquireAsync(item.Priority, item.EstimatedVramBytes, ct).ConfigureAwait(false);
        var execCt = lease.ExecutionToken;

        if (item.Scope == MeshScopes.ComputeEmbed)
        {
            return await ExecuteEmbeddingsOverVethAsync(item, execCt).ConfigureAwait(false);
        }

        // Try registered local runtime IChatClient if available
        foreach (var rt in _inProcessRuntimes)
        {
            var chat = rt.Chat(new IntoChat.OS.Modules.AI.Models.ModelId(item.ModelId));
            if (chat is not null)
            {
                var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
                var resp = await chat.GetResponseAsync(
                    msgs,
                    new ChatOptions { MaxOutputTokens = item.MaxTokens, Temperature = item.Temperature },
                    execCt).ConfigureAwait(false);
                return new ComputeExecutionResult(
                    item.RequestId,
                    Kind,
                    resp.Text ?? string.Empty,
                    Embeddings: null,
                    PromptTokens: (int)(resp.Usage?.InputTokenCount ?? 0),
                    CompletionTokens: (int)(resp.Usage?.OutputTokenCount ?? 0));
            }
        }

        return await ExecuteChatOverVethAsync(item, execCt).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _jail.EnsureNamespaceProvisionedAsync(_topology, ct).ConfigureAwait(false);
        using var lease = await _scheduler.AcquireAsync(item.Priority, item.EstimatedVramBytes, ct).ConfigureAwait(false);
        var execCt = lease.ExecutionToken;

        foreach (var rt in _inProcessRuntimes)
        {
            var chat = rt.Chat(new IntoChat.OS.Modules.AI.Models.ModelId(item.ModelId));
            if (chat is not null)
            {
                var msgs = item.Inputs.Select(static t => new ChatMessage(ChatRole.User, t)).ToList();
                await foreach (var update in chat.GetStreamingResponseAsync(
                    msgs,
                    new ChatOptions { MaxOutputTokens = item.MaxTokens, Temperature = item.Temperature },
                    execCt).ConfigureAwait(false))
                {
                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        yield return update.Text;
                    }
                }

                yield break;
            }
        }

        using var client = _egress.Client(EgressClientName);
        var payload = new OpenAiChatReq(
            Model: item.ModelId,
            Messages: [.. item.Inputs.Select(static i => new OpenAiChatMsg("user", i))],
            MaxTokens: item.MaxTokens,
            Temperature: item.Temperature,
            Stream: true);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(_jailBaseUri, "/v1/chat/completions"))
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload, ComputeBackendOpenAiJsonContext.Default.OpenAiChatReq)),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, execCt).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(execCt).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(execCt).ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line["data:".Length..].Trim();
            if (data == "[DONE]" || data.Length == 0)
            {
                if (data == "[DONE]") { yield break; }
                continue;
            }

            var parsed = JsonSerializer.Deserialize(data, ComputeBackendOpenAiJsonContext.Default.OpenAiChatResp);
            var text = parsed?.Choices?.FirstOrDefault()?.Delta?.Content ?? parsed?.Choices?.FirstOrDefault()?.Message?.Content;
            if (!string.IsNullOrEmpty(text))
            {
                yield return text;
            }
        }
    }

    private async Task<ComputeExecutionResult> ExecuteChatOverVethAsync(ComputeWorkItem item, CancellationToken ct)
    {
        using var client = _egress.Client(EgressClientName);
        var payload = new OpenAiChatReq(
            Model: item.ModelId,
            Messages: [.. item.Inputs.Select(static i => new OpenAiChatMsg("user", i))],
            MaxTokens: item.MaxTokens,
            Temperature: item.Temperature,
            Stream: false);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(_jailBaseUri, "/v1/chat/completions"))
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload, ComputeBackendOpenAiJsonContext.Default.OpenAiChatReq)),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiChatResp);
        var text = parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
        return new ComputeExecutionResult(
            item.RequestId,
            Kind,
            text,
            Embeddings: null,
            PromptTokens: parsed?.Usage?.PromptTokens ?? 0,
            CompletionTokens: parsed?.Usage?.CompletionTokens ?? 0);
    }

    private async Task<ComputeExecutionResult> ExecuteEmbeddingsOverVethAsync(ComputeWorkItem item, CancellationToken ct)
    {
        using var client = _egress.Client(EgressClientName);
        var payload = new OpenAiEmbedReq(item.ModelId, item.Inputs);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(_jailBaseUri, "/v1/embeddings"))
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload, ComputeBackendOpenAiJsonContext.Default.OpenAiEmbedReq)),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiEmbedResp);
        var vectors = parsed?.Data?.Select(static d => d.Embedding).ToArray() ?? [];
        return new ComputeExecutionResult(
            item.RequestId,
            Kind,
            string.Empty,
            Embeddings: vectors,
            PromptTokens: parsed?.Usage?.PromptTokens ?? 0,
            CompletionTokens: 0);
    }
}

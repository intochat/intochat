using System.Text.Json;
using IntoChat.OS.Kernel.Mcp.Tools;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

internal static class BrainTrainingMcpHarness
{
    public const string Relay = "training.relay";
    public const string Transform = "training.transform";
    public const string Sink = "training.sink";
    public const string StrictSink = "training.strict_sink";
    public const string Echo = "training.echo";

    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public static string NewBrainId(string tag)
    {
        var raw = $"train-{tag}-{Guid.NewGuid():N}";
        return raw.Length <= 24 ? raw : raw[..24];
    }

    public static Uri ResolveBaseUrl()
    {
        var env = Environment.GetEnvironmentVariable("INTOCHAT_LIVE_OS_URL");
        if (!string.IsNullOrWhiteSpace(env) && Uri.TryCreate(env.Trim(), UriKind.Absolute, out var uri))
        {
            return uri;
        }

        return new Uri("http://127.0.0.1:5155");
    }

    public static Task<McpClient> ConnectAsync(CancellationToken ct = default)
    {
        var baseUrl = ResolveBaseUrl();
        var http = new HttpClient { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(60) };
        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(baseUrl, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: ct);
    }

    public static async Task<JsonDocument> CallJsonAsync(
        McpClient client,
        string tool,
        IReadOnlyDictionary<string, object?> args,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(tool, args, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{tool}' failed: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{tool}' returned empty payload.");
        return JsonDocument.Parse(text);
    }

    public static async Task<T> CallAsync<T>(
        McpClient client,
        string tool,
        IReadOnlyDictionary<string, object?> args,
        CancellationToken ct)
    {
        using var doc = await CallJsonAsync(client, tool, args, ct);
        var value = doc.RootElement.Deserialize<T>(Json);
        Assert.NotNull(value);
        return value!;
    }

    public static Task<BrainMountResult> MountAsync(McpClient client, string brainId, string neuronType, string neuronKey, CancellationToken ct)
        => CallAsync<BrainMountResult>(client, "brain_mount_neuron", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["neuronType"] = neuronType,
            ["neuronKey"] = neuronKey,
        }, ct);

    public static Task<BrainSynapseDto> ConnectSynapseAsync(
        McpClient client,
        string brainId,
        string synapseId,
        string sourceType,
        string? sourceKey,
        string targetType,
        string? targetKey,
        string mode = "for",
        float baseWeight = 0.7f,
        float personalDelta = 0f,
        bool isPlastic = false,
        string? signalType = null,
        string? knowledgeId = null,
        CancellationToken ct = default)
        => CallAsync<BrainSynapseDto>(client, "brain_connect_synapse", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["synapseId"] = synapseId,
            ["sourceType"] = sourceType,
            ["sourceKey"] = sourceKey,
            ["targetType"] = targetType,
            ["targetKey"] = targetKey,
            ["mode"] = mode,
            ["baseWeight"] = baseWeight,
            ["personalDelta"] = personalDelta,
            ["isPlastic"] = isPlastic,
            ["signalType"] = signalType,
            ["knowledgeId"] = knowledgeId,
        }, ct);

    public static Task<BrainSynapseDto[]> DisconnectSynapseAsync(McpClient client, string brainId, string synapseId, CancellationToken ct)
        => CallAsync<BrainSynapseDto[]>(client, "brain_disconnect_synapse", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["synapseId"] = synapseId,
        }, ct);

    public static Task<BrainSynapseDto[]> GetSynapsesAsync(McpClient client, string brainId, string? knowledgeId = null, CancellationToken ct = default)
        => CallAsync<BrainSynapseDto[]>(client, "brain_get_synapses", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["knowledgeId"] = knowledgeId,
        }, ct);

    public static Task<BrainPropagateResult> PropagateAsync(
        McpClient client,
        string brainId,
        string signalKind = "training",
        string channel = "default",
        string payload = "ping",
        string? tag = null,
        CancellationToken ct = default)
        => CallAsync<BrainPropagateResult>(client, "brain_propagate_signal", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["signalKind"] = signalKind,
            ["channel"] = channel,
            ["payload"] = payload,
            ["tag"] = tag,
        }, ct);

    public static Task<BrainLearnResult> LearnAsync(McpClient client, string brainId, string causeId, float valence, CancellationToken ct)
        => CallAsync<BrainLearnResult>(client, "brain_learn_outcome", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["causeId"] = causeId,
            ["valence"] = valence,
        }, ct);

    public static Task<BrainMergeResult> MergeKnowledgeAsync(
        McpClient client,
        string brainId,
        string knowledgeId,
        string? synapsesJson = null,
        string policy = "PreferPersonalDelta",
        string operation = "merge",
        CancellationToken ct = default)
        => CallAsync<BrainMergeResult>(client, "brain_merge_knowledge", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
            ["knowledgeId"] = knowledgeId,
            ["synapsesJson"] = synapsesJson,
            ["policy"] = policy,
            ["operation"] = operation,
        }, ct);

    public static Task<BrainReloadResult> ReloadFromPostgresAsync(McpClient client, string brainId, CancellationToken ct)
        => CallAsync<BrainReloadResult>(client, "brain_reload_from_postgres", new Dictionary<string, object?>
        {
            ["brainId"] = brainId,
        }, ct);

    public static string SerializeInputs(params BrainSynapseInputDto[] inputs)
        => JsonSerializer.Serialize(inputs, Json);
}

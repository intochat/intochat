using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.AI;
using Polly;
using Polly.Retry;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkAccelerator(
    NvidiaSparkClusterService cluster,
    SparkStatusCache status,
    IHttpClientFactory httpClientFactory) : IRuntimeAccelerator
{
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 1, Delay = TimeSpan.FromMilliseconds(200) })
        .Build();

    public RuntimeId RuntimeId => RuntimeId.NvidiaSpark;
    public string DisplayName => "NVIDIA DGX Spark / ThinkStation PGX Cluster";
    public string EndpointOrPath => cluster.Options.VllmEndpoint.ToString();

    public int GetEffectivePriority(HardwareCapabilityProfile hardware) => cluster.Options.HostMode ? 310 : 0;

    public ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
    {
        if (!cluster.Options.HostMode || !cluster.Options.Enabled)
        {
            return ValueTask.FromResult(RuntimeHealth.Unavailable("PGX Anchor host mode disabled."));
        }

        var health = status.GetHealth();
        return ValueTask.FromResult(health.Backends.DeepSeekV4Flash
            ? RuntimeHealth.Ready(health.Summary)
            : RuntimeHealth.Unavailable(health.Summary));
    }

    public bool Supports(ModelId modelId, ModelAbilities required)
    {
        if (!cluster.Options.HostMode) { return false; }
        if ((required & (ModelAbilities.Hear | ModelAbilities.Embed)) != 0) { return false; }

        var id = modelId.Value;
        return id.StartsWith("nvidia-spark/", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "deepseek-v4-flash", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "muse-glimmer-1.5-uncensored", StringComparison.OrdinalIgnoreCase);
    }

    public IChatClient CreateChatClient(ModelId modelId)
    {
        var inner = new NvidiaSparkChatClient(httpClientFactory, cluster.Options.VllmEndpoint, modelId.Value, _pipeline);
        return new ChatClientBuilder(inner)
            .UseOpenTelemetry(sourceName: "IntoChat.AI")
            .Build();
    }
}

internal sealed class NvidiaSparkChatClient(
    IHttpClientFactory httpClientFactory,
    Uri endpoint,
    string modelId,
    ResiliencePipeline pipeline) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Nvidia.Spark", endpoint, modelId);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var req = new SparkChatReqWire(
            modelId,
            [.. list.Select(static m => new SparkChatMsgWire(m.Role.Value, m.Text))],
            Stream: false,
            options?.Temperature,
            options?.MaxOutputTokens);

        var text = await pipeline.ExecuteAsync(async ct =>
        {
            var client = httpClientFactory.CreateClient(NvidiaSparkClusterService.HttpClientName);
            using var content = new StringContent(
                JsonSerializer.Serialize(req, NvidiaSparkJsonContext.Default.SparkChatReqWire),
                Encoding.UTF8,
                "application/json");
            using var resp = await client.PostAsync(new Uri(endpoint, "/v1/chat/completions"), content, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize(body, NvidiaSparkJsonContext.Default.SparkChatRespWire);
            return parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
        }, cancellationToken).ConfigureAwait(false);

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { ModelId = modelId };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var resp = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(resp.Text))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, resp.Text) { ModelId = modelId };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose() { }
}

internal sealed class NvidiaSparkSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        NvidiaSparkSoftware.PackageId,
        "NVIDIA DGX Spark / ThinkStation PGX Cluster",
        "cpu",
        [
            new SettingField("nvidia-spark.hostMode", "Enable PGX Anchor Host Mode (:8000 Gateway + UDP Discovery)", "toggle", "Expose paired PGX vLLM, on-demand Muse/FLUX, and Concentus PersonaPlex bridge inside IntoChat.Kernel."),
            new SettingField("nvidia-spark.enabled", "Enable NVIDIA Spark Acceleration", "toggle", "Route Intochat AI turns through paired 2x GB10 unified memory nodes."),
        ],
        SettingsSectionId.Ai);
}

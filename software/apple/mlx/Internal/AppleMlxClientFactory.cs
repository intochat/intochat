using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Settings;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace Apple.Software.Mlx.Internal;

internal interface IMlxSidecarTransport
{
    ValueTask<(bool Available, string Summary)> ProbeAsync(CancellationToken ct = default);

    Task<string> CompleteChatAsync(
        string modelId,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default);

    IAsyncEnumerable<string> StreamChatAsync(
        string modelId,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default);

    IAsyncEnumerable<byte[]> StreamCaramel2Pcm48KhzAsync(
        string text,
        string? voiceId,
        float speed,
        CancellationToken ct = default);
}

internal sealed record MlxChatMessageWire(string Role, string Content);

internal sealed record MlxChatRequestWire(string Model, MlxChatMessageWire[] Messages, bool Stream, float? Temperature, int? MaxTokens);

internal sealed record MlxChatChoiceDeltaWire(string? Content);

internal sealed record MlxChatChoiceWire(MlxChatMessageWire? Message, MlxChatChoiceDeltaWire? Delta);

internal sealed record MlxChatResponseWire(MlxChatChoiceWire[]? Choices);

internal sealed record MlxTtsRequestWire(string Model, string Input, string Voice, float Speed, int SampleRateHz);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MlxChatRequestWire))]
[JsonSerializable(typeof(MlxChatResponseWire))]
[JsonSerializable(typeof(MlxTtsRequestWire))]
internal sealed partial class AppleMlxJsonContext : JsonSerializerContext;

internal sealed class HttpMlxSidecarTransport(
    IHttpClientFactory httpClientFactory,
    IOptions<AppleMlxOptions>? options = null) : IMlxSidecarTransport
{
    public const string HttpClientName = "AppleMlxSidecar";
    private readonly AppleMlxOptions _options = options?.Value ?? new AppleMlxOptions();

    public async ValueTask<(bool Available, string Summary)> ProbeAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.OSArchitecture != Architecture.Arm64)
        {
            return (false, "Apple MLX requires macOS on Apple Silicon (Arm64).");
        }

        if (!_options.Enabled)
        {
            return (false, "Apple MLX disabled by configuration.");
        }

        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var resp = await client.GetAsync("/health", ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode
                ? (true, $"Apple MLX ready ({_options.SidecarBinaryName} · zero-Python mlx-c)")
                : (false, $"Apple MLX sidecar returned HTTP {(int)resp.StatusCode}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, "Apple MLX sidecar not running; falling back to llama.cpp / CPU ONNX.");
        }
    }

    public async Task<string> CompleteChatAsync(
        string modelId,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        var wire = new MlxChatRequestWire(
            modelId,
            [.. messages.Select(static m => new MlxChatMessageWire(m.Role.Value, m.Text ?? string.Empty))],
            Stream: false,
            options?.Temperature,
            options?.MaxOutputTokens);
        var json = JsonSerializer.Serialize(wire, AppleMlxJsonContext.Default.MlxChatRequestWire);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await client.PostAsync("/v1/chat/completions", content, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(body, AppleMlxJsonContext.Default.MlxChatResponseWire);
        return parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
    }

    public async IAsyncEnumerable<string> StreamChatAsync(
        string modelId,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var full = await CompleteChatAsync(modelId, messages, options, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(full))
        {
            yield return full;
        }
    }

    public async IAsyncEnumerable<byte[]> StreamCaramel2Pcm48KhzAsync(
        string text,
        string? voiceId,
        float speed,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        var wire = new MlxTtsRequestWire("caramel-2", text, voiceId ?? "studio-warm", speed, Caramel2MlxTtsSynthesizer.SampleRateHz);
        var json = JsonSerializer.Serialize(wire, AppleMlxJsonContext.Default.MlxTtsRequestWire);
        using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/audio/speech/pcm48k")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[3_840]; // 40 ms @ 48 kHz mono 16-bit PCM
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            var chunk = new byte[read];
            Buffer.BlockCopy(buffer, 0, chunk, 0, read);
            yield return chunk;
        }
    }
}

internal sealed class AppleMlxClientFactory(
    IMlxSidecarTransport transport,
    IOptions<AppleMlxOptions>? options = null,
    HardwareCapabilityProfile? hardwareOverride = null,
    TimeProvider? clock = null) : IRuntimeAccelerator
{
    private readonly AppleMlxOptions _options = options?.Value ?? new AppleMlxOptions();
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder
    {
        TimeProvider = clock ?? TimeProvider.System,
    }
    .AddRetry(new RetryStrategyOptions
    {
        MaxRetryAttempts = 1,
        Delay = TimeSpan.FromMilliseconds(150),
        BackoffType = DelayBackoffType.Constant,
        ShouldHandle = new PredicateBuilder().Handle<TimeoutException>(),
    })
    .Build();

    public RuntimeId RuntimeId => RuntimeId.AppleMlx;

    public string DisplayName => "Apple Silicon MLX (Zero-Python mlx-c)";

    public string EndpointOrPath => _options.SidecarEndpoint.ToString().TrimEnd('/');

    public int GetEffectivePriority(HardwareCapabilityProfile hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        if (!_options.Enabled)
        {
            return 0;
        }

        var isMetal = (hardware.Accelerators ?? []).Contains(Accelerator.Metal);
        var minMem = (long)(_options.MinUnifiedMemoryBytes * 0.93);
        return isMetal && hardware.RamBytes >= minMem ? 100 : 0;
    }

    public async ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return RuntimeHealth.Unavailable("Apple MLX disabled.");
        }

        if (hardwareOverride is not null)
        {
            if (GetEffectivePriority(hardwareOverride) <= 0)
            {
                return RuntimeHealth.Unavailable("Apple Silicon (>=16 GB Unified Memory) required; falling back to llama.cpp / CPU ONNX.");
            }
        }
        else if (!OperatingSystem.IsMacOS() || RuntimeInformation.OSArchitecture != Architecture.Arm64)
        {
            return RuntimeHealth.Unavailable("Apple MLX requires macOS on Apple Silicon (Arm64).");
        }

        var (available, summary) = await transport.ProbeAsync(ct).ConfigureAwait(false);
        return available
            ? RuntimeHealth.Ready(summary)
            : RuntimeHealth.Unavailable(summary);
    }

    public bool Supports(ModelId modelId, ModelAbilities required)
    {
        if ((required & (ModelAbilities.Hear | ModelAbilities.Embed)) != 0)
        {
            return false;
        }

        var id = modelId.Value;
        return id.StartsWith("mlx/", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("apple-mlx/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "caramel-2", StringComparison.OrdinalIgnoreCase)
            || !id.Contains('/', StringComparison.Ordinal);
    }

    public IChatClient CreateChatClient(ModelId modelId)
    {
        var normalized = modelId.Value.StartsWith("mlx/", StringComparison.OrdinalIgnoreCase)
            ? modelId.Value["mlx/".Length..]
            : modelId.Value.StartsWith("apple-mlx/", StringComparison.OrdinalIgnoreCase)
                ? modelId.Value["apple-mlx/".Length..]
                : modelId.Value;

        var inner = new AppleMlxChatClient(transport, normalized, _options.SidecarEndpoint, _pipeline);
        return new ChatClientBuilder(inner)
            .UseOpenTelemetry(sourceName: "IntoChat.AI")
            .Build();
    }
}

internal sealed class AppleMlxChatClient(
    IMlxSidecarTransport transport,
    string modelId,
    Uri endpoint,
    ResiliencePipeline pipeline) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Apple.Mlx", endpoint, modelId);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var text = await pipeline.ExecuteAsync(
            async ct => await transport.CompleteChatAsync(modelId, list, options, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = modelId,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        await foreach (var delta in transport.StreamChatAsync(modelId, list, options, cancellationToken).ConfigureAwait(false))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, delta)
            {
                ModelId = modelId,
            };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;
    }

    public void Dispose()
    {
    }
}

internal sealed class AppleMlxSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        AppleMlxSoftware.PackageId,
        "Apple Silicon MLX & Caramel-2 Voice Pack",
        "sparkles",
        [
            new SettingField("apple-mlx.caramel2.install", "Install Caramel-2 48 kHz Studio Voice Pack (2.4 GB · Apache-2.0)", "action", "1-click zero-Python mlx-c studio 48 kHz neural voice pack routed through IModelProvisioner."),
            new SettingField("apple-mlx.enabled", "Enable Apple MLX Metal Acceleration", "toggle", "Prioritize native mlx-c inference on Apple Silicon Macs (>=16 GB Unified Memory)."),
        ],
        SettingsSectionId.Voice);
}

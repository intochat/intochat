using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Settings;
using IntoChat.Telemetry;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using FoundryChatMessage = Betalgo.Ranul.OpenAI.ObjectModels.RequestModels.ChatMessage;

namespace Microsoft.Software.FoundryLocal.Internal;

internal interface IFoundryLocalBackend
{
    ValueTask<(bool HasNpu, string Summary)> ProbeNpuAsync(CancellationToken ct = default);

    Task<string> CompleteAsync(
        string modelAlias,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default);

    IAsyncEnumerable<string> StreamCompleteAsync(
        string modelAlias,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default);
}

internal sealed class FoundryLocalSdkBackend(
    IOptions<FoundryLocalOptions>? options = null,
    ILogger<FoundryLocalSdkBackend>? logger = null) : IFoundryLocalBackend
{
    private readonly FoundryLocalOptions _options = options?.Value ?? new FoundryLocalOptions();
    private readonly ILogger _logger = logger ?? NullLogger<FoundryLocalSdkBackend>.Instance;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public async ValueTask<(bool HasNpu, string Summary)> ProbeNpuAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, "Foundry Local NPU requires Windows 11 24H2+.");
        }

        if (!_options.Enabled)
        {
            return (false, "Foundry Local disabled by configuration.");
        }

        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            var eps = FoundryLocalManager.Instance.DiscoverEps();
            var npuEp = eps.FirstOrDefault(static ep =>
                ep.Name.Contains("QNN", StringComparison.OrdinalIgnoreCase)
                || ep.Name.Contains("VitisAI", StringComparison.OrdinalIgnoreCase)
                || ep.Name.Contains("OpenVINO", StringComparison.OrdinalIgnoreCase)
                || ep.Name.Contains("NPU", StringComparison.OrdinalIgnoreCase));

            return npuEp is not null
                ? (true, $"Foundry Local NPU ready ({npuEp.Name} · {_options.DefaultModelAlias} · 0 W dGPU)")
                : (false, "No NPU execution provider detected; falling back to llama.cpp.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Foundry Local NPU probe unavailable on this host.");
            return (false, "Foundry Local runtime unavailable; falling back to llama.cpp.");
        }
    }

    public async Task<string> CompleteAsync(
        string modelAlias,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var model = await catalog.GetModelAsync(modelAlias, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Foundry Local model '{modelAlias}' not found in catalog.");
        await model.LoadAsync(ct).ConfigureAwait(false);

#pragma warning disable CS0618
        var chatClient = await model.GetChatClientAsync(ct).ConfigureAwait(false);
        ApplySettings(chatClient, options);
        var response = await chatClient.CompleteChatAsync(ToFoundryMessages(messages), ct).ConfigureAwait(false);
#pragma warning restore CS0618
        return response.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
    }

    public async IAsyncEnumerable<string> StreamCompleteAsync(
        string modelAlias,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var model = await catalog.GetModelAsync(modelAlias, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Foundry Local model '{modelAlias}' not found in catalog.");
        await model.LoadAsync(ct).ConfigureAwait(false);

#pragma warning disable CS0618
        var chatClient = await model.GetChatClientAsync(ct).ConfigureAwait(false);
        ApplySettings(chatClient, options);
        await foreach (var chunk in chatClient.CompleteChatStreamingAsync(ToFoundryMessages(messages), ct).ConfigureAwait(false))
#pragma warning restore CS0618
        {
            var delta = chunk.Choices?.FirstOrDefault()?.Delta?.Content;
            if (!string.IsNullOrEmpty(delta))
            {
                yield return delta;
            }
        }
    }

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (FoundryLocalManager.IsInitialized)
        {
            return;
        }

        await _initGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (FoundryLocalManager.IsInitialized)
            {
                return;
            }

            var config = new Configuration
            {
                AppName = _options.AppName,
                ModelCacheDir = _options.ModelCacheDirectory,
            };
            await FoundryLocalManager.CreateAsync(config, _logger, ct).ConfigureAwait(false);
        }
        finally
        {
            _initGate.Release();
        }
    }

#pragma warning disable CS0618
    private static void ApplySettings(OpenAIChatClient chatClient, ChatOptions? options)
#pragma warning restore CS0618
    {
        if (options?.Temperature is { } temp) { chatClient.Settings.Temperature = temp; }
        if (options?.MaxOutputTokens is { } maxTokens) { chatClient.Settings.MaxTokens = maxTokens; }
        if (options?.TopP is { } topP) { chatClient.Settings.TopP = topP; }
    }

    private static FoundryChatMessage[] ToFoundryMessages(IReadOnlyList<ChatMessage> messages)
    {
        var result = new FoundryChatMessage[messages.Count];
        for (var i = 0; i < messages.Count; i++)
        {
            var msg = messages[i];
            var text = msg.Text ?? string.Empty;
            result[i] = msg.Role == ChatRole.System
                ? FoundryChatMessage.FromSystem(text)
                : msg.Role == ChatRole.Assistant
                    ? FoundryChatMessage.FromAssistant(text)
                    : FoundryChatMessage.FromUser(text);
        }

        return result;
    }
}

internal sealed class FoundryLocalClientFactory(
    IFoundryLocalBackend backend,
    IOptions<FoundryLocalOptions>? options = null,
    HardwareCapabilityProfile? hardwareOverride = null,
    TimeProvider? clock = null) : IRuntimeAccelerator
{
    private readonly FoundryLocalOptions _options = options?.Value ?? new FoundryLocalOptions();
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

    public RuntimeId RuntimeId => RuntimeId.FoundryLocal;

    public string DisplayName => "Foundry Local (Copilot+ NPU)";

    public string EndpointOrPath => "in-process://foundry-local/npu";

    public int GetEffectivePriority(HardwareCapabilityProfile hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        if (!_options.Enabled)
        {
            return 0;
        }

        var hasNpu = (hardware.Accelerators ?? []).Contains(Accelerator.Npu);
        if (!hasNpu)
        {
            return 0;
        }

        return hardware.IsOnBattery && _options.PreferNpuOnBattery ? 100 : 95;
    }

    public async ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return RuntimeHealth.Unavailable("Foundry Local disabled.");
        }

        if (hardwareOverride is not null && !(hardwareOverride.Accelerators ?? []).Contains(Accelerator.Npu))
        {
            return RuntimeHealth.Unavailable("No NPU detected; falling back to llama.cpp.");
        }

        var (hasNpu, summary) = await backend.ProbeNpuAsync(ct).ConfigureAwait(false);
        return hasNpu
            ? RuntimeHealth.Ready(summary)
            : RuntimeHealth.Unavailable(summary);
    }

    public bool Supports(ModelId modelId, ModelAbilities required)
    {
        if ((required & (ModelAbilities.Hear | ModelAbilities.Speak | ModelAbilities.Embed)) != 0)
        {
            return false;
        }

        var id = modelId.Value;
        return id.StartsWith("foundry-local/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "phi-4-mini", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, _options.DefaultModelAlias, StringComparison.OrdinalIgnoreCase);
    }

    public IChatClient CreateChatClient(ModelId modelId)
    {
        var alias = modelId.Value.StartsWith("foundry-local/", StringComparison.OrdinalIgnoreCase)
            ? modelId.Value["foundry-local/".Length..]
            : string.IsNullOrWhiteSpace(modelId.Value) ? _options.DefaultModelAlias : modelId.Value;

        var inner = new FoundryLocalChatClient(backend, alias, _pipeline);
        return new ChatClientBuilder(inner)
            .UseOpenTelemetry(sourceName: "IntoChat.AI")
            .Build();
    }
}

internal sealed class FoundryLocalChatClient(
    IFoundryLocalBackend backend,
    string modelAlias,
    ResiliencePipeline pipeline) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Microsoft.FoundryLocal", new Uri("in-process://foundry-local/npu"), modelAlias);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var text = await pipeline.ExecuteAsync(
            async ct => await backend.CompleteAsync(modelAlias, list, options, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = modelAlias,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var sb = new StringBuilder();
        await foreach (var delta in backend.StreamCompleteAsync(modelAlias, list, options, cancellationToken).ConfigureAwait(false))
        {
            sb.Append(delta);
            yield return new ChatResponseUpdate(ChatRole.Assistant, delta)
            {
                ModelId = modelAlias,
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

internal sealed class FoundryLocalSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        FoundryLocalSoftware.PackageId,
        "Foundry Local (Copilot+ NPU)",
        "cpu",
        [
            new SettingField("foundry-local.enabled", "Enable Copilot+ NPU Acceleration", "toggle", "Prioritize Phi-4-mini (MIT) on Windows NPU without waking the dGPU."),
            new SettingField("foundry-local.prefer-battery", "Prefer NPU on Battery", "toggle", "Automatically route lightweight IModelFabric turns to NPU when running on battery."),
        ],
        SettingsSectionId.Ai);
}

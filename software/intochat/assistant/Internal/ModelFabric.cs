using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Media;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal;

[StatelessWorker]
[GrainType(IModelFabric.TypeName)]
internal sealed class ModelFabric(
    IProviderChatClientFactory clientFactory,
    IntoChat.Sdk.Sandbox.Hosting.SovereignHome home,
    IntoChatInferenceHttpClient? intoChatHttp = null,
    IOptions<AssistantOptions>? options = null,
    IPerceptionPort? perception = null) : Neuron, IModelFabric
{
    public async Task<ModelFabricCapabilitiesDto> DescribeCapabilitiesAsync(CancellationToken ct = default)
    {
        var router = await TryReadRouterAsync(ct);
        var modes = new List<ModelModeDescriptorDto>();
        if (router?.AvailableModes is { Length: > 0 })
        {
            modes.AddRange(router.AvailableModes);
        }

        if (perception is not null)
        {
            try
            {
                var perceptionModes = await perception.DescribeModesAsync(ct);
                var existing = new HashSet<string>(modes.Select(static m => m.ModeId), StringComparer.OrdinalIgnoreCase);
                foreach (var pm in perceptionModes)
                {
                    if (existing.Add(pm.ModeId))
                    {
                        modes.Add(pm);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var backing = !string.IsNullOrWhiteSpace(router?.ClusterSummary)
            ? router.ClusterSummary!
            : string.IsNullOrWhiteSpace(router?.ActiveRouteSummary)
                ? "Auto"
                : router.ActiveRouteSummary;

        return new ModelFabricCapabilitiesDto(backing, [.. modes], router?.ClusterSummary);
    }

    public async Task<ModelReply> CompleteAsync(FabricChatRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, request.Role, request.ExplicitModel, router, ct);
        var messages = BuildMessages(request);
        var chatOptions = BuildChatOptions(request, router, modelId);
        var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken: ct);
        var reasoning = string.Concat(response.Messages.SelectMany(static m => m.Contents).OfType<TextReasoningContent>().Select(static r => r.Text));
        return new ModelReply(response.Text ?? string.Empty, modelId, string.IsNullOrEmpty(reasoning) ? null : reasoning);
    }

    public async IAsyncEnumerable<ModelDelta> StreamAsync(
        FabricChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, request.Role, request.ExplicitModel, router, ct);
        var messages = BuildMessages(request);
        var chatOptions = BuildChatOptions(request, router, modelId);

        await foreach (var update in client.GetStreamingResponseAsync(messages, chatOptions, cancellationToken: ct))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextReasoningContent reasoning && !string.IsNullOrEmpty(reasoning.Text))
                {
                    yield return new ModelDelta(reasoning.Text, IsReasoning: true, ModelId: modelId);
                }
                else if (content is TextContent text && !string.IsNullOrEmpty(text.Text))
                {
                    yield return new ModelDelta(text.Text, IsReasoning: false, ModelId: modelId);
                }
            }
        }
    }

    public async Task<string> ClassifyJsonAsync(
        string prompt,
        string jsonSchema,
        string? systemPrompt = null,
        ModelRole role = ModelRole.Light,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, _) = await clientFactory.CreateAsync(Id.Brain, role, explicitModel: null, router, ct);
        var combinedSystem = string.IsNullOrWhiteSpace(systemPrompt)
            ? $"Respond ONLY with valid JSON matching this schema:\n{jsonSchema}"
            : $"{systemPrompt}\n\nRespond ONLY with valid JSON matching this schema:\n{jsonSchema}";

        var messages = new List<ChatMessage>(2)
        {
            new(ChatRole.System, combinedSystem),
            new(ChatRole.User, prompt),
        };

        ChatOptions? chatOptions = null;
        if (TryParseJsonSchema(jsonSchema, out var schemaElement))
        {
            chatOptions = new ChatOptions
            {
                MaxOutputTokens = 1024,
                ResponseFormat = ChatResponseFormat.ForJsonSchema(
                    schemaElement,
                    schemaName: "classification_result",
                    schemaDescription: "Structured JSON classification result"),
            };
        }

        var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken: ct);
        return UnwrapJsonPayload(response.Text);
    }

    private static string UnwrapJsonPayload(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }

            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }

            trimmed = trimmed.Trim();
        }

        return trimmed;
    }

    public Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default)
        => RequirePerception().TranscribeAsync(clip, options, ct);

    public IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        CancellationToken ct = default)
        => RequirePerception().StreamTranscribeAsync(pcm16Stream, options, ct);

    public IAsyncEnumerable<AudioChunk> SynthesizeAsync(string text, TtsOptions? options = null, CancellationToken ct = default)
        => RequirePerception().SynthesizeAsync(text, options, ct);

    public Task<VoiceSessionHandle> OpenVoiceSessionAsync(VoiceSessionConfig config, CancellationToken ct = default)
        => RequirePerception().OpenVoiceSessionAsync(config, ct);

    public async Task<ImageGenerationResult> GenerateImageAsync(IntoChat.Sdk.AI.Media.ImageGenerationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);

        var router = await TryReadRouterAsync(ct);
        var endpoint = !string.IsNullOrWhiteSpace(router?.IntoChatEndpoint)
            && Uri.TryCreate(router.IntoChatEndpoint, UriKind.Absolute, out var parsed)
            ? parsed
            : options?.Value.IntoChatEndpoint ?? SparkClusterStore.TryResolveStoredEndpoint(home.RootPath);
        if (endpoint is null || intoChatHttp is null)
        {
            throw new InvalidOperationException("image_generation_unavailable: Configure IntoChat Spark server URL in Settings -> AI & Providers to generate images.");
        }

        var model = string.IsNullOrWhiteSpace(request.Model)
            ? (string.IsNullOrWhiteSpace(options?.Value.IntoChatImageModel) ? "flux-schnell" : options.Value.IntoChatImageModel.Trim())
            : request.Model.Trim();
        var size = string.IsNullOrWhiteSpace(request.Size) ? "1024x1024" : request.Size.Trim();

        var v1Base = IntoChatClusterDiscovery.EnsureV1Base(endpoint);
        var target = new Uri(v1Base, "images/generations");

        using var ms = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("model", model);
            writer.WriteString("prompt", request.Prompt);
            writer.WriteString("size", size);
            writer.WriteNumber("n", 1);
            writer.WriteString("response_format", "b64_json");
            writer.WriteEndObject();
        }

        using var content = new StringContent(Encoding.UTF8.GetString(ms.ToArray()), Encoding.UTF8, "application/json");
        using var response = await intoChatHttp.Http.PostAsync(target, content, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errBody = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Image generation failed with HTTP {(int)response.StatusCode}: {errBody}");
        }

        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Array
            && data.GetArrayLength() > 0)
        {
            var first = data[0];
            if (first.TryGetProperty("b64_json", out var b64Prop))
            {
                var b64 = b64Prop.GetString();
                if (!string.IsNullOrWhiteSpace(b64))
                {
                    var png = Convert.FromBase64String(b64);
                    return new ImageGenerationResult(Guid.NewGuid(), new MediaPayload(png, "image/png"), model);
                }
            }
        }

        throw new InvalidOperationException("image_generation_invalid_response: Server did not return b64_json image payload.");
    }

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default)
        => RequirePerception().EmbedAsync(inputs, targetDimensions, ct);

    private IPerceptionPort RequirePerception()
        => perception ?? throw new InvalidOperationException("perception_unavailable: IntoChat.Software.Perception is not registered in this host.");

    private static List<ChatMessage> BuildMessages(FabricChatRequest request)
    {
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, request.SystemPrompt));
        }

        if (request.ImageBytes is { Length: > 0 })
        {
            messages.Add(new ChatMessage(
                ChatRole.User,
                [new TextContent(request.Prompt), new DataContent(request.ImageBytes, request.MediaType)]));
        }
        else
        {
            messages.Add(new ChatMessage(ChatRole.User, request.Prompt));
        }

        return messages;
    }

    private static ChatOptions? BuildChatOptions(
        FabricChatRequest request,
        ProviderRouterSnapshotDto? router,
        string resolvedModel)
    {
        var minThinkingTokens = IsThinkingRoute(router, resolvedModel, request.ExplicitModel?.Value) ? 1024 : (int?)null;
        var maxTokens = request.MaxOutputTokens is { } requested
            ? (minThinkingTokens is { } floor ? Math.Max(requested, floor) : requested)
            : (int?)null;

        return maxTokens is null && request.Temperature is null
            ? null
            : new ChatOptions
            {
                MaxOutputTokens = maxTokens,
                Temperature = request.Temperature,
            };
    }

    private static bool IsThinkingRoute(
        ProviderRouterSnapshotDto? router,
        string resolvedModel,
        string? explicitModel)
    {
        var target = string.IsNullOrWhiteSpace(explicitModel) ? resolvedModel : explicitModel.Trim();
        if (router?.Providers is { Length: > 0 })
        {
            foreach (var provider in router.Providers)
            {
                foreach (var model in provider.Models)
                {
                    if (string.Equals(model.ModelId, target, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(model.ModelId, resolvedModel, StringComparison.OrdinalIgnoreCase))
                    {
                        if (model.HasCapability("thinking") || model.HasCapability("reasoning"))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        if (router?.AvailableModes is { Length: > 0 })
        {
            var deepMode = router.AvailableModes.FirstOrDefault(static m =>
                string.Equals(m.ModeId, "intochat/deep", StringComparison.OrdinalIgnoreCase));
            if (deepMode is not null
                && (string.Equals(target, "intochat/auto", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(target, "intochat/deep", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(target, deepMode.ModelId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(resolvedModel, deepMode.ModelId, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseJsonSchema(string? jsonSchema, out JsonElement schemaElement)
    {
        schemaElement = default;
        if (string.IsNullOrWhiteSpace(jsonSchema))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonSchema);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            schemaElement = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<ProviderRouterSnapshotDto?> TryReadRouterAsync(CancellationToken ct)
    {
        try
        {
            return await Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey)).ReadRouterAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}

internal static class StructuredJsonClassifier
{
    internal static bool TryDeserialize<T>(string json, JsonSerializerOptions options, out T? result)
    {
        if (string.IsNullOrWhiteSpace(json) || !options.TryGetTypeInfo<T>(out var typeInfo) || typeInfo is null)
        {
            result = default;
            return false;
        }

        try
        {
            result = JsonSerializer.Deserialize(json, typeInfo);
            return result is not null;
        }
        catch (JsonException)
        {
            result = default;
            return false;
        }
    }
}

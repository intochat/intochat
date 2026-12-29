using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal;

internal abstract class TextModelBase(IProviderChatClientFactory clientFactory) : Neuron, ITextModel
{
    protected abstract ModelRole Role { get; }

    public async Task<ModelReply> AskAsync(ModelPrompt request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
        var messages = BuildMessages(request);
        var options = BuildChatOptions(request);
        var response = await client.GetResponseAsync(messages, options, cancellationToken: ct);
        var reasoning = string.Concat(response.Messages.SelectMany(static m => m.Contents).OfType<TextReasoningContent>().Select(static r => r.Text));
        return new ModelReply(response.Text ?? string.Empty, modelId, string.IsNullOrEmpty(reasoning) ? null : reasoning);
    }

    public async IAsyncEnumerable<ModelDelta> StreamAsync(
        ModelPrompt request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
        var messages = BuildMessages(request);
        var options = BuildChatOptions(request);

        await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken: ct))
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

    public async Task<string> ClassifyJsonAsync(string prompt, string jsonSchema, string? systemPrompt = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, _) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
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
                ResponseFormat = ChatResponseFormat.ForJsonSchema(
                    schemaElement,
                    schemaName: "classification_result",
                    schemaDescription: "Structured JSON classification result"),
            };
        }

        var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken: ct);
        return response.Text ?? string.Empty;
    }

    public async Task<ResolvedModelInfo> DescribeAsync(CancellationToken ct = default)
    {
        var router = await TryReadRouterAsync(ct);
        var binding = router?.RoleBindings?.FirstOrDefault(b => b.Role == Role);
        return binding is { IsReady: true }
            ? new ResolvedModelInfo(
                binding.ResolvedModelId,
                binding.ResolvedDisplayName,
                $"{Role} · {binding.EngineLabel}",
                IsLocal: binding.EngineLabel is "Ollama" or "Local")
            : new ResolvedModelInfo(
                $"intochat/{Role.ToString().ToLowerInvariant()}",
                $"{Role} Model",
                "Not configured",
                IsLocal: false);
    }

    private static List<ChatMessage> BuildMessages(ModelPrompt request)
    {
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, request.SystemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.Prompt));
        return messages;
    }

    private static ChatOptions? BuildChatOptions(ModelPrompt request)
        => request.MaxOutputTokens is null && request.Temperature is null
            ? null
            : new ChatOptions
            {
                MaxOutputTokens = request.MaxOutputTokens,
                Temperature = request.Temperature,
            };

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

[StatelessWorker]
[GrainType(ILightModel.TypeName)]
internal sealed class LightModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), ILightModel
{
    protected override ModelRole Role => ModelRole.Light;
}

[StatelessWorker]
[GrainType(IMediumModel.TypeName)]
internal sealed class MediumModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), IMediumModel
{
    protected override ModelRole Role => ModelRole.Medium;
}

[StatelessWorker]
[GrainType(IHardModel.TypeName)]
internal sealed class HardModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), IHardModel
{
    protected override ModelRole Role => ModelRole.Hard;
}

[StatelessWorker]
[GrainType(IVisionModel.TypeName)]
internal sealed class VisionModel(IProviderChatClientFactory clientFactory) : Neuron, IVisionModel
{
    public async Task<ModelReply> InspectAsync(VisionPrompt request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, ModelRole.Vision, explicitModel: null, routerSnapshot: null, ct);
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, request.SystemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, [new TextContent(request.Prompt), new DataContent(request.ImageBytes, request.MediaType)]));
        var response = await client.GetResponseAsync(messages, cancellationToken: ct);
        return new ModelReply(response.Text ?? string.Empty, modelId);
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

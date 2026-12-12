using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Connections;

/// <summary>
/// Projects connected <see cref="IInferenceConnection"/> neurons (such as NVIDIA DGX Spark, vLLM, NIM, or custom LAN Ollama servers)
/// into <see cref="ModelCard"/>s and builds zero-token <see cref="Microsoft.Extensions.AI"/> clients over the connection neuron.
/// </summary>
internal sealed class InferenceConnectionClients(
    INeuronProxies? neurons = null,
    EdgeAuthority? edge = null,
    ILogger<InferenceConnectionClients>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InferenceConnectionClients>.Instance;

    public async Task<InferenceNodeView[]> ListNodesAsync(BrainId brain, CancellationToken ct)
    {
        if (neurons is null || brain.IsSystem || string.IsNullOrWhiteSpace(brain.Value))
        {
            return [];
        }

        try
        {
            using var _ = EnterModuleIfUnstamped(brain);
            var view = await neurons.Get<IConnectionCatalog>(IConnectionCatalog.Id(brain.Value)).Project().WaitAsync(ct).ConfigureAwait(false);
            var aiRows = (view.Rows ?? [])
                .Where(static r => string.Equals(r.ConnectorId, IInferenceConnection.ConnectorId, StringComparison.Ordinal))
                .ToArray();
            if (aiRows.Length == 0)
            {
                return [];
            }

            var nodes = new List<InferenceNodeView>(aiRows.Length);
            foreach (var row in aiRows)
            {
                var node = await neurons
                    .Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, row.ConnectionId))
                    .ReadNode(ct)
                    .ConfigureAwait(false);
                nodes.Add(node);
            }

            return [.. nodes];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not enumerate IInferenceConnection nodes for brain {BrainId}.", brain.Value);
            return [];
        }
    }

    public async Task<ModelCard[]> ListModelCardsAsync(BrainId brain, CancellationToken ct)
    {
        var nodes = await ListNodesAsync(brain, ct).ConfigureAwait(false);
        if (nodes.Length == 0)
        {
            return [];
        }

        var cards = new List<ModelCard>();
        foreach (var node in nodes)
        {
            if (node.Status != ConnectionStatus.Connected)
            {
                continue;
            }

            var where = node.Kind == InferenceNodeKind.LocalServer ? Where.Device : Where.Server;
            foreach (var m in node.Models)
            {
                cards.Add(new ModelCard(
                    Id: IInferenceConnection.ModelIdOf(node.ConnectionId, m.Id),
                    Provider: AiProvider.OpenAICompatible,
                    Family: node.Title,
                    Name: $"{m.Name} ({node.Title})",
                    Where: where,
                    Can: m.Can,
                    Tier: m.Tier,
                    ContextWindowTokens: m.ContextWindowTokens));
            }
        }

        return [.. cards];
    }

    public IChatClient CreateChatClient(BrainId brain, string connectionId, string rawModelId)
    {
        if (neurons is null)
        {
            throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.");
        }

        var proxy = neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));
        return new NodeNeuronChatClient(proxy, brain, rawModelId, edge);
    }

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(BrainId brain, string connectionId, string rawModelId)
    {
        if (neurons is null)
        {
            throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.");
        }

        var proxy = neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));
        return new NodeNeuronEmbeddingGenerator(proxy, brain, rawModelId, edge);
    }

    public ISpeechToTextClient CreateSpeechToTextClient(BrainId brain, string connectionId, string rawModelId)
    {
        if (neurons is null)
        {
            throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.");
        }

        var proxy = neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));
        return new NodeNeuronSpeechToTextClient(proxy, brain, rawModelId, edge);
    }

    public ITextToSpeechClient CreateTextToSpeechClient(BrainId brain, string connectionId, string rawModelId)
    {
        if (neurons is null)
        {
            throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.");
        }

        var proxy = neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));
        return new NodeNeuronTextToSpeechClient(proxy, brain, rawModelId, edge);
    }

    private IDisposable? EnterModuleIfUnstamped(BrainId brain)
        => edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;

    private sealed class NodeNeuronChatClient(
        IInferenceConnection connection,
        BrainId brain,
        string modelId,
        EdgeAuthority? edge) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(messages);
            var turnMessages = new List<InferenceChatTurnMessage>();
            foreach (var msg in messages)
            {
                var fcs = msg.Contents.OfType<FunctionCallContent>().ToArray();
                var frs = msg.Contents.OfType<FunctionResultContent>().ToArray();
                if (fcs.Length > 0)
                {
                    foreach (var fc in fcs)
                    {
                        turnMessages.Add(new InferenceChatTurnMessage(
                            "assistant",
                            msg.Text ?? string.Empty,
                            fc.CallId,
                            fc.Name,
                            fc.Arguments is null ? "{}" : JsonSerializer.Serialize(fc.Arguments)));
                    }
                }
                else if (frs.Length > 0)
                {
                    foreach (var fr in frs)
                    {
                        turnMessages.Add(new InferenceChatTurnMessage(
                            "tool",
                            fr.Result?.ToString() ?? string.Empty,
                            fr.CallId));
                    }
                }
                else
                {
                    turnMessages.Add(new InferenceChatTurnMessage(msg.Role.Value, msg.Text ?? string.Empty));
                }
            }

            InferenceChatToolSpec[]? toolSpecs = null;
            if (options?.Tools is { Count: > 0 } tools)
            {
                toolSpecs = tools
                    .OfType<AIFunctionDeclaration>()
                    .Select(static f => new InferenceChatToolSpec(f.Name, f.Description, f.JsonSchema.GetRawText()))
                    .ToArray();
            }

            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
            var reply = await connection.CompleteChat(
                new InferenceChatRequest(
                    options?.ModelId ?? modelId,
                    [.. turnMessages],
                    toolSpecs,
                    options?.MaxOutputTokens,
                    options?.Temperature),
                cancellationToken).ConfigureAwait(false);

            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(reply.Text))
            {
                contents.Add(new TextContent(reply.Text));
            }

            foreach (var tc in reply.ToolCalls)
            {
                Dictionary<string, object?>? args = null;
                if (!string.IsNullOrWhiteSpace(tc.ArgumentsJson))
                {
                    try { args = JsonSerializer.Deserialize<Dictionary<string, object?>>(tc.ArgumentsJson); }
                    catch (JsonException) { args = null; }
                }
                contents.Add(new FunctionCallContent(tc.CallId, tc.Name, args));
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
            {
                ModelId = modelId,
                Usage = reply.InputTokens is not null || reply.OutputTokens is not null
                    ? new UsageDetails { InputTokenCount = reply.InputTokens, OutputTokenCount = reply.OutputTokens }
                    : null,
            };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(messages);
            var req = BuildTurnRequest(messages, modelId, options);
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;

            await foreach (var delta in connection.StreamChat(req, cancellationToken).ConfigureAwait(false))
            {
                var contents = new List<AIContent>();
                if (!string.IsNullOrEmpty(delta.TextDelta))
                {
                    contents.Add(new TextContent(delta.TextDelta));
                }

                if (delta.ToolCalls is { Length: > 0 } calls)
                {
                    foreach (var tc in calls)
                    {
                        Dictionary<string, object?>? args = null;
                        if (!string.IsNullOrWhiteSpace(tc.ArgumentsJson))
                        {
                            try { args = JsonSerializer.Deserialize<Dictionary<string, object?>>(tc.ArgumentsJson); }
                            catch (JsonException) { args = null; }
                        }
                        contents.Add(new FunctionCallContent(tc.CallId, tc.Name, args));
                    }
                }

                if (delta.InputTokens is not null || delta.OutputTokens is not null)
                {
                    contents.Add(new UsageContent(new UsageDetails
                    {
                        InputTokenCount = delta.InputTokens,
                        OutputTokenCount = delta.OutputTokens,
                    }));
                }

                if (contents.Count > 0)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, contents) { ModelId = modelId };
                }
            }
        }

        private static InferenceChatRequest BuildTurnRequest(
            IEnumerable<ChatMessage> messages,
            string fallbackModelId,
            ChatOptions? options)
        {
            var turnMessages = new List<InferenceChatTurnMessage>();
            foreach (var msg in messages)
            {
                var fcs = msg.Contents.OfType<FunctionCallContent>().ToArray();
                var frs = msg.Contents.OfType<FunctionResultContent>().ToArray();
                if (fcs.Length > 0)
                {
                    foreach (var fc in fcs)
                    {
                        turnMessages.Add(new InferenceChatTurnMessage(
                            "assistant",
                            msg.Text ?? string.Empty,
                            fc.CallId,
                            fc.Name,
                            fc.Arguments is null ? "{}" : JsonSerializer.Serialize(fc.Arguments)));
                    }
                }
                else if (frs.Length > 0)
                {
                    foreach (var fr in frs)
                    {
                        turnMessages.Add(new InferenceChatTurnMessage(
                            "tool",
                            fr.Result?.ToString() ?? string.Empty,
                            fr.CallId));
                    }
                }
                else
                {
                    turnMessages.Add(new InferenceChatTurnMessage(msg.Role.Value, msg.Text ?? string.Empty));
                }
            }

            InferenceChatToolSpec[]? toolSpecs = null;
            if (options?.Tools is { Count: > 0 } tools)
            {
                toolSpecs = tools
                    .OfType<AIFunctionDeclaration>()
                    .Select(static f => new InferenceChatToolSpec(f.Name, f.Description, f.JsonSchema.GetRawText()))
                    .ToArray();
            }

            return new InferenceChatRequest(
                options?.ModelId ?? fallbackModelId,
                [.. turnMessages],
                toolSpecs,
                options?.MaxOutputTokens,
                options?.Temperature);
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class NodeNeuronEmbeddingGenerator(
        IInferenceConnection connection,
        BrainId brain,
        string modelId,
        EdgeAuthority? edge) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(values);
            var inputs = values.ToArray();
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
            var vectors = await connection.GenerateEmbeddings(options?.ModelId ?? modelId, inputs, cancellationToken).ConfigureAwait(false);
            return [.. vectors.Select(static v => new Embedding<float>(v))];
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class NodeNeuronSpeechToTextClient(
        IInferenceConnection connection,
        BrainId brain,
        string modelId,
        EdgeAuthority? edge) : ISpeechToTextClient
    {
        public async Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(audioSpeechStream);
            using var ms = new MemoryStream();
            await audioSpeechStream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
            var text = await connection.TranscribeAudio(options?.ModelId ?? modelId, ms.ToArray(), options?.SpeechLanguage, cancellationToken).ConfigureAwait(false);
            return new SpeechToTextResponse(text) { ModelId = modelId };
        }

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var res = await GetTextAsync(audioSpeechStream, options, cancellationToken).ConfigureAwait(false);
            yield return new SpeechToTextResponseUpdate(res.Text) { ModelId = modelId };
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class NodeNeuronTextToSpeechClient(
        IInferenceConnection connection,
        BrainId brain,
        string modelId,
        EdgeAuthority? edge) : ITextToSpeechClient
    {
        public async Task<TextToSpeechResponse> GetAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(text);
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
            var pcm24 = await connection.SynthesizeSpeech(options?.ModelId ?? modelId, text, options?.VoiceId, cancellationToken).ConfigureAwait(false);
            return new TextToSpeechResponse([new DataContent(pcm24, "audio/pcm;rate=24000")]) { ModelId = modelId };
        }

        public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var res = await GetAudioAsync(text, options, cancellationToken).ConfigureAwait(false);
            yield return new TextToSpeechResponseUpdate(res.Contents) { ModelId = modelId };
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }
}

using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace IntoChat.Modules.AI.Connections;

internal sealed partial class InferenceConnectionClients(
    INeuronProxies? neurons = null,
    OpenAiEndpointClientFactory? clientFactory = null,
    CallerAuthority? edge = null,
    ILogger<InferenceConnectionClients>? logger = null)
{
    private readonly OpenAiEndpointClientFactory _clientFactory = clientFactory ?? new OpenAiEndpointClientFactory();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InferenceConnectionClients>.Instance;

    public async Task<InferenceNodeView[]> ListNodesAsync(BrainId brain, CancellationToken ct)
    {
        if (neurons is null || brain.IsSystem || string.IsNullOrWhiteSpace(brain.Value)) { return []; }
        try
        {
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(InoSoftware.ModuleName, brain)) : null;
            var view = await neurons.Get<IConnectionCatalog>(IConnectionCatalog.Id(brain.Value)).Project().WaitAsync(ct).ConfigureAwait(false);
            var aiRows = (view.Rows ?? []).Where(static r => string.Equals(r.ConnectorId, IInferenceConnection.ConnectorId, StringComparison.Ordinal)).ToArray();
            if (aiRows.Length == 0) { return []; }

            var nodes = new List<InferenceNodeView>(aiRows.Length);
            foreach (var row in aiRows)
            {
                nodes.Add(await neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, row.ConnectionId)).ReadNode(ct).ConfigureAwait(false));
            }
            return [.. nodes];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogListNodesFailed(_logger, ex, brain.Value);
            return [];
        }
    }

    public async Task<ModelCard[]> ListModelCardsAsync(BrainId brain, CancellationToken ct)
    {
        var nodes = await ListNodesAsync(brain, ct).ConfigureAwait(false);
        if (nodes.Length == 0) { return []; }

        var cards = new List<ModelCard>();
        foreach (var node in nodes)
        {
            if (node.Status != ConnectionStatus.Connected) { continue; }
            var where = node.Kind == InferenceNodeKind.LocalServer ? Where.Device : Where.Server;
            foreach (var m in node.Models)
            {
                cards.Add(new ModelCard(IInferenceConnection.ModelIdOf(node.ConnectionId, m.Id), AiProvider.OpenAICompatible, node.Title, $"{m.Name} ({node.Title})", where, m.Can, m.Tier, ContextWindowTokens: m.ContextWindowTokens));
            }
        }
        return [.. cards];
    }

    public async Task<IChatClient> CreateChatClientAsync(BrainId brain, string connectionId, string rawModelId, CancellationToken ct)
        => (await CreateOpenAiClientAsync(brain, connectionId, ct).ConfigureAwait(false))
            .GetChatClient(rawModelId)
            .AsIChatClient();

    public async Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGeneratorAsync(BrainId brain, string connectionId, string rawModelId, CancellationToken ct)
        => (await CreateOpenAiClientAsync(brain, connectionId, ct).ConfigureAwait(false))
            .GetEmbeddingClient(rawModelId)
            .AsIEmbeddingGenerator();

    public async Task<ISpeechToTextClient> CreateSpeechToTextClientAsync(BrainId brain, string connectionId, string rawModelId, CancellationToken ct)
        => (await CreateOpenAiClientAsync(brain, connectionId, ct).ConfigureAwait(false))
            .GetAudioClient(rawModelId)
            .AsISpeechToTextClient();

    public async Task<ITextToSpeechClient> CreateTextToSpeechClientAsync(BrainId brain, string connectionId, string rawModelId, CancellationToken ct)
        => (await CreateOpenAiClientAsync(brain, connectionId, ct).ConfigureAwait(false))
            .GetAudioClient(rawModelId)
            .AsITextToSpeechClient();

    private async Task<OpenAIClient> CreateOpenAiClientAsync(BrainId brain, string connectionId, CancellationToken ct)
    {
        var proxy = neurons is null
            ? throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.")
            : neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));

        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(InoSoftware.ModuleName, brain)) : null;
        var resolved = await proxy.ResolveEndpoint(ct).ConfigureAwait(false);
        var spec = new OpenAiEndpointSpec(
            new Uri(resolved.BaseV1Url, UriKind.Absolute),
            _ => ValueTask.FromResult(resolved.BearerToken),
            InferenceConnectionNeuron.HttpClientName);
        return await _clientFactory.CreateAsync(spec, ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not enumerate IInferenceConnection nodes for brain {BrainId}.")]
    private static partial void LogListNodesFailed(ILogger logger, Exception ex, string brainId);
}

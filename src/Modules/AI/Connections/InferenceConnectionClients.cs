using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Connections;

internal sealed partial class InferenceConnectionClients(
    INeuronProxies? neurons = null,
    EdgeAuthority? edge = null,
    ILogger<InferenceConnectionClients>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InferenceConnectionClients>.Instance;

    public async Task<InferenceNodeView[]> ListNodesAsync(BrainId brain, CancellationToken ct)
    {
        if (neurons is null || brain.IsSystem || string.IsNullOrWhiteSpace(brain.Value)) { return []; }
        try
        {
            using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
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

    public IChatClient CreateChatClient(BrainId brain, string connectionId, string rawModelId)
        => new NodeNeuronChatClient(RequireProxy(brain, connectionId), brain, rawModelId, edge);

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(BrainId brain, string connectionId, string rawModelId)
        => new NodeNeuronEmbeddingGenerator(RequireProxy(brain, connectionId), brain, rawModelId, edge);

    public ISpeechToTextClient CreateSpeechToTextClient(BrainId brain, string connectionId, string rawModelId)
        => new NodeNeuronSpeechToTextClient(RequireProxy(brain, connectionId), brain, rawModelId, edge);

    public ITextToSpeechClient CreateTextToSpeechClient(BrainId brain, string connectionId, string rawModelId)
        => new NodeNeuronTextToSpeechClient(RequireProxy(brain, connectionId), brain, rawModelId, edge);

    private IInferenceConnection RequireProxy(BrainId brain, string connectionId)
        => neurons is null
            ? throw new InvalidOperationException("INeuronProxies is required to invoke an inference connection neuron.")
            : neurons.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, connectionId));

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not enumerate IInferenceConnection nodes for brain {BrainId}.")]
    private static partial void LogListNodesFailed(ILogger logger, Exception ex, string brainId);
}

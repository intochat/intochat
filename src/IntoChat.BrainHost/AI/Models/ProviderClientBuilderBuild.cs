using System.ClientModel;
using IntoChat.Capabilities.Http;
using IntoChat.Modules.AI.Models.Cli;
using IntoChat.Modules.AI.Connections;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;

namespace IntoChat.Modules.AI.Models;

internal sealed partial class ProviderClientBuilder
{
    private async Task<IChatClient> BuildNonHostInnerClientAsync(IServiceProvider services, string? brainId, ResolvedModel resolved, CancellationToken ct)
    {
        if (IInferenceConnection.TryParseModelId(resolved.Model, out var nodeConnId, out var nodeModelId))
        {
            if (string.IsNullOrWhiteSpace(brainId) || !BrainId.IsValid(brainId)) { throw new NoProviderConfiguredException($"Inference node model '{resolved.Model}' requires a brain scope."); }
            return await services.GetRequiredService<InferenceConnectionClients>().CreateChatClientAsync(new BrainId(brainId), nodeConnId, nodeModelId, ct).ConfigureAwait(false);
        }

        if (TryCreateCliChatClient(resolved) is { } cliClient) { return cliClient; }
        if (LocalRuntimeInventory.IsDeviceProvider(resolved.Provider)) { return await CreateDeviceChatClientAsync(resolved, ct).ConfigureAwait(false); }

        return await BuildCloudChatClientAsync(brainId, resolved, CurrentEgressHost(), ct).ConfigureAwait(false);
    }

    private static IChatClient? TryCreateCliChatClient(ResolvedModel resolved) => resolved.Provider switch
    {
        AiProvider.ClaudeCli => new CliChatClient(CliSpecs.Claude, resolved.Model, resolved.Reasoning),
        AiProvider.CodexCli => new CliChatClient(CliSpecs.Codex, resolved.Model, resolved.Reasoning),
        AiProvider.Antigravity => new CliChatClient(CliSpecs.Antigravity, resolved.Model, resolved.Reasoning),
        _ => null,
    };

    private static IChatClient PinResolvedOptions(IChatClient inner, ResolvedModel resolved)
        => new ChatClientBuilder(inner).ConfigureOptions(request =>
        {
            request.ModelId = IInferenceConnection.TryParseModelId(resolved.Model, out _, out var rawNodeModel)
                ? rawNodeModel
                : resolved.Model;
            if (resolved.Reasoning is not null) { request.Reasoning = ModelDecisionPolicy.ToReasoningOptions(resolved.Reasoning); }
            if (resolved.MaxOutputTokens is not null) { request.MaxOutputTokens = resolved.MaxOutputTokens; }
            else if (request.MaxOutputTokens is null && UsesOpenAiCompatibleMaxTokensDefault(resolved.Provider))
            {
                request.MaxOutputTokens = DefaultOpenAiCompatibleMaxOutputTokens;
            }
        }).Build();

    private async Task<IChatClient> CreateDeviceChatClientAsync(ResolvedModel resolved, CancellationToken ct)
    {
        if (HasProfileEndpoint(resolved) && resolved.Endpoint is { Length: > 0 } profileEndpoint)
        {
            var uri = new Uri(profileEndpoint, UriKind.Absolute);
            return new OpenAIClient(new ApiKeyCredential("local"), new OpenAIClientOptions { Endpoint = uri })
                .GetChatClient(resolved.Model)
                .AsIChatClient();
        }

        var chosen = await _inventory.FindRuntimeForModelAsync(resolved.Provider, resolved.Model, ct).ConfigureAwait(false)
            ?? throw new NoProviderConfiguredException($"No local runtime is registered for provider '{resolved.Provider}' (model '{resolved.Model}').");
        return chosen.Chat(new ModelId(resolved.Model));
    }

    private async Task<IChatClient> BuildCloudChatClientAsync(string? brainId, ResolvedModel resolved, EgressHost egressHost, CancellationToken ct)
    {
        BrainId? brain = brainId is not null && BrainId.IsValid(brainId) ? new BrainId(brainId) : null;
        return await ProviderFactoryRegistry.CreateChatClientAsync(
            resolved.Provider, resolved.Model, egressHost, Credentials, brain, resolved.Endpoint, ct).ConfigureAwait(false);
    }

    private static bool HasProfileEndpoint(ResolvedModel resolved) => false;

    private sealed class NonDisposingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing) { }
    }
}

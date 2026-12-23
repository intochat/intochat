using System.ClientModel;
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

        var credentials = CredentialsFor(brainId);
        var egressHost = CurrentEgressHost();

        return new RebuildingChatClient(
            token => BuildCloudChatClientAsync(brainId, resolved, egressHost, token),
            token => AiIntegrations.KeyedProviders.Contains(resolved.Provider) ? credentials.GenerationOf(AiIntegrations.IdOf(resolved.Provider), token) : Task.FromResult(0L));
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
        var deployment = DeploymentCredentials;
        if (brainId is not null && BrainId.IsValid(brainId) && AiIntegrations.KeyedProviders.Contains(resolved.Provider)
            && await deployment.BrainKey(brainId, resolved.Provider, ct).ConfigureAwait(false) is { Length: > 0 } key)
        {
            var publicEndpoint = resolved.Provider == AiProvider.AzureFoundry
                ? resolved.Endpoint
                : _services!.GetRequiredService<ProviderPublicEndpoints>().Of(resolved.Provider);
            return await ProviderFactoryRegistry.CreateChatClientAsync(
                resolved.Provider, resolved.Model, egressHost,
                new BrainKeyCredentials(AiIntegrations.IdOf(resolved.Provider), key), publicEndpoint, ct).ConfigureAwait(false);
        }

        return await ProviderFactoryRegistry.CreateChatClientAsync(resolved.Provider, resolved.Model, egressHost, deployment, resolved.Endpoint, ct).ConfigureAwait(false);
    }

    private static bool HasProfileEndpoint(ResolvedModel resolved) => false;

    private sealed class NonDisposingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing) { }
    }
}

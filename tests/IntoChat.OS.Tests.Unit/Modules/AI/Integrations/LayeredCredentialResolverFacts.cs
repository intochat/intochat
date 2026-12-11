using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Integrations;

public sealed class LayeredCredentialResolverFacts
{
    private static readonly BrainId BrainA = new("brain-alpha");
    private static readonly BrainId BrainB = new("brain-beta");

    [Theory]
    [InlineData(AiProvider.OpenAI, "openai")]
    [InlineData(AiProvider.OpenRouter, "openrouter")]
    [InlineData(AiProvider.AzureFoundry, "azure-foundry")]
    [InlineData(AiProvider.Anthropic, "anthropic")]
    [InlineData(AiProvider.Google, "google")]
    [InlineData(AiProvider.XAI, "xai")]
    public async Task Vault_key_overrides_deployment_integration_for_all_cloud_providers(AiProvider provider, string integrationId)
    {
        var integrations = new FakeModuleIntegrations()
            .WithReadyKey(integrationId, "config-key", "https://example.test/v1");

        var vault = new FakeBrainProviderKeys()
            .WithKey(BrainA.Value, integrationId, "vault-key");

        var resolver = new LayeredCredentialResolver(integrations, vault);

        var resolved = await resolver.ResolveAsync(BrainA, provider, CancellationToken.None);

        Assert.Equal("vault-key", resolved.ApiKey);
        Assert.Equal("https://example.test/v1", resolved.Endpoint);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "openai")]
    [InlineData(AiProvider.OpenRouter, "openrouter")]
    [InlineData(AiProvider.AzureFoundry, "azure-foundry")]
    [InlineData(AiProvider.Anthropic, "anthropic")]
    [InlineData(AiProvider.Google, "google")]
    [InlineData(AiProvider.XAI, "xai")]
    public async Task Deployment_integration_fallback_is_used_when_vault_is_empty(AiProvider provider, string integrationId)
    {
        var integrations = new FakeModuleIntegrations()
            .WithReadyKey(integrationId, "config-fallback-key");

        var vault = new FakeBrainProviderKeys();
        var resolver = new LayeredCredentialResolver(integrations, vault);

        var resolved = await resolver.ResolveAsync(BrainA, provider, CancellationToken.None);

        Assert.Equal("config-fallback-key", resolved.ApiKey);
    }

    [Fact]
    public async Task BrainId_isolation_prevents_one_brains_vault_key_from_leaking_to_another()
    {
        var integrations = new FakeModuleIntegrations();
        var vault = new FakeBrainProviderKeys()
            .WithKey(BrainA.Value, "openai", "brain-a-secret");

        var resolver = new LayeredCredentialResolver(integrations, vault);

        var resolvedA = await resolver.ResolveAsync(BrainA, AiProvider.OpenAI, CancellationToken.None);
        var resolvedB = await resolver.ResolveAsync(BrainB, AiProvider.OpenAI, CancellationToken.None);

        Assert.Equal("brain-a-secret", resolvedA.ApiKey);
        Assert.Null(resolvedB.ApiKey);
    }

    private sealed class FakeModuleIntegrations : IModuleIntegrations<AIModule>
    {
        private readonly Dictionary<string, (string ApiKey, string? Endpoint)> _ready = new(StringComparer.Ordinal);

        public FakeModuleIntegrations WithReadyKey(string integrationId, string apiKey, string? endpoint = null)
        {
            _ready[integrationId] = (apiKey, endpoint);
            return this;
        }

        public IIntegrationHandle Get(string integrationId)
            => new Handle(integrationId, _ready.TryGetValue(integrationId, out var entry) ? entry : null);

        private sealed class Handle(string integrationId, (string ApiKey, string? Endpoint)? entry) : IIntegrationHandle
        {
            public string IntegrationId => integrationId;

            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(entry is { } ready
                    ? new IntegrationSnapshot
                    {
                        IntegrationId = integrationId,
                        Status = IntegrationStatus.Ready,
                        Settings = ready.Endpoint is null
                            ? []
                            : new Dictionary<string, string>(StringComparer.Ordinal) { [AiIntegrations.EndpointField] = ready.Endpoint },
                    }
                    : new IntegrationSnapshot
                    {
                        IntegrationId = integrationId,
                        Status = IntegrationStatus.Unconfigured,
                        MissingFields = [AiIntegrations.ApiKeyField],
                    });

            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default)
                => Task.FromResult(entry?.ApiKey ?? throw new KeyNotFoundException(field));

            public async Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default)
                => new()
                {
                    Snapshot = await ReadAsync(cancellationToken),
                    Values = entry is { } ready
                        ? new Dictionary<string, string>(StringComparer.Ordinal) { [AiIntegrations.ApiKeyField] = ready.ApiKey }
                        : [],
                };
        }
    }

    private sealed class FakeBrainProviderKeys : IBrainProviderKeys
    {
        private readonly Dictionary<(string BrainId, string IntegrationId), string> _keys = new();

        public FakeBrainProviderKeys WithKey(string brainId, string integrationId, string key)
        {
            _keys[(brainId, integrationId)] = key;
            return this;
        }

        public Task<string?> Release(string brainId, string integrationId, CancellationToken ct = default)
            => Task.FromResult(_keys.TryGetValue((brainId, integrationId), out var key) ? key : null);

        public Task<bool> Exists(string brainId, string integrationId, CancellationToken ct = default)
            => Task.FromResult(_keys.ContainsKey((brainId, integrationId)));

        public Task Put(string brainId, string integrationId, string key, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _keys[(brainId, integrationId)] = key;
            return Task.CompletedTask;
        }

        public Task Remove(string brainId, string integrationId, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _keys.Remove((brainId, integrationId));
            return Task.CompletedTask;
        }
    }
}

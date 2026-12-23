using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Vault;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Neurons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.AI.Integrations;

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
        var config = BuildConfig(integrationId, "config-key", "https://example.test/v1");

        var vault = new FakeBrainVaultServices()
            .WithKey(BrainA.Value, integrationId, "vault-key");

        var resolver = new LayeredCredentialResolver(config, vault.Services, IntoChat.Tests.TestEdge.Authority);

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
        var config = BuildConfig(integrationId, "config-fallback-key");

        var vault = new FakeBrainVaultServices();
        var resolver = new LayeredCredentialResolver(config, vault.Services, IntoChat.Tests.TestEdge.Authority);

        var resolved = await resolver.ResolveAsync(BrainA, provider, CancellationToken.None);

        Assert.Equal("config-fallback-key", resolved.ApiKey);
    }

    [Fact]
    public async Task BrainId_isolation_prevents_one_brains_vault_key_from_leaking_to_another()
    {
        var config = new ConfigurationBuilder().Build();
        var vault = new FakeBrainVaultServices()
            .WithKey(BrainA.Value, "openai", "brain-a-secret");

        var resolver = new LayeredCredentialResolver(config, vault.Services, IntoChat.Tests.TestEdge.Authority);

        var resolvedA = await resolver.ResolveAsync(BrainA, AiProvider.OpenAI, CancellationToken.None);
        var resolvedB = await resolver.ResolveAsync(BrainB, AiProvider.OpenAI, CancellationToken.None);

        Assert.Equal("brain-a-secret", resolvedA.ApiKey);
        Assert.Null(resolvedB.ApiKey);
    }

    private static IConfiguration BuildConfig(string integrationId, string apiKey, string? endpoint = null)
    {
        var data = new Dictionary<string, string?> { [IntegrationSchema.Key(integrationId, AiIntegrations.ApiKeyField)] = apiKey };
        if (endpoint is not null) { data[IntegrationSchema.Key(integrationId, AiIntegrations.EndpointField)] = endpoint; }
        return new ConfigurationBuilder().AddInMemoryCollection(data).Build();
    }

    private sealed class FakeBrainVaultServices : INeuronProxies
    {
        private readonly Dictionary<(string BrainId, string IntegrationId), string> _keys = new();

        public IServiceProvider Services { get; }

        public FakeBrainVaultServices()
        {
            Services = new ServiceCollection()
                .AddSingleton<INeuronProxies>(this)
                .BuildServiceProvider();
        }

        public T Get<T>(NeuronId id) where T : class
            => (T)(object)new VaultStub(this, id.Key);

        public FakeBrainVaultServices WithKey(string brainId, string integrationId, string key)
        {
            _keys[(brainId, integrationId)] = key;
            return this;
        }

        private sealed class VaultStub(FakeBrainVaultServices owner, string brainId) : IVault
        {
            public Task<SecretRef> Set(string name, string label, string value) => throw new NotSupportedException();
            public Task Remove(string name) => throw new NotSupportedException();
            public Task<SecretMetadata[]> List() => Task.FromResult<SecretMetadata[]>([]);
            public Task<string> Resolve(SecretRef secret)
            {
                var name = secret.Reference[(secret.Reference.LastIndexOf('/') + 1)..];
                var id = name.StartsWith("provider:", StringComparison.Ordinal) ? name["provider:".Length..] : name;
                return owner._keys.TryGetValue((brainId, id), out var key)
                    ? Task.FromResult(key)
                    : throw new InvalidOperationException("Not found.");
            }
            public Task<string[]> Values() => Task.FromResult<string[]>([]);
            public Task<long> Version() => Task.FromResult(0L);
        }
    }
}

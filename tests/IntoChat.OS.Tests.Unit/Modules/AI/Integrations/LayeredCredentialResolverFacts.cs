using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Configuration;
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
    public async Task Vault_key_overrides_configuration_for_all_cloud_providers(AiProvider provider, string integrationId)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntegrationSchema.Key(integrationId, "ApiKey")] = "config-key",
            })
            .Build();

        var vault = new FakeBrainProviderKeys()
            .WithKey(BrainA.Value, integrationId, "vault-key");

        var resolver = new LayeredCredentialResolver(config, vault);

        var resolved = await resolver.ResolveAsync(BrainA, provider, CancellationToken.None);

        Assert.Equal("vault-key", resolved.ApiKey);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "openai")]
    [InlineData(AiProvider.OpenRouter, "openrouter")]
    [InlineData(AiProvider.AzureFoundry, "azure-foundry")]
    [InlineData(AiProvider.Anthropic, "anthropic")]
    [InlineData(AiProvider.Google, "google")]
    [InlineData(AiProvider.XAI, "xai")]
    public async Task Configuration_fallback_is_used_when_vault_is_empty(AiProvider provider, string integrationId)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntegrationSchema.Key(integrationId, "ApiKey")] = "config-fallback-key",
            })
            .Build();

        var vault = new FakeBrainProviderKeys();
        var resolver = new LayeredCredentialResolver(config, vault);

        var resolved = await resolver.ResolveAsync(BrainA, provider, CancellationToken.None);

        Assert.Equal("config-fallback-key", resolved.ApiKey);
    }

    [Fact]
    public async Task BrainId_isolation_prevents_one_brains_vault_key_from_leaking_to_another()
    {
        var config = new ConfigurationBuilder().Build();
        var vault = new FakeBrainProviderKeys()
            .WithKey(BrainA.Value, "openai", "brain-a-secret");

        var resolver = new LayeredCredentialResolver(config, vault);

        var resolvedA = await resolver.ResolveAsync(BrainA, AiProvider.OpenAI, CancellationToken.None);
        var resolvedB = await resolver.ResolveAsync(BrainB, AiProvider.OpenAI, CancellationToken.None);

        Assert.Equal("brain-a-secret", resolvedA.ApiKey);
        Assert.Null(resolvedB.ApiKey);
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

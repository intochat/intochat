using IntoChat.Orleans;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Orleans.Tests.Integration;

public sealed class OrleansStorageProviderFacts
{
    [Fact]
    public void InMemoryStorageProviderIsRegisteredByDefault()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        OrleansSoftware.ConfigureServices(services, config);

        using var provider = services.BuildServiceProvider();
        var storageProviders = provider.GetServices<IOrleansStorageProvider>().ToArray();
        Assert.Contains(storageProviders, static p => p is InMemoryOrleansStorageProvider);
    }
}

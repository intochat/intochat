using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Software.Orleans;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Xunit;

namespace Microsoft.Software.Orleans.Specs;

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

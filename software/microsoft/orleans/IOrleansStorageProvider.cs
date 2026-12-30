using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Software.Orleans;

internal sealed class InMemoryOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "memory";
    public int Priority => 0;

    public bool CanConfigure(IConfiguration configuration) => true;

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.UseDynamicLocalhostClustering(configuration)
            .AddMemoryGrainStorageAsDefault()
            .AddMemoryGrainStorage(BrainStorage.Store)
            .AddMemoryGrainStorage("brain-state")
            .AddMemoryGrainStorage(IntoChatOSNames.ClusterGrainStorage)
            .AddMemoryGrainStorage(IntoChatOSNames.PlatformGrainStorage)
            .UseInMemoryReminderService();
    }
}

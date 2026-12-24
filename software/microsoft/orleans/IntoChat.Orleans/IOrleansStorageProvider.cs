using IntoChat.Host.Configuration;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Orleans;

public interface IOrleansStorageProvider
{
    string Name { get; }
    int Priority { get; }
    bool CanConfigure(IConfiguration configuration);
    void Configure(ISiloBuilder silo, IConfiguration configuration);
}

public sealed class InMemoryOrleansStorageProvider : IOrleansStorageProvider
{
    public string Name => "memory";
    public int Priority => 0;

    public bool CanConfigure(IConfiguration configuration) => true;

    public void Configure(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.UseLocalhostClustering()
            .AddMemoryGrainStorageAsDefault()
            .AddMemoryGrainStorage(BrainStorage.Store)
            .AddMemoryGrainStorage("brain-state")
            .AddMemoryGrainStorage(IntoChatOSNames.ClusterGrainStorage)
            .AddMemoryGrainStorage(IntoChatOSNames.PlatformGrainStorage)
            .UseInMemoryReminderService();
    }
}

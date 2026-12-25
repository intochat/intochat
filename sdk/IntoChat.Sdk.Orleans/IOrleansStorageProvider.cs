using Microsoft.Extensions.Configuration;
using Orleans.Hosting;

namespace IntoChat.Sdk.Orleans;

public interface IOrleansStorageProvider
{
    string Name { get; }
    int Priority { get; }
    bool CanConfigure(IConfiguration configuration);
    void Configure(ISiloBuilder silo, IConfiguration configuration);
}

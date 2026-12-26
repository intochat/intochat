using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Strategies;

public interface IBootstrapStrategy : IAsyncDisposable
{
    string Name { get; }

    void ConfigureBuilder(WebApplicationBuilder builder);

    void OnApplicationBuilt(WebApplication app);

    void MarkIntentionalShutdown();
}

public interface IIsolationStrategy
{
    string Name { get; }

    bool SupportsLocalOciContainers { get; }

    bool OffloadsOciToMesh { get; }

    void Register(IServiceCollection services, IConfiguration configuration);
}

public interface ILedgerAnchorStrategy
{
    string LedgerId { get; }

    ValueTask<string> AnchorMerkleRootAsync(
        string brainId,
        string commitCid,
        ReadOnlyMemory<byte> merkleRoot32,
        ReadOnlyMemory<byte> ownerP256Signature,
        CancellationToken ct = default);
}

public sealed record EnvironmentProfile(
    string Name,
    SovereignHome Home,
    IBootstrapStrategy Bootstrap,
    IIsolationStrategy? Isolation = null,
    ILedgerAnchorStrategy? LedgerAnchor = null);

public sealed class StandardHostBootstrapStrategy(Action<WebApplicationBuilder>? configureManifest = null) : IBootstrapStrategy
{
    public string Name => "host-daemon";

    public void ConfigureBuilder(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        configureManifest?.Invoke(builder);
    }

    public void OnApplicationBuilt(WebApplication app)
    {
    }

    public void MarkIntentionalShutdown()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

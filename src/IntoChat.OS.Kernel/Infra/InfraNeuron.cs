using DigitalBrain.Neurons;
using IntoChat.OS.Contracts.Infra;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Kernel.Infra;

[Neuron("os.infra")]
public sealed class InfraNeuron(
    LocalSqliteInfraProvider sqlite,
    DockerInfraProvider? docker = null,
    AspireInfraProvider? aspire = null,
    IConfiguration? configuration = null) : Neuron, IInfra
{
    private bool IsSovereign => IntoChatOSNames.IsSovereignTopology(configuration?[IntoChatOSNames.TopologyKey]);

    public async Task<InfraCapabilities> Capabilities(CancellationToken cancellationToken = default)
    {
        if (IsSovereign && aspire is null && docker is null)
        {
            var nativeReady = await sqlite.IsAvailableAsync(cancellationToken);
            return new InfraCapabilities(AspireAttached: false, DockerAvailable: false, SqliteAvailable: nativeReady);
        }

        var aspireAttached = aspire is not null && await aspire.IsAvailableAsync(cancellationToken);
        var dockerAvailable = docker is not null && await docker.IsAvailableAsync(cancellationToken);
        return new InfraCapabilities(aspireAttached, dockerAvailable, SqliteAvailable: true);
    }

    public async Task<DatabaseResult> CreateDatabase(
        string name,
        DatabaseEngine engine = DatabaseEngine.Auto,
        CancellationToken cancellationToken = default)
    {
        var caps = await Capabilities(cancellationToken);
        if (engine == DatabaseEngine.Sqlite || (engine == DatabaseEngine.Auto && !caps.AspireAttached && !caps.DockerAvailable))
        {
            return await sqlite.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.AspireAttached && aspire is not null)
        {
            return await aspire.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.DockerAvailable && docker is not null)
        {
            return await docker.CreateDatabaseAsync(name, cancellationToken);
        }

        return MissingPostgresResult();
    }

    private DatabaseResult MissingPostgresResult()
        => new(
            Succeeded: false,
            Engine: DatabaseEngine.Postgres,
            ConnectionString: null,
            Error: IsSovereign
                ? "Bare-metal Sovereign OS runs containerless without Docker; ask for a local SQLite or embedded RelateDB store instead."
                : "Postgres requires Docker or AppHost. Install Docker, or ask me to create a local SQLite database instead.");
}

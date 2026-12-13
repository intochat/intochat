using DigitalBrain.Neurons;
using IntoChat.OS.Contracts.Infra;

namespace IntoChat.OS.Kernel.Infra;

[Neuron("os.infra")]
public sealed class InfraNeuron(
    LocalSqliteInfraProvider sqlite,
    DockerInfraProvider? docker = null,
    AspireInfraProvider? aspire = null,
    SovereignNativeInfraProvider? sovereignNative = null) : Neuron, IInfra
{
    public async Task<InfraCapabilities> Capabilities(CancellationToken cancellationToken = default)
    {
        if (sovereignNative is not null && aspire is null && docker is null)
        {
            var nativeReady = await sovereignNative.IsAvailableAsync(cancellationToken);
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

        if (engine == DatabaseEngine.Sqlite ||
            (engine == DatabaseEngine.Auto && !caps.AspireAttached && !caps.DockerAvailable))
        {
            return sovereignNative is not null
                ? await sovereignNative.CreateDatabaseAsync(name, cancellationToken)
                : await sqlite.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.AspireAttached && aspire is not null)
        {
            return await aspire.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.DockerAvailable && docker is not null)
        {
            return await docker.CreateDatabaseAsync(name, cancellationToken);
        }

        return new DatabaseResult(
            Succeeded: false,
            Engine: DatabaseEngine.Postgres,
            ConnectionString: null,
            Error: sovereignNative is not null
                ? "Bare-metal Sovereign OS runs containerless without Docker; ask for a local SQLite or embedded RelateDB store instead."
                : "Postgres requires Docker or AppHost. Install Docker, or ask me to create a local SQLite database instead.");
    }
}

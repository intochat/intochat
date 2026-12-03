using DigitalBrain.Neurons;
using IntoChat.OS.Contracts.Infra;

namespace IntoChat.OS.Kernel.Infra;

[Neuron("os.infra")]
public sealed class InfraNeuron(
    LocalSqliteInfraProvider sqlite,
    DockerInfraProvider docker,
    AspireInfraProvider aspire) : Neuron, IInfra
{
    public async Task<InfraCapabilities> Capabilities(CancellationToken cancellationToken = default)
    {
        var aspireAttached = await aspire.IsAvailableAsync(cancellationToken);
        var dockerAvailable = await docker.IsAvailableAsync(cancellationToken);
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
            return await sqlite.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.AspireAttached)
        {
            return await aspire.CreateDatabaseAsync(name, cancellationToken);
        }

        if (caps.DockerAvailable)
        {
            return await docker.CreateDatabaseAsync(name, cancellationToken);
        }

        return new DatabaseResult(
            Succeeded: false,
            Engine: DatabaseEngine.Postgres,
            ConnectionString: null,
            Error: "Postgres requires Docker or AppHost. Install Docker, or ask me to create a local SQLite database instead.");
    }
}

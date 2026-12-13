using DigitalBrain.Neurons;
using IntoChat.OS.Contracts.Infra;

namespace IntoChat.OS.Bdd.Tests.Unit.Bindings;

public sealed class FakeInfraState
{
    public bool AspireAttached { get; set; }
    public bool DockerAvailable { get; set; }
}

[Neuron("os.infra")]
public sealed class FakeInfraNeuron(FakeInfraState state) : Neuron, IInfra
{
    public Task<InfraCapabilities> Capabilities(CancellationToken cancellationToken = default)
        => Task.FromResult(new InfraCapabilities(state.AspireAttached, state.DockerAvailable, SqliteAvailable: true));

    public Task<DatabaseResult> CreateDatabase(
        string name,
        DatabaseEngine engine = DatabaseEngine.Auto,
        CancellationToken cancellationToken = default)
    {
        if (engine == DatabaseEngine.Sqlite ||
            (engine == DatabaseEngine.Auto && !state.AspireAttached && !state.DockerAvailable))
        {
            return Task.FromResult(new DatabaseResult(true, DatabaseEngine.Sqlite, $"Data Source={name}.db"));
        }

        if (state.AspireAttached || state.DockerAvailable)
        {
            return Task.FromResult(new DatabaseResult(true, DatabaseEngine.Postgres, $"Host=127.0.0.1;Port=5432;Database={name}"));
        }

        return Task.FromResult(new DatabaseResult(
            false,
            DatabaseEngine.Postgres,
            null,
            "Postgres requires Docker or AppHost. Install Docker, or ask me to create a local SQLite database instead."));
    }
}

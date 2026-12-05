using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Contracts.Infra;

public enum DatabaseEngine
{
    Auto = 0,
    Sqlite = 1,
    Postgres = 2,
}

public sealed record InfraCapabilities(
    bool AspireAttached,
    bool DockerAvailable,
    bool SqliteAvailable);

public sealed record DatabaseResult(
    bool Succeeded,
    DatabaseEngine Engine,
    string? ConnectionString,
    string? Error = null);

[NeuronAlias("os.infra"), DefaultNeuronType("os.infra"), DefaultNeuronKey(DefaultKey)]
[DigitalBrain.Access.Shared]
public interface IInfra
{
    const string DefaultKey = "infra";

    Task<InfraCapabilities> Capabilities(CancellationToken cancellationToken = default);

    Task<DatabaseResult> CreateDatabase(
        string name,
        DatabaseEngine engine = DatabaseEngine.Auto,
        CancellationToken cancellationToken = default);
}

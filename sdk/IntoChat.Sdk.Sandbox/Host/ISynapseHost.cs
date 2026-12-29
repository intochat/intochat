using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Sandbox.Host;

public enum DeployStatus
{
    Deployed,

    Staged,

    Unchanged,

    Retired,

    Refused,

    Failed,

    RebuildRequired,
}

public sealed record DeployOutcome(
    DeployStatus Status,
    string? Hash,
    IReadOnlyList<SynapseDiagnostic> Diagnostics,
    IReadOnlyDictionary<string, InstallOutcome> Installs,
    string? Reason,
    string? Code = null)
{
    public static DeployOutcome Refused(string? hash, IReadOnlyDictionary<string, InstallOutcome> installs, Rules.Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return new(DeployStatus.Refused, hash, [], installs, refusal.Message, refusal.Code);
    }
}

public sealed record DeployedSource(string SourceKey, string Hash, IReadOnlyList<string> Aliases, DeployStatus Status, string? StagedHash, DateTimeOffset At, string? Reason = null);

[NeuronAlias("synapse.host")]
public interface ISynapseHost
{
    Task<DeployOutcome> Deploy(BrainId brain, SynapseSource source, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindingsPerAlias, CancellationToken ct);

    Task<DeployOutcome> Retire(BrainId brain, string sourceKey, CancellationToken ct);

    [ReadOnly]
    Task<IReadOnlyList<DeployedSource>> List(BrainId brain, CancellationToken ct);
}

using IntoChat.Contracts;

namespace IntoChat.Units;

public enum InstallStatus
{
    Installed,

    Updated,

    Unchanged,

    Denied,

    Refused,

    Pending,
}

public sealed record InstallRequest(string Alias, IReadOnlyDictionary<string, string> Bindings);

public sealed record InstallOutcome(InstallStatus Status, string Sentence, string? Reason);

public sealed record InstallRecord(
    string Alias,
    string NeedsHash,
    IReadOnlyDictionary<string, string> Bindings,
    IReadOnlyList<string> Schedules,
    DateTimeOffset ConsentedAt);

public sealed record PendingInstall(string PlanId, string Alias, IReadOnlyDictionary<string, string> Bindings, string NeedsHash, string Sentence);

[NeuronAlias("synapse.installs")]
public interface IInstalls
{
    Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct);

    [Orleans.Concurrency.ReadOnly]
    Task<string?> Validate(InstallRequest request, CancellationToken ct);

    Task Retire(string alias, CancellationToken ct);

    Task Uninstall(string alias, CancellationToken ct = default);

    Task CancelPending(string alias, CancellationToken ct);

    [Orleans.Concurrency.ReadOnly]
    Task<InstallRecord?> Describe(string alias, CancellationToken ct);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct);

    Task Rewire(string alias, CancellationToken ct = default);

    Task SetBindings(string alias, IReadOnlyDictionary<string, string> bindings, CancellationToken ct = default);
}

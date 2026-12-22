using DigitalBrain.Components;
using DigitalBrain.Contracts;

namespace DigitalBrain.Units;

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
    DateTimeOffset ConsentedAt,
    Binding[]? Typed = null)
{
    public IReadOnlyList<Binding> EffectiveBindings()
    {
        var result = new List<Binding>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (Typed is { Length: > 0 })
        {
            foreach (var binding in Typed)
            {
                if (seen.Add(binding.Slot)) { result.Add(binding); }
            }
        }
        if (Bindings is { Count: > 0 })
        {
            foreach (var (slot, connectionKey) in Bindings)
            {
                if (seen.Add(slot)) { result.Add(new Binding(slot, new BindingTarget.Connection(connectionKey))); }
            }
        }
        return result;
    }
}

public sealed record PendingInstall(string PlanId, string Alias, IReadOnlyDictionary<string, string> Bindings, string NeedsHash, string Sentence);

[NeuronAlias("synapse.installs")]
public interface IInstalls
{
    Task<InstallOutcome> Install(InstallRequest request, CancellationToken ct);

    [ReadOnlyCall]
    Task<string?> Validate(InstallRequest request, CancellationToken ct);

    Task Retire(string alias, CancellationToken ct);

    Task Uninstall(string alias, CancellationToken ct = default);

    Task CancelPending(string alias, CancellationToken ct);

    [ReadOnlyCall]
    Task<InstallRecord?> Describe(string alias, CancellationToken ct);

    [ReadOnlyCall]
    Task<IReadOnlyList<InstallRecord>> List(CancellationToken ct);

    [ReadOnlyCall]
    Task<IReadOnlyList<PendingInstall>> Pending(CancellationToken ct);

    Task Rewire(string alias, CancellationToken ct = default);

    Task BindComponent(ComponentId component, Binding[] bindings, CancellationToken ct = default);
}

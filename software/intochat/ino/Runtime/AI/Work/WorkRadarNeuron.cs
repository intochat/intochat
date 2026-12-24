using System.Collections.Immutable;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Wire;
using IntoChat.Signals;

namespace IntoChat.Modules.AI;

[GenerateSerializer, Alias("ino.work-radar-state")]
public sealed record WorkRadarState(
    [property: Id(0)] ImmutableDictionary<string, WorkUpdated> Items)
{
    private const int MaxEntries = 64;

    public WorkRadarState() : this(ImmutableDictionary<string, WorkUpdated>.Empty) { }

    public static WorkRadarState Empty { get; } = new();

    public WorkRadarState Apply(WorkUpdated ev)
    {
        if (Items.TryGetValue(ev.WorkId, out var existing) && IsTerminal(existing.Status))
        {
            return this;
        }

        var next = Items.SetItem(ev.WorkId, ev);
        if (next.Count <= MaxEntries)
        {
            return new(next);
        }

        var evict = next.Values.FirstOrDefault(static x => IsTerminal(x.Status));
        return new(evict is null ? next : next.Remove(evict.WorkId));
    }

    public static bool IsTerminal(WorkStatus status)
        => status is WorkStatus.Completed or WorkStatus.Failed or WorkStatus.Cancelled;
}

[NeuronAlias("ino.work-radar"), DefaultNeuronType("ino.work-radar"), DefaultNeuronKey(DefaultKey)]
public interface IWorkRadar
{
    const string DefaultKey = "default";

    Task<WorkUpdated?> ProvideInput(string workId, string action, string? input = null, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<WorkUpdated?> Get(string workId, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<WorkUpdated[]> List(bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WorkUpdated))]
[JsonSerializable(typeof(WorkUpdated[]))]
[JsonSerializable(typeof(WorkInputProvided))]
[JsonSerializable(typeof(WorkStatus))]
[JsonSerializable(typeof(OrchestrationCodeChanged))]
internal sealed partial class WorkRadarJsonContext : JsonSerializerContext;

[Neuron("ino.work-radar")]
internal sealed partial class WorkRadarNeuron : Neuron<WorkRadarState>, IWorkRadar
{
    static WorkRadarNeuron() => RuntimeProtocol.Register(WorkRadarJsonContext.Default);

    [On]
    public Task On(WorkUpdated ev) => Save(State.Apply(ev), []);

    public async Task<WorkUpdated?> ProvideInput(string workId, string action, string? input = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var key = workId.Trim();
        if (!State.Items.TryGetValue(key, out var current)) { return null; }
        var cancel = action.Equals("cancel", StringComparison.OrdinalIgnoreCase);
        var next = current with
        {
            Status = cancel ? WorkStatus.Cancelled : WorkStatus.Running,
            Detail = cancel
                ? (string.IsNullOrWhiteSpace(input) ? "Cancelled" : input.Trim())
                : (!string.IsNullOrWhiteSpace(input) ? input.Trim() : current.Detail),
        };
        await Save(State.Apply(next), [next, new WorkInputProvided(next.WorkId, action, input)]);
        return next;
    }

    public Task<WorkUpdated?> Get(string workId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.Items.GetValueOrDefault(workId.Trim()));
    }

    public Task<WorkUpdated[]> List(bool includeRecentTerminal = false, string? owner = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        IEnumerable<WorkUpdated> query = State.Items.Values;
        if (!includeRecentTerminal)
        {
            query = query.Where(static x => !WorkRadarState.IsTerminal(x.Status));
        }

        if (!string.IsNullOrWhiteSpace(owner))
        {
            var filter = owner.Trim();
            query = query.Where(x => x.Owner.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult(query.Take(64).ToArray());
    }
}

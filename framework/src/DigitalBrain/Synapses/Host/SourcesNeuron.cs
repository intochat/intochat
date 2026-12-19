using System.Text.Json.Serialization;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Units;

public sealed record AliasConflict(string Alias, string Owner);

[NeuronAlias("synapse.sources")]
public interface ISources
{
    Task<AliasConflict?> Claim(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default);

    Task Release(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<string?> OwnerOf(string alias, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<IReadOnlyList<string>> Keys(CancellationToken ct = default);
}

public sealed record SourcesState
{
    public IReadOnlyDictionary<string, string> Owners { get; init; }

    public SourcesState() : this(new Dictionary<string, string>(StringComparer.Ordinal)) { }

    [JsonConstructor]
    public SourcesState(IReadOnlyDictionary<string, string>? owners)
    {
        Owners = owners ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public void Deconstruct(out IReadOnlyDictionary<string, string> owners)
    {
        owners = Owners;
    }
}

[Neuron("synapse.sources")]
public sealed class SourcesNeuron : Neuron<SourcesState>, ISources
{
    public async Task<AliasConflict?> Claim(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(aliases);
        foreach (var alias in aliases)
        {
            if (State.Owners.TryGetValue(alias, out var existingOwner) && !string.Equals(existingOwner, sourceKey, StringComparison.Ordinal))
            {
                return new AliasConflict(alias, existingOwner);
            }
        }
        var nextOwners = new Dictionary<string, string>(State.Owners, StringComparer.Ordinal);
        var newlyClaimed = new List<string>();
        foreach (var alias in aliases) { if (!nextOwners.ContainsKey(alias)) { newlyClaimed.Add(alias); } nextOwners[alias] = sourceKey; }
        if (newlyClaimed.Count > 0) { await Save(State with { Owners = nextOwners }, [new AliasesClaimed(sourceKey, newlyClaimed)]).ConfigureAwait(true); }
        return null;
    }

    public async Task Release(string sourceKey, IReadOnlyList<string> aliases, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(aliases);

        var nextOwners = new Dictionary<string, string>(State.Owners, StringComparer.Ordinal);
        var released = new List<string>();
        foreach (var alias in aliases)
        {
            if (nextOwners.TryGetValue(alias, out var owner) && string.Equals(owner, sourceKey, StringComparison.Ordinal))
            {
                nextOwners.Remove(alias);
                released.Add(alias);
            }
        }

        if (released.Count > 0)
        {
            await Save(State with { Owners = nextOwners }, [new AliasesReleased(sourceKey, released)]).ConfigureAwait(true);
        }
    }

    [ReadOnlyCall]
    public Task<string?> OwnerOf(string alias, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alias);
        return Task.FromResult(State.Owners.TryGetValue(alias, out var owner) ? owner : null);
    }

    [ReadOnlyCall]
    public Task<IReadOnlyList<string>> Keys(CancellationToken ct = default)
    {
        var keys = State.Owners.Values.Distinct(StringComparer.Ordinal);
        return Task.FromResult<IReadOnlyList<string>>([.. keys.OrderBy(k => k, StringComparer.Ordinal)]);
    }
}

using IntoChat.Software;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("software.override.state")]
internal sealed record SoftwareOverrideState
{
    [Id(0)] public SoftwareOverride? Value { get; set; }
}

internal interface ISoftwareOverrideGrain : ISoftwareOverride, IGrainWithStringKey;

[GrainType("software.override")]
internal sealed class SoftwareOverrideNeuron(
    [PersistentState("software-override", "brain-state")] IPersistentState<SoftwareOverrideState> state)
    : AggregateGrainBase<SoftwareOverrideState>(state), ISoftwareOverrideGrain
{
    public Task<SoftwareOverride> Read()
        => Task.FromResult(State.Value ?? new SoftwareOverride(ParseSoftwareId(Id.Key)));

    public async Task<SoftwareOverride> Apply(SoftwareOverride next)
    {
        ArgumentNullException.ThrowIfNull(next);
        RequireSameBrain();
        await Save(new SoftwareOverrideState { Value = next }, new SoftwareOverrideChanged(next.Id));
        return next;
    }

    private static SoftwareId ParseSoftwareId(string key)
    {
        var slash = key.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 && slash < key.Length - 1
            ? new SoftwareId(key[..slash], key[(slash + 1)..])
            : new SoftwareId("local", string.IsNullOrWhiteSpace(key) ? "default" : key);
    }
}

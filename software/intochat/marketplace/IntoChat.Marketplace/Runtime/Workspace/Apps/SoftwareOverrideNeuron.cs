using IntoChat.Software;

namespace IntoChat.Modules.Apps;

internal sealed record SoftwareOverrideState
{
    public SoftwareOverride? Value { get; set; }
}

[IntoChat.Neurons.Neuron("software.override")]
internal sealed class SoftwareOverrideNeuron : IntoChat.Neurons.Neuron<SoftwareOverrideState>, ISoftwareOverride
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

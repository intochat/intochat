using IntoChat.Software;

namespace IntoChat.Modules.Apps;

[IntoChat.Neurons.Neuron("software.override")]
internal sealed class SoftwareOverrideNeuron : IntoChat.Neurons.Neuron<SoftwareOverride>, ISoftwareOverride
{
    public Task<SoftwareOverride> Read() => Task.FromResult(State);

    public async Task<SoftwareOverride> Apply(SoftwareOverride next)
    {
        ArgumentNullException.ThrowIfNull(next);
        RequireSameBrain();
        await Save(next, new SoftwareOverrideChanged(next.Id));
        return next;
    }
}

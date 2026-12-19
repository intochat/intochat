using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using DigitalBrain.Time;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Synapses;

internal sealed class OrleansInstallHooks(IServiceProvider services) : IInstallHooks
{
    internal const string InstallsType = "synapse.installs";

    private const string TimeType = "time";

    public Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, CancellationToken ct) => EnsureReactionEdges(state, signals, [], ct);

    public async Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, IReadOnlyList<string> signalAliases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signals);
        ArgumentNullException.ThrowIfNull(signalAliases);
        if (signals.Count == 0 && signalAliases.Count == 0) { return; }
        var map = services.GetRequiredService<JournalPayloads>().Types;
        string[] aliases = [.. signals.Select(signal => map.TryAliasOf(signal, out var alias)
            ? alias
            : throw new ArgumentException($"{signal.Name} is not a registered [Signal] type.", nameof(signals))).Concat(signalAliases).Distinct(StringComparer.Ordinal)];
        await AsInstalls(state, host => host.EnsureBrainWide(aliases)).ConfigureAwait(true);
    }

    public Task RemoveReactionEdges(NeuronId state, CancellationToken ct)
    {
        return AsInstalls(state, host => host.RemoveBrainWide());
    }

    public Task RegisterSchedules(NeuronId state, IReadOnlyList<Schedule> schedules, CancellationToken ct)
        => ScheduleDiff.Apply(Time(state.Brain), state.Type, schedules, ct);

    public Task UnregisterSchedules(NeuronId state, CancellationToken ct) => Time(state.Brain).Unregister(state.Type, ct);

    private ITime Time(BrainId brain) => NeuronHosting.Get<ITime>(services, new NeuronId(brain, TimeType, "default"));

    private async Task AsInstalls(NeuronId state, Func<ISynapseHost, Task> call)
    {
        var types = services.GetRequiredService<NeuronTypeRegistry>();
        var grainType = types.TryGetRegistration(state.Type, out var reg)
            ? NeuronTypeRegistry.GrainTypeOf(reg.Policy)
            : "neuron.host";
        var host = services.GetRequiredService<IGrainFactory>().GetGrain<ISynapseHost>(
            GrainId.Create(grainType, state.ToString()));
        var installs = new NeuronId(state.Brain, InstallsType, "default");
        var previous = RequestContext.Get(HostNeuronContext.CallerKey);
        RequestContext.Set(HostNeuronContext.CallerKey, installs.ToString());
        using var callerScope = Access.OrleansCallerAmbient.Instance.Enter(DigitalBrain.Access.Caller.OfKernel(state.Brain, via: installs));
        try { await call(host).ConfigureAwait(true); }
        finally
        {
            if (previous is null) { RequestContext.Remove(HostNeuronContext.CallerKey); }
            else { RequestContext.Set(HostNeuronContext.CallerKey, previous); }
        }
    }
}

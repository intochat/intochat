using DigitalBrain.Hosting;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;
using Conformance = DigitalBrain.Testing.Conformance.Host;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;

public sealed record KeeperState
{
    public string[] Heard { get; init; } = [];
}

public interface IKeeper
{
    Task FollowNumbers(string source);

    Task FollowCounter(string source);

    Task Unfollow(string source);

    Task<string[]> Heard();
}

[Neuron("probe.keeper", State = "heard")]
public sealed class KeeperNeuron : Neuron<KeeperState>, IKeeper
{
    public Task FollowNumbers(string source) => Context.Wires.Ensure<Conformance.Number>(NeuronId.Parse(source));

    public Task FollowCounter(string source) => Context.Wires.Ensure<Counted>(NeuronId.Parse(source));

    public Task Unfollow(string source) => Context.Wires.Remove(NeuronId.Parse(source));

    public Task<string[]> Heard() => Task.FromResult(State.Heard);

    [On]
    public Task On(Conformance.Number signal) => Record("number:" + signal.Value);

    [On]
    public Task On(Counted signal) => Record("counted:" + signal.Value);

    private Task Record(string item) => Save(State with { Heard = [.. State.Heard, item] }, new Noted(item));
}

public sealed class RemovedNeuronTypeFacts
{
    private const string Removed = "b1/e2e.source/gone";
    private const string Keeper = "b1/probe.keeper/stays";
    private const string Counter = "b1/probe.counter/stays";

    [Fact]
    public async Task A_brain_with_state_signals_and_a_wire_of_a_removed_type_keeps_working_on_a_silo_that_no_longer_hosts_it()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        using var home = new TempHome();

        await SeedRemovedSourceAndKeeperAsync(home.Path, ct);

        await using var after = await Start(home.Path, [typeof(HostingModule)], ct);
        var types = after.Services.GetRequiredService<NeuronTypeRegistry>();
        Assert.False(types.IsHosted("e2e.source"));
        Assert.True(types.IsHosted("probe.keeper"));
        await VerifyKeeperStillWorksAndRemovedSourceInertAsync(after, ct);
    }

    private static async Task SeedRemovedSourceAndKeeperAsync(string homePath, CancellationToken ct)
    {
        await using var before = await Start(homePath, [typeof(HostingModule), typeof(Conformance.FrameworkModule)], ct);
        var keeper = NeuronHosting.Get<IKeeper>(before.Services, NeuronId.Parse(Keeper));
        await keeper.FollowNumbers(Removed);
        await keeper.FollowCounter(Counter);
        var source = NeuronHosting.Get<Conformance.ISource>(before.Services, NeuronId.Parse(Removed));
        await source.Emit(7);
        await source.Emit(8);
        await HeardUntil(() => NeuronHosting.Get<IKeeper>(before.Services, NeuronId.Parse(Keeper)).Heard(), 2, ct);
        Assert.Equal(["number:7", "number:8"], await keeper.Heard());
        Assert.Equal(2, await source.Count());
    }

    private static async Task VerifyKeeperStillWorksAndRemovedSourceInertAsync(IInProcessHost after, CancellationToken ct)
    {
        var kept = NeuronHosting.Get<IKeeper>(after.Services, NeuronId.Parse(Keeper));
        Assert.Equal(["number:7", "number:8"], await kept.Heard());
        Assert.Equal(1, await NeuronHosting.Get<ICounter>(after.Services, NeuronId.Parse(Counter)).Add(1));
        await HeardUntil(kept.Heard, 3, ct);
        Assert.Equal(["number:7", "number:8", "counted:1"], await kept.Heard());

        var error = await Assert.ThrowsAnyAsync<Exception>(() => NeuronHosting.Get<Conformance.ISource>(after.Services, NeuronId.Parse(Removed)).Count());
        Assert.Contains("e2e.source", error.ToString(), StringComparison.Ordinal);

        var history = after.Services.GetRequiredService<DigitalBrain.Runtime.Orleans.Storage.OrleansBrainCoordinator>().For("b1");
        Assert.Empty((await history.Read(NeuronId.Parse(Removed), 0, 100, ct)).Signals);
        var brainWide = await history.Read(0, 100, ct);
        Assert.Contains(brainWide.Signals, signal => signal.Signal is Counted);
        Assert.DoesNotContain(brainWide.Signals, signal => signal.Publisher == NeuronId.Parse(Removed));

        await kept.Unfollow(Removed);
        Assert.Equal(2, await NeuronHosting.Get<ICounter>(after.Services, NeuronId.Parse(Counter)).Add(1));
        await HeardUntil(kept.Heard, 4, ct);
        Assert.Equal(["number:7", "number:8", "counted:1", "counted:2"], await kept.Heard());
    }

    [Fact]
    public async Task On_TestOS_stored_state_of_a_type_that_is_not_registered_is_inert_and_a_wire_on_it_cannot_be_made()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = await JourneyOS.Start(NeuronRuntimeKind.TestOS, [typeof(HostingModule)], ct: ct);
        var ada = os.Person("ada");
        var removed = new NeuronId(ada.Brain, "e2e.source", "gone");
        var keeperId = new NeuronId(ada.Brain, "probe.keeper", "stays");
        var counterId = new NeuronId(ada.Brain, "probe.counter", "stays");
        await os.Runtime.SeedState(removed, """{"count":2}""", ct);

        var keeper = ada.Get<IKeeper>(keeperId);
        await keeper.FollowCounter(counterId.ToString());
        Assert.Equal(1, await ada.Get<ICounter>(counterId).Add(1));
        await os.Idle();
        Assert.Equal(["counted:1"], await keeper.Heard());

        await Assert.ThrowsAnyAsync<Exception>(() => ada.Get<Conformance.ISource>(removed).Count());
        await Assert.ThrowsAnyAsync<Exception>(() => keeper.FollowNumbers(removed.ToString()));

        Assert.Equal(2, await ada.Get<ICounter>(counterId).Add(1));
        await os.Idle();
        Assert.Equal(["counted:1", "counted:2"], await keeper.Heard());
    }

    private static Task<IInProcessHost> Start(string home, IReadOnlyList<Type> modules, CancellationToken ct)
    {
        var assemblies = modules.Select(module => module.Assembly).Distinct().ToArray();
        return new LocalSiloHostFactory(new BrainStorageRegistration(assemblies)).Start(new InProcessHostOptions { Home = home, Modules = modules }, ct);
    }

    private static Task<string[]> HeardUntil(Func<Task<string[]>> heard, int count, CancellationToken ct)
        => AsyncWait.ForValueAsync(heard, items => items.Length >= count, TimeSpan.FromSeconds(20), ct: ct);
}

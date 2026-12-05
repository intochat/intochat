using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Identity.Local.Tests.Unit;

// The vault decides from the caller the kernel stamped. A neuron that calls it directly cannot claim to be the owner, an app or the platform.
public sealed class VaultCallerFacts : IAsyncLifetime
{
    private static readonly BrainId Brain = new("system");
    private static readonly Actor.Person Alice = new("alice", "acc-1");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "db-vault-callers-" + Guid.NewGuid().ToString("N"));
    private TestOS _os = null!;
    private SimpleServiceProvider _provider = null!;

    private EdgeAuthority Edge => _os.Edge;

    private IVault Vault => _os.Get<IVault>(new NeuronId(Brain, IVault.Type, "alice"));

    public ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        TestOS? os = null;
        services.AddSingleton(_ => os!.Edge);
        services.AddLocalIdentity((_, _) => throw new InvalidOperationException("Not used."), _directory);
        _provider = services.BuildServiceProvider();
        _os = os = TestOS.Local(options => options.Services = _provider);
        _os.Register<VaultNeuron>();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_os is not null)
            {
                await _os.DisposeAsync();
            }
        }
        finally
        {
            TempDirectory.DeleteIfPresent(_directory);
        }
    }

    private async Task<SecretRef> Stored()
    {
        using (Edge.EnterKernel(Brain)) { return await Vault.Set("pat", "PAT", "s3cret"); }
    }

    [Fact]
    public async Task SetRefusesDirectEdgePersonCallerBecauseVaultIsInternal()
    {
        using (Edge.Enter(Edge.Person("alice", "acc-1", Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Set("pat", "PAT", "x"));
        }

        using (Edge.Enter(Edge.Person("bob", "acc-2", Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Set("pat", "PAT", "x"));
        }
    }

    [Fact]
    public async Task ValuesAllowsOnlyTheKernel()
    {
        await Stored();
        using (Edge.Enter(Edge.Person("alice", "acc-1", Brain))) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Values()); }
        using (Edge.EnterKernel(Brain)) { Assert.Equal(["s3cret"], await Vault.Values()); }
    }

    [Fact]
    public async Task ValuesRefusesAnotherPersonAndAnApp()
    {
        await Stored();
        using (Edge.Enter(Edge.Person("bob", "acc-2", Brain))) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Values()); }
        using (Edge.Enter(Edge.App("assistant", Alice, Brain))) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Values()); }
    }

    [Fact]
    public async Task ResolveRefusesAnAppAndAPersonAndAllowsOnlyKernel()
    {
        var secret = await Stored();
        var app = Edge.App("assistant", Alice, Brain);
        var person = Edge.Person("alice", "acc-1", Brain);
        var kernel = Edge.Kernel(Brain);

        Assert.False(VaultPolicy.CanResolve(app, "alice"));
        Assert.False(VaultPolicy.CanResolve(person, "alice"));
        Assert.False(VaultPolicy.CanResolve(Edge.Agent(Alice, Brain), "alice"));
        Assert.True(VaultPolicy.CanResolve(kernel, "alice"));

        using (Edge.Enter(app)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Resolve(secret)); }
        using (Edge.Enter(person)) { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Resolve(secret)); }
        using (Edge.EnterKernel(Brain)) { Assert.Equal("s3cret", await Vault.Resolve(secret)); }
    }

    [Fact]
    public async Task RemoveRefusesAnAppThatIsNotThePlatform()
    {
        await Stored();
        using var _ = Edge.Enter(Edge.App("assistant", Alice, Brain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Remove("pat"));
    }

    [Fact]
    public async Task AnAppActingForAnotherPersonCannotResolveOrStore()
    {
        var secret = await Stored();
        using var _ = Edge.Enter(Edge.App("assistant", new Actor.Person("bob", "acc-2"), Brain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Resolve(secret));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Vault.Set("pat", "PAT", "x"));
    }

    // A vault belongs to a person or a module: the kernel or the scheduler acting for no owner is refused, not mistaken for a bug.
    [Fact]
    public async Task A_caller_with_no_vault_is_refused_by_the_vault_port()
    {
        var port = _provider.GetRequiredService<ISecretVaultPort>();
        foreach (var caller in new[] { Edge.Kernel(Brain), Edge.Scheduler(Brain) })
        {
            using (Edge.Enter(caller))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => port.Set("k", "K", "v", TestContext.Current.CancellationToken));
            }
        }
    }

    [Fact]
    public async Task Set_refuses_scheduler_and_relayed_person_fail_closed()
    {
        using (Edge.Enter(Edge.Scheduler(Brain)))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Vault.Set("pat", "PAT", "x"));
        }

        using (Edge.Enter(Edge.RelayedPerson("alice", "acc-1", Brain)))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Vault.Set("pat", "PAT", "x"));
        }
    }
}

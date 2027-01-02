using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Identity.Authority;

namespace IntoChat.Authority.Rules;

public sealed class IdentityRulesFacts
{
    [Fact]
    public void EveryRuleNameIsPrefixedAndUnique()
    {
        var rules = typeof(AuthorityMirror).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Rule)))
            .Select(CreateDefault)
            .ToArray();

        Assert.NotEmpty(rules);
        Assert.All(rules, r => Assert.True(
            r.Name.StartsWith("identity.", StringComparison.Ordinal) || r.Name.StartsWith("circles.", StringComparison.Ordinal),
            $"Unexpected rule prefix: {r.Name}"));
        Assert.Equal(rules.Length, rules.Select(r => r.Name).Distinct(StringComparer.Ordinal).Count());
    }

    private static Rule CreateDefault(Type type)
    {
        var ctor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters()
            .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
            .ToArray();
        return (Rule)ctor.Invoke(args);
    }

    [Fact]
    public async Task DirectoryRefusesAccountOwnerConflict()
    {
        var directory = new IntoChat.Identity.Directory.OsIdentityDirectory(new IntoChat.Identity.Directory.InMemoryIdentityDirectoryStore(), TimeProvider.System);

        await directory.EnsureAccount(new Account { AccountId = "acct-1", OwnerPrincipalId = "alice", Name = "Alice" }, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.EnsureAccount(new Account { AccountId = "acct-1", OwnerPrincipalId = "bob", Name = "Bob" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VaultNeuronRefusesNonOwnerStore()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IntoChat.Host.Custody.IMasterKeyCustody>(
            new IntoChat.Host.Custody.ConfiguredMasterKeyCustody(System.Text.Encoding.UTF8.GetBytes("test-master-key-rules")));
        services.AddSingleton(IntoChat.Testing.TestSovereignHome.Amnesic);
        await using var os = RingZeroTestHarness.Create(services: services.BuildServiceProvider()).Register<IntoChat.Host.Vault.VaultNeuron>();
        var vault = os.Get<IntoChat.Sdk.Secrets.IVault>(new NeuronId(new BrainId("system"), IntoChat.Sdk.Secrets.IVault.Type, "alice"));

        using var bob = os.Edge.Enter(os.Edge.RelayedPerson("bob", "bob", new BrainId("system")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => vault.Set("api", "API", "secret"));
    }
}

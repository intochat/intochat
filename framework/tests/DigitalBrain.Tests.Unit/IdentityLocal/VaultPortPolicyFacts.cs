using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Identity.Local.Tests.Unit;

public sealed class VaultPortPolicyFacts
{
    private static LocalVaultPort CreatePort(
        TestOS os,
        ConfiguredMasterKeyCustody custody,
        IConfiguration? configuration = null,
        IBrainCapabilityPolicy? capabilityPolicy = null) =>
        new(
            (_, fullKey) =>
            {
                var sep = fullKey.IndexOf('/', StringComparison.Ordinal);
                return os.Get<IVault>(new NeuronId(new BrainId(fullKey[..sep]), IVault.Type, fullKey[(sep + 1)..]));
            },
            custody,
            configuration: configuration,
            edge: os.Edge,
            callers: os.Callers,
            capabilityPolicy: capabilityPolicy);

    private static Microsoft.Extensions.DependencyInjection.ServiceProvider CreateVaultProvider(ConfiguredMasterKeyCustody custody, IBrainCapabilityPolicy? policy = null)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<IMasterKeyCustody>(custody);
        if (policy is not null)
        {
            services.AddSingleton(policy);
        }
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task LocalVaultPort_enforces_CanStore_and_CanRemove_before_elevating_to_kernel()
    {
        var ct = TestContext.Current.CancellationToken;
        var custody = new ConfiguredMasterKeyCustody(VaultDualOpenAndCacheFacts.TestMasterBytes);
        await using var provider = CreateVaultProvider(custody);
        await using var os = TestOS.Local(o => o.Services = provider);
        os.Register<VaultNeuron>();
        var port = CreatePort(os, custody);
        var brain = new BrainId("brain-1");
        var alice = new Actor.Person("alice", "acc-1");

        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
        {
            Assert.Equal(SecretVaultStatus.Ok, (await port.Set("item", "Item", "dummy-val-aaa", ct)).Status);
        }

        await AssertSetAndRemoveDeniedForNonOwnersAsync(os, port, alice, brain, ct);

        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
        {
            Assert.Equal(SecretVaultStatus.Ok, await port.Remove("item", ct));
        }
    }

    private static async Task AssertSetAndRemoveDeniedForNonOwnersAsync(
        TestOS os,
        LocalVaultPort port,
        Actor.Person alice,
        BrainId brain,
        CancellationToken ct)
    {
        using (os.Edge.Enter(os.Edge.App("sandbox", alice, brain)))
        {
            Assert.Equal(SecretVaultStatus.Denied, (await port.Set("item", "Item", "dummy-val-bbb", ct)).Status);
            Assert.Equal(SecretVaultStatus.Denied, await port.Remove("item", ct));
        }

        using (os.Edge.Enter(os.Edge.RelayedPerson("alice", "acc-1", brain)))
        {
            Assert.Equal(SecretVaultStatus.Denied, (await port.Set("item", "Item", "dummy-val-ccc", ct)).Status);
            Assert.Equal(SecretVaultStatus.Denied, await port.Remove("item", ct));
        }

        using (os.Edge.Enter(os.Edge.Agent(alice, brain)))
        {
            Assert.Equal(SecretVaultStatus.Denied, await port.Remove("item", ct));
        }
    }

    [Fact]
    public async Task LocalVaultPort_forbids_App_from_resolving_vault_or_deployment_secrets()
    {
        var ct = TestContext.Current.CancellationToken;
        var custody = new ConfiguredMasterKeyCustody(VaultDualOpenAndCacheFacts.TestMasterBytes);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ModuleConfiguration.ModuleSection("auth") + ":Secrets:signing-key"] = "deploy-secret-value",
            })
            .Build();
        await using var provider = CreateVaultProvider(custody);
        await using var os = TestOS.Local(o => o.Services = provider);
        os.Register<VaultNeuron>();
        var port = CreatePort(os, custody, configuration);
        var brain = new BrainId("brain-1");
        var alice = new Actor.Person("alice", "acc-1");

        SecretRef storedRef;
        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
        {
            var stored = await port.Set("item", "Item", "dummy-val-aaa", ct);
            Assert.Equal(SecretVaultStatus.Ok, stored.Status);
            storedRef = stored.Secret!;
        }

        await AssertAppDeniedModuleAllowedAsync(os, port, alice, brain, storedRef, ct);
    }

    private static async Task AssertAppDeniedModuleAllowedAsync(
        TestOS os,
        LocalVaultPort port,
        Actor.Person alice,
        BrainId brain,
        SecretRef storedRef,
        CancellationToken ct)
    {
        using (os.Edge.Enter(os.Edge.App("auth", alice, brain)))
        {
            Assert.Equal(SecretVaultStatus.Denied, (await port.Resolve(storedRef, ct)).Status);
            Assert.Equal(SecretVaultStatus.Denied, (await port.Resolve(new SecretRef { Reference = SecretRef.NamedPrefix + "signing-key" }, ct)).Status);
            Assert.False((await port.Named("signing-key", ct)).Secret!.IsSet);
        }

        using (os.Edge.Enter(os.Edge.Module("auth", new BrainId("system"))))
        {
            var named = await port.Named("signing-key", ct);
            Assert.True(named.Secret!.IsSet);
            var resolved = await port.Resolve(named.Secret, ct);
            Assert.Equal(SecretVaultStatus.Ok, resolved.Status);
            Assert.Equal("deploy-secret-value", resolved.Value);
        }
    }

    [Fact]
    public async Task VaultNeuron_blocks_ephemeral_brains_via_capability_policy_and_supports_module_owner()
    {
        var custody = new ConfiguredMasterKeyCustody(VaultDualOpenAndCacheFacts.TestMasterBytes);
        var policy = new DenyEphemeralPolicy();
        await using var provider = CreateVaultProvider(custody, policy);
        await using var os = TestOS.Local(o => o.Services = provider);
        os.Register<VaultNeuron>();
        var port = CreatePort(os, custody, capabilityPolicy: policy);

        using (os.Edge.Enter(os.Edge.Person("try-guest1", "try-guest1", new BrainId("try-guest1"))))
        {
            var denied = await port.Set("item", "Item", "dummy-val-aaa", TestContext.Current.CancellationToken);
            Assert.Equal(SecretVaultStatus.Denied, denied.Status);
        }

        var moduleVault = os.Get<IVault>(new NeuronId(new BrainId("system"), IVault.Type, "mod.billing"));
        using (os.Edge.Enter(os.Edge.Module("mod.billing", new BrainId("system"))))
        {
            var stored = await moduleVault.Set("billing", "Billing", "dummy-billing-aaa");
            Assert.Equal("secret://mod.billing/billing", stored.Reference);
        }

        using (os.Edge.EnterKernel(new BrainId("system")))
        {
            Assert.Equal(["dummy-billing-aaa"], await moduleVault.Values());
        }
    }

    private sealed class DenyEphemeralPolicy : IBrainCapabilityPolicy
    {
        public CapabilityDecision Evaluate(BrainResidency residency, BrainCapability capability, string? resource = null, int usedTurns = 0)
            => residency is BrainResidency.Ephemeral
                ? CapabilityDecision.RequireClaim(capability, "Claim required for durable secrets.", resource)
                : CapabilityDecision.Allow(capability, resource);

        public ValueTask<CapabilityDecision> EvaluateAsync(string brainId, BrainCapability capability, string? resource = null, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(brainId.StartsWith("try-", StringComparison.Ordinal)
                ? CapabilityDecision.RequireClaim(capability, "Claim required for durable secrets.", resource)
                : CapabilityDecision.Allow(capability, resource));
    }
}

using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Identity;

public sealed class LocalVaultPortExternalSchemeFacts
{
    private static readonly byte[] TestMasterBytes = Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LocalVaultPort_GenericallyDelegatesAnyNonSecretUriWithSchemeToExternalResolvers()
    {
        var custody = new ConfiguredMasterKeyCustody(TestMasterBytes);
        var services = new ServiceCollection();
        services.AddSingleton<IMasterKeyCustody>(custody);
        var provider = services.BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = provider);
        os.Register<VaultNeuron>();

        var seenReferences = new List<string>();
        ValueTask<string?> ResolveExternal(string reference, CancellationToken _)
        {
            seenReferences.Add(reference);
            return ValueTask.FromResult<string?>(reference switch
            {
                "pinvault://github-pat" => "ghp_resolved_from_pinvault",
                "customvault://team/api-key" => "custom_resolved_secret",
                "op://IntoChat/Anthropic/api-key" => "sk-ant-resolved",
                "bw://Muncly/pat" => "bw-resolved",
                _ => null,
            });
        }

        var port = new LocalVaultPort(
            (_, fullKey) =>
            {
                var sep = fullKey.IndexOf('/', StringComparison.Ordinal);
                return os.Get<IVault>(new NeuronId(new BrainId(fullKey[..sep]), IVault.Type, fullKey[(sep + 1)..]));
            },
            custody,
            edge: os.Edge,
            callers: os.Callers,
            externalResolvers: [ResolveExternal]);

        var brain = new BrainId("brain-ext");
        var alice = new Actor.Person("alice", "acc-1");

        using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
        {
            var pinRes = await port.Resolve(new SecretRef { Reference = "pinvault://github-pat" }, Ct);
            Assert.Equal(SecretVaultStatus.Ok, pinRes.Status);
            Assert.Equal("ghp_resolved_from_pinvault", pinRes.Value);

            var customRes = await port.Resolve(new SecretRef { Reference = "customvault://team/api-key" }, Ct);
            Assert.Equal(SecretVaultStatus.Ok, customRes.Status);
            Assert.Equal("custom_resolved_secret", customRes.Value);

            var opRes = await port.Resolve(new SecretRef { Reference = "op://IntoChat/Anthropic/api-key" }, Ct);
            Assert.Equal(SecretVaultStatus.Ok, opRes.Status);
            Assert.Equal("sk-ant-resolved", opRes.Value);

            var bwRes = await port.Resolve(new SecretRef { Reference = "bw://Muncly/pat" }, Ct);
            Assert.Equal(SecretVaultStatus.Ok, bwRes.Status);
            Assert.Equal("bw-resolved", bwRes.Value);

            var unknownExt = await port.Resolve(new SecretRef { Reference = "unknown://missing" }, Ct);
            Assert.Equal(SecretVaultStatus.NotFound, unknownExt.Status);

            var noScheme = await port.Resolve(new SecretRef { Reference = "plain-no-scheme" }, Ct);
            Assert.Equal(SecretVaultStatus.NotFound, noScheme.Status);

            // secret:// never hits external resolvers and resolves from the local VaultNeuron.
            var stored = await port.Set("local-item", "Local", "local-secret-value", Ct);
            Assert.Equal(SecretVaultStatus.Ok, stored.Status);
            var beforeCount = seenReferences.Count;
            var localRes = await port.Resolve(stored.Secret!, Ct);
            Assert.Equal(SecretVaultStatus.Ok, localRes.Status);
            Assert.Equal("local-secret-value", localRes.Value);
            Assert.Equal(beforeCount, seenReferences.Count);
        }

        // App callers remain denied for external schemes as well.
        using (os.Edge.Enter(os.Edge.App("sandbox", alice, brain)))
        {
            var denied = await port.Resolve(new SecretRef { Reference = "pinvault://github-pat" }, Ct);
            Assert.Equal(SecretVaultStatus.Denied, denied.Status);
        }
    }
}

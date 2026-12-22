using System.Reflection;
using IntoChat.OS.Rules;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Rules;

namespace IntoChat.OS.Tests.Unit.Framework.Rules;

public sealed class IdentityRulesFacts
{
    [Fact]
    public void PrimaryConstructorsOfIdentityRulesJudgeDomainValuesWithoutBooleanFlags()
    {
        var ruleAssembly = typeof(IssuerIsKnown).Assembly;
        var identityRuleTypes = ruleAssembly
            .GetTypes()
            .Where(t => typeof(Rule).IsAssignableFrom(t) && !t.IsAbstract && t.Namespace == typeof(IssuerIsKnown).Namespace)
            .ToArray();

        Assert.NotEmpty(identityRuleTypes);

        foreach (var ruleType in identityRuleTypes)
        {
            var ctors = ruleType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var nonCopyCtors = ctors
                .Where(c => !(c.GetParameters() is { Length: 1 } p && p[0].ParameterType == ruleType))
                .ToArray();
            Assert.Contains(nonCopyCtors, c => c.GetParameters().All(p => p.ParameterType != typeof(bool)));
        }
    }

    [Fact]
    public void IdentityAndVaultRulesJudgeDomainObjectsAccurately()
    {
        var edge = IntoChat.OS.Tests.TestEdge.Authority;
        var vaultBrain = new DigitalBrain.BrainId("brain-1");
        var ownerCaller = edge.Person("alice", "acct-1", vaultBrain);
        var otherCaller = edge.Person("mallory", "acct-2", vaultBrain);
        var platformCaller = edge.Kernel(vaultBrain);
        Assert.True(IntoChat.OS.Host.Vault.VaultPolicy.CanStore(ownerCaller, "alice"));
        Assert.False(IntoChat.OS.Host.Vault.VaultPolicy.CanStore(otherCaller, "alice"));
        Assert.True(IntoChat.OS.Host.Vault.VaultPolicy.CanRemove(ownerCaller, "alice"));
        Assert.True(IntoChat.OS.Host.Vault.VaultPolicy.CanRemove(platformCaller, "alice"));
        Assert.False(IntoChat.OS.Host.Vault.VaultPolicy.CanRemove(otherCaller, "alice"));

        var issuers = new[] { new TrustedIssuer { Name = "https://auth.example" } };
        Assert.False(new IssuerIsKnown("https://auth.example", issuers).Broken);
        Assert.True(new IssuerIsKnown("https://evil.example", issuers).Broken);
    }
}

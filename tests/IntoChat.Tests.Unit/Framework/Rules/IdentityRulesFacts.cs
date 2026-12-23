namespace IntoChat.Tests.Unit.Framework.Rules;

public sealed class IdentityRulesFacts
{
    [Fact]
    public void VaultPolicyJudgesCallersAccurately()
    {
        var edge = IntoChat.Tests.TestEdge.Authority;
        var vaultBrain = new DigitalBrain.BrainId("brain-1");
        var ownerCaller = edge.Person("alice", "acct-1", vaultBrain);
        var otherCaller = edge.Person("mallory", "acct-2", vaultBrain);
        var platformCaller = edge.Kernel(vaultBrain);
        Assert.True(IntoChat.Host.Vault.VaultPolicy.CanStore(ownerCaller, "alice"));
        Assert.False(IntoChat.Host.Vault.VaultPolicy.CanStore(otherCaller, "alice"));
        Assert.True(IntoChat.Host.Vault.VaultPolicy.CanRemove(ownerCaller, "alice"));
        Assert.True(IntoChat.Host.Vault.VaultPolicy.CanRemove(platformCaller, "alice"));
        Assert.False(IntoChat.Host.Vault.VaultPolicy.CanRemove(otherCaller, "alice"));
    }
}

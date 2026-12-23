using IntoChat.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.Tests.Unit.Modules.Infrastructure.Secrets;

public sealed class VaultwardenCredentialVaultFacts
{
    [Fact]
    public void VaultSecretRef_parses_bitwarden_uris()
    {
        var pat = new VaultSecretRef("bw://Muncly CRM/pat");
        Assert.Equal("bw", pat.Scheme);
        Assert.True(pat.TryParseBitwarden(out var item, out var field));
        Assert.Equal("Muncly CRM", item);
        Assert.Equal("pat", field);

        var op = new VaultSecretRef("op://IntoChat/Muncly CRM/pat");
        Assert.False(op.TryParseBitwarden(out _, out _));
    }
}

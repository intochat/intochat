using IntoChat.Sandbox;
using Xunit;

namespace IntoChat.Tests.Unit.Sandbox;

public sealed class PeAssemblyVerifierHardeningFacts
{
    [Theory]
    [InlineData("IntoChat.Identity.Contracts")]
    [InlineData("IntoChat.Auth.Contracts")]
    [InlineData("Custom.Identity.Internal")]
    [InlineData("Custom.Auth.Tokens")]
    public void Restricted_identity_and_auth_contracts_are_never_allowed(string assemblyName)
    {
        Assert.True(PeAssemblyVerifier.IsRestrictedContractName(assemblyName));
        Assert.False(PeAssemblyVerifier.IsAssemblyAllowed(assemblyName));
    }

    [Fact]
    public void Path_traversal_assembly_names_are_rejected()
    {
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("../IntoChat.Chat.Contracts", AppContext.BaseDirectory));
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly(@"..\IntoChat.Chat.Contracts", AppContext.BaseDirectory));
    }

    [Fact]
    public void Empty_or_oversized_pe_images_are_rejected()
    {
        Assert.NotEmpty(PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke([]));
        var oversized = new byte[PeAssemblyVerifier.MaxAssemblyBytes + 1];
        Assert.NotEmpty(PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(oversized));
    }
}

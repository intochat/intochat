using IntoChat.Sandbox;
using IntoChat.Sdk.Sandbox;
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
        Assert.False(BehaviorAlc.IsAssemblyAdmitted(assemblyName));
    }

    [Fact]
    public void Path_traversal_assembly_names_are_rejected()
    {
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly("../IntoChat.Chat", AppContext.BaseDirectory));
        Assert.False(PeAssemblyVerifier.IsTrustedAdmittedContractAssembly(@"..\IntoChat.Chat", AppContext.BaseDirectory));
    }

    [Fact]
    public void Empty_or_oversized_pe_images_are_rejected()
    {
        Assert.NotEmpty(PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke([]));
        var oversized = new byte[PeAssemblyVerifier.MaxAssemblyBytes + 1];
        Assert.NotEmpty(PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(oversized));
    }

    [Theory]
    [InlineData("intochat", "IntoChat")]
    [InlineData("1password", "OnePassword")]
    [InlineData("acme-corp", "AcmeCorp")]
    [InlineData("artcraft", "Artcraft")]
    public void Canonical_publisher_prefix_normalizes_owner_ids(string publisherId, string expected)
    {
        Assert.Equal(expected, PeAssemblyVerifier.CanonicalPublisherPrefix(publisherId));
    }

    [Fact]
    public void External_publisher_spoofing_intochat_namespace_is_rejected()
    {
        var intoChatSdkBytes = File.ReadAllBytes(typeof(IntoChat.Sdk.Secrets.ISecrets).Assembly.Location);
        var errors = PeAssemblyVerifier.VerifyPublisherNamespaceIsolation(intoChatSdkBytes, "evil");
        Assert.NotEmpty(errors);
        Assert.Contains(errors, static e => e.Contains("forbidden from declaring types in reserved namespace", StringComparison.Ordinal));
    }
}

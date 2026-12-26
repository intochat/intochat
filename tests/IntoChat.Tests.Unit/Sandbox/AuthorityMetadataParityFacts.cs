using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Tests.Unit.Sandbox;

// Authority contract discovery is derived from framework access metadata ([Internal], [PerAccount], [PersonOnly], any other
// non-public access attribute), never from namespace strings. Every contract the old prefix heuristic protected is still
// excluded by metadata (equal or stricter); ordinary contracts stay discoverable and scriptable.
public sealed class AuthorityMetadataParityFacts
{
    public static TheoryData<Type> AttributedAuthorityContracts => new()
    {
        typeof(IntoChat.Sdk.Tools.Confirmation.IConfirmations),
        typeof(IntoChat.Sdk.Identity.IIdentity),
        typeof(IntoChat.Sdk.Identity.IGrants),
        typeof(IntoChat.Sdk.Identity.ISessions),
        typeof(IntoChat.Capabilities.Identity.IIdentityProvider),
        typeof(IntoChat.Capabilities.Identity.IIdentityDirectoryPort),
        typeof(IntoChat.Capabilities.Identity.IIdentitySessionPort),
        typeof(IntoChat.Capabilities.Secrets.ISecretRedactor),
        typeof(IntoChat.Capabilities.Secrets.ISecretValueSource),
        typeof(IntoChat.Sdk.Secrets.ISecretVaultPort),
        typeof(IntoChat.Sdk.Secrets.ISecretSealer),
        typeof(IntoChat.Sdk.Identity.IBrainBirths),
        typeof(IntoChat.Sdk.Identity.IIdentityClient),
        typeof(IntoChat.Sdk.Identity.IServiceAssertions),
        typeof(IntoChat.Sdk.Identity.IServiceAssertionSigner),
        typeof(IntoChat.Sdk.Connectors.Connections.IConnectionSecretBinder),
        typeof(IntoChat.Sdk.Secrets.IVault),
        typeof(IntoChat.Identity.Codes.ICodeKey),
        typeof(IntoChat.Identity.Codes.ICodeIndex),
        typeof(IntoChat.Sdk.Identity.ICodeBook),
    };

    [Theory]
    [MemberData(nameof(AttributedAuthorityContracts))]
    public void AttributedAuthorityContractsAreExcludedByMetadataNotByPrefix(Type contract)
    {
        Assert.True(ContractCatalog.IsAuthorityOrInternal(contract), $"{contract.FullName} must stay an authority contract.");
        Assert.True(ContractCatalog.IsAuthority(contract.FullName), $"{contract.FullName} name is authority.");
        Assert.False(ContractCatalog.IsDiscoverable(contract), $"{contract.FullName} must not be discoverable by scripts.");

        var attributes = contract.GetCustomAttributes(inherit: false);
        Assert.Contains(attributes, static attribute => attribute is InternalAttribute or PerAccountAttribute or PersonOnlyAttribute);
    }

    [Theory]
    [InlineData("IntoChat.Confirmation")]
    [InlineData("IntoChat.Capabilities.Identity")]
    [InlineData("IntoChat.Capabilities.Secrets")]
    [InlineData("IntoChat.Capabilities.Connections.Sealing")]
    [InlineData("IntoChat.Identity")]
    public void NamespacesWithAttributedAuthorityTypesStayProtected(string @namespace)
        => Assert.True(ContractCatalog.IsAuthority(@namespace), $"{@namespace} still contains authority contracts.");

    [Fact]
    public void OrdinaryScriptFacingContractsStayDiscoverableAndCallable()
    {
        // Contracts scripts legitimately use stay outside the authority set (Ai.Memory is script-facing via ai.memory).
        Type[] ordinary =
        [
            typeof(IntoChat.Sdk.Memory.IBrainMemory),
            typeof(IntoChat.Sdk.AI.Agents.IAgentAsk),
        ];

        foreach (var contract in ordinary)
        {
            Assert.False(ContractCatalog.IsAuthorityOrInternal(contract), $"{contract.FullName} is not an authority contract.");
        }
    }

    [Fact]
    public void MethodLevelInternalOrchestrationOperationsAreFilteredFromTheDescribedContract()
    {
        var described = ContractCatalog.Describe(typeof(IntoChat.Sdk.Memory.IBrainMemory));

        Assert.DoesNotContain(described.Methods, static m => m.Name is nameof(IntoChat.Sdk.Memory.IBrainMemory.AssembleTurnPack) or nameof(IntoChat.Sdk.Memory.IBrainMemory.RecordSettledTurn));
        Assert.Contains(described.Methods, static m => m.Name == nameof(IntoChat.Sdk.Memory.IBrainMemory.SearchMemory));
    }
}

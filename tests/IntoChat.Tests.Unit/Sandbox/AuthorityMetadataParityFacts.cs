using IntoChat.Access;
using InoMemory = IntoChat.Modules.AI.Memory.IMemory;
using IntoChat.Modules.Apps.Approvals;
using IntoChat.Host.Surface;

namespace IntoChat.Tests.Unit.Sandbox;

// Authority contract discovery is derived from framework access metadata ([Internal], [PerAccount], [PersonOnly], any other
// non-public access attribute), never from namespace strings. Every contract the old prefix heuristic protected is still
// excluded by metadata (equal or stricter); ordinary contracts stay discoverable and scriptable.
public sealed class AuthorityMetadataParityFacts
{
    public static TheoryData<Type> AttributedAuthorityContracts => new()
    {
        typeof(IntoChat.Confirmation.IConfirmations),
        typeof(IntoChat.Confirmation.IConfirmationInbox),
        typeof(IntoChat.Capabilities.Identity.IIdentity),
        typeof(IntoChat.Capabilities.Identity.IGrants),
        typeof(IntoChat.Capabilities.Identity.ISessions),
        typeof(IntoChat.Capabilities.Identity.IIdentityProvider),
        typeof(IntoChat.Capabilities.Identity.IIdentityDirectoryPort),
        typeof(IntoChat.Capabilities.Identity.IIdentitySessionPort),
        typeof(IntoChat.Capabilities.Identity.ISignInHandler),
        typeof(IntoChat.Capabilities.Secrets.ISecrets),
        typeof(IntoChat.Capabilities.Secrets.ISecretRedactor),
        typeof(IntoChat.Capabilities.Secrets.ISecretStoreBackend),
        typeof(IntoChat.Capabilities.Secrets.ISecretValueSource),
        typeof(IntoChat.Capabilities.Secrets.ISecretVaultPort),
        typeof(IntoChat.Capabilities.Connections.Sealing.ISecretSealer),
        typeof(IntoChat.Capabilities.Connections.Sealing.IBrainSecretSealer),
        typeof(IApprovals),
        typeof(IntoChat.Modules.Identity.Contracts.Accounts.IBrainBirths),
        typeof(IntoChat.Modules.Identity.Contracts.Accounts.IIdentityClient),
        typeof(IntoChat.Modules.Identity.Contracts.Accounts.IServiceAssertions),
        typeof(IntoChat.Modules.Identity.Contracts.Accounts.IServiceAssertionSigner),
        typeof(IntoChat.Modules.Identity.Contracts.Connections.IConnectionSecretBinder),
        typeof(IntoChat.Modules.Identity.Contracts.Entries.IBrainEntries),
        typeof(IntoChat.Modules.Identity.Contracts.Entries.IBrainProviderKeys),
        typeof(IntoChat.Modules.Identity.Contracts.Entries.IBrainProviderKeyStatus),
        typeof(IntoChat.Modules.Identity.Contracts.Integrations.IIntegration),
        typeof(IntoChat.Modules.Identity.Contracts.Codes.ICodeKey),
        typeof(IntoChat.Modules.Identity.Contracts.Codes.ICodeIndex),
        typeof(IntoChat.Modules.Identity.Contracts.Codes.ICodeBook),
        typeof(IntoChat.Modules.Identity.Contracts.Handles.IHandleDirectory),
        typeof(IntoChat.Modules.Identity.Contracts.Handles.IHandleLandingRenderer),
        typeof(IntoChat.Modules.Identity.Contracts.Keys.IBrainKeys),
        typeof(IntoChat.Modules.Identity.Contracts.Keys.IBrainKeysCrypto),
    };

    [Theory]
    [MemberData(nameof(AttributedAuthorityContracts))]
    public void AttributedAuthorityContractsAreExcludedByMetadataNotByPrefix(Type contract)
    {
        Assert.True(NeuronContractDiscovery.IsAuthorityOrInternal(contract), $"{contract.FullName} must stay an authority contract.");
        Assert.True(NeuronContractDiscovery.IsAuthorityContract(contract.FullName), $"{contract.FullName} name is authority.");
        Assert.False(NeuronContractDiscovery.IsDiscoverableContract(contract), $"{contract.FullName} must not be discoverable by scripts.");

        var attributes = contract.GetCustomAttributes(inherit: false);
        Assert.Contains(attributes, static attribute => attribute is InternalAttribute or PerAccountAttribute or PersonOnlyAttribute);
    }

    [Theory]
    [InlineData("IntoChat.Confirmation")]
    [InlineData("IntoChat.Capabilities.Identity")]
    [InlineData("IntoChat.Capabilities.Secrets")]
    [InlineData("IntoChat.Capabilities.Connections.Sealing")]
    [InlineData("IntoChat.Modules.Apps.Approvals")]
    [InlineData("IntoChat.Modules.Identity")]
    public void NamespacesWithAttributedAuthorityTypesStayProtected(string @namespace)
        => Assert.True(NeuronContractDiscovery.IsAuthorityContract(@namespace), $"{@namespace} still contains authority contracts.");

    [Fact]
    public void OrdinaryScriptFacingContractsStayDiscoverableAndCallable()
    {
        // Contracts scripts legitimately use stay outside the authority set (Ai.Memory is script-facing via ai.memory).
        Type[] ordinary =
        [
            typeof(InoMemory),
            typeof(IntoChat.Modules.AI.Memory.IBrainMemory),
            typeof(IntoChat.Modules.Web.IWebSearch),
            typeof(IntoChat.Modules.Flutter.Conversations.IConversation),
            typeof(IntoChat.Modules.Apps.IFiles),
            typeof(IntoChat.Modules.Apps.IFocus),
            typeof(IntoChat.Modules.Microsoft.GitHub.IGitHubRepo),
        ];

        foreach (var contract in ordinary)
        {
            Assert.False(NeuronContractDiscovery.IsAuthorityOrInternal(contract), $"{contract.FullName} is not an authority contract.");
        }
    }

    [Fact]
    public void MethodLevelInternalOrchestrationOperationsAreFilteredFromTheDescribedContract()
    {
        var described = NeuronContractDiscovery.Describe(typeof(IntoChat.Modules.AI.Memory.IBrainMemory));

        Assert.DoesNotContain(described.Methods, static m => m.Name is nameof(IntoChat.Modules.AI.Memory.IBrainMemory.AssembleTurnPack) or nameof(IntoChat.Modules.AI.Memory.IBrainMemory.RecordSettledTurn));
        Assert.Contains(described.Methods, static m => m.Name == nameof(IntoChat.Modules.AI.Memory.IBrainMemory.SearchMemory));
    }
}

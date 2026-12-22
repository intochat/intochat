using IntoChat.OS.Access;
using InoMemory = IntoChat.OS.Modules.AI.Memory.IMemory;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Host.Surface;

namespace IntoChat.OS.Tests.Unit.Sandbox;

// Authority contract discovery is derived from framework access metadata ([Internal], [PerAccount], [PersonOnly], any other
// non-public access attribute), never from namespace strings. Every contract the old prefix heuristic protected is still
// excluded by metadata (equal or stricter); ordinary contracts stay discoverable and scriptable.
public sealed class AuthorityMetadataParityFacts
{
    public static TheoryData<Type> AttributedAuthorityContracts => new()
    {
        typeof(IntoChat.OS.Confirmation.IConfirmations),
        typeof(IntoChat.OS.Confirmation.IConfirmationInbox),
        typeof(IntoChat.OS.Capabilities.Identity.IIdentity),
        typeof(IntoChat.OS.Capabilities.Identity.IGrants),
        typeof(IntoChat.OS.Capabilities.Identity.ISessions),
        typeof(IntoChat.OS.Capabilities.Identity.IIdentityProvider),
        typeof(IntoChat.OS.Capabilities.Identity.IIdentityDirectoryPort),
        typeof(IntoChat.OS.Capabilities.Identity.IIdentitySessionPort),
        typeof(IntoChat.OS.Capabilities.Identity.ISignInHandler),
        typeof(IntoChat.OS.Capabilities.Secrets.ISecrets),
        typeof(IntoChat.OS.Capabilities.Secrets.ISecretRedactor),
        typeof(IntoChat.OS.Capabilities.Secrets.ISecretStoreBackend),
        typeof(IntoChat.OS.Capabilities.Secrets.ISecretValueSource),
        typeof(IntoChat.OS.Capabilities.Secrets.ISecretVaultPort),
        typeof(IntoChat.OS.Capabilities.Connections.Sealing.ISecretSealer),
        typeof(IntoChat.OS.Capabilities.Connections.Sealing.IBrainSecretSealer),
        typeof(IApprovals),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Accounts.IBrainBirths),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Accounts.IServiceAssertions),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Accounts.IServiceAssertionSigner),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Connections.IConnectionSecretBinder),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainEntries),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainProviderKeys),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Entries.IBrainProviderKeyStatus),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Integrations.IIntegration),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeKey),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeIndex),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Codes.ICodeBook),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Handles.IHandleDirectory),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Handles.IHandleLandingRenderer),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Keys.IBrainKeys),
        typeof(IntoChat.OS.Modules.Identity.Contracts.Keys.IBrainKeysCrypto),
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
    [InlineData("IntoChat.OS.Confirmation")]
    [InlineData("IntoChat.OS.Capabilities.Identity")]
    [InlineData("IntoChat.OS.Capabilities.Secrets")]
    [InlineData("IntoChat.OS.Capabilities.Connections.Sealing")]
    [InlineData("IntoChat.OS.Modules.Apps.Approvals")]
    [InlineData("IntoChat.OS.Modules.Identity")]
    public void NamespacesWithAttributedAuthorityTypesStayProtected(string @namespace)
        => Assert.True(NeuronContractDiscovery.IsAuthorityContract(@namespace), $"{@namespace} still contains authority contracts.");

    [Fact]
    public void OrdinaryScriptFacingContractsStayDiscoverableAndCallable()
    {
        // Contracts scripts legitimately use stay outside the authority set (Ai.Memory is script-facing via ai.memory).
        Type[] ordinary =
        [
            typeof(InoMemory),
            typeof(IntoChat.OS.Modules.AI.Memory.IBrainMemory),
            typeof(IntoChat.OS.Modules.Web.IWebSearch),
            typeof(IntoChat.OS.Modules.Flutter.Conversations.IConversation),
            typeof(IntoChat.OS.Modules.Apps.IFiles),
            typeof(IntoChat.OS.Modules.Apps.IFocus),
            typeof(IntoChat.OS.Modules.Microsoft.GitHub.IGitHubRepo),
        ];

        foreach (var contract in ordinary)
        {
            Assert.False(NeuronContractDiscovery.IsAuthorityOrInternal(contract), $"{contract.FullName} is not an authority contract.");
        }
    }

    [Fact]
    public void MethodLevelInternalOrchestrationOperationsAreFilteredFromTheDescribedContract()
    {
        var described = NeuronContractDiscovery.Describe(typeof(IntoChat.OS.Modules.AI.Memory.IBrainMemory));

        Assert.DoesNotContain(described.Methods, static m => m.Name is nameof(IntoChat.OS.Modules.AI.Memory.IBrainMemory.AssembleTurnPack) or nameof(IntoChat.OS.Modules.AI.Memory.IBrainMemory.RecordSettledTurn));
        Assert.Contains(described.Methods, static m => m.Name == nameof(IntoChat.OS.Modules.AI.Memory.IBrainMemory.SearchMemory));
    }
}

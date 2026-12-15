using System.Reflection;
using DigitalBrain.Access;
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
        typeof(DigitalBrain.Confirmation.IConfirmations),
        typeof(DigitalBrain.Confirmation.IConfirmationInbox),
        typeof(DigitalBrain.Capabilities.Identity.IIdentity),
        typeof(DigitalBrain.Capabilities.Identity.IGrants),
        typeof(DigitalBrain.Capabilities.Identity.ISessions),
        typeof(DigitalBrain.Capabilities.Identity.IIdentityProvider),
        typeof(DigitalBrain.Capabilities.Identity.IIdentityDirectoryPort),
        typeof(DigitalBrain.Capabilities.Identity.IIdentitySessionPort),
        typeof(DigitalBrain.Capabilities.Identity.ISignInHandler),
        typeof(DigitalBrain.Capabilities.Secrets.ISecrets),
        typeof(DigitalBrain.Capabilities.Secrets.ISecretRedactor),
        typeof(DigitalBrain.Capabilities.Secrets.ISecretStoreBackend),
        typeof(DigitalBrain.Capabilities.Secrets.ISecretValueSource),
        typeof(DigitalBrain.Capabilities.Secrets.ISecretVaultPort),
        typeof(DigitalBrain.Capabilities.Connections.Sealing.ISecretSealer),
        typeof(DigitalBrain.Capabilities.Connections.Sealing.IBrainSecretSealer),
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
    [InlineData("DigitalBrain.Confirmation")]
    [InlineData("DigitalBrain.Capabilities.Identity")]
    [InlineData("DigitalBrain.Capabilities.Secrets")]
    [InlineData("DigitalBrain.Capabilities.Connections.Sealing")]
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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Metadata;
using Orleans.Runtime;
using Orleans.Versions.Compatibility;
using Orleans.Versions.Selector;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public static partial class OrleansRuntimeAot
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterCoreEnums(IServiceCollection services)
    {
        AddEnum<BrainRecordChange>(services);
        AddEnum<BrainLogFormat>(services);
        AddEnum<JournalStateChange>(services);
        AddEnum<HostPolicy>(services);
        AddEnum<CapabilityConnectionMode>(services);
        AddEnum<ClusteringBinding>(services);
        AddEnum<GrainStoreBinding>(services);
        AddEnum<RemindersBinding>(services);
        AddEnum<SecretsBinding>(services);
        AddEnum<HttpBinding>(services);
        AddEnum<SandboxBinding>(services);
        AddEnum<ModelBinding>(services);
        AddEnum<UiBinding>(services);
        AddEnum<ClusterStoreBinding>(services);
        AddEnum<Topology>(services);
        AddEnum<DigitalBrain.Confirmation.ConfirmationAction>(services);
        AddEnum<DigitalBrain.Confirmation.ConfirmationPolicy>(services);
        AddEnum<DigitalBrain.Confirmation.ConfirmationOutcome>(services);
        AddEnum<DigitalBrain.Confirmation.ConfirmationDenyReason>(services);
        AddEnum<DigitalBrain.Confirmation.PrincipalKind>(services);
        AddEnum<BrainActivityKind>(services);
        AddEnum<InvocationResultKind>(services);
        RegisterCoreEnumsTail(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterCoreEnumsTail(IServiceCollection services)
    {
        AddEnum<DigitalBrain.Modules.NeedKind>(services);
        AddEnum<DeactivationCause>(services);
        AddEnum<DigitalBrain.Operations.OperationPhase>(services);
        AddEnum<DigitalBrain.Limits.ProposalStatus>(services);
        AddEnum<DigitalBrain.Limits.PolicyMeasure>(services);
        AddEnum<DigitalBrain.Limits.PolicyWindowKind>(services);
        AddEnum<DigitalBrain.Limits.PolicyOp>(services);
        AddEnum<DigitalBrain.Units.SynapseKind>(services);
        AddEnum<AnswerStatus>(services);
        AddEnum<DigitalBrain.Units.DeployStatus>(services);
        AddEnum<DigitalBrain.Units.InstallStatus>(services);
        AddEnum<DigitalBrain.Time.ScheduleKind>(services);
        AddEnum<DigitalBrain.Units.UnitView>(services);
        AddEnum<TraceDetailStatus>(services);
        AddEnum<CostKind>(services);
        AddEnum<UsageGrouping>(services);
        AddEnum<ExternalCallOutcomeKind>(services);
        AddEnum<ExternalAccountingStatus>(services);
        AddEnum<ExternalCallState>(services);
        AddEnum<FundingKind>(services);
        AddEnum<PricingStatus>(services);
        AddEnum<ExternalChargePolicy>(services);
        AddEnum<DigitalBrain.Graph.KnotModality>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterCapabilityEnums(IServiceCollection services)
    {
        AddEnum<DigitalBrain.Capabilities.Connections.Connectors.OAuthTokenFailure>(services);
        AddEnum<IdentityPosture>(services);
        AddEnum<DigitalBrain.Capabilities.Identity.Model.Refusal>(services);
        AddEnum<SecretVaultStatus>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.ItemKind>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.ItemFlags>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.SortKey>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.SearchMode>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.QuotaState>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.WriteKind>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.ConflictPolicy>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.Confinement.ConfinementReason>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.Confinement.PathFlavor>(services);
        AddEnum<DigitalBrain.UI.FieldKind>(services);
        AddEnum<DigitalBrain.UI.IntentKind>(services);
        AddEnum<DigitalBrain.UI.BadgeTone>(services);
        AddEnum<DigitalBrain.UI.AppLaunch>(services);
        AddEnum<ConnectionStatus>(services);
        RegisterCapabilityEnumsTail(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterCapabilityEnumsTail(IServiceCollection services)
    {
        AddEnum<ConnectionProbeOutcome>(services);
        AddEnum<IntegrationStatus>(services);
        AddEnum<SecretStatus>(services);
        AddEnum<MemberRole>(services);
        AddEnum<BrainKind>(services);
        AddEnum<CallDenial>(services);
        AddEnum<GrantMode>(services);
        AddEnum<TypeKind>(services);
        AddEnum<TypeKindSurrogate>(services);
        AddEnum<SiloStatus>(services);
        AddEnum<EnumerationResult>(services);
        AddEnum<DigitalBrain.Capabilities.Mesh.CapabilityGrantFailure>(services);
        AddEnum<DigitalBrain.Identity.Local.Custody.MasterKeyCustodyKind>(services);
        AddEnum<DigitalBrain.Capabilities.Connections.Catalog.ConnectionKind>(services);
        AddEnum<DigitalBrain.Capabilities.Connections.Connectors.OAuthDevicePollStatus>(services);
        AddEnum<DigitalBrain.Capabilities.Connections.Requests.AuthorizationChallengeKind>(services);
        AddEnum<DigitalBrain.Capabilities.Http.EgressReach>(services);
        AddEnum<DigitalBrain.Capabilities.Storage.Gating.StorageWritePolicy>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterValueTypes(IServiceCollection services)
    {
        AddValue<DateTimeOffset>(services);
        AddNullableValue<DateTimeOffset>(services);
        AddValue<TimeSpan>(services);
        AddNullableValue<TimeSpan>(services);
        AddValue<long>(services);
        AddNullableValue<long>(services);
        AddValue<int>(services);
        AddNullableValue<int>(services);
        AddValue<double>(services);
        AddNullableValue<double>(services);
        AddValue<bool>(services);
        AddNullableValue<bool>(services);
        AddValue<Guid>(services);
        AddNullableValue<Guid>(services);
        AddValue<byte>(services);
        AddNullableValue<byte>(services);
        AddValue<float>(services);
        AddNullableValue<float>(services);
        AddValue<decimal>(services);
        AddNullableValue<decimal>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterSurrogates(IServiceCollection services)
    {
        AddValueSurrogate<JsonElement, JsonElementSurrogate, JsonElementSurrogateConverter>(services);
        AddClassSurrogate<RuntimeInvocation, RuntimeInvocationSurrogate, RuntimeInvocationSurrogateConverter>(services);
        AddClassSurrogate<BrainInstance, BrainInstanceSurrogate, BrainInstanceSurrogateConverter>(services);
        AddValueSurrogate<TypeKind, TypeKindSurrogate, TypeKindSurrogateConverter>(services);
        AddClassSurrogate<BrainType, BrainTypeSurrogate, BrainTypeSurrogateConverter>(services);
        AddClassSurrogate<ConnectionView, ConnectionViewSurrogate, ConnectionViewSurrogateConverter>(services);
        AddClassSurrogate<OAuthGrant, OAuthGrantSurrogate, OAuthGrantSurrogateConverter>(services);
        AddClassSurrogate<ConnectionProbeResult, ConnectionProbeResultSurrogate, ConnectionProbeResultSurrogateConverter>(services);
        AddClassSurrogate<IntegrationSnapshot, IntegrationSnapshotSurrogate, IntegrationSnapshotSurrogateConverter>(services);
        AddClassSurrogate<ConfigureIntegration, ConfigureIntegrationSurrogate, ConfigureIntegrationSurrogateConverter>(services);
        AddClassSurrogate<ReleasedIntegration, ReleasedIntegrationSurrogate, ReleasedIntegrationSurrogateConverter>(services);
        AddClassSurrogate<Trace, TraceSurrogate, TraceSurrogateConverter>(services);
        AddClassSurrogate<Owner, OwnerSurrogate, OwnerSurrogateConverter>(services);
        AddClassSurrogate<BrainResidency, BrainResidencySurrogate, BrainResidencySurrogateConverter>(services);
        AddClassSurrogate<BrainResidency.Ephemeral, BrainResidencySurrogate, EphemeralBrainResidencySurrogateConverter>(services);
        RegisterSurrogatesTail(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterSurrogatesTail(IServiceCollection services)
    {
        AddClassSurrogate<BrainResidency.Persistent, BrainResidencySurrogate, PersistentBrainResidencySurrogateConverter>(services);
        AddClassSurrogate<BrainState, BrainStateSurrogate, BrainStateSurrogateConverter>(services);
        AddClassSurrogate<SealedSecret, SealedSecretSurrogate, SealedSecretSurrogateConverter>(services);
        AddClassSurrogate<SecretRef, SecretRefSurrogate, SecretRefSurrogateConverter>(services);
        AddClassSurrogate<Account, AccountSurrogate, AccountSurrogateConverter>(services);
        AddClassSurrogate<Member, MemberSurrogate, MemberSurrogateConverter>(services);
        AddClassSurrogate<DigitalBrain.Capabilities.Identity.BrainEntry, BrainEntrySurrogate, BrainEntrySurrogateConverter>(services);
        AddClassSurrogate<BrainProvision, BrainProvisionSurrogate, BrainProvisionSurrogateConverter>(services);
        AddClassSurrogate<CallDecision, CallDecisionSurrogate, CallDecisionSurrogateConverter>(services);
        AddClassSurrogate<Grant, GrantSurrogate, GrantSurrogateConverter>(services);
        AddValueSurrogate<NeuronId, NeuronIdSurrogate, NeuronIdSurrogateConverter>(services);
        AddValueSurrogate<BrainId, BrainIdSurrogate, BrainIdSurrogateConverter>(services);
        AddValueSurrogate<DigitalBrain.Capabilities.Mesh.ShardCid, ShardCidSurrogate, ShardCidSurrogateConverter>(services);
        AddValueSurrogate<DigitalBrain.Capabilities.Mesh.CapabilityGrantDecision, CapabilityGrantDecisionSurrogate, CapabilityGrantDecisionSurrogateConverter>(services);
    }
}

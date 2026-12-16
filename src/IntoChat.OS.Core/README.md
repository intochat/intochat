# IntoChat.OS.Core

One OS Core implementation assembly: the AI, Workspace, Plugins, Roslyn, Identity and Infrastructure bounded contexts, the Aspire, ComputeFabric, Mesh and SystemLifecycle components, and the shipped shell apps. Contract SDK assemblies stay at their frozen paths (D-014).

Module id: `ai`.

How to test: this module has no tests project yet.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:ai:Options` (environment prefix `IntoChatOS__Modules__ai__Options__`).

Options:

| Option | Type | Default | Required |
| --- | --- | --- | --- |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |
| `Endpoint` | integration setting | unset | no |

Secrets (names only; values are sealed per brain, never configuration):

| Secret | Required |
| --- | --- |
| `ApiKey` | yes |
| `ApiKey` | yes |
| `ApiKey` | yes |
| `ApiKey` | yes |
| `ApiKey` | yes |
| `ApiKey` | no |
| `ApiKey` | yes |

Contracts: assembly `IntoChat.OS.Modules.AI.Contracts` (`IAgentAsk`, `IAgentContext`, `IAgentMessage`, `IAgentTurnEngine`, `IAttachments`, `IBrainMemory`, `ICallArchive`, `ICallRoom`, `ICallTranscript`, `IClientCodeSandboxConsent`, `IClientResourceConsent`, `ICloudBrainRelayClient`, `IConnectedComputeRouter`, `IConnectedComputeTransport`, `IConsentedFolderRootProvider`, `ICredentialResolver`, `IDecisionGate`, `IDeviceChatRoute`, `IDeviceEnrollmentRedeemer`, `IDeviceEnrollment`, `IDeviceInstallReports`, `IDeviceLinkCredentialsProvider`, `IDeviceLink`, `IDevice`, `IDocumentationEntity`, `IEmbeddingModel`, `IEntityPerception`, `IImageGeneration`, `IImageGenerator`, `IInferenceConnection`, `ILLM`, `ILocalPcResourceExecutor`, `ILocalRuntime`, `ILocalSandboxExecutor`, `IMemoryEntry`, `IMemoryScoped`, `IMemoryWriter`, `IMemory`, `IModelCatalog`, `IModelInference`, `IModelRoleClient`, `IModelRoleClients`, `INonceCache`, `IOfferedWorkflows`, `IOwnerVoicePreemptionHook`, `IPendingDeviceEnrollmentStore`, `IPersonalMemory`, `IRemotePcResource`, `IRemoteSynapseTunnel`, `IResonanceField`, `ISessionJournal`, `ISqliteImporters`, `IStreamingLocalSandboxExecutor`, `ISystemOne`, `ITrainingGym`, `IUiIntrospector`, `IVennSystemOne`, `IVoiceActivityDetector`, `IVoiceActivity`, `IWork`, `IWorkingMemory`).
Hosting: runs in process.
<!-- END GENERATED -->

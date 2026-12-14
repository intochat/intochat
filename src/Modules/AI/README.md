# IntoChat.OS.Modules.AI

Intelligence and compute bounded context: multi-provider LLM and embedding clients, agents, memory, voice, local device runtimes, and device link.

Module id: `ai`.

How to test: unit facts in `tests/IntoChat.OS.Tests.Unit/Modules/AI`, integration facts in `tests/IntoChat.OS.Tests.Integration/Modules/AI`.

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

Contracts: assembly `IntoChat.OS.Modules.AI.Contracts` (`IAgentAsk`, `IAgentContext`, `IAgentMessage`, `IAgentTurnEngine`, `IAttachments`, `IBrainMemory`, `ICallArchive`, `ICallRoom`, `ICallTranscript`, `IClientCodeSandboxConsent`, `IClientResourceConsent`, `ICloudBrainRelayClient`, `IConnectedComputeRouter`, `IConnectedComputeTransport`, `IConsentedFolderRootProvider`, `ICredentialResolver`, `IDeviceChatRoute`, `IDeviceEnrollmentRedeemer`, `IDeviceEnrollment`, `IDeviceInstallReports`, `IDeviceLinkCredentialsProvider`, `IDeviceLink`, `IDevice`, `IEmbeddingModel`, `IGiDojo`, `IImageGeneration`, `IImageGenerator`, `IInferenceConnection`, `ILLM`, `ILocalPcResourceExecutor`, `ILocalRuntime`, `ILocalSandboxExecutor`, `IMemoryEntry`, `IMemoryWriter`, `IMemory`, `IModelCatalog`, `IModelInference`, `IModelRoleClient`, `IModelRoleClients`, `INonceCache`, `IOfferedWorkflows`, `IOwnerVoicePreemptionHook`, `IPendingDeviceEnrollmentStore`, `IPersonalMemory`, `IRemotePcResource`, `IRemoteSynapseTunnel`, `IResonanceField`, `ISessionJournal`, `ISqliteImporters`, `IStreamingLocalSandboxExecutor`, `ISystemOne`, `IUiIntrospector`, `IVennSystemOne`, `IVoiceActivityDetector`, `IVoiceActivity`, `IWork`, `IWorkingMemory`).
Hosting: runs in process.
<!-- END GENERATED -->

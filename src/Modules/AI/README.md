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
| `ApiKey` | yes |
| `ApiKey` | yes |

Contracts: assembly `IntoChat.OS.Contracts` (`IAgentAsk`, `IAgentContext`, `IAppRun`, `IAppSettings`, `IAppStorageHook`, `IAppStore`, `IAppStudio`, `IApp`, `IApprovals`, `IArtCraftEngine`, `IBrainOwners`, `IBrainToolsConnection`, `IBuildChoices`, `ICapabilitySatisfaction`, `IClientGrants`, `ICodeGraph`, `ICodeOrchestrationAstSanitizer`, `ICodeOrchestrationModel`, `ICodeOrchestration`, `ICompiledApps`, `ICompute`, `IConsentedFolderRootProvider`, `IConversationMigrationService`, `IConversation`, `ICreator`, `IData`, `IDebuggerReads`, `IDeployedApp`, `IDeployedApps`, `IDesktopRecords`, `IDesktopShell`, `IDrafter`, `IEmbeddingModel`, `IEngineerFlow`, `IEngineerPlanner`, `IEngineerRuns`, `IEngineerWorkbench`, `IEngineeringHarness`, `IFeatureReconciler`, `IFileShares`, `IFiles`, `IFlowStarter`, `IFlows`, `IFocus`, `IFriendPeerDirectory`, `IFriends`, `IImageGeneration`, `IImageGenerator`, `IInoRecords`, `IInstalledApps`, `IInstalledModules`, `IKnowledgeStore`, `ILLM`, `ILegacyAgent`, `ILiveEnvironment`, `ILiveVerifier`, `IMarketplace`, `IMcpConnectionSeedProvider`, `IMcpToolConnection`, `IMemory`, `IModelCatalog`, `IModelInference`, `INotifications`, `IPosts`, `IPresence`, `IProfileContextWriter`, `IProfile`, `IRoslyn`, `IRuns`, `ISandboxRuntimeBridge`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `ISelfImprovementLoop`, `ISessionJournal`, `ISharedWithMe`, `ISquadTasks`, `IStudio`, `ISynapseDefinitions`, `ISynapseStudio`, `ISystemOne`, `ITasks`, `IThreadDirectory`, `IToolSource`, `ITraceReader`, `IUiIntrospector`, `IUiRootProvider`, `IUnitVerifier`, `IUserSettings`, `IVennSystemOne`, `IView`, `IViewport`, `IWebBrowser`, `IWorkflowRun`, `IWorkingMemory`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`, `IWorktreeEdits`, `IWorktreeRoslyn`).
Hosting: runs in process.
<!-- END GENERATED -->

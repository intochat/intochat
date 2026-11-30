# IntoChat.OS.Modules.Microsoft.Roslyn

Roslyn workspace neuron. MSBuild loads the solution; the grain keeps it.

Module id: `roslyn`.

How to test: unit facts in `tests/IntoChat.OS.Tests.Unit/Modules/Roslyn`, integration facts in `tests/IntoChat.OS.Tests.Integration/Modules/Roslyn`.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:roslyn:Options` (environment prefix `IntoChatOS__Modules__roslyn__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Contracts` (`IAgentAsk`, `IAgentContext`, `IAppRun`, `IAppSettings`, `IAppStorageHook`, `IAppStore`, `IAppStudio`, `IApp`, `IApprovals`, `IArtCraftEngine`, `IBrainOwners`, `IBrainToolsConnection`, `IBuildChoices`, `ICapabilitySatisfaction`, `IClientGrants`, `ICodeGraph`, `ICodeOrchestrationAstSanitizer`, `ICodeOrchestrationModel`, `ICodeOrchestration`, `ICompiledApps`, `ICompute`, `IConsentedFolderRootProvider`, `IConversationMigrationService`, `IConversation`, `ICreator`, `IData`, `IDebuggerReads`, `IDeployedApp`, `IDeployedApps`, `IDesktopRecords`, `IDesktopShell`, `IDrafter`, `IEmbeddingModel`, `IEngineerFlow`, `IEngineerPlanner`, `IEngineerRuns`, `IEngineerWorkbench`, `IEngineeringHarness`, `IFeatureReconciler`, `IFileShares`, `IFiles`, `IFlowStarter`, `IFlows`, `IFocus`, `IFriendPeerDirectory`, `IFriends`, `IImageGeneration`, `IImageGenerator`, `IInoRecords`, `IInstalledApps`, `IInstalledModules`, `IKnowledgeStore`, `ILLM`, `ILegacyAgent`, `ILiveEnvironment`, `ILiveVerifier`, `IMarketplace`, `IMcpConnectionSeedProvider`, `IMcpToolConnection`, `IMemory`, `IModelCatalog`, `IModelInference`, `INotifications`, `IPosts`, `IPresence`, `IProfileContextWriter`, `IProfile`, `IRoslyn`, `IRuns`, `ISandboxRuntimeBridge`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `ISelfImprovementLoop`, `ISessionJournal`, `ISharedWithMe`, `ISquadTasks`, `IStudio`, `ISynapseDefinitions`, `ISynapseStudio`, `ISystemOne`, `ITasks`, `IThreadDirectory`, `IToolSource`, `ITraceReader`, `IUiIntrospector`, `IUiRootProvider`, `IUnitVerifier`, `IUserSettings`, `IVennSystemOne`, `IView`, `IViewport`, `IWebBrowser`, `IWorkflowRun`, `IWorkingMemory`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`, `IWorktreeEdits`, `IWorktreeRoslyn`).
Hosting: runs in process.
<!-- END GENERATED -->

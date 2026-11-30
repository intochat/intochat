# IntoChat.OS.Modules.Workspace

Workspace bounded context: shell surfaces (workspaces, views, viewports, browser, sessions), apps catalog, authoring, runs, social, files, and diagnostics. Invariants are rules in `src/Modules/Workspace/Apps/Rules` and `src/Modules/Workspace/Flows/Rules`, and `DB0040` is on (off for `Files`).

Module id: `apps`.

How to test: unit facts in `tests/IntoChat.OS.Tests.Unit/Modules/Workspace`, integration facts in `tests/IntoChat.OS.Tests.Integration/Modules/Shell`, `tests/IntoChat.OS.Tests.Integration/Modules/Catalog` and `tests/IntoChat.OS.Tests.Integration/Modules/Authoring`.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:apps:Options` (environment prefix `IntoChatOS__Modules__apps__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Contracts` (`IAgentAsk`, `IAgentContext`, `IAppRun`, `IAppSettings`, `IAppStorageHook`, `IAppStore`, `IAppStudio`, `IApp`, `IApprovals`, `IArtCraftEngine`, `IBrainOwners`, `IBrainToolsConnection`, `IBuildChoices`, `ICapabilitySatisfaction`, `IClientGrants`, `ICodeGraph`, `ICodeOrchestrationAstSanitizer`, `ICodeOrchestrationModel`, `ICodeOrchestration`, `ICompiledApps`, `ICompute`, `IConsentedFolderRootProvider`, `IConversationMigrationService`, `IConversation`, `ICreator`, `IData`, `IDebuggerReads`, `IDeployedApp`, `IDeployedApps`, `IDesktopRecords`, `IDesktopShell`, `IDrafter`, `IEmbeddingModel`, `IEngineerFlow`, `IEngineerPlanner`, `IEngineerRuns`, `IEngineerWorkbench`, `IEngineeringHarness`, `IFeatureReconciler`, `IFileShares`, `IFiles`, `IFlowStarter`, `IFlows`, `IFocus`, `IFriendPeerDirectory`, `IFriends`, `IImageGeneration`, `IImageGenerator`, `IInoRecords`, `IInstalledApps`, `IInstalledModules`, `IKnowledgeStore`, `ILLM`, `ILegacyAgent`, `ILiveEnvironment`, `ILiveVerifier`, `IMarketplace`, `IMcpConnectionSeedProvider`, `IMcpToolConnection`, `IMemory`, `IModelCatalog`, `IModelInference`, `INotifications`, `IPosts`, `IPresence`, `IProfileContextWriter`, `IProfile`, `IRoslyn`, `IRuns`, `ISandboxRuntimeBridge`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `ISelfImprovementLoop`, `ISessionJournal`, `ISharedWithMe`, `ISquadTasks`, `IStudio`, `ISynapseDefinitions`, `ISynapseStudio`, `ISystemOne`, `ITasks`, `IThreadDirectory`, `IToolSource`, `ITraceReader`, `IUiIntrospector`, `IUiRootProvider`, `IUnitVerifier`, `IUserSettings`, `IVennSystemOne`, `IView`, `IViewport`, `IWebBrowser`, `IWorkflowRun`, `IWorkingMemory`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`, `IWorktreeEdits`, `IWorktreeRoslyn`).
Hosting: runs in process.
<!-- END GENERATED -->

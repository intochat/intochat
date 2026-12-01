# IntoChat.OS.Modules.Workspace

Workspace bounded context: shell surfaces (workspaces, views, viewports, browser, sessions), apps catalog, authoring, runs, social, files, and diagnostics. Invariants are rules in `src/Modules/Workspace/Apps/Rules` and `src/Modules/Workspace/Flows/Rules`, and `DB0040` is on (off for `Files`). The `DB0040` severity, and the `Files` exception, are set in `src/Modules/Workspace/.editorconfig`.

Module id: `apps`.

How to test: unit facts in `tests/IntoChat.OS.Tests.Unit/Modules/Workspace`, integration facts in `tests/IntoChat.OS.Tests.Integration/Modules/Shell`, `tests/IntoChat.OS.Tests.Integration/Modules/Catalog` and `tests/IntoChat.OS.Tests.Integration/Modules/Authoring`.

Documentation: `docs/modules.md` at the repository root.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:apps:Options` (environment prefix `IntoChatOS__Modules__apps__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Modules.Workspace.Contracts` (`IAppRun`, `IAppSettings`, `IAppStorageHook`, `IAppStore`, `IAppStudio`, `IApp`, `IApprovals`, `IArtCraftEngine`, `IBrainOwners`, `IBuildChoices`, `ICapabilitySatisfaction`, `IClientEngineeringConsent`, `ICodeOrchestrationModel`, `ICodeOrchestration`, `ICompiledApps`, `ICompute`, `IConversationMigrationService`, `IConversation`, `ICreator`, `IData`, `IDebuggerReads`, `IDeployedApp`, `IDeployedApps`, `IDesktopRecords`, `IDesktopShell`, `IDrafter`, `IEngineerFlow`, `IEngineerPlanner`, `IEngineerRuns`, `IEngineerWorkbench`, `IEngineeringHarness`, `IFeatureReconciler`, `IFileShares`, `IFiles`, `IFlowStarter`, `IFlows`, `IFocus`, `IFriendPeerDirectory`, `IFriends`, `IInoRecords`, `IInstalledApps`, `IInstalledModules`, `ILiveEnvironment`, `ILiveVerifier`, `ILocalEngineeringExecutor`, `IMarketplace`, `INotifications`, `IPosts`, `IPresence`, `IProfileContextWriter`, `IProfile`, `IRuns`, `ISandboxRuntimeBridge`, `ISavedScripts`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `IScriptHost`, `ISelfImprovementLoop`, `ISharedWithMe`, `IStreamingLocalEngineeringExecutor`, `IStudio`, `ISynapseDefinitions`, `ISynapseStudio`, `ITasks`, `IThreadDirectory`, `ITraceReader`, `IUiRootProvider`, `IUnitVerifier`, `IUserSettings`, `IView`, `IViewport`, `IWebBrowser`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`, `IWorktreeEdits`).
Hosting: runs in process.
<!-- END GENERATED -->

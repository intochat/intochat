# IntoChat.OS.Modules.Workspace

Workspace bounded context: shell surfaces (workspaces, views, viewports, browser, sessions), apps catalog, authoring, runs, social, files, and diagnostics. Invariants are rules in `src/Modules/Workspace/Apps/Rules` and `src/Modules/Workspace/Flows/Rules`, and `DB0040` is on (off for `Files`). The `DB0040` severity, and the `Files` exception, are set in `src/Modules/Workspace/.editorconfig`.

Module id: `apps`.

How to test: unit facts in `tests/IntoChat.OS.Tests.Unit/Modules/Workspace`, integration facts in `tests/IntoChat.OS.Tests.Integration/Modules/Shell`, `tests/IntoChat.OS.Tests.Integration/Modules/Catalog` and `tests/IntoChat.OS.Tests.Integration/Modules/Authoring`.

Documentation: `docs/modules.md` at the repository root.

Flutter live UI: module id `flutter`. Set `IntoChatOS:Modules:flutter:Options:VmServiceUri` (environment `IntoChatOS__Modules__flutter__Options__VmServiceUri`) to the running app's VM service URI. The `IFlutter` neuron publishes the widget tree and runtime errors and hot reloads the app; the MCP tools `flutter_widget_tree`, `flutter_runtime_errors` and `flutter_hot_reload` expose the same reads to Ino. With no URI, the reads fail with an error naming that setting rather than returning a fake tree.

Compute budget: `IntoChatOS:Modules:flutter:Options:Compute:MonthlyBudgetMicros` (environment `IntoChatOS__Modules__flutter__Options__Compute__MonthlyBudgetMicros`) is the 30-day compute cap for every brain that has not set its own, defaulting to $50.00; `0` is uncapped. A brain's own cap, set in Settings or through `ICompute.SetBudget`, wins, and setting it to `0` makes that brain inherit the deployment option again.

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:apps:Options` (environment prefix `IntoChatOS__Modules__apps__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Modules.Workspace.Contracts` (`IAppSettings`, `IAppStorageHook`, `IAppStore`, `IApp`, `IAppearanceSettings`, `IApprovals`, `IArtCraftEngine`, `IArtCraftWebBundleStore`, `IAspireHost`, `IBehaviorAuthoring`, `IBehaviorHost`, `IBehaviorSandboxExecutor`, `IBrainOwners`, `IButtonControl`, `ICapabilitySatisfaction`, `IChatThreadControl`, `IChatWorkspace`, `ICheckBoxControl`, `IClientEngineeringConsent`, `IComboBoxControl`, `ICompiledApps`, `ICompute`, `IConversationMigrationService`, `IConversationTurnRouter`, `IConversation`, `IData`, `IDebuggerReads`, `IDefaultBehaviorSeeder`, `IDevBox`, `IDiffControl`, `IExpanderControl`, `IExperienceStore`, `IFeatureReconciler`, `IFileShares`, `IFilesBrowser`, `IFiles`, `IFlutter`, `IFocus`, `IFormControl`, `IFriendPeerDirectory`, `IFriends`, `IInoRecords`, `IInstalledApps`, `IInstalledModules`, `IKanbanControl`, `IListBoxControl`, `ILiveChartControl`, `ILiveChartWriter`, `ILocalDevBoxExecutor`, `ILocalEngineeringExecutor`, `IMarkdrawCanvas`, `IMarketplace`, `INotifications`, `IPosts`, `IPresence`, `IProfile`, `IQueryTableControl`, `IRoslynSolution`, `ISandboxRuntimeBridge`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `ISharedWithMe`, `ISliderControl`, `IStepperControl`, `IStreamingLocalEngineeringExecutor`, `ISweCanvasMount`, `ISweChatThreadMount`, `ISweComboBoxMount`, `ISweDiffMount`, `ISweKanbanMount`, `ISweLiveChartMount`, `ISweQueryTableMount`, `ISweTabStripMount`, `ISweTreeMount`, `ITabStripControl`, `ITasks`, `IThreadDirectory`, `IToggleSwitchControl`, `ITraceReader`, `ITreeControl`, `IUiFormat`, `IUiRootProvider`, `IUserSettings`, `IView`, `IViewport`, `IWebBrowser`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`).
Hosting: runs in process.
<!-- END GENERATED -->

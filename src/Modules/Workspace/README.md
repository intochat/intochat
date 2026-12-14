# IntoChat.OS.Modules.Workspace

Workspace bounded context: shell surfaces (workspaces, views, viewports, browser, sessions), apps catalog, authoring, runs, social, files, and diagnostics. Invariants are rules in `src/Modules/Workspace/Apps/Rules` and `src/Modules/Workspace/Flows/Rules`, and `DB0040` is on (off for `Files`). The `DB0040` severity, and the `Files` exception, are set in `src/Modules/Workspace/.editorconfig`.

## Layer Responsibilities (`Workspace` vs `Plugins` vs `Roslyn`)

Every Neuron in IntoChat OS models a real-world object or platform aggregate, while **all workflow and policy behavior lives in reactive C# Behavior skills** using `Brain.Get<T>()` and `Brain.On<TSignal>(twin)`:

- **Domain Twins (`src/Modules/Plugins` & `src/Modules/Roslyn`)**: Pure 1:1 representations of external or real-world objects (`IGitHubRepo`, `IGitHubPullRequest`, `IGitHubIssue`, `IRoslyn`, `IGmail`, `ILinearIssue`, `IWork`). Twins handle external HTTP/webhook sync and factual queries/mutations (`FindSymbols`, `References`, `SubmitReview`, `CreateDraft`) and emit typed signals on their own Neuron stream — **never opinionated workflow or review policy**.
- **`Scripts` (`IBehaviorHost` / `BehaviorHostNeuron`, `IScriptCursor`)**: The live reactive C# execution engine. Compiles top-level C# scripts against admitted contract references, enforces `ScopedContracts` and `[PersonOnly]` gates, and pumps per-neuron (`Brain.On<TSignal>(twin)`) or brain-wide journaled signal streams with durable cursors.
- **`Behaviors` (`ISkill` / `SkillRegistryNeuron`, `IBehaviorAuthoring`, `ISkillVerifier`)**: Thin durable skill registry and self-programming loop. Each `ISkill` (`workspace.skill/{id}`) stores `{ CSharpSource, FeatureText, Version, ConsentedContracts, LastVerification }`, verifies proposed C# + Gherkin `.feature` changes in-memory on `TestOS` via `ISkillVerifier` (`InMemoryFeatureRunner`), and hot-mounts onto `IBehaviorHost`.
- **`Packages` (`AppPackage`, `AppPackageCompiler`)**: Roslyn compilation, semantic safety inspection (`AppPackageCompiler.Inspector`), and content-addressed SHA-256 packaging for C# behavior scripts.
- **`Apps` & `Shell` (`IApp`, `IScreen`, `IWorkspace`, `IConversation`)**: Visual UI screens, stateful UI controls, and conversation threads rendered by Flutter (`ui/`).
- **`Experiences` & `Marketplace` (`IExperienceStore`, `IMarketplace`)**: Shareable multi-skill/app distribution bundles (`intochat://a/{owner}/{slug}`) published to friends or the public catalog.
- **`DevBox` (`IDevBox`, `IAspireHost`)**: Isolated engineering worktree, local/container command execution, and Aspire app-host lifecycle twins.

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

Contracts: assembly `IntoChat.OS.Modules.Workspace.Contracts` (`IAppSettings`, `IAppStorageHook`, `IAppStore`, `IApp`, `IAppearanceSettings`, `IApprovals`, `IArtCraftEngine`, `IArtCraftWebBundleStore`, `IAspireHost`, `IBehaviorAuthoring`, `IBehaviorHost`, `IBehaviorSandboxExecutor`, `IBrainOwners`, `IButtonControl`, `ICapabilitySatisfaction`, `IChatThreadControl`, `IChatWorkspace`, `ICheckBoxControl`, `IClientEngineeringConsent`, `IComboBoxControl`, `ICompiledApps`, `ICompute`, `IConversationMigrationService`, `IConversationTurnRouter`, `IConversation`, `IData`, `IDebuggerReads`, `IDefaultBehaviorSeeder`, `IDevBox`, `IDiffControl`, `IExpanderControl`, `IExperienceStore`, `IFeatureReconciler`, `IFileShares`, `IFilesBrowser`, `IFiles`, `IFlutter`, `IFocus`, `IFormControl`, `IFriendPeerDirectory`, `IFriends`, `IInoRecords`, `IInoWorkbench`, `IInstalledApps`, `IInstalledModules`, `IKanbanControl`, `IListBoxControl`, `ILiveChartControl`, `ILiveChartWriter`, `ILocalDevBoxExecutor`, `ILocalEngineeringExecutor`, `IMarkdrawCanvas`, `IMarketplace`, `INotifications`, `IPosts`, `IPresence`, `IProfile`, `IQueryTableControl`, `IRoslynSolution`, `ISandboxRuntimeBridge`, `IScreenDirectory`, `IScreenTargetResolver`, `IScriptCursor`, `ISearchBoxControl`, `ISharedWithMe`, `ISkillVerifier`, `ISkill`, `ISliderControl`, `IStepperControl`, `IStreamingLocalEngineeringExecutor`, `ISweCanvasMount`, `ISweChatThreadMount`, `ISweComboBoxMount`, `ISweDiffMount`, `ISweGuild`, `ISweKanbanMount`, `ISweLiveChartMount`, `ISweQueryTableMount`, `ISweTabStripMount`, `ISweTreeMount`, `ISweWorkerLane`, `ITabStripControl`, `ITasks`, `IThreadDirectory`, `IToggleSwitchControl`, `ITraceReader`, `ITreeControl`, `IUiFormat`, `IUiRootProvider`, `IUserSettings`, `IView`, `IViewport`, `IWebBrowser`, `IWorkspaceFiles`, `IWorkspaceSandbox`, `IWorkspace`).
Hosting: runs in process.
<!-- END GENERATED -->

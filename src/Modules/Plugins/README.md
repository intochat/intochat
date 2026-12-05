# IntoChat.OS.Modules.Plugins

Consolidated external tool connectors and app plugins (MCP, Playwright, Web, GitHub, Google, Salesforce, ArtCraft, Muncly, and Treg).

How to test: `dotnet test --project tests/IntoChat.OS.Tests.Unit -- --filter-namespace "IntoChat.OS.Modules.*"`

<!-- generated:manifest -->
<!-- /generated:manifest -->

<!-- BEGIN GENERATED options -->
Configuration section: `IntoChatOS:Modules:artcraft:Options` (environment prefix `IntoChatOS__Modules__artcraft__Options__`).

Options:

None.

Secrets (names only; values are sealed per brain, never configuration):

None.

Contracts: assembly `IntoChat.OS.Modules.Plugins.Contracts` (`IArtCraftStudio`, `IBrainToolsConnection`, `IBrowserPageSession`, `IBrowserSessionProvider`, `IGitHubIssueSync`, `IGitHubIssue`, `IGitHubPullRequestSync`, `IGitHubPullRequest`, `IGitHubRepoSync`, `IGitHubRepo`, `IGmail`, `IGoogleCalendar`, `IIntegrationCloudBroker`, `ILinearIssueSync`, `ILinearIssue`, `ILinearProjectSync`, `ILinearProject`, `ILinearTeamSync`, `ILinearTeam`, `IMcpConnectionSeedProvider`, `IMcpToolConnection`, `IPageTools`, `IPlaudConnector`, `IPlaywright`, `ISalesforce`, `IToolSource`, `IWebRead`, `IWebSearch`, `IWorkTree`, `IXFeed`).
Hosting: needs a container.
<!-- END GENERATED -->

using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class SemanticToolBeltSteps
{
    private readonly List<AITool> _extraTools = [];
    private IList<AITool> _selected = [];
    private int _totalToolCount;

    [Given("40 registered MCP tools including {string}, {string}, and {string}")]
    public void Given40RegisteredMcpTools(string tool1, string tool2, string tool3)
    {
        _extraTools.Clear();
        _extraTools.Add(AIFunctionFactory.Create(
            (string studio, string command) => $"ok:{studio}:{command}",
            tool1,
            "Execute a live command inside an open ArtCraft GridCraft spreadsheet studio window such as cell.set =SUM(B2:B12) on Book1.xlsx."));
        _extraTools.Add(AIFunctionFactory.Create(
            (string studio) => $"saved:{studio}",
            tool2,
            "Save the currently open ArtCraft GridCraft spreadsheet workbook document to disk."));
        _extraTools.Add(AIFunctionFactory.Create(
            (string query) => $"found:{query}",
            "search_workspace",
            "Search local workspace files and documents."));

        // Fill up to 40 total tools with diverse unrelated domain tools (GitHub, Linear, Gmail, Salesforce, Vault, ClickHouse).
        string[] unrelatedDomains =
        [
            "github_list_prs: List open GitHub pull requests in a repository.",
            "github_merge_pr: Merge a GitHub pull request by number.",
            "github_create_branch: Create a new git branch in GitHub.",
            "github_get_commit: Inspect git commit metadata on GitHub.",
            "linear_list_issues: List sprint issues in Linear workspace.",
            "linear_create_issue: Create a new bug ticket in Linear.",
            "linear_update_cycle: Move a Linear issue into the active sprint cycle.",
            "gmail_list_messages: List recent inbox messages in Gmail.",
            "gmail_send_email: Compose and send an email via Gmail.",
            "gmail_archive_thread: Archive a Gmail conversation thread.",
            "drive_upload_blob: Upload a binary archive to Google Drive.",
            "drive_share_link: Share a Google Drive file link with collaborators.",
            "salesforce_list_leads: Query CRM leads in Salesforce.",
            "salesforce_update_deal: Update opportunity stage in Salesforce CRM.",
            "salesforce_create_account: Create a new enterprise account in Salesforce.",
            "vaultwarden_get_secret: Retrieve an encrypted password from Vaultwarden.",
            "onepassword_rotate_key: Rotate an API credential in 1Password Connect.",
            "clickhouse_query_metrics: Run an analytical OLAP query on ClickHouse.",
            "clickhouse_list_tables: List columnar tables in ClickHouse.",
            "postgres_vacuum_table: Run maintenance vacuum on PostgreSQL.",
            "qdrant_list_collections: List remote vector collections in Qdrant.",
            "calls_start_meeting: Start a LiveKit voice or video call room.",
            "calls_mute_microphone: Mute the local call microphone.",
            "browser_open_tab: Open a URL in the embedded browser.",
            "browser_close_tab: Close an active browser tab.",
            "gallery_filter_photos: Filter photos in Gallery by camera lens.",
            "gallery_export_album: Export a photo album from Gallery.",
            "notes_create_notebook: Create a new colored notebook tab in Notes.",
            "notes_archive_page: Archive an old meeting note page.",
            "tasks_create_todo: Create a personal checklist item in Tasks.",
            "tasks_complete_todo: Mark a Tasks checklist item completed.",
            "spaces_post_announcement: Post a message in a team Space channel.",
            "spaces_invite_member: Invite a teammate to a Space.",
            "markdraw_export_diagram: Export a whiteboard sketch from Markdraw.",
            "calculator_convert_units: Convert physical units in Calculator.",
            "devtools_run_healthcheck: Run a DevTools service health check.",
        ];

        foreach (var entry in unrelatedDomains)
        {
            var split = entry.Split(": ", 2, StringSplitOptions.TrimEntries);
            _extraTools.Add(AIFunctionFactory.Create(() => "ok", split[0], split[1]));
        }

        // SemanticToolContextProvider automatically adds window_open + discover_tools; total >= 40.
        Assert.Equal("window_open", tool3);
        _totalToolCount = _extraTools.Count + 2;
        Assert.True(_totalToolCount >= 40);
    }

    [When("the user asks {string}")]
    public async Task WhenUserAsks(string prompt)
    {
        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            additionalTools: _extraTools);

        _selected = await provider.SelectToolsForQueryAsync(prompt);
    }

    [Then("SemanticToolContextProvider returns at most 12 tools including {string}, {string}, and {string}")]
    public void ThenReturnsAtMost12ToolsIncludingExpected(string expected1, string expected2, string expected3)
    {
        Assert.True(_selected.Count <= 12, $"Expected <= 12 tools, got {_selected.Count}.");
        var names = _selected.Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(expected1, names);
        Assert.Contains(expected2, names);
        Assert.Contains(expected3, names);
        Assert.Contains("search_capabilities", names);
    }

    [Then("estimated tool schema tokens are reduced by at least 70 percent")]
    public void ThenEstimatedTokensReducedByAtLeast70Percent()
    {
        var fullTokens = _totalToolCount * CapabilityRoutingContextProvider.EstimatedTokensPerToolSchema;
        var selectedTokens = _selected.Count * CapabilityRoutingContextProvider.EstimatedTokensPerToolSchema;
        var reductionRatio = (double)(fullTokens - selectedTokens) / fullTokens;
        Assert.True(
            reductionRatio >= 0.70,
            $"Expected >= 70% token reduction, got {reductionRatio:P1} ({_selected.Count}/{_totalToolCount} tools).");
    }
}

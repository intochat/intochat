using IntoChat.Browser.Contracts;
using IntoChat.Modules.Web;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.WorkspaceApps;

[Signal("browser.search")]
public sealed partial record BrowserSearchSignal(string Query) : Signal;

[Signal("browser.navigate")]
public sealed partial record BrowserNavigateSignal(string Url) : Signal;

[Signal("browser.barge-in")]
public sealed partial record BrowserBargeInSignal : Signal;

[GenerateSerializer, Alias("app.browser.state")]
public sealed partial record BrowserAppState(
    [property: Id(0)] string CurrentUrl,
    [property: Id(1)] string Query,
    [property: Id(2)] string[][] SearchRows,
    [property: Id(3)] double CursorX,
    [property: Id(4)] double CursorY,
    [property: Id(5)] bool BargeInActive,
    [property: Id(6)] string ApprovalStatus,
    [property: Id(7)] string Status)
{
    public BrowserAppState() : this("about:blank", string.Empty, [], 0, 0, false, "idle", "Browser ready.") { }
}

[GrainType("app.browser"), Screen("app.browser", Title = "Browser", Icon = "globe", Category = "Workspace")]
public sealed partial class BrowserApp : WorkbenchScreenBase<BrowserAppState>
{
    [ActivatorUtilitiesConstructor]
    public BrowserApp([PersistentState("app-browser", "brain-state")] IPersistentState<BrowserAppState> state)
        : base(state)
    {
    }

    internal BrowserApp() : this(new InMemoryPersistentState<BrowserAppState>()) { }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<BrowserApp>(
        "browser",
        "1.0.0",
        description: "Zero-Docker browser and search workbench with SkyDive cursor and approval status.",
        operations:
        [
            new("search", "Search the web or local offline index."),
            new("navigate", "Navigate the browser session to a URL."),
            new("barge-in", "Interrupt SkyDive automation immediately."),
        ]);

    public new BrowserAppState State => base.State;

    public View Render() => PreviewView(State);

    [On]
    public async Task Search(BrowserSearchSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var search = IsAttached ? TryNeuron<IWebSearch>(IWebSearch.DefaultKey) : null;
        var results = search is not null
            ? await search.Search(signal.Query, 8)
            : [new WebResult($"Offline result for '{signal.Query}'", new Uri("https://intochat.local/search"), "Local zero-Docker fallback result.")];
        var rows = results.Select(static r => new[] { r.Title, r.Url.ToString(), r.Snippet }).ToArray();
        await Show(State with { Query = signal.Query, SearchRows = rows, Status = $"Found {rows.Length} result(s)." });
    }

    [On]
    public async Task Navigate(BrowserNavigateSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var session = IsAttached ? TryNeuron<ISkyDiveSession>("default") : null;
        if (session is not null)
        {
            var sky = await session.Navigate(signal.Url);
            await Show(ApplySkyDive(State, sky, $"Navigated to {sky.CurrentUrl}."));
            return;
        }

        await Show(State with { CurrentUrl = signal.Url, Status = $"Navigated to {signal.Url}." });
    }

    [On]
    public async Task BargeIn(BrowserBargeInSignal _)
    {
        var session = IsAttached ? TryNeuron<ISkyDiveSession>("default") : null;
        if (session is not null)
        {
            var sky = await session.BargeIn();
            await Show(ApplySkyDive(State, sky, "SkyDive interrupted by user barge-in."));
            return;
        }

        await Show(State with { BargeInActive = true, ApprovalStatus = "paused", Status = "SkyDive interrupted by user barge-in." });
    }

    protected override Node RenderNode(BrowserAppState state)
        => VStack(
            Space.Md,
            new Heading("Browser", 2, state.Status),
            new Text($"URL: {state.CurrentUrl} | Cursor: ({state.CursorX:0}, {state.CursorY:0}) | SkyDive: {state.ApprovalStatus}"),
            new DataTable("Search Results", ["Title", "URL", "Snippet"], state.SearchRows, From: "Browser"));

    private static BrowserAppState ApplySkyDive(BrowserAppState current, SkyDiveState sky, string status)
    {
        var approval = sky.PendingProposal is null
            ? (sky.BargeInActive ? "barge-in" : "idle")
            : (sky.PendingProposal.Approved ? "approved" : sky.PendingProposal.Rejected ? "rejected" : "pending-approval");
        return current with
        {
            CurrentUrl = sky.CurrentUrl,
            CursorX = sky.CursorX,
            CursorY = sky.CursorY,
            BargeInActive = sky.BargeInActive,
            ApprovalStatus = approval,
            Status = status,
        };
    }
}

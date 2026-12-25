using System.Text;
using DigitalBrain;
using IntoChat.Invocation;
using IntoChat.Apps.WorkspaceApps;
using IntoChat.Browser.Runtime.Web;
using IntoChat.Modules.Web;
using IntoChat.Modules.Web.Search;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.ShellApps.Tests.Unit;

public sealed class Wave4WorkspaceSoftwareFacts
{
    [Fact]
    public async Task DataStudio_ExecutesSqlCsvAndSqliteHeaderInspection()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new DataStudioEngine();
        await engine.ImportCsv("sales", "region,amount\nnorth,100\nsouth,250\neast,150", ct);
        var top = await engine.Query("SELECT region, amount FROM sales WHERE amount >= 150 ORDER BY amount DESC LIMIT 1", ct);
        Assert.Null(top.Error);
        Assert.Single(top.Rows);
        Assert.Equal(["south", "250"], top.Rows[0]);

        var sum = await engine.Query("SELECT SUM(amount) FROM sales", ct);
        Assert.Equal("500", sum.Rows[0][0]);

        var header = new byte[32];
        Encoding.ASCII.GetBytes("SQLite format 3\0").CopyTo(header, 0);
        header[16] = 0x10;
        header[17] = 0x00;
        header[18] = 1;
        header[19] = 1;
        var info = await engine.InspectSqliteHeader(header, ct);
        Assert.True(info.IsValidSqlite);
        Assert.Equal(4096, info.PageSize);

        var app = Attach(new DataStudioApp(), "app.data-studio");
        await app.Query(new DataStudioQuerySignal("SELECT service, latency_ms FROM metrics ORDER BY latency_ms ASC LIMIT 2"));
        var view = app.Render();
        Assert.Equal("Data Studio", view.Title);
    }

    [Fact]
    public async Task Markdraw_UpdatesNodesEdgesAndRendersDiagramCanvas()
    {
        var app = Attach(new MarkdrawApp(), "app.markdraw");
        await app.UpsertNode(new MarkdrawUpsertNodeSignal("n1", "Kernel", 10, 20));
        await app.UpsertNode(new MarkdrawUpsertNodeSignal("n2", "Sandbox", 220, 20, "ellipse"));
        await app.Connect(new MarkdrawConnectSignal("n1", "n2", "RPC"));

        Assert.Equal(2, app.State.Nodes.Length);
        Assert.Single(app.State.Edges);
        var column = Assert.IsType<Column>(app.Render().Root);
        Assert.Contains(column.Children, static child => child is DiagramCanvas);
    }

    [Fact]
    public async Task Calculator_EvaluatesExpressionsAndMaintainsTape()
    {
        var app = Attach(new CalculatorApp(), "app.calculator");
        await app.Evaluate(new CalculatorEvaluateSignal("-(2 + 3) * 4 + 2 ^ 3"));
        Assert.Equal("-12", app.State.Display);
        Assert.Single(app.State.Tape);

        await app.Clear(new CalculatorClearSignal());
        Assert.Empty(app.State.Tape);
    }

    [Fact]
    public async Task BrowserApp_And_SkyDiveSession_EnforceFailClosedApprovalAndBargeIn()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = new SkyDiveSessionNeuron(TimeProvider.System);
        var proposed = await session.ProposeAction("click", "#submit", "Submit form", ct);
        Assert.True(proposed.IsPaused);
        Assert.NotNull(proposed.PendingProposal);
        Assert.False(proposed.PendingProposal!.Approved);

        var interrupted = await session.BargeIn(ct);
        Assert.True(interrupted.BargeInActive);
        Assert.True(interrupted.PendingProposal!.Rejected);

        var browser = Attach(new BrowserApp(), "app.browser");
        await browser.Search(new BrowserSearchSignal("intochat"));
        Assert.NotEmpty(browser.State.SearchRows);
    }

    private static T Attach<T>(T grain, string type) where T : IInMemoryGrainAttachable
    {
        grain.AttachInMemory(new NeuronId(new BrainId("test"), type, "default"), new ServiceCollection().BuildServiceProvider());
        return grain;
    }

    [Fact]
    public async Task WebSearchNeuron_FallsBackDeterministicallyOfflineWhenAdaptersFail()
    {
        ISearchAdapter[] failingAdapters =
        [
            new FailingSearchAdapter(SearchProvider.Searxng),
            new FailingSearchAdapter(SearchProvider.Free),
        ];
        var options = Options.Create(new WebModuleOptions { Provider = SearchProvider.Searxng });
        var neuron = new WebSearchNeuron(
            new NeuronId(new BrainId("test"), "web.search", IWebSearch.DefaultKey),
            options: options,
            adapters: failingAdapters);

        var results = await neuron.Search("orleans grains", 5);
        Assert.Single(results);
        Assert.Contains("Offline index", results[0].Title, StringComparison.Ordinal);
    }

    private sealed class FailingSearchAdapter(SearchProvider provider) : ISearchAdapter
    {
        public SearchProvider Provider => provider;

        public Task<WebResult[]> Search(string query, int count, CancellationToken ct)
            => throw new HttpRequestException("Simulated offline network failure.");
    }
}

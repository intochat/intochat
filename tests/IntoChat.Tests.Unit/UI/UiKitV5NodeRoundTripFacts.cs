using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;

namespace IntoChat.Tests.Unit.UI;

public sealed class UiKitV5NodeRoundTripFacts
{
    [Fact]
    public void All56UiV5NodesRoundTripUnderAotUiCoreJsonContext()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(Node));
        var cmd = new Command(".", "test.act");
        var intent = new Intent(IntentKind.OpenWindow, "gridcraft");

        Node[] allNodes =
        [
            // Original 31 nodes
            new Panel("p1", [new Text("Hello")], "Panel"),
            new SplitPane(new Text("L"), new Text("R")),
            new Grid(2, [new Text("A"), new Text("B")]),
            new Column([new Text("C")]),
            new Row([new Text("R")]),
            new Divider("Section"),
            new TextBox("tb1", "Name", TextBoxKind.Text, "Ada", "Enter name", cmd),
            new Button("b1", "Save", cmd),
            new IconButton("ib1", "check", "Save", cmd),
            new Toggle("t1", "Auto-route", true, cmd),
            new CheckBox("cb1", "Confirm", false, cmd),
            new Select("s1", "Profile", "balanced", [new ComboBoxOption("balanced", "Balanced")], cmd),
            new Slider("sl1", "Temp", 0.7, 0, 2, cmd, 0.1),
            new Tabs("tabs1", "apps", [new TabStripItem("apps", "Apps")], cmd),
            new DataTable("Metrics", ["Name", "Value"], [["CPU", "12%"]]),
            new Badge("Beta", "accent"),
            new StatusPill(StatusKind.Done, "Ready", "check"),
            new Heading("Settings", 2, "System"),
            new Text("Body"),
            new Markdown("**Bold**"),
            new CodeBlock("var x = 1;", "csharp", "sample.cs"),
            new ApprovalCard("ap1", "plan-1", "Approve", "Summary", [new ApprovalRowNode("Field", "Old", "New")]),
            new EmptyState("Empty", "Nothing here"),
            new NeuronRef(NeuronRef.ChildKind, "owner/settings.ai/owner/app.settings/default/ai"),
            new MasterDetail("md1", [new Text("M")], [new Text("D")]),
            new ListItem("li1", "Item", "Sub", "folder", null, "New", "accent", true, cmd),
            new SettingRow("sr1", "Theme", new Toggle("t2", "Dark", true, cmd), "Switch theme", "palette"),
            new InlineSave("is1", "Endpoint", "http://localhost:11434", "URL", cmd),
            new Banner("bn1", "Saved", "done", "Success"),
            new Lottie("lt1", "assets/mascots/ino.lottie", "idle", 64, 64),
            new Viewport("vp1", "gridcraft", "http://localhost/artcraft/gridcraft/index.html", "Book1.xlsx"),

            // New 25 UI v5 nodes (total = 56)
            new NavigationView(
                "nav:settings",
                [new NavItemNode("general", "General", "settings", Selected: true, OnSelect: cmd)],
                new Text("Content"),
                SearchKey: "textbox:search",
                OnSearch: cmd),
            new DockPanel("dock:main", new Text("Center"), Top: new Text("Top"), Bottom: new Text("Bottom")),
            new ModalOverlay("modal:consent", "Install?", new Text("Body"), Width: 540, SecureCaptureGuard: true, OnClose: cmd),
            new Drawer("drawer:task", "Task Details", new Text("Detail"), Width: 380, OnClose: cmd),
            new Popover("pop:router", new Button("btn:anchor", "Auto", cmd), new Text("Models"), Open: true, OnDismiss: cmd),
            new ScrollViewer("scroll:body", new Text("Long content"), MaxContentWidth: 860, Padding: 24),
            new Expander("exp:advanced", "Advanced", new Text("Options"), Expanded: true, Icon: "sliders", OnToggle: cmd),
            new CommandBar("bar:files", [new Button("btn:new", "New", cmd)], [new IconButton("btn:more", "more-horizontal", "More", cmd)]),
            new BreadcrumbBar("crumbs:files", [new BreadcrumbItem("root", "Downloads", "folder")], cmd),
            new StatusBar("status:files", [new Text("12 items")], [new Text("14.2 ms")]),
            new BrandIcon("brand:github", "assets/icons/brands/github.png", 24, IsAppTile: false),
            new KeyCap("Ctrl + /"),
            new HyperlinkPill("pill:book1", "@Book1.xlsx", "gridcraft", "assets/brands/artcraft/gridcraft.png", intent),
            new TaskProgressCard("card:progress", "Computing SUM", [new TaskProgressStep("Open Book1.xlsx", "done")]),
            new ChartCard("card:chart", "Monthly Spend", "bar", [new ChartSeries("Jan", 18.4, 20.0)]),
            new MarkdrawCard("card:arch", "arch-1", 42, "<svg></svg>"),
            new VoiceClipCard("card:voice", "clip-1", "0:14", "Summary transcript", cmd),
            new ColoredTabStrip("tabs:notes", [new ColoredTab("t1", "Architecture", "#1F5EFF", Selected: true)], cmd, cmd),
            new MediaGrid("grid:gallery", [new MediaGridItem("m1", "Hero", "assets/hero.png", "PNG", cmd)], Columns: 3),
            new CallDock("dock:calls", [new CallDockAction("btn:mic", "mic", "Microphone", Command: cmd)]),
            new GraphCanvas("graph:relate", "MATCH (n) RETURN n", [new GraphNodeItem("n1", "Brain", "accent", 10, 20)], [new GraphEdgeItem("n1", "n1", "SELF")]),
            new FilterChipBar("chips:files", [new FilterChipItem("all", "All Types", Selected: true, Count: 4)], cmd, cmd),
            new TreeView("tree:mounts", [new TreeItemNode("local", "Local PC", "hard-drive", Children: [new TreeItemNode("dl", "Downloads", "folder")])], "dl", cmd),
            new PropertyGrid("props:file", [new PropertyGridRow("Source", "Local · Downloads", Copyable: true)], "Metadata"),
            new MetricCard("metric:gpu", "Shared GPU", "84 tok/s", "+12%", "done", "cpu"),
        ];

        Assert.Equal(56, allNodes.Length);
        var seenKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in allNodes)
        {
            var json = JsonSerializer.Serialize(node, options);
            using var doc = JsonDocument.Parse(json);
            Assert.True(seenKinds.Add(doc.RootElement.GetProperty("kind").GetString()!));

            var roundTripped = JsonSerializer.Deserialize<Node>(json, options);
            Assert.Equal(node, roundTripped);
        }

        Assert.Equal(56, seenKinds.Count);
    }

    [Fact]
    public void NavigationViewResolvesItemCommandByValueAndDirectKey()
    {
        var generalCmd = new Command(".", "settings.pane", JsonDocument.Parse("""{"pane":"general"}""").RootElement.Clone());
        var vaultCmd = new Command(".", "settings.pane", JsonDocument.Parse("""{"pane":"vault"}""").RootElement.Clone());
        var searchCmd = new Command(".", "settings.search");

        var view = new View("Settings", new NavigationView(
            "nav:settings",
            [
                new NavItemNode("general", "General", "settings", Selected: true, OnSelect: generalCmd),
                new NavItemNode("vault", "API Keys & Vault", "key-round", OnSelect: vaultCmd),
            ],
            new Text("Body"),
            SearchKey: "textbox:settings-search",
            OnSearch: searchCmd));

        var wire = ViewValidation.Parse(ViewValidation.Serialize(view));
        var published = new PublishedView("app.settings", 1, wire);

        var viaContainer = published.CommandAt("nav:settings", "vault");
        Assert.Equal("settings.pane", viaContainer.Signal);
        Assert.Equal("vault", viaContainer.Args!.Value.GetProperty("pane").GetString());

        var viaDirectItem = published.CommandAt("nav:vault");
        Assert.Equal("settings.pane", viaDirectItem.Signal);

        var viaSearch = published.CommandAt("textbox:settings-search", "key");
        Assert.Equal("settings.search", viaSearch.Signal);
        Assert.Equal("key", viaSearch.Args!.Value.GetProperty("value").GetString());
    }

    [Fact]
    public async Task CrossSoftwareDiscoverySdkContractsResolveDeterministically()
    {
        Assert.Equal("gridcraft", FileAssociationCatalog.Resolve("Book1.xlsx").AppId);
        Assert.Equal("figcraft", FileAssociationCatalog.Resolve("demo.figcraft").AppId);
        Assert.Equal("files", FileAssociationCatalog.Resolve("unknown.xyz").AppId);
        Assert.Equal(14, Enum.GetValues<SettingsSectionId>().Length);

        var registry = new DataSourceRegistry(
        [
            new StubDataSource(new DataSourceDescriptor("sqlite", "SQLite", "assets/icons/brands/sqlite.png", DataEngineKind.Sql, "local", true)),
            new StubDataSource(new DataSourceDescriptor("postgres", "PostgreSQL", "assets/icons/brands/postgresql.png", DataEngineKind.Sql, "localhost:5432", true)),
        ]);
        var sources = await registry.ListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, sources.Count);
        Assert.Equal("PostgreSQL", sources[0].DisplayName);
        Assert.Equal("SQLite", sources[1].DisplayName);

        var connector = new ConnectorDescriptor("github", "GitHub", "assets/icons/brands/github.png", "Developer", "Repos & PRs");
        Assert.Equal("github", connector.Id);
        var devStack = new DevStackServiceDescriptor("orleans", "Microsoft Orleans", "assets/icons/brands/orleans.png", "Healthy", "http://localhost:8080");
        Assert.True(devStack.AssistantAccessible);
    }

    [Fact]
    public void OpenUrlIntentAndBannerSecondaryActionRoundTrip()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(Node));
        var retryButton = new Button("btn:retry", "Retry", new Command(".", "chat.screen.retry-message"));
        var reportButton = new Button("btn:report", "Report Issue", Intent: new Intent(IntentKind.OpenUrl, "https://github.com/intochat/intochat/issues"));
        var banner = new Banner("banner:err", "Upstream error", "error", "Error", Action: retryButton, SecondaryAction: reportButton);

        var json = JsonSerializer.Serialize<Node>(banner, options);
        Assert.Contains("\"intentKind\":\"OpenUrl\"", json, StringComparison.Ordinal);
        Assert.Contains("https://github.com/intochat/intochat/issues", json, StringComparison.Ordinal);

        var roundTripped = Assert.IsType<Banner>(JsonSerializer.Deserialize<Node>(json, options));
        Assert.Equal(banner, roundTripped);
        Assert.Equal(IntentKind.OpenUrl, roundTripped.SecondaryAction?.Intent?.Kind);
        Assert.Equal("https://github.com/intochat/intochat/issues", roundTripped.SecondaryAction?.Intent?.Arg);
    }

    private sealed class StubDataSource(DataSourceDescriptor descriptor) : IDataSourceContributor
    {
        public ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default) => ValueTask.FromResult(descriptor);
    }
}

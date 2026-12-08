using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.UI;

public sealed class ViewModelJsonFacts
{
    private static readonly string[] ActionMembers = ["Command", "Intent", "Resolve", "OnSubmit"];
    private static readonly Type[] ActionCarriers = [typeof(Button), typeof(IconButton), typeof(InfoBar), typeof(Field), typeof(ApprovalCardNode), typeof(AppTileNode), typeof(NavItemNode), typeof(ComposerNode), typeof(ModelSelectNode), typeof(SettingsPageNode), typeof(ThreadRowNode)];
    private static readonly Type[] PickCarriers = [typeof(Chart), typeof(DataTable), typeof(BrainSceneNode)];
    private static readonly Type[] RedirectCarriers = [typeof(ToggleSwitchProps), typeof(FormProps)];

    private static bool CarriesAction(Type type) => type.GetProperties().Any(p => ActionMembers.Contains(p.Name)
        || p.PropertyType == typeof(Command) || p.PropertyType == typeof(Intent) || p.PropertyType == typeof(Resolve));

    [Fact]
    public void InteractiveNodesActionCarriersRedirectPropsAndConfirmationsGuardrailsHold()
    {
        foreach (var type in ActionCarriers)
        {
            Assert.True(CarriesAction(type), $"{type.Name} carries no action.");
            Assert.True(type.GetProperty("Key")?.PropertyType == typeof(string), $"{type.Name} has no string Key.");
        }

        var model = typeof(Node).Assembly.GetTypes().Where(t => t.Namespace == typeof(Node).Namespace && t.IsPublic && t != typeof(Command) && t != typeof(Resolve) && t != typeof(Intent));
        Assert.Equal(ActionCarriers.Concat(PickCarriers).Concat(RedirectCarriers).Select(t => t.Name).Order(StringComparer.Ordinal), model.Where(CarriesAction).Select(t => t.Name).Order(StringComparer.Ordinal));

        foreach (var type in RedirectCarriers)
        {
            Assert.True(typeof(ICommandRedirect).IsAssignableFrom(type), $"{type.Name} carries a command but does not redirect it to its parent.");
        }

        Assert.DoesNotContain(typeof(Node).Assembly.GetTypes(), type => type.Name is "ButtonAction" or "TextField");

        string? root = null;
        for (var dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (Directory.Exists(Path.Combine(dir, "src", "DigitalBrain", "UI"))) { root = dir; break; }
            var framework = Path.Combine(dir, "framework");
            if (Directory.Exists(Path.Combine(framework, "src", "DigitalBrain", "UI"))) { root = framework; break; }
        }
        Assert.NotNull(root);
        var needle = "new Command(\"" + "confirmations\"";
        var sep = Path.DirectorySeparatorChar;
        var offenders = new[] { "src" + sep + "DigitalBrain" + sep + "UI", "src" + sep + "DigitalBrain.Testing", "tests" }
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(root!, dir), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep))
            .Where(f => File.ReadAllText(f).Contains(needle, StringComparison.Ordinal))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void AllViewModelNodesAndLegacyButtonEmitRoundTripThroughWireJson()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(View));
        var select = new Command(".", "studio.pick");
        foreach (var node in new Node[] { new Chart("columns", "Revenue", [new ChartPointNode("Q1", 1)]) { Select = select }, new DataTable("Deals", ["Name"], [["Acme"]]) { Select = select }, new BrainSceneNode([], []) { Select = select } })
        {
            var wire = JsonSerializer.SerializeToElement(node, options);
            Assert.Equal("studio.pick", wire.GetProperty("select").GetProperty("signal").GetString());
            Assert.Equal(node, JsonSerializer.Deserialize<Node>(wire.GetRawText(), options));
        }

        var btnView = new View("v", new Column([new Button("go", "Go", new Command(".", "files.open", JsonSerializer.SerializeToElement(new { id = 1 })))]));
        var btnElem = JsonSerializer.SerializeToElement(btnView, options);
        var button = btnElem.GetProperty("root").GetProperty("children")[0];
        Assert.Equal(("button", "go", "go"), (button.GetProperty("kind").GetString(), button.GetProperty("key").GetString(), button.GetProperty("automationName").GetString()));
        Assert.False(button.TryGetProperty("emit", out _));
        var sent = ViewNodes.CommandOf(ViewNodes.Find(btnElem, "go")!.Value)!;
        Assert.Equal((".", "files.open", 1), (sent.Target, sent.Signal, sent.Args!.Value.GetProperty("id").GetInt32()));
        var again = Assert.IsType<Button>(Assert.IsType<Column>(JsonSerializer.Deserialize<View>(btnElem.GetRawText(), options)!.Root).Children[0]);
        Assert.Equal("files.open", again.Command!.Signal);

        Assert.Throws<ArgumentException>(() => new IconButton("r", "refresh-cw", "Refresh"));
        var icon = new IconButton("r", "refresh-cw", "Refresh", new Command(".", "refreshed"));
        var iconWire = JsonSerializer.SerializeToElement<Node>(icon, options);
        Assert.Equal(("iconButton", "r", "Refresh"), (iconWire.GetProperty("kind").GetString(), iconWire.GetProperty("automationName").GetString(), iconWire.GetProperty("tooltip").GetString()));
        Assert.Equal(icon, JsonSerializer.Deserialize<Node>(iconWire.GetRawText(), options));

        Assert.Throws<ArgumentException>(() => new InfoBar("Paused", "Reconnect.", Close: new Command(".", "dismissed")));
        var barWire = JsonSerializer.SerializeToElement(new View("v", new Column([new InfoBar("Paused", "Reconnect.", "warning", Close: new Command(".", "dismissed"), Key: "paused")])), options);
        var bar = ViewNodes.Find(barWire, "paused")!.Value;
        Assert.Equal(new Command(".", "dismissed"), ViewNodes.CommandOf(bar));

        var word = JsonSerializer.SerializeToElement<Node>(new Badge("Connected", "done") { Word = true }, options);
        var pill = JsonSerializer.SerializeToElement<Node>(new Badge("Staging"), options);
        Assert.True(word.GetProperty("word").GetBoolean());
        Assert.False(pill.TryGetProperty("word", out _));
        Assert.DoesNotContain("statusWord", ViewNodeAttribute.DiscoverAll().Keys);

        var cardView = new View("v", new Card("Deploy", "Ready.", [new Markdown("**bold**")], Header: new Badge("Staging"), Footer: new Button("ship", "Ship", new Command(".", "shipped"))));
        Assert.Equal(cardView, JsonSerializer.Deserialize<View>(JsonSerializer.Serialize(cardView, options), options));

        const string stored = """{"title":"v","root":{"kind":"button","key":"go","label":"Go","emit":{"owner":"app.files","signal":"files.open","args":{"id":1}}}}""";
        var migratedBtn = Assert.IsType<Button>(JsonSerializer.Deserialize<View>(stored, options)!.Root);
        Assert.Equal((".", "files.open", 1), (migratedBtn.Command!.Target, migratedBtn.Command.Signal, migratedBtn.Command.Args!.Value.GetProperty("id").GetInt32()));
        var writtenMigrated = JsonSerializer.SerializeToElement<Node>(migratedBtn, options);
        Assert.True(writtenMigrated.TryGetProperty("command", out _));
        Assert.False(writtenMigrated.TryGetProperty("emit", out _));

        Assert.Throws<ArgumentException>(() => new Button("a", "A"));
        Assert.Throws<ArgumentException>(() => new Button("a", "A", new Command(".", "s"), new Intent(IntentKind.Copy, "x")));
        var copyJson = JsonSerializer.Serialize<Node>(new Button("c", "Copy", Intent: new Intent(IntentKind.Copy, "x")));
        Assert.Equal(IntentKind.Copy, Assert.IsType<Button>(JsonSerializer.Deserialize<Node>(copyJson)).Intent!.Kind);
        Assert.Equal("intent", typeof(Node).GetCustomAttributes<JsonDerivedTypeAttribute>().Single(a => a.DerivedType == typeof(Intent)).TypeDiscriminator);

        var field = new Field("q", "search", FieldKind.Search, "Find", new Command(".", "search"), "Search");
        Assert.Equal(field, JsonSerializer.Deserialize<Node>(JsonSerializer.Serialize<Node>(field)));

        var approval = new ApprovalCardNode("k", "p1", "t", "s", []) { Resolve = new Resolve("p1") };
        Assert.DoesNotContain(typeof(ApprovalCardNode).GetProperties(), p => p.PropertyType == typeof(Command));
        Assert.Equal("p1", Assert.IsType<ApprovalCardNode>(JsonSerializer.Deserialize<Node>(JsonSerializer.Serialize<Node>(approval))).Resolve!.PlanId);
    }
}

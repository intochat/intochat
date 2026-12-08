using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Errors;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Flutter.Views;
using TestOS = DigitalBrain.Testing.TestOS;

namespace IntoChat.OS.Modules.Flutter;

// The view neuron on TestOS: it stores an app's View as its wire JSON, and each keyed node of it names the command it sends.
public sealed class ViewNeuronFacts
{
    private static readonly NeuronId Tasks = new(new BrainId("owner"), UIVocabulary.ViewType, "apps/tasks/view");

    private static readonly View Sample = new("Tasks", new Column(
    [
        new DigitalBrain.UI.Text("Two open"),
        new DigitalBrain.UI.Button("cancel", "Cancel", new Command(".", "cancel", JsonSerializer.SerializeToElement(new[] { "f/1", "x:y" }))),
        new DigitalBrain.UI.Button("copy", "Copy", Intent: new Intent(IntentKind.Copy, "neuron://owner/tasks")),
        new DigitalBrain.UI.Button("off", "Off", new Command(".", "off"), Enabled: false),
        new Field("title", "apps/tasks/title", FieldKind.Text, OnSubmit: new Command(".", "rename")),
        new ApprovalCardNode("approval", "plan-1", "Approve", "Detail", [], Resolve: new Resolve("plan-1")),
        new NavItemNode("nav-filter", "All", "list", "filter-all", Command: new Command(".", "filter", JsonSerializer.SerializeToElement("all"))),
    ]));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TestOS Started() => TestOS.Local().Register(typeof(FlutterModule).Assembly);

    [Fact]
    public async Task ViewNeuron_PublishesAdvancesGenerationsResolvesCommandsEnforcesLimitsAndCallerAdmission()
    {
        var contracts = typeof(IView).Assembly.GetTypes().Select(type => type.Name).ToArray();
        Assert.DoesNotContain("UiNode", contracts);
        Assert.DoesNotContain("UiView", contracts);

        const string old = """{"view":{"generation":2,"version":3,"root":{"kind":0,"key":"r","children":[]}},"changes":4}""";
        var oldState = JsonSerializer.Deserialize<ViewState>(old, RuntimeProtocol.OptionsFor(typeof(ViewState)))!;
        Assert.Equal((null, 0, 4), (oldState.Json, oldState.Generation, oldState.Changes));

        using (Edge.AsPerson())
        {
            await using var os = Started();
            var view = os.Get<IView>(Tasks);

            await view.Publish(1, Sample);
            var published = (await view.Read())!;
            Assert.Equal(1, published.Generation);
            Assert.Equal(Sample, published.View.Deserialize<View>(RuntimeProtocol.OptionsFor(typeof(View))));

            await view.Publish(1, Sample);
            Assert.Equal(1, (await view.Read())!.Generation);
            await view.Publish(1, Sample with { Title = "Tasks (2)" });
            Assert.Equal(2, (await view.Read())!.Generation);
            await view.Publish(2, Sample);
            await view.Publish(1, Sample with { Title = "Old" });
            Assert.Equal("Tasks", (await view.Read())!.View.GetProperty("title").GetString());

            published = (await view.Read())!;
            Assert.Equal((".", "cancel"), (published.CommandAt("cancel").Target, published.CommandAt("cancel").Signal));
            Assert.Equal("Ship docs", published.CommandAt("title", "Ship docs").Args!.Value.GetProperty("value").GetString());
            Assert.Equal("filter", published.CommandAt("nav-filter").Signal);
            Assert.Equal(ActivationRefusedException.NoEmit, Assert.Throws<ActivationRefusedException>(() => published.CommandAt("copy")).Reason);
            Assert.Equal(ActivationRefusedException.NoEmit, Assert.Throws<ActivationRefusedException>(() => published.CommandAt("approval")).Reason);
            Assert.Equal(ActivationRefusedException.UnknownNode, Assert.Throws<ActivationRefusedException>(() => published.CommandAt("missing")).Reason);

            var many = new View("Big", new Column([.. Enumerable.Range(0, 600).Select(index => (Node)new DigitalBrain.UI.Text("t" + index))]));
            await Assert.ThrowsAsync<ArgumentException>(() => view.Publish(1, many));
            Node deep = new DigitalBrain.UI.Text("leaf");
            for (var depth = 0; depth < 40; depth++) { deep = new Column([deep]); }
            await Assert.ThrowsAsync<ArgumentException>(() => view.Publish(1, new("Deep", deep)));
        }

        foreach (var (kind, allowed) in new[]
        {
            ("person", true), ("platform", true), ("owning-app", true),
            ("other-app", false), ("platform-of-another-brain", false), ("other-brain", false), ("none", false),
        })
        {
            await using var os = Started();
            Caller? caller = kind switch
            {
                "person" => IntoChat.OS.Tests.TestEdge.Authority.Person("p1", "a1", new BrainId("owner")),
                "platform" => IntoChat.OS.Tests.TestEdge.Authority.Kernel(new BrainId("owner")),
                "owning-app" => IntoChat.OS.Tests.TestEdge.Authority.App("owner/apps/tasks", new Actor.Person("p1", "a1"), new BrainId("owner")),
                "other-app" => IntoChat.OS.Tests.TestEdge.Authority.App("owner/apps/other", new Actor.Person("p1", "a1"), new BrainId("owner")),
                "platform-of-another-brain" => IntoChat.OS.Tests.TestEdge.Authority.Kernel(new BrainId("elsewhere")),
                "other-brain" => IntoChat.OS.Tests.TestEdge.Authority.Person("p1", "a1", new BrainId("elsewhere")),
                _ => null,
            };
            using (caller is null ? null : IntoChat.OS.Tests.TestEdge.Authority.Enter(caller))
            {
                if (allowed) { await os.Get<IView>(Tasks).Publish(1, Sample); }
                else { await Assert.ThrowsAsync<UnauthorizedAccessException>(() => os.Get<IView>(Tasks).Publish(1, Sample)); }
            }
            using (Edge.AsPerson()) { Assert.Equal(allowed, await os.Get<IView>(Tasks).Read() is not null); }
        }
    }
}

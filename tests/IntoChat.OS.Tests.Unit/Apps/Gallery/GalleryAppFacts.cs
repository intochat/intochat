using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using DigitalBrain.Units;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Gallery;

// The UI Gallery (that every catalog kind has a page is GalleryCatalogFacts, beside the catalog generator): a page per catalog kind and per chat scenario, real control neurons slotted on them, and a log of every signal they send.
public sealed class GalleryAppFacts
{
    private static readonly BrainId Brain = new("local");

    private static async Task<InstalledApp<GalleryApp>> Gallery(TestOS os, string page)
    {
        RegisterControls(os);
        var gallery = await os.Install<GalleryApp>();
        await gallery.Request("open", new GalleryOpen(page));
        return gallery;
    }

    private static async Task Send(InstalledApp<GalleryApp> gallery, string slot, Signal command)
    {
        var alias = command.GetType().GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        using (gallery.OS.Edge.Enter(gallery.OS.Edge.Person("local", "local", Brain)))
        {
            await gallery.Screen.Dispatch(new Command(slot, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }
        await gallery.OS.Idle();
    }

    private static async Task<T> Drawn<T>(TestOS os, string type, string slot) where T : Node
    {
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var id = new NeuronId(Brain, type, ScreenExtensions.ChildAddress(new NeuronId(Brain, "app.gallery", "default"), slot));
        var view = await os.Get<IScreen>(id).Read() ?? throw new InvalidOperationException($"{id} has no view.");
        return Assert.IsType<T>(view.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web));
    }

    [Fact]
    public async Task GalleryRendersEveryPageGroupsNavHandlesAllCommandsAndMigratesOldStoredState()
    {
        var neuron = typeof(GalleryApp).GetCustomAttributes(typeof(DigitalBrain.Neurons.NeuronAttribute), false).Cast<DigitalBrain.Neurons.NeuronAttribute>().Single();
        var screen = typeof(GalleryApp).GetCustomAttributes(typeof(IntoChat.OS.UI.ScreenAttribute), false).Cast<IntoChat.OS.UI.ScreenAttribute>().Single();
        Assert.Equal("app.gallery", neuron.Type);
        Assert.Equal(("app.gallery", "UI Gallery", "layout-grid", "Developer", -1), (screen.Alias, screen.Title, screen.Icon, screen.Category, screen.Dock));
        Assert.Equal("gallery", GalleryApp.Bundle.Name);
        Assert.Null(typeof(GalleryApp).Assembly.GetType("IntoChat.OS.Apps.UiKit.UiKitApp"));

        await using var os = TestOS.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);
        var clicked = 0;
        var checkedCommands = 0;

        foreach (var page in GalleryPages.All)
        {
            var preview = gallery.App.PreviewView(gallery.App.State with { Page = page.Id });
            Assert.Equal("UI Gallery", preview.Title);
            JsonSerializer.SerializeToElement(preview, JsonSerializerOptions.Web);

            await gallery.Request("open", new GalleryOpen(page.Id));
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
            var view = await gallery.Screen.Read() ?? throw new InvalidOperationException("no view");
            Assert.DoesNotContain("ui.command", view.View.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("\"ui.", view.View.GetRawText(), StringComparison.Ordinal);

            if (page.Id == GalleryPages.First)
            {
                var nav = Slots(view.View).Single(slot => slot.GetProperty("neuronUri").GetString()!.EndsWith("/nav", StringComparison.Ordinal));
                var groups = nav.GetProperty("props").GetProperty("items").EnumerateArray().Select(item => item.GetProperty("group").GetString()).Distinct();
                Assert.Equal(new[] { GalleryPages.Scenario, GalleryPages.ControlNeuron, GalleryPages.DataNode }.Order(StringComparer.Ordinal), groups.Order(StringComparer.Ordinal));
            }

            foreach (var command in Commands(view.View))
            {
                if (command.GetProperty("target").GetString() == ".")
                {
                    var sig = command.GetProperty("signal").GetString()!;
                    Assert.True(DigitalBrain.Kernel.ScreenSignals.Find(typeof(GalleryApp), sig) is not null);
                    checkedCommands++;
                }
                if (page.Group == GalleryPages.DataNode)
                {
                    var signal = command.GetProperty("signal").GetString()!;
                    Assert.Equal(GalleryPages.ShowcaseCommandSignal, signal);
                    await gallery.Screen.Dispatch(new Command(".", signal, command.GetProperty("args")));
                    await os.Idle();
                    clicked++;
                }
            }
        }
        Assert.True(clicked >= 4);
        Assert.True(checkedCommands > 0);
        Assert.Contains(gallery.App.State.Log, entry => entry.Signal == "Saved");

        await Send(gallery, GalleryPages.Nav, new DigitalBrain.UI.Commands.Select("form"));
        Assert.Equal("form", gallery.App.State.Page);

        foreach (var (storedPage, drawnPage) in new[] { ("form", "form"), ("charts", GalleryPages.First) })
        {
            await using var oldOs = TestOS.Local().RegisterCatalog();
            oldOs.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly).Register<SampleTableSource>().Register<GalleryApp>();
            var id = new NeuronId(Brain, "app.gallery", "default");
            oldOs.SeedStoredState(id, $$$"""{"page":"{{{storedPage}}}","stylePreset":"cyber-synaptic","account":{"isOpen":true,"holder":"Alice","balance":20}}""");
            using var person = oldOs.Edge.Enter(oldOs.Edge.Person("local", "local", Brain));
            var view = await oldOs.Get<IScreen>(id).Read() ?? throw new InvalidOperationException("no view");
            var nav = Slots(view.View).Single(slot => slot.GetProperty("neuronUri").GetString()!.EndsWith("/nav", StringComparison.Ordinal));
            Assert.Equal(drawnPage, nav.GetProperty("props").GetProperty("selectedId").GetString());
        }
    }

    [Fact]
    public async Task GalleryControlNeuronsLogCapChartSeedKanbanTableAndSecretFormEnforceInvariants()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var gallery = await Gallery(os, "checkBox");

        for (var i = 0; i < GalleryState.MaxLog + 5; i++) { await Send(gallery, "checkBox", new SetChecked(i % 2 == 0)); }
        Assert.Equal(GalleryState.MaxLog, gallery.App.State.Log.Length);
        Assert.Equal(("checkBox", "control.toggled", """{"isOn":true}"""), (gallery.App.State.Log[^1].Control, gallery.App.State.Log[^1].Signal, gallery.App.State.Log[^1].ArgsJson));

        await gallery.Request("open", new GalleryOpen(GalleryPages.LiveChart));
        await gallery.Request("open", new GalleryOpen(GalleryPages.First));
        await gallery.Request("open", new GalleryOpen(GalleryPages.LiveChart));
        Assert.Equal(["Mon", "Tue", "Wed"], (await Drawn<LiveChartView>(os, "control.liveChart", GalleryPages.LiveChart)).Points.Select(p => p.Label));

        await gallery.Request("append", new GalleryAppend());
        await gallery.Request("append", new GalleryAppend());
        Assert.Equal(["Mon", "Tue", "Wed", "#1", "#2"], (await Drawn<LiveChartView>(os, "control.liveChart", GalleryPages.LiveChart)).Points.Select(p => p.Label));

        await gallery.Request("open", new GalleryOpen(GalleryPages.FailedReply));
        var thread = await Drawn<ChatThreadView>(os, "control.chatThread", GalleryPages.FailedReply);
        Assert.Equal("failed", thread.Messages[^1].Status);

        await gallery.Request("open", new GalleryOpen("toggleSwitch"));
        await Send(gallery, GalleryPages.ControlledSwitch, new SetChecked(true));
        Assert.True(gallery.App.State.ControlledOn);

        await gallery.Request("open", new GalleryOpen("kanban"));
        await Send(gallery, "kanban", new MoveCard("notes", "done", 0));
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(gallery, "kanban", new MoveCard("plan", "nowhere", 0)));
        Assert.Equal("done", gallery.App.State.Cards.Single(card => card.Id == "notes").ColumnId);

        await gallery.Request("open", new GalleryOpen("queryTable"));
        await Send(gallery, GalleryPages.InlineTable, new SelectRow("ship"));
        Assert.Equal(TableRefusals.UnknownRow, (await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(gallery, GalleryPages.InlineTable, new SelectRow("nowhere")))).Reason);
        Assert.Equal("ship", (await Drawn<QueryTableView>(os, "control.queryTable", GalleryPages.InlineTable)).SelectedRowId);

        await gallery.Request("open", new GalleryOpen("form"));
        var reference = "secret://local/gallery-api-key";
        await Send(gallery, "form", new Submit(new Dictionary<string, string> { ["name"] = "Ada" }, new Dictionary<string, string> { [GalleryPages.SecretField] = reference }));
        Assert.Equal(FormRefusals.SecretInValues, (await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(gallery, "form", new Submit(new Dictionary<string, string> { [GalleryPages.SecretField] = "sk-plaintext" })))).Reason);
        Assert.DoesNotContain(gallery.App.State.Log, logged => logged.ArgsJson.Contains("sk-plaintext", StringComparison.Ordinal));
    }

    private static void RegisterControls(TestOS os)
        => os.Register<ButtonNeuron>().Register<CheckBoxNeuron>().Register<ExpanderNeuron>().Register<TabStripNeuron>().Register<ListBoxNeuron>()
            .Register<LiveChartNeuron>().Register<QueryTableNeuron>().Register<SampleTableSource>()
            .Register<KanbanNeuron>().Register<StepperNeuron>().Register<TreeNeuron>().Register<SliderNeuron>()
            .Register<CanvasNeuron>().Register<DiffNeuron>();

    private static IEnumerable<JsonElement> Commands(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Object => (json.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.Object ? [command] : Enumerable.Empty<JsonElement>())
            .Concat(json.TryGetProperty("close", out var close) && close.ValueKind == JsonValueKind.Object ? [close] : [])
            .Concat(json.EnumerateObject().SelectMany(property => Commands(property.Value))),
        JsonValueKind.Array => json.EnumerateArray().SelectMany(Commands),
        _ => [],
    };

    private static IEnumerable<JsonElement> Slots(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Object => (json.TryGetProperty("refKind", out var kind) && kind.GetString() == "child" ? [json] : Enumerable.Empty<JsonElement>())
            .Concat(json.EnumerateObject().SelectMany(property => Slots(property.Value))),
        JsonValueKind.Array => json.EnumerateArray().SelectMany(Slots),
        _ => [],
    };
}

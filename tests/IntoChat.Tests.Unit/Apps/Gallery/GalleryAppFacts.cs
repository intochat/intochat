using System.Text.Json;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Units;
using IntoChat.Apps.Gallery;
using IntoChat.Modules.Apps;

namespace IntoChat.Apps.Tests.Unit.Gallery;

// The UI Gallery (that every catalog kind has a page is GalleryCatalogFacts, beside the catalog generator): a page per catalog kind and per chat scenario, real control neurons slotted on them, and a log of every signal they send.
public sealed class GalleryAppFacts
{
    private static readonly BrainId Brain = new("local");

    private static async Task<InstalledApp<GalleryApp>> Gallery(TestHost os, string page)
    {
        var gallery = await os.Install<GalleryApp>();
        await gallery.Request("open", new GalleryOpen(page));
        return gallery;
    }

    [Fact]
    public async Task Every_page_renders_without_error()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);
        foreach (var page in GalleryPages.All)
        {
            var view = gallery.App.PreviewView(gallery.App.State with { Page = page.Id });
            Assert.Equal("UI Kit", view.Title);
            JsonSerializer.SerializeToElement(view, JsonSerializerOptions.Web);
        }
    }

    [Fact]
    public async Task Toggle_signal_lands_in_log_and_updates_controlled_state()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);

        await gallery.Request("toggle", new GalleryToggle(true));

        var entry = gallery.App.State.Log[^1];
        Assert.Equal("GalleryToggle", entry.Control);
        Assert.True(gallery.App.State.ControlledOn);
    }

    [Fact]
    public async Task Log_capped_at_50()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);

        for (var i = 0; i < GalleryState.MaxLog + 5; i++) { await gallery.Request("toggle", new GalleryToggle(i % 2 == 0)); }

        Assert.Equal(GalleryState.MaxLog, gallery.App.State.Log.Length);
        Assert.Contains("true", gallery.App.State.Log[^1].ArgsJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Chart_page_append_updates_view()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.LiveChart);

        await gallery.Request("append", new GalleryAppend());
        await gallery.Request("append", new GalleryAppend());

        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var wire = (await gallery.Screen.Read())!.View.GetRawText();
        Assert.Contains("Mon", wire, StringComparison.Ordinal);
        Assert.Contains("#1", wire, StringComparison.Ordinal);
        Assert.Contains("#2", wire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_reply_page_writes_its_failed_message_on_show()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.FailedReply);

        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var wire = (await gallery.Screen.Read())!.View.GetRawText();
        Assert.Contains("Summarise my week", wire, StringComparison.Ordinal);
        Assert.Contains("The model did not answer.", wire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_kanban_move_lands_in_the_app_cards()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);

        await gallery.Request("moveCard", new GalleryMoveCard("notes", "done", 0));

        Assert.Equal(["ship", "notes", "plan"], gallery.App.State.Cards.Select(card => card.Id));
        Assert.Equal("done", gallery.App.State.Cards.Single(card => card.Id == "notes").ColumnId);
    }

    [Fact]
    public async Task The_nav_switches_pages()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);

        await gallery.Request("open", new GalleryOpen("card"));

        Assert.Equal("card", gallery.App.State.Page);
    }

    [Fact]
    public async Task The_chart_page_is_seeded_once()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.LiveChart);
        await gallery.Request("open", new GalleryOpen(GalleryPages.First));
        await gallery.Request("open", new GalleryOpen(GalleryPages.LiveChart));

        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var wire = (await gallery.Screen.Read())!.View.GetRawText();
        Assert.Contains("Mon", wire, StringComparison.Ordinal);
        Assert.Contains("Tue", wire, StringComparison.Ordinal);
        Assert.Contains("Wed", wire, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_data_node_example_command_lands_in_the_log()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);
        var clicked = 0;
        foreach (var page in GalleryPages.All)
        {
            await gallery.Request("open", new GalleryOpen(page.Id));
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
            var view = await gallery.Screen.Read() ?? throw new InvalidOperationException("no view");
            if (page.Group != GalleryPages.DataNode) { continue; }
            var previewKey = $"preview:{page.Id}";
            if (!TryFindKeyed(view.View, previewKey, out var previewNode)) { continue; }
            foreach (var command in Commands(previewNode))
            {
                var signal = command.GetProperty("signal").GetString();
                Assert.Equal(GalleryPages.ShowcaseCommandSignal, signal);
                var before = gallery.App.State.Log.Length;
                await gallery.Screen.Dispatch(new Command(".", signal!, command.GetProperty("args")));
                await os.Idle();
                var entry = gallery.App.State.Log[^1];
                Assert.Equal(page.Id, entry.Control);
                Assert.Equal(Math.Min(before + 1, GalleryState.MaxLog), gallery.App.State.Log.Length);
                clicked++;
            }
        }
        Assert.True(clicked >= 4, $"Only {clicked} example commands were found.");
        Assert.Contains(gallery.App.State.Log, entry => entry.Signal == "Saved");
    }

    [Fact]
    public void The_gallery_keeps_its_id_title_icon_and_dock_place()
    {
        var neuron = typeof(GalleryApp).GetCustomAttributes(typeof(IntoChat.Neurons.NeuronAttribute), false).Cast<IntoChat.Neurons.NeuronAttribute>().Single();
        var screen = typeof(GalleryApp).GetCustomAttributes(typeof(IntoChat.UI.ScreenAttribute), false).Cast<IntoChat.UI.ScreenAttribute>().Single();
        Assert.Equal("app.gallery", neuron.Type);
        Assert.Equal(("app.gallery", "UI Kit", "layout-grid", "Developer", -1), (screen.Alias, screen.Title, screen.Icon, screen.Category, screen.Dock));
        Assert.Equal("gallery", GalleryApp.Bundle.Name);
        Assert.Null(typeof(GalleryApp).Assembly.GetType("IntoChat.Apps.UiKit.UiKitApp"));
    }

    // A Gallery written by the old app (GalleryAppState: a page id of its own, an identity preset, a bank account demo and more) loads: the
    // members this Gallery does not know are ignored, a page id it also has opens that page, and any other id draws the first page.
    [Theory]
    [InlineData("card", "card")]
    [InlineData("charts", GalleryPages.First)]
    public async Task A_state_the_old_gallery_stored_loads_and_draws(string storedPage, string drawnPage)
    {
        await using var os = TestHost.Local().RegisterCatalog();
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly).Register<GalleryApp>();
        var id = new NeuronId(Brain, "app.gallery", "default");
        os.SeedStoredState(id, $$"""
            {"page":"{{storedPage}}","stylePreset":"cyber-synaptic","barLayout":"split-top","status":"UI Gallery · Charts (IChart)",
             "account":{"isOpen":true,"holder":"Alice","balance":20,"nonNegativeBalance":true},"selectedId":"table-card","selectedGraphStateId":"s1",
             "showRejectedSelfLoops":true,"streamPointCounter":6,"revenueQueryFilter":"q1","buttonClicks":3,"iconCategory":"All",
             "codeLanguage":"csharp","lastAction":"Navigated to Charts","hasValidPage":true,"embeddedAccountHealthy":true}
            """);

        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var view = await os.Get<IScreen>(id).Read() ?? throw new InvalidOperationException("The Gallery has no view.");
        var wire = view.View.GetRawText();

        Assert.Contains($"\"key\":\"nav:{drawnPage}\"", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ui.", wire, StringComparison.Ordinal);
    }

    // Every button the Gallery draws sends a typed command the Gallery handles ([On]); no page names a method-bound ui.command or a ui.* neuron.
    [Fact]
    public async Task Every_command_on_every_page_is_one_the_gallery_or_a_child_handles()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);
        var checkedCommands = 0;
        foreach (var page in GalleryPages.All)
        {
            await gallery.Request("open", new GalleryOpen(page.Id));
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
            var view = await gallery.Screen.Read() ?? throw new InvalidOperationException("no view");
            Assert.DoesNotContain("ui.command", view.View.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("\"ui.", view.View.GetRawText(), StringComparison.Ordinal);
            foreach (var command in Commands(view.View).Where(command => command.GetProperty("target").GetString() == "."))
            {
                var signal = command.GetProperty("signal").GetString()!;
                Assert.True(IntoChat.UI.ScreenSignals.Find(typeof(GalleryApp), signal) is not null, $"Page '{page.Id}' sends '{signal}', which the Gallery does not handle.");
                checkedCommands++;
            }
        }
        Assert.True(checkedCommands > 0);
    }

    [Fact]
    public async Task Gallery_density_switcher_updates_gallery_state_and_brain_appearance()
    {
        await using var os = TestHost.Local().RegisterCatalog();
        var gallery = await Gallery(os, GalleryPages.First);

        await gallery.Request("setDensity", new GallerySetDensity("compact"));

        Assert.Equal("compact", gallery.App.State.Density);
        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            var stored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey)).Read();
            Assert.Contains(stored.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Density && v.Value == "compact");
        }
    }

    private static bool TryFindKeyed(JsonElement json, string key, out JsonElement found)
    {
        if (json.ValueKind == JsonValueKind.Object)
        {
            if (json.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key)
            {
                found = json;
                return true;
            }
            foreach (var prop in json.EnumerateObject())
            {
                if (TryFindKeyed(prop.Value, key, out found)) { return true; }
            }
        }
        else if (json.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in json.EnumerateArray())
            {
                if (TryFindKeyed(item, key, out found)) { return true; }
            }
        }

        found = default;
        return false;
    }

    private static IEnumerable<JsonElement> Commands(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Object => (json.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.Object ? [command] : Enumerable.Empty<JsonElement>())
            .Concat(json.TryGetProperty("close", out var close) && close.ValueKind == JsonValueKind.Object ? [close] : [])
            .Concat(json.EnumerateObject().SelectMany(property => Commands(property.Value))),
        JsonValueKind.Array => json.EnumerateArray().SelectMany(Commands),
        _ => [],
    };
}

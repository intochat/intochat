using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.Aspire;
using IntoChat.Aspire.Screens;
using IntoChat.CreativeStudio;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Apps.Usage;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering;

namespace IntoChat.OS.Tests.Unit.Scenarios;

/// <summary>
/// Exports the real wire <see cref="View"/> JSON of every shipped OS app across all major sections and lenses to
/// <c>ui/test/scenarios/shipped_app_views.json</c> so Flutter widget tests pump the exact C# <c>Kit</c> + <c>OsMixStyles</c> +
/// <c>ControlNeuron</c> trees the desktop shell renders at runtime.
/// Run with <c>INTOCHAT_REGENERATE_SHIPPED_VIEWS=1</c> whenever a shipped app's view changes.
/// </summary>
public sealed class ShippedAppViewsExportFacts
{
    private static readonly BrainId Brain = new("local");
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerOptions.Web) { WriteIndented = true };

    [Fact]
    public async Task Exported_shipped_app_views_match_every_live_csharp_os_app()
    {
        var ct = TestContext.Current.CancellationToken;
        var target = Path.Combine(Root(), "ui", "test", "scenarios", "shipped_app_views.json");
        var snapshots = await BuildAllSnapshotsAsync();
        var generated = JsonSerializer.Serialize(snapshots, WriteOptions).ReplaceLineEndings("\n") + "\n";

        if (Environment.GetEnvironmentVariable("INTOCHAT_REGENERATE_SHIPPED_VIEWS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, generated, ct);
            return;
        }

        Assert.True(File.Exists(target), $"{target} is missing; run this fact with INTOCHAT_REGENERATE_SHIPPED_VIEWS=1.");
        Assert.Equal(generated, (await File.ReadAllTextAsync(target, ct)).ReplaceLineEndings("\n"));
    }

    private static async Task<IReadOnlyList<ShippedViewEntry>> BuildAllSnapshotsAsync()
    {
        var entries = new List<ShippedViewEntry>();

        await using var os = TestOS.Local().RegisterCatalog();
        os.Register<IntoChat.OS.Modules.UI.Controls.ExpanderNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.LiveChartNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.KanbanNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.StepperNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.TreeNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.CanvasNeuron>()
            .Register<IntoChat.OS.Modules.UI.Controls.DiffNeuron>();

        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("local", "local", Brain), Standing.Owner));

        static ShippedViewEntry Preview<TApp, TState>(string id, string title, TState state)
            where TApp : AggregateScreen<TState>, new()
            where TState : class, new()
        {
            var node = AggregateExplorer<TState>.PreviewNode<TApp>(state);
            var viewJson = JsonSerializer.SerializeToElement(new View(title, node), RuntimeProtocol.OptionsFor(typeof(View)));
            return new ShippedViewEntry(id, viewJson);
        }

        static async Task<ShippedViewEntry> LiveViewAsync<TApp>(string id, InstalledApp<TApp> installed)
            where TApp : DigitalBrain.Neurons.Neuron, IScreen
        {
            var published = await installed.Screen.Read() ?? throw new InvalidOperationException($"No view for {id}");
            return new ShippedViewEntry(id, published.View);
        }

        // 1. Creative Studio (Native Hub, Focused WASM Studio, MCP Agent Canvas)
        var creative = await os.Install<CreativeStudioApp>();
        await creative.Request("open", new CreativeStudioOpen("artcraft", "/work/project.craft", "wasm-ui"));
        entries.Add(await LiveViewAsync("creative-studio:hub", creative));

        await creative.Request("open", new CreativeStudioOpen("photocraft", "/work/hero.png", "wasm-ui"));
        entries.Add(await LiveViewAsync("creative-studio:wasm:photocraft", creative));

        await creative.Request("open", new CreativeStudioOpen("photocraft", "/work/hero.png", "mcp"));
        entries.Add(await LiveViewAsync("creative-studio:mcp:photocraft", creative));

        await creative.Request("open", new CreativeStudioOpen("filmcraft", "/work/trailer.mp4", "mcp"));
        entries.Add(await LiveViewAsync("creative-studio:mcp:filmcraft", creative));

        // 2. Settings (every single section in SearchIndex, including General & Desktop & Dock!)
        foreach (var section in SettingsApp.SearchIndex)
        {
            entries.Add(Preview<SettingsApp, SettingsAppState>(
                $"settings:{section.SectionId}",
                $"Settings · {section.Title}",
                new SettingsAppState().Navigate(section.SectionId)));
        }

        // 3. Usage (empty & populated with spend chart + cap buttons)
        var usage = await os.Install<UsageApp>();
        await usage.Request("open", new UsageOpen());
        entries.Add(await LiveViewAsync("usage:default", usage));
        entries.Add(Preview<UsageApp, UsageAppState>(
            "usage:with-spend",
            "Usage",
            new UsageAppState
            {
                SpentMicros = 12_500_000L,
                MonthlyBudgetMicros = 50_000_000L,
                FormattedUsd = "$12.50",
                Status = "Recorded compute spending over the last 30 days.",
                Rows = [new("ino/chat:gpt-5", 10_000_000L, 42), new("creator/compile", 2_500_000L, 7)],
            }));

        // 4. Marketplace (live mounted controls + experience detail + app detail)
        var marketplace = await os.Install<MarketplaceApp>();
        await marketplace.Request("open", new MarketplaceOpen());
        entries.Add(await LiveViewAsync("marketplace:default", marketplace));

        // 5. Creator (live Skills Studio, Brain Topology Graph, State Graph)
        var creator = await os.Install<CreatorApp>();
        await creator.Request("open", new CreatorOpen());
        entries.Add(await LiveViewAsync("creator:skills", creator));
        await creator.Screen.Dispatch(new Command(CreatorView.GraphModeKey, "control.select", JsonSerializer.SerializeToElement(new { id = "brain" }, JsonSerializerOptions.Web)));
        await os.Idle();
        entries.Add(await LiveViewAsync("creator:brain", creator));
        await creator.Screen.Dispatch(new Command(CreatorView.GraphModeKey, "control.select", JsonSerializer.SerializeToElement(new { id = "state" }, JsonSerializerOptions.Web)));
        await os.Idle();
        entries.Add(await LiveViewAsync("creator:state", creator));

        // 6. UI Gallery (live mounted controls & shell)
        var gallery = await os.Install<GalleryApp>();
        await gallery.Request("open", new GalleryOpen("control.button"));
        entries.Add(await LiveViewAsync("gallery:control.button", gallery));
        await gallery.Request("open", new GalleryOpen("searchBox"));
        entries.Add(await LiveViewAsync("gallery:searchBox", gallery));
        await gallery.Request("open", new GalleryOpen("masterDetail"));
        entries.Add(await LiveViewAsync("gallery:masterDetail", gallery));
        await gallery.Request("open", new GalleryOpen("workbenchPage"));
        entries.Add(await LiveViewAsync("gallery:workbenchPage", gallery));

        // 7. Tasks (Board, List, Details)
        foreach (var tab in new[] { "board", "list", "details" })
        {
            entries.Add(Preview<TasksApp, TasksWorkspaceState>(
                $"tasks:{tab}",
                "Tasks",
                new TasksWorkspaceState { ActiveTab = tab }));
        }

        // 8. Data Studio, Markdraw, DevUI, Engineer, Aspire
        entries.Add(Preview<DataStudioApp, DataStudioAppState>("data-studio:default", "Data Studio", new DataStudioAppState()));
        entries.Add(Preview<MarkdrawApp, MarkdrawAppState>("markdraw:default", "Markdraw", new MarkdrawAppState()));
        entries.Add(Preview<DevUiApp, DevUiAppState>("devui:default", "DevUI", new DevUiAppState()));
        entries.Add(Preview<EngineerScreen, EngineerState>("engineer:default", "Engineer", new EngineerState()));
        var aspire = await os.Install<AspireApp>();
        entries.Add(await LiveViewAsync("aspire:default", aspire));

        return entries;
    }

    private sealed record ShippedViewEntry(string Id, JsonElement View);

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ui", "pubspec.yaml"))) { return directory.FullName; }
        }
        throw new DirectoryNotFoundException("No repository root (ui/pubspec.yaml) above " + AppContext.BaseDirectory);
    }
}

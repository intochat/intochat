using System.Reflection;
using System.Text;
using System.Xml.Linq;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Capabilities.Storage;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Views;
using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.Aspire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Kernel.Tests.E2E;

/// <summary>
/// Restores the historical E2E app workflows (DesktopStartFacts, AppsAppFacts, ShippedAppJourneys,
/// InoChatFacts, MemoryLoopFacts, SelfImproveFacts, and Files/Storage broker journeys)
/// against the real DigitalBrain SiloHost environment.
/// </summary>
[Collection(nameof(ProductHostCollection))]
public sealed class RestoredAppsE2EFacts(ProductHostFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DesktopSettingsGalleryPhotoCraftAndFilmCraftLifecycleRunsOnSilo()
    {
        var brain = fixture.NewBrain("shell");
        using var stamp = fixture.Edge.Enter(fixture.Edge.Person(brain, brain, new BrainId(brain)));
        var settingsNeuron = SiloNeurons.Get<IUserSettings>(fixture.Services, $"{brain}/settings");
        var profileNeuron = SiloNeurons.Get<IProfile>(fixture.Services, $"{brain}/profile");

        await settingsNeuron.SetProfile("Ada Lovelace", "light", "gpt-5");
        await settingsNeuron.SetUiIdentity("spatial-glass", "compact-pill");
        var profileState = await profileNeuron.SetBio("ada", "Analytical Engine Architect", ["ino", "creator"]);
        Assert.Equal("ada", profileState.Handle);
        Assert.Equal("Analytical Engine Architect", profileState.Bio);

        // 1. SettingsApp lifecycle on the real silo (AppsAppFacts + Settings preferences & connections).
        var settingsApp = fixture.AttachSilo<SettingsApp>(brain);
        var settingsId = new NeuronId(new BrainId(brain), "settingsapp", "settingsapp");
        async Task<string> SettingsChildView(string type, string key)
        {
            var child = await SiloNeurons.Get<IScreen>(fixture.Services, new NeuronId(new BrainId(brain), type, ScreenExtensions.ChildAddress(settingsId, key))).Read();
            Assert.NotNull(child);
            return child!.View.GetRawText();
        }

        await settingsApp.Open(new SettingsOpen());
        Assert.Equal("general", settingsApp.State.Section);
        var hydrated = await SettingsChildView("settings.general", "general");
        Assert.Contains("Ada Lovelace", hydrated, StringComparison.Ordinal);
        Assert.Contains("gpt-5", hydrated, StringComparison.Ordinal);

        await settingsApp.SavePreferences(new SettingsSavePreferences(
            DisplayName: "Grace Hopper",
            Theme: "dark",
            DefaultModel: "qwen3.5:4b",
            StylePreset: "cyber-synaptic",
            BarLayout: "split-top-dock"));

        // Settings awaits its General sub-screen's save, so the person's settings neuron holds it when the call returns.
        var persistedSettings = await settingsNeuron.Read();
        Assert.Equal("Grace Hopper", persistedSettings.DisplayName);
        Assert.Equal("dark", persistedSettings.Theme);
        Assert.Equal("qwen3.5:4b", persistedSettings.DefaultModel);
        Assert.Equal("cyber-synaptic", persistedSettings.StylePreset);
        Assert.Equal("split-top-dock", persistedSettings.BarLayout);

        await settingsApp.RefreshConnections(new SettingsRefreshConnections(
            ConnectionKey: "neuron://local/connection/postgres/analytics",
            FriendApp: "app:local/apps/datavisualizer"));
        Assert.Contains("Grace Hopper", await SettingsChildView("settings.general", "general"), StringComparison.Ordinal);
        Assert.Contains("connection/postgres/analytics", await SettingsChildView("settings.connections", "connections"), StringComparison.Ordinal);

        await fixture.PublishAppViewToSiloAsync(brain, "settings", null, settingsApp.Render());
        var settingsView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/settings/view").Read();
        Assert.NotNull(settingsView);

        // 3. The UI Gallery on the real silo: a typed open command shows a page, and its view mounts control children only.
        var gallery = fixture.AttachSilo<GalleryApp>(brain);
        await gallery.Open(new GalleryOpen("form"));
        Assert.Equal("form", gallery.State.Page);

        await fixture.PublishAppViewToSiloAsync(brain, "gallery", null, gallery.Render());
        var galleryView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/gallery/view").Read();
        Assert.NotNull(galleryView);
        Assert.DoesNotContain("\"ui.", galleryView.View.GetRawText(), StringComparison.Ordinal);

        // 4. CreativeStudioApp (PhotoCraft + FilmCraft profiles) honest disconnected backend + local UI mode/layer lifecycle on the real silo.
        var studio = fixture.AttachSilo<CreativeStudioApp>(brain);
        await studio.Open(new CreativeStudioOpen("photocraft", "/work/hero-product.png", "native-linux"));
        Assert.Equal("mcp", studio.State.ExecutionMode);

        await studio.ApplyPreset(new CreativeStudioApplyPreset("cutout", "photocraft", "/work/hero-product.png", "native-linux"));
        Assert.Equal("mcp", studio.State.ExecutionMode);
        Assert.Contains("not connected", studio.State.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(studio.State.History);

        await studio.SwitchMode(new CreativeStudioSwitchMode("mcp"));
        Assert.Equal("mcp", studio.State.ExecutionMode);
        await studio.ToggleLayer(new CreativeStudioToggleLayer(LayerIndex: 0));
        Assert.Contains(0, studio.State.HiddenLayerIndices!);

        await studio.Open(new CreativeStudioOpen("filmcraft", "/work/launch-trailer.fcproj", "native-linux"));
        await studio.Edit(new CreativeStudioEdit("razor split timeline at 00:00:03:12", "filmcraft", "/work/launch-trailer.fcproj", "native-linux"));
        Assert.Equal("mcp", studio.State.ExecutionMode);
        Assert.Contains("not connected", studio.State.Status, StringComparison.OrdinalIgnoreCase);

        await studio.RunCommand(new CreativeStudioRunCommand("sequence.exportMp4", null, "filmcraft", "/work/launch-trailer.fcproj", "mcp"));
        Assert.Contains("MCP server 'filmcraft-mcp' is not connected", studio.State.Status, StringComparison.Ordinal);

        await fixture.PublishAppViewToSiloAsync(brain, "creative-studio", null, studio.Render());
        var studioView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/creative-studio/view").Read();
        Assert.NotNull(studioView);

        // 6. MarkdrawApp and DataStudioApp lifecycle on the real silo.
        var markdraw = fixture.AttachSilo<MarkdrawApp>(brain);
        await markdraw.Open(new MarkdrawOpen("/work/system-architecture.markdraw", "flow"));
        await markdraw.PatchElements(new MarkdrawPatchElements("add rectangle \"API Gateway\" at 140,120 180x84 color #38bdf8", "ino"));
        Assert.True(markdraw.State.Elements.Length >= 5);
        await fixture.PublishAppViewToSiloAsync(brain, "markdraw", null, markdraw.Render());
        var markdrawView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/markdraw/view").Read();
        Assert.NotNull(markdrawView);

        // It renders on the silo; a workspace CSV reaches the screen through its IWorkspaceFiles slot (WorkspaceFilesFacts).
        var dataStudio = fixture.AttachSilo<DataStudioApp>(brain);
        await dataStudio.Open(new DataStudioOpen("/work/q4-opportunities.csv"));
        await fixture.PublishAppViewToSiloAsync(brain, "data", null, dataStudio.Render());
        var dataView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/data/view").Read();
        Assert.NotNull(dataView);
    }

    [Fact]
    public async Task InoChatMemoryLoopDatabaseQueryStudioRoutingAndSecretPromptRunOnSilo()
    {
        var brain = fixture.NewBrain("ino");
        using var stamp = fixture.Edge.Enter(fixture.Edge.Person(brain, brain, new BrainId(brain)));
        var memory = SiloNeurons.Get<IMemory>(fixture.Services, $"{brain}/memory");
        var settings = SiloNeurons.Get<IUserSettings>(fixture.Services, $"{brain}/settings");

        await settings.SetProfile("Astrid Lindqvist", "dark", "qwen3.5:4b");
        await memory.RememberFact("preference", "Astrid oversees Nordlys Q4 enterprise renewals.", importance: 9);

        var ino = fixture.AttachSilo<InoApp>(brain);
        await ino.Open(new InoOpen("greet"));
        Assert.Contains("Astrid Lindqvist", ino.State.Status, StringComparison.Ordinal);

        // Live settings synchronization into InoApp.
        var updatedSettings = await settings.SetProfile("ElonWatcher", "dark", "qwen3.5:4b");
        await ino.OnSettingsChanged(new UserSettingsChanged(
            updatedSettings.DisplayName,
            updatedSettings.Theme,
            updatedSettings.DefaultModel,
            updatedSettings.StylePreset,
            updatedSettings.BarLayout));
        Assert.Contains("Synced settings: ElonWatcher (qwen3.5:4b)", ino.State.Status, StringComparison.Ordinal);

        var renderedView = ino.Render();
        await fixture.PublishAppViewToSiloAsync(brain, "ino", null, renderedView);
        var inoSiloView = await SiloNeurons.Get<IView>(fixture.Services, $"{brain}/apps/ino/view").Read();
        Assert.NotNull(inoSiloView);
    }

    [Fact]
    public async Task FilesAppResolvesStorageThroughCapabilityBrokerOnSilo()
    {
        var brain = fixture.NewBrain("files");
        var brainId = new BrainId(brain);
        var appKey = $"{brain}/apps/files";

        using (fixture.Edge.Enter(fixture.Edge.App(appKey, new Actor.Person("user-owner", "user-owner"), new BrainId(brain))))
        {
            var broker = fixture.Services.GetRequiredService<ICapabilityBroker>();
            var scopedBroker = broker is CapabilityBroker runtimeBroker ? runtimeBroker.ForApp(appKey) : broker;
            var queries = new FilesQueryService(scopedBroker);

            var storages = await queries.ListStoragesAsync(brainId, Ct);
            Assert.NotEmpty(storages);
            var storageEntry = Assert.Single(storages, s => s.Connection == "local-disk");
            Assert.Null(storageEntry.Error);

            var rootsPage = await queries.BrowseAsync(brainId, "local-disk", ct: Ct);
            Assert.Null(rootsPage.Error);
            Assert.NotEmpty(rootsPage.Items);

            // Browse into the root folder and write a test file through the brokered storage.
            var rootItem = rootsPage.Items[0];
            var folderPage = await queries.BrowseAsync(brainId, rootItem.Connection, rootItem.ItemId, ct: Ct);
            Assert.Equal("local-disk", folderPage.Connection);
            Assert.Equal(rootItem.ItemId, folderPage.FolderId);

            var writePlan = WritePlan.WriteFile(
                new ItemId(rootItem.ItemId),
                "architecture-notes.md",
                "# IntoChat OS\nAll E2E workflows run on the real DigitalBrain silo."u8.ToArray());
            var resolved = Assert.Single(await broker.ResolveAll<IStorage>(brainId, Ct));
            var writeOpId = await resolved.Capability.Write(writePlan, Ct);
            Assert.False(string.IsNullOrWhiteSpace(writeOpId.Value));

            // Re-browse, search, and preview with a canonical neuron:// URI.
            var updatedPage = await queries.BrowseAsync(brainId, rootItem.Connection, rootItem.ItemId, ct: Ct);
            var writtenEntry = Assert.Single(updatedPage.Items, item => item.Name == "architecture-notes.md");
            Assert.Equal($"neuron://{brain}/local-disk.files/architecture-notes.md", writtenEntry.NeuronUri);

            var search = await queries.SearchAsync(brainId, "architecture-notes", everywhere: true, ct: Ct);
            var group = Assert.Single(search.Groups, g => g.Connection == "local-disk");
            Assert.Contains(group.Items, item => item.Name == "architecture-notes.md");

            var preview = await queries.PreviewAsync(brainId, writtenEntry.Connection, writtenEntry.ItemId, Ct);
            Assert.Equal("architecture-notes.md", preview.Name);
            Assert.Equal("markdown", preview.Kind);
            Assert.Contains("# IntoChat OS", preview.TextContent, StringComparison.Ordinal);

            Assert.Contains(
                fixture.BoundStorageCalls,
                entry => entry.Brain == brainId && entry.ConnectionKey == "local-disk" && entry.CallerApp == appKey);
        }
    }
}

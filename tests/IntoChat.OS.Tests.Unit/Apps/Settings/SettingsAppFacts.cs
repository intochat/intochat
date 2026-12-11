using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.UI;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

[DigitalBrain.Neurons.Neuron("approvals"), DigitalBrain.Neurons.StatelessNeuron]
public sealed class FakeApprovalsNeuron : DigitalBrain.Neurons.Neuron, IntoChat.OS.Modules.Apps.Approvals.IApprovals
{
    public static IntoChat.OS.Modules.Apps.Approvals.Approval[] Items { get; set; } = [];
    public Task<IReadOnlyList<IntoChat.OS.Modules.Apps.Approvals.Approval>> Pending(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<IntoChat.OS.Modules.Apps.Approvals.Approval>>(Items);
}

[DigitalBrain.Neurons.Neuron("behavior.host"), DigitalBrain.Neurons.StatelessNeuron]
public sealed class InMemoryPortableBehaviorHost : DigitalBrain.Neurons.Neuron, IBehaviorHost
{
    public static Dictionary<string, string> Store { get; } = new(StringComparer.Ordinal);

    public static string Sha256Of(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
        => Task.FromResult(new BehaviorCapabilities(scriptId, Sha256Of(csharpSource), [], [], [], true, []));

    public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
    {
        Store[scriptId] = csharpSource;
        var manifest = new BehaviorScriptManifest(scriptId, Sha256Of(csharpSource), [], [], BehaviorMountStatus.Mounted, [], experienceId, CSharpSource: csharpSource);
        return Task.FromResult(new BehaviorMountResult(true, manifest, []));
    }

    public Task<bool> Unmount(string scriptId, CancellationToken ct = default)
        => Task.FromResult(Store.Remove(scriptId));

    public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
        => Task.FromResult(Store.Select(kv => new BehaviorScriptManifest(kv.Key, Sha256Of(kv.Value), [], [], BehaviorMountStatus.Mounted, [], CSharpSource: kv.Value)).ToArray());
}

public sealed class SettingsAppFacts
{
    private static readonly BrainId Brain = new("local");

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> Operations
        => ScreenBaseline.Cases(typeof(SettingsApp), os => os.RegisterCatalog().RegisterSettingsSubScreens().Register(typeof(UiModule).Assembly));

    [Theory, MemberData(nameof(Operations))]
    public Task Baseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task SettingsBddScenariosPass()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(SettingsApp).Assembly);
        os.Register(typeof(UiModule).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.settings", "default"));
        Assert.NotNull(await screen.Read());
    }

    [Fact]
    public void SettingsCarriesTheFlutterTreesAndTheAppsLibrary()
    {
        var bundle = SettingsApp.Bundle;
        Assert.Equal("settings", bundle.Name);
        Assert.Equal("2.1.0", bundle.Version);
        Assert.Equal(typeof(SettingsApp).AssemblyQualifiedName, bundle.CompiledType);
        Assert.Equal("Settings", bundle.Manifest.Title);
        Assert.Contains(bundle.Manifest.Operations, op => op.Name == "open");
    }

    [Fact]
    public async Task SettingsNavigationAndBackstackTracksHistory()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var installed = await os.Install<SettingsApp>();
        var app = installed.App;
        Assert.Equal("general", app.State.Section);
        Assert.Null(app.State.SubPage);
        Assert.Null(app.State.Sheet);

        await app.Navigate(new SettingsNavigate("connections", SubPage: "github"));
        Assert.Equal("connections", app.State.Section);
        Assert.Equal("github", app.State.SubPage);
        Assert.Single(app.State.History!);
        Assert.Equal("general", app.State.History![0]);

        await app.Navigate(new SettingsNavigate("models", Sheet: "ollama-config"));
        Assert.Equal("models", app.State.Section);
        Assert.Null(app.State.SubPage);
        Assert.Equal("ollama-config", app.State.Sheet);
        Assert.Equal(2, app.State.History!.Count);
        Assert.Equal("connections/github", app.State.History![1]);

        await app.GoBack(new SettingsGoBack());
        Assert.Equal("connections", app.State.Section);
        Assert.Equal("github", app.State.SubPage);
        Assert.Null(app.State.Sheet);
        Assert.Single(app.State.History!);

        await app.GoBack(new SettingsGoBack());
        Assert.Equal("general", app.State.Section);
        Assert.Null(app.State.SubPage);
        Assert.Empty(app.State.History!);
    }

    [Fact]
    public async Task SettingsRendersAllSectionsSubPagesAndModalSheetsViaBoundedSubScreens()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var installed = await os.Install<SettingsApp>();
        var app = installed.App;
        string[] sections =
        [
            "general", "desktop", "apps", "connections", "files",
            "models", "keys", "vault", "variables", "billing", "team",
            "notifications", "keyboard", "danger",
        ];

        var jsonOptions = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        Assert.Equal(14, SettingsApp.SearchIndex.Count);
        Assert.Contains(SettingsApp.SearchIndex, s => s.ActionUri == "os://window/secure");

        foreach (var section in sections)
        {
            await app.Navigate(new SettingsNavigate(section));
            Assert.Equal(section, app.State.Section);
            var json = JsonSerializer.Serialize(app.Render(), jsonOptions);
            Assert.Contains(SettingsApp.SearchIndex.Single(s => s.SectionId == section).Title, json, StringComparison.Ordinal);
        }

        (string Section, string SubPage, string ChildKey, string ExpectedMarker)[] subPages =
        [
            ("apps", "ino", "apps", "apps:open-ino"),
            ("apps", "memory", "apps", "apps-memory"),
            ("team", "astrid", "workspace", "person:role"),
            ("models", "local-server", "models", "Ollama Local Server"),
        ];

        foreach (var (sec, sub, childKey, marker) in subPages)
        {
            await installed.Request("navigate", new SettingsNavigate($"{sec}:{sub}"));
            Assert.Equal(sec, app.State.Section);
            Assert.Equal(sub, app.State.SubPage);
            var childJson = await installed.ReadChildJsonAsync(childKey, Brain);
            Assert.Contains(marker, childJson, StringComparison.Ordinal);
        }

        await app.Navigate(new SettingsNavigate("connections", SubPage: "google_drive", SearchQuery: "Ollama"));
        var filtered = SettingsApp.FilterSections("Ollama");
        Assert.Single(filtered);
        Assert.Equal("models", filtered[0].SectionId);
    }

    [Fact]
    public async Task SettingsExportAndImportBrainArchiveRestoresSettingsAndUnits()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        InMemoryPortableBehaviorHost.Store.Clear();
        try
        {
            await using var os = TestOS.Local()
                .RegisterSettingsSubScreens()
                .Register<UserSettingsNeuron>()
                .Register<ProfileNeuron>()
                .Register<InMemoryPortableBehaviorHost>();

            var settings = await os.Install<SettingsApp>();
            const string watchSource = "// watch.web";
            await os.Get<IBehaviorHost>(new NeuronId(Brain, "behavior.host", IBehaviorHost.DefaultKey))
                .Mount("watch.web", watchSource, InMemoryPortableBehaviorHost.Sha256Of(watchSource), ct: TestContext.Current.CancellationToken);

            await settings.Request("save-preferences", new SettingsSavePreferences(DisplayName: "Linus", Theme: "dark", DefaultModel: "claude-opus-4-6"));
            await settings.Request("set-variable", new SettingsSetVariable("ANTHROPIC_API_KEY", "vault://ANTHROPIC_API_KEY"));

            var storedBefore = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
            var profile = await os.Get<IProfile>(new NeuronId(Brain, "os.profile", "profile")).Read();
            Assert.Equal("Linus", storedBefore.DisplayName);

            await settings.Request("export-brain", new SettingsExportBrain());
            Assert.Equal("danger", settings.App.State.Section);
            Assert.Equal("export-archive", settings.App.State.Sheet);

            var exported = await PortableBrainArchive.ExportAsync(
                "local",
                os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")),
                os.Get<IProfile>(new NeuronId(Brain, "os.profile", "profile")),
                os.Get<IBehaviorHost>(new NeuronId(Brain, "behavior.host", IBehaviorHost.DefaultKey)));
            var archiveJson = PortableBrainArchive.ToJson(exported);

            InMemoryPortableBehaviorHost.Store.Clear();
            await settings.Request("save-preferences", new SettingsSavePreferences(DisplayName: "Wiped", Theme: "light", DefaultModel: "qwen3.5:4b"));
            Assert.Empty(InMemoryPortableBehaviorHost.Store);

            await settings.Request("import-brain", new SettingsImportBrain(archiveJson));

            var restored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
            Assert.Equal("Linus", restored.DisplayName);
            Assert.Equal("dark", restored.Theme);
            Assert.Equal("claude-opus-4-6", restored.DefaultModel);
            Assert.Contains(restored.Variables ?? [], v => v.Key == "ANTHROPIC_API_KEY" && v.Value == "vault://ANTHROPIC_API_KEY");
            Assert.Equal(watchSource, InMemoryPortableBehaviorHost.Store["watch.web"]);
        }
        finally
        {
            InMemoryPortableBehaviorHost.Store.Clear();
        }
    }

    [Fact]
    public async Task SettingsProjectsVariablesTeamFriendsKeysAndMountsFromLiveNeurons()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        os.SeedStoredState(
            FriendsDefaults.Id("local"),
            """{"pending":[],"refused":0,"friends":[{"account":"grace","brain":"grace-brain","name":"Grace Hopper","since":"2026-01-01T00:00:00+00:00"}]}""");
        var settings = await os.Install<SettingsApp>();

        await settings.Request("set-variable", new SettingsSetVariable("OLLAMA_HOST", "http://127.0.0.1:11434"));
        Assert.Equal("variables", settings.App.State.Section);
        var varJson = await settings.ReadChildJsonAsync("workspace", Brain);
        Assert.Contains("OLLAMA_HOST", varJson, StringComparison.Ordinal);

        await settings.Request("navigate", new SettingsNavigate("team"));
        var teamJson = await settings.ReadChildJsonAsync("workspace", Brain);
        Assert.Contains("Grace Hopper (@grace)", teamJson, StringComparison.Ordinal);

        await settings.Request("navigate", new SettingsNavigate("keys"));
        var initialKeysJson = await settings.ReadChildJsonAsync("models", Brain);
        Assert.DoesNotContain("Saved in vault", initialKeysJson, StringComparison.OrdinalIgnoreCase);

        await settings.Request("set-variable", new SettingsSetVariable("OPENAI_API_KEY", "vault://OPENAI_API_KEY"));
        await settings.Request("navigate", new SettingsNavigate("keys"));
        var updatedKeysJson = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Saved in vault", updatedKeysJson, StringComparison.OrdinalIgnoreCase);

        await settings.Request("refresh-connections", new SettingsRefreshConnections());
        await settings.Request("navigate", new SettingsNavigate("files"));
        var updatedFilesJson = await settings.ReadChildJsonAsync("connections", Brain);
        Assert.Contains("Locations", updatedFilesJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsSurfacesPendingApprovalsInNotificationsSection()
    {
        FakeApprovalsNeuron.Items =
        [
            new IntoChat.OS.Modules.Apps.Approvals.Approval(
                "plan-99",
                IntoChat.OS.Modules.Apps.Approvals.ApprovalKind.StorageWrite,
                "/work/budget.csv",
                "Delete /work/budget.csv?",
                "Storage write requires confirmation.",
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch.AddHours(1),
                ""),
        ];

        try
        {
            await using var os = TestOS.Local().RegisterSettingsSubScreens().Register<UserSettingsNeuron>().Register<FakeApprovalsNeuron>();
            using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
            var settings = await os.Install<SettingsApp>();
            await settings.Request("navigate", new SettingsNavigate("notifications"));

            var wireJson = await settings.ReadChildJsonAsync("workspace", Brain);
            Assert.Contains("plan-99", wireJson, StringComparison.Ordinal);
            Assert.Contains("Delete /work/budget.csv?", wireJson, StringComparison.Ordinal);
            Assert.Contains("\"resolve\":null", wireJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"planId\"", wireJson, StringComparison.OrdinalIgnoreCase);

            await settings.App.Navigate(new SettingsNavigate("keyboard"));
            var keyboardJson = await settings.ReadChildJsonAsync("workspace", Brain);
            Assert.DoesNotContain("Ctrl+N", keyboardJson, StringComparison.Ordinal);
        }
        finally
        {
            FakeApprovalsNeuron.Items = [];
        }
    }

    [Fact]
    public void ShippedAppsInitialViewsContainZeroFakeDemoData()
    {
        var jsonOptions = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        View[] initialViews =
        [
            ScreenPreview.With<SettingsApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Usage.UsageApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Data.DataStudioApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.Markdraw.Screens.MarkdrawApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.CreativeStudio.Screens.CreativeStudioApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Marketplace.MarketplaceApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Tasks.TasksApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Creator.CreatorApp, View>(app => app.Render()),
            ScreenPreview.With<IntoChat.OS.Apps.Gallery.GalleryApp, View>(app => app.Render()),
        ];

        string[] forbiddenDemoTokens = ["Nordlys", "Havbris", "Kari Holm", "$420,000", "42.80", "1,250,000"];
        foreach (var view in initialViews)
        {
            var json = JsonSerializer.Serialize(view, jsonOptions);
            foreach (var token in forbiddenDemoTokens)
            {
                Assert.DoesNotContain(token, json, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task SettingsKeyStatusFromIdentityNeverExposesRawSecrets()
    {
        var keys = new RecordingProviderKeyStatus();
        await using var sp = new ServiceCollection().AddSingleton<IBrainProviderKeyStatus>(keys).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();

        await settings.Request("navigate", new SettingsNavigate("keys"));
        var initialJson = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Not set", initialJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved in vault", initialJson, StringComparison.OrdinalIgnoreCase);

        keys.Seal("anthropic");
        await settings.Request("navigate", new SettingsNavigate("keys"));
        var updatedJson = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Saved in vault", updatedJson, StringComparison.Ordinal);

        await settings.Request("set-variable", new SettingsSetVariable("SERVICE_SECRET_KEY", "sensitive-secret-token"));
        var varJson = await settings.ReadChildJsonAsync("workspace", Brain);
        Assert.Contains("SERVICE_SECRET_KEY", varJson, StringComparison.Ordinal);
        Assert.DoesNotContain("sensitive-secret-token", varJson, StringComparison.Ordinal);
        Assert.Contains("Configured", varJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VaultPageListsEveryProviderAndWhatThisBrainCanSee()
    {
        var vault = new FakeCredentialVault(
            CredentialVaultProvider.Vaultwarden,
            [new VaultItemSummary("item-1", "Muncly CRM", "Private", "Login")]);
        await using var sp = new ServiceCollection().AddSingleton<ICredentialVault>(vault).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();

        await settings.Request("navigate", new SettingsNavigate("vault"));
        var json = await settings.ReadChildJsonAsync("models", Brain);

        // Both providers are listed whether or not the host linked them; the linked one shows what it holds.
        Assert.Contains("1Password Connect", json, StringComparison.Ordinal);
        Assert.Contains("Vaultwarden (Bitwarden)", json, StringComparison.Ordinal);
        Assert.Contains("Muncly CRM", json, StringComparison.Ordinal);
        Assert.Contains("Not linked", json, StringComparison.Ordinal);
        Assert.Contains("Connected", json, StringComparison.Ordinal);
        Assert.Contains("os://window/secure", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrainPreferenceStorePersistsPreferencesAcrossReload()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        var userSettings = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings"));
        var store = new BrainPreferenceStore(userSettings);

        await settings.Request("save-preferences", new SettingsSavePreferences(
            DisplayName: "Ada Lovelace",
            Theme: "dark",
            DefaultModel: "claude-sonnet-4-6",
            StylePreset: "cyber-synaptic",
            BarLayout: "compact-pill",
            ThemeMode: "dark",
            DesktopTone: "sand",
            Language: "Norwegian",
            TimeZone: "Europe/Oslo",
            DateFormat: "dd.MM.yyyy"));

        var loaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Ada Lovelace", loaded.DisplayName);
        Assert.Equal("dark", loaded.Theme);
        Assert.Equal("claude-sonnet-4-6", loaded.DefaultModel);
        Assert.Equal("cyber-synaptic", loaded.StylePreset);
        Assert.Equal("compact-pill", loaded.BarLayout);
        Assert.Equal("Europe/Oslo", loaded.TimeZone);
    }

    [Fact]
    public async Task EveryIdOfferedToAUserIsInTheCatalogue()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var settings = await os.Install<SettingsApp>();
        await settings.App.Navigate(new SettingsNavigate("models"));

        var json = await settings.ReadChildJsonAsync("models", Brain);
        using var doc = JsonDocument.Parse(json);
        var offeredModels = new List<string>();
        CollectOptionValues(doc.RootElement, offeredModels);

        Assert.NotEmpty(offeredModels);
        var catalogIds = KnownModels.All.Select(m => m.Id.Value).ToHashSet(StringComparer.Ordinal);
        Assert.All(offeredModels, id => Assert.True(catalogIds.Contains(id), $"Uncatalogued model '{id}' offered in Settings."));

        static void CollectOptionValues(JsonElement element, List<string> values)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("neuronUri", out var uriProp) && uriProp.GetString() is { } uri && !uri.Contains("/role-", StringComparison.Ordinal)) { return; }
                if (element.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array)
                {
                    foreach (var opt in options.EnumerateArray())
                    {
                        if (opt.ValueKind == JsonValueKind.Object && opt.TryGetProperty("id", out var idProp) && idProp.GetString() is { Length: > 0 } id) { values.Add(id); }
                    }
                }
                foreach (var prop in element.EnumerateObject()) { CollectOptionValues(prop.Value, values); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { CollectOptionValues(item, values); }
            }
        }
    }

    [Fact]
    public void SettingsAppState_AggregateExplorer_UnfoldsHealthyStateGraphAndRuleGuards()
    {
        var graph = AggregateExplorer<SettingsAppState>.ExploreScreen<SettingsApp>(maxStates: 48).EnsureHealthy();

        Assert.True(graph.IsHealthy, string.Join("\n", graph.Violations));
        Assert.Empty(graph.Violations);
        Assert.Contains(graph.States, s => s.State.Section == "general");
        Assert.Contains(graph.States, s => s.State.Section == "models");
        Assert.Contains(graph.States, s => s.State.Section == "billing");
        Assert.Contains(graph.States, s => s.State.Section == "connections");
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_section", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("can_go_back", StringComparer.Ordinal));

        var dot = graph.ToDot();
        Assert.Contains("digraph SettingsAppState", dot, StringComparison.Ordinal);

        // Also explore ModelsBillingSettingsState budget guard and GeneralAppearanceState preferences guard.
        var modelsGraph = AggregateExplorer<ModelsBillingSettingsState>.Explore(
            render: s => AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "models", Models = s }),
            maxStates: 24).EnsureHealthy();
        Assert.Contains(modelsGraph.RejectedTransitions, t => t.BrokenRules.Contains("valid_monthly_budget", StringComparer.Ordinal));

        var generalGraph = AggregateExplorer<GeneralAppearanceState>.Explore(
            render: s => AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "general", General = s }),
            maxStates: 24).EnsureHealthy();
        Assert.Contains(generalGraph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_display_name", StringComparer.Ordinal));
        Assert.Contains(generalGraph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_theme", StringComparer.Ordinal));
    }

    [Fact]
    public async Task SettingsDomainRules_RefuseInvalidSectionsThemesBudgetsConnectionsVariablesAndMissingArchives()
    {
        var initial = new SettingsAppState();
        Assert.True(initial.OpenSection("nonexistent-tab").IsRefused);
        Assert.True(initial.ReturnPrevious().IsRefused);
        var moved = initial.OpenSection("connections", "github");
        Assert.True(moved.IsAccepted);
        Assert.Equal("general", moved.Next!.ReturnPrevious().Next!.Section);

        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        Assert.NotNull(await settings.Screen.Open());

        await settings.Request("save-preferences", new SettingsSavePreferences(DisplayName: "   ", Theme: "neon"));
        Assert.NotNull(settings.App.LastRejection);
        Assert.Contains("invalid_display_name", settings.App.LastRejection!.Rules);
        Assert.Contains("invalid_theme", settings.App.LastRejection.Rules);

        await settings.Request("set-budget", new SettingsSetBudget(-1));
        Assert.NotNull(settings.App.LastRejection);
        Assert.Contains("valid_monthly_budget", settings.App.LastRejection!.Rules);

        // Zero is the explicit "inherit the deployment cap" choice, not a refused budget.
        await settings.Request("set-budget", new SettingsSetBudget(0));
        Assert.Null(settings.App.LastRejection);
        Assert.Equal(0L, settings.App.State.Models.MonthlyBudgetMicros);

        await settings.Request("set-variable", new SettingsSetVariable("   ", "val"));
        Assert.NotNull(settings.App.LastRejection);
        Assert.Contains("variable_key_required", settings.App.LastRejection!.Rules);

        await settings.Request("import-brain", new SettingsImportBrain(""));
        Assert.NotNull(settings.App.LastRejection);
        Assert.Contains("archive_required", settings.App.LastRejection!.Rules);

        var renderedJson = JsonSerializer.Serialize(settings.App.Render());
        Assert.Contains("Invalid setting value", renderedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsApp_UiIntrospector_UnfoldsCleanAccordantStateGraphAndDot()
    {
        var brain = new BrainId("settings-introspect");
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", brain));
        await using var os = TestOS.Local();
        os.Register(typeof(UiModule).Assembly);
        os.Register<AgentContextNeuron>();
        os.Register<UiIntrospectorNeuron>();

        var introspector = os.Get<IUiIntrospector>(IUiIntrospector.NeuronIdOf(brain));
        var snapshot = await introspector.ExploreStateGraph(typeof(SettingsApp).FullName!, maxStates: 48);

        Assert.True(snapshot.IsHealthy, string.Join("\n", snapshot.Violations));
        Assert.Empty(snapshot.Violations);
        Assert.True(snapshot.States.Length >= 5);
        Assert.Contains(snapshot.Transitions, t => !t.Accepted && t.BrokenRules.Contains("invalid_section", StringComparer.Ordinal));
        Assert.Contains("digraph SettingsAppState", snapshot.Dot, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsShowsTheHardwareLineRuntimesAndInstallQueue()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-settings-device-{Guid.NewGuid():N}");
        var machine = new MachineId(Path.Combine(tempDir, "machine-id"));
        var services = new ServiceCollection().AddSingleton(machine).BuildServiceProvider();

        FakeSettingsDevice.Reset(
            machine.Value,
            new DeviceView(
                machine.Value,
                new Hardware(32L * 1024 * 1024 * 1024, 12L * 1024 * 1024 * 1024, [Accelerator.Cpu, Accelerator.Cuda]),
                [
                    new RuntimeStatus(RuntimeId.Ollama, true, "0.9.0", new Uri("http://127.0.0.1:11434")),
                    new RuntimeStatus(RuntimeId.FoundryLocal, true, "2.5.0", new Uri("http://127.0.0.1:5272")),
                    new RuntimeStatus(RuntimeId.OpenAiCompat("lmstudio"), true, null, new Uri("http://127.0.0.1:1234/v1")),
                ],
                [new DeviceModel(KnownModels.Qwen35, RuntimeId.Ollama, InstallState.Ready, Fit.Good)],
                [new Install(KnownModels.Gemma4.Id, RuntimeId.Ollama, InstallState.Downloading, 42, 420, 1000, null, null)]));

        try
        {
            await using var os = TestOS.Local(o => o.Services = services)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeSettingsDevice>();
            var settings = await os.Install<SettingsApp>();
            await settings.Request("navigate", new SettingsNavigate("models", SubPage: "providers"));

            var rendered = await settings.ReadChildJsonAsync("models", Brain);
            Assert.Contains("32 GB RAM", rendered, StringComparison.Ordinal);
            Assert.Contains("12 GB VRAM", rendered, StringComparison.Ordinal);
            Assert.Contains("CUDA", rendered, StringComparison.Ordinal);
            Assert.Contains("lmstudio", rendered, StringComparison.Ordinal);
            Assert.Contains("Downloading 42%", rendered, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task ChoosingBraveWritesTheBrainVariable()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("models", SubPage: "web-tools"));

        await settings.SendChildCommandAsync($"models/{SettingsControls.WebSearchProvider}", new DigitalBrain.UI.Commands.Select("Brave"), Brain);

        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            var stored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
            Assert.Contains(stored.Variables ?? [], v => v.Key == "web.search.provider" && v.Value == "Brave");
        }
    }

    [Fact]
    public async Task ChoosingAiStackPresetAppliesCoordinatedRoleBundle()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("models"));

        await settings.SendChildCommandAsync($"models/{SettingsControls.AiStackPreset}", new DigitalBrain.UI.Commands.Select(SettingsControls.PresetDevDual), Brain);

        using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
        {
            var stored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
            Assert.Contains(stored.Variables ?? [], v => v.Key == SettingsControls.AiStackPresetVariable && v.Value == SettingsControls.PresetDevDual);
        }

        var withOpenAiKey = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["gpt-5.6-luna"] = true,
            ["gpt-5.4-nano"] = true,
            ["foundry/DeepSeek-V4.1-Flash"] = true,
        };
        var dualRoles = ModelsSettingsDomain.ResolvePresetRoleAssignments(SettingsControls.PresetDevDual, withOpenAiKey);
        Assert.Equal("foundry/DeepSeek-V4.1-Flash", dualRoles[ModelRole.Chat]);
        Assert.Equal("gpt-5.6-luna", dualRoles[ModelRole.Think]);
        Assert.Equal("gpt-5.4-nano", dualRoles[ModelRole.Fast]);

        // Voice belongs to the deployment and one probe-verified brain override. A preset must
        // never choose Hear/Speak/Talk; a Foundry Hear was exactly how a call could connect with no captions.
        Assert.False(dualRoles.ContainsKey(ModelRole.Hear));
        Assert.False(dualRoles.ContainsKey(ModelRole.Talk));
        Assert.False(dualRoles.ContainsKey(ModelRole.Speak));

        // Zero-key Cloud users get Chinese + OpenAI Voice (Default) out of the box and never see "Custom" on Day 0.
        var dayZeroCloudState = new ModelsBillingSettingsState { IsCloudTopology = true };
        Assert.Equal(SettingsControls.PresetChineseCost, SettingsControls.ResolveAiStackPreset(dayZeroCloudState));

        var chineseRoles = ModelsSettingsDomain.ResolvePresetRoleAssignments(SettingsControls.PresetChineseCost, new Dictionary<string, bool>());
        Assert.Equal(KnownModels.FoundryDeepSeekV41Flash.Id.Value, chineseRoles[ModelRole.Chat]);
        Assert.Equal(KnownModels.FoundryKimiK31Pro.Id.Value, chineseRoles[ModelRole.Think]);
        Assert.Equal(KnownModels.FoundryDeepSeekV32.Id.Value, chineseRoles[ModelRole.Fast]);
        Assert.Equal(KnownModels.FoundryTextEmbedding3Small.Id.Value, chineseRoles[ModelRole.Embed]);
        ModelPreset.ChineseHybridDefault.ValidateDeploymentsCoverRoles();
        ModelPreset.DevDual.ValidateDeploymentsCoverRoles();
    }

    [Fact]
    public async Task SettingsInstallModelFormCallsDeviceInstall()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-settings-device-{Guid.NewGuid():N}");
        var machine = new MachineId(Path.Combine(tempDir, "machine-id"));
        var services = new ServiceCollection().AddSingleton(machine).BuildServiceProvider();

        FakeSettingsDevice.Reset(
            machine.Value,
            new DeviceView(machine.Value, new Hardware(32L * 1024 * 1024 * 1024, 12L * 1024 * 1024 * 1024, [Accelerator.Cpu, Accelerator.Cuda]),
                [new RuntimeStatus(RuntimeId.Ollama, true, "0.9.0", new Uri("http://127.0.0.1:11434"))], [], []));

        try
        {
            await using var os = TestOS.Local(o => o.Services = services)
                .RegisterCatalog()
                .RegisterSettingsSubScreens()
                .Register<FakeSettingsDevice>();
            var settings = await os.Install<SettingsApp>();
            await settings.Request("navigate", new SettingsNavigate("models", SubPage: "providers"));

            await settings.SendChildCommandAsync($"models/{SettingsControls.InstallModel}", new Submit(new Dictionary<string, string> { ["model"] = KnownModels.Gemma4.Id.Value }), Brain);

            Assert.Equal(KnownModels.Gemma4.Id, Assert.Single(FakeSettingsDevice.Installs));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task AddingAServerConnectsIt()
    {
        RecordingMcpServerNeuron.Reset();
        try
        {
            await using var os = TestOS.Local()
                .RegisterCatalog()
                .RegisterConnectionCatalog()
                .RegisterSettingsSubScreens()
                .Register<RecordingMcpServerNeuron>();
            var settings = await os.Install<SettingsApp>();
            await settings.Request("navigate", new SettingsNavigate("connections"));

            await settings.Request("mcp-add", new SettingsMcpAdd("docs", "https://example.org/mcp"));
            await os.Idle();

            Assert.Equal(new IntoChat.OS.Modules.Mcp.McpConnectionConfig("https://example.org/mcp", "docs"), RecordingMcpServerNeuron.LastConnectedConfig);
            Assert.Equal("connection/mcp/docs", RecordingMcpServerNeuron.LastConnectedKey);

            await settings.Request("mcp-remove", new SettingsMcpRemove("docs"));
            await os.Idle();

            Assert.Equal("connection/mcp/docs", RecordingMcpServerNeuron.LastDisconnectedKey);
        }
        finally
        {
            RecordingMcpServerNeuron.Reset();
        }
    }

    [Fact]
    public void SettingsInitialStateIncludesDefaultThemeAndAppearance()
    {
        var general = new GeneralAppearanceState();
        Assert.Equal("auto", general.ThemeMode);
        Assert.Equal("cream", general.DesktopTone);
        Assert.Equal("English", general.Language);
        Assert.Equal("UTC", general.TimeZone);
        Assert.Equal("17 Oct 2026", general.DateFormat);
        Assert.Equal("warm-paper", general.StylePreset);
        Assert.Equal("dark", general.Theme);
    }

    [Fact]
    public async Task ExportAndImportBrainRoundTripsSeededUnitsVariablesAndFriendsAcrossReset()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        InMemoryPortableBehaviorHost.Store.Clear();
        try
        {
            await using var os = TestOS.Local()
                .RegisterSettingsSubScreens()
                .Register<UserSettingsNeuron>()
                .Register<ProfileNeuron>()
                .Register<InMemoryPortableBehaviorHost>();

            var settings = await os.Install<SettingsApp>();
            const string watchSource = "// watch.web";
            await os.Get<IBehaviorHost>(new NeuronId(Brain, "behavior.host", IBehaviorHost.DefaultKey))
                .Mount("watch.web", watchSource, InMemoryPortableBehaviorHost.Sha256Of(watchSource), ct: TestContext.Current.CancellationToken);

            await settings.Request("save-preferences", new SettingsSavePreferences(DisplayName: "Linus", Theme: "dark", DefaultModel: "claude-opus-4-6"));
            await settings.Request("set-variable", new SettingsSetVariable("ANTHROPIC_API_KEY", "vault://ANTHROPIC_API_KEY"));

            // The Danger zone is the General sub-screen's: its buttons are clicked there, and the export shows up on the page.
            await settings.Request("navigate", new SettingsNavigate("danger"));
            var danger = await settings.ReadChildJsonAsync("general", Brain);
            Assert.Contains("danger:export-brain", danger, StringComparison.Ordinal);
            Assert.Contains("danger:import-brain", danger, StringComparison.Ordinal);
            Assert.DoesNotContain("Exported brain archive", danger, StringComparison.Ordinal);

            await settings.SendChildCommandAsync("general", new SettingsExportBrain(), Brain);
            Assert.Equal("danger", settings.App.State.Section);
            Assert.Equal("export-archive", settings.App.State.Sheet);
            Assert.StartsWith("Exported portable brain archive", settings.App.State.Status, StringComparison.Ordinal);
            var exported = await settings.ReadChildJsonAsync("general", Brain);
            Assert.Contains("Exported brain archive", exported, StringComparison.Ordinal);
            Assert.Contains("watch.web", exported, StringComparison.Ordinal);
            Assert.Contains("vault://ANTHROPIC_API_KEY", exported, StringComparison.Ordinal);

            // Wipe the mounted behaviors and mutate the settings, then Restore with no JSON: the app restores its own last export.
            InMemoryPortableBehaviorHost.Store.Clear();
            await settings.Request("save-preferences", new SettingsSavePreferences(DisplayName: "Wiped", Theme: "light", DefaultModel: "qwen3.5:4b"));
            await settings.Request("navigate", new SettingsNavigate("danger"));
            Assert.Empty(InMemoryPortableBehaviorHost.Store);

            await settings.SendChildCommandAsync("general", new SettingsImportBrain(), Brain);

            Assert.Null(settings.App.LastRejection);
            Assert.StartsWith("Restored portable brain archive", settings.App.State.Status, StringComparison.Ordinal);
            var restored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
            Assert.Equal("Linus", restored.DisplayName);
            Assert.Equal("dark", restored.Theme);
            Assert.Equal("claude-opus-4-6", restored.DefaultModel);
            Assert.Contains(restored.Variables ?? [], v => v.Key == "ANTHROPIC_API_KEY" && v.Value == "vault://ANTHROPIC_API_KEY");
            Assert.Equal(watchSource, InMemoryPortableBehaviorHost.Store["watch.web"]);

            // The same restore through the import-brain operation with no JSON is accepted too.
            await settings.Request("import-brain", new SettingsImportBrain());
            Assert.Null(settings.App.LastRejection);
        }
        finally
        {
            InMemoryPortableBehaviorHost.Store.Clear();
        }
    }

    private sealed class OwnedBy(string account) : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default) => Task.FromResult<string?>(account);
    }

    // Settings with the real security posture neuron and a brain whose owner is the given account.
    private static TestOS StopInoHost(string owner, out ServiceProvider services)
    {
        services = new ServiceCollection().AddSingleton<IBrainOwners>(new OwnedBy(owner)).BuildServiceProvider();
        var provider = services;
        var os = TestOS.Local(options => options.Services = provider)
            .RegisterSettingsSubScreens()
            .Register<UserSettingsNeuron>();
        os.Register(typeof(IntoChat.OS.Modules.AI.AIModule).Assembly);
        return os;
    }

    private static Task<ContextSnapshot> PostureOf(TestOS os)
    {
        using var kernel = os.Edge.Enter(os.Edge.Kernel(Brain));
        return os.Get<IAgentContext>(new NeuronId(Brain, "agent-context", SecurityPosture.Key)).Read();
    }

    // Danger zone · Stop Ino: two steps, the cancel-flows choice, the owner's interrupt in the posture, then Resume.
    [Fact]
    public async Task TheOwnerStopsInoFromTheDangerZoneAndResumesIt()
    {
        await using var os = StopInoHost("local", out var services);
        await using var _ = services;
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("danger"));

        var running = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("danger:stop-ino", running, StringComparison.Ordinal);
        Assert.Contains(DangerSection.CancelInoFlowsKey, running, StringComparison.Ordinal);
        Assert.DoesNotContain("danger:resume-ino", running, StringComparison.Ordinal);

        // Step one only asks: nothing is written until the confirmation.
        await settings.SendChildCommandAsync("general", new SettingsStopIno(CancelFlows: true), Brain);
        Assert.Empty((await PostureOf(os)).Entries);
        var confirming = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("danger:stop-ino-confirm", confirming, StringComparison.Ordinal);
        Assert.Contains("Resume does not restart them", confirming, StringComparison.Ordinal);
        // The irreversible line is an error-tone pill, not the neutral or accent one.
        Assert.Contains("Resume does not restart them.\",\"tone\":\"error\"", confirming, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("general", new SettingsStopIno(CancelFlows: true, Confirmed: true), Brain);
        Assert.Null(settings.App.LastRejection);
        var stop = Assert.Single((await PostureOf(os)).Entries);
        Assert.Equal(SecurityPosture.StopEntry, stop.Name);
        Assert.Equal([ContextTags.Interrupt, SecurityPosture.CancelFlowsTag], stop.EffectiveTags);
        Assert.Equal(ContextTrust.User, stop.Provenance?.Trust);

        var stopped = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("Stopped since", stopped, StringComparison.Ordinal);
        Assert.Contains("danger:resume-ino", stopped, StringComparison.Ordinal);
        Assert.Contains("stay cancelled", stopped, StringComparison.Ordinal);

        await settings.SendChildCommandAsync("general", new SettingsResumeIno(), Brain);
        Assert.Null(settings.App.LastRejection);
        Assert.Empty((await PostureOf(os)).Entries);
        Assert.Contains("stay cancelled", settings.App.State.Status, StringComparison.Ordinal);
        Assert.Contains("danger:stop-ino", await settings.ReadChildJsonAsync("general", Brain), StringComparison.Ordinal);
    }

    // A stop without the cancel-flows choice writes a plain interrupt; dismissing the confirmation writes nothing.
    [Fact]
    public async Task StopInoWithoutCancellingFlowsAndDismissingTheConfirmation()
    {
        await using var os = StopInoHost("local", out var services);
        await using var _ = services;
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("danger"));

        await settings.SendChildCommandAsync("general", new SettingsStopIno(), Brain);
        await settings.SendChildCommandAsync("general", new SettingsDismissStopIno(), Brain);
        Assert.Empty((await PostureOf(os)).Entries);
        Assert.DoesNotContain("danger:stop-ino-confirm", await settings.ReadChildJsonAsync("general", Brain), StringComparison.Ordinal);

        await settings.SendChildCommandAsync("general", new SettingsStopIno(), Brain);
        await settings.SendChildCommandAsync("general", new SettingsStopIno(Confirmed: true), Brain);
        Assert.Equal([ContextTags.Interrupt], Assert.Single((await PostureOf(os)).Entries).EffectiveTags);
        Assert.DoesNotContain("Running flows cancelled", await settings.ReadChildJsonAsync("general", Brain), StringComparison.Ordinal);
    }

    // A person who does not own the brain is refused by the posture: the rejection banner shows it, and Ino keeps running.
    [Fact]
    public async Task ANonOwnersStopIsRefusedAndShownAsTheRejectionBanner()
    {
        await using var os = StopInoHost("someone-else", out var services);
        await using var _ = services;
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("danger"));

        await settings.SendChildCommandAsync("general", new SettingsStopIno(), Brain);
        await settings.SendChildCommandAsync("general", new SettingsStopIno(Confirmed: true), Brain);

        Assert.NotNull(settings.App.LastRejection);
        Assert.Contains("only the brain's owner or the platform", string.Join(" ", settings.App.LastRejection!.Messages), StringComparison.Ordinal);
        Assert.Empty((await PostureOf(os)).Entries);
        // The rejection banner over the page carries the posture's refusal.
        Assert.Contains("or the platform sets or clears an agent context interrupt", JsonSerializer.Serialize(settings.App.Render()), StringComparison.Ordinal);
        Assert.Contains("danger:stop-ino", await settings.ReadChildJsonAsync("general", Brain), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASubScreenFailureReachesTheOperationCallerInsteadOfAFalseSuccess()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", Brain));
        // No Profile or Synapse Studio in this host: an export cannot be made, and the caller must hear so.
        await using var os = TestOS.Local().RegisterSettingsSubScreens().Register<UserSettingsNeuron>();
        var settings = await os.Install<SettingsApp>();

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => settings.Screen.Dispatch(
            new Command(".", "settings.export-brain", JsonSerializer.SerializeToElement(new SettingsExportBrain(), JsonSerializerOptions.Web))));
        await os.Idle();
        Assert.Contains("brain archive cannot be exported", failure.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Exported", settings.App.State.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeysPageListsBraveAndTavily()
    {
        var keys = new RecordingProviderKeyStatus();
        await using var sp = new ServiceCollection().AddSingleton<IBrainProviderKeyStatus>(keys).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();

        await settings.Request("navigate", new SettingsNavigate("keys"));
        var json = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Brave Search", json, StringComparison.Ordinal);
        Assert.Contains("BRAVE_API_KEY", json, StringComparison.Ordinal);
        Assert.Contains("Tavily", json, StringComparison.Ordinal);
        Assert.Contains("TAVILY_API_KEY", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved in vault", json, StringComparison.OrdinalIgnoreCase);

        keys.Seal("brave");
        await settings.Request("navigate", new SettingsNavigate("keys"));
        var updated = await settings.ReadChildJsonAsync("models", Brain);
        Assert.Contains("Saved in vault", updated, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WebToolsPageShowsProviderKeysAndLinksToTheMcpServers()
    {
        var state = new ModelsBillingSettingsState() with
        {
            WebSearchProvider = "Searxng",
            WebSearxngUrl = "http://localhost:8080",
        };

        var json = JsonSerializer.Serialize(
            AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "models", SubPage = "web-tools", Models = state }),
            DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(Node)));

        Assert.Contains("web-search-provider", json, StringComparison.Ordinal);
        Assert.Contains("web-searxng-url", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"models:open-keys\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"models:open-connections\"", json, StringComparison.Ordinal);
        Assert.Contains("Brave", json, StringComparison.Ordinal);
        Assert.Contains("Tavily", json, StringComparison.Ordinal);
        Assert.Contains("Chat model", json, StringComparison.Ordinal);

        // The MCP servers themselves are listed, with their Remove buttons, on Connections next to the add form.
        var connections = new ConnectionsSettingsState(Rows:
        [
            new ConnectionRow("owner/connection/mcp/microsoft-learn", "mcp", "microsoft-learn", "Microsoft Learn", "https://learn.microsoft.com/api/mcp", ConnectionStatus.Connected, null, 3, ConnectionKind.ToolServer, [], DateTimeOffset.UnixEpoch),
            new ConnectionRow("owner/connection/mcp/broken", "mcp", "broken", "Broken", "https://broken.example/mcp", ConnectionStatus.Failing, "401 Unauthorized", 0, ConnectionKind.ToolServer, [], DateTimeOffset.UnixEpoch),
        ]);
        var connectionsJson = JsonSerializer.Serialize(
            AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(new SettingsAppState { Section = "connections", Connections = connections }),
            DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.Contains("\"key\":\"mcp:microsoft-learn\"", connectionsJson, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"mcp:broken\"", connectionsJson, StringComparison.Ordinal);
        Assert.Contains("3 tools", connectionsJson, StringComparison.Ordinal);
        Assert.Contains("401 Unauthorized", connectionsJson, StringComparison.Ordinal);

        var filtered = SettingsApp.FilterSections("searxng");
        Assert.Contains(filtered, entry => entry.SectionId == "models");
    }

    [Fact]
    public async Task SearxngUrlFormAndMcpAddFormWorkEndToEnd()
    {
        RecordingMcpServerNeuron.Reset();
        try
        {
            await using var os = TestOS.Local().RegisterCatalog().RegisterConnectionCatalog().RegisterSettingsSubScreens().Register<RecordingMcpServerNeuron>();
            var settings = await os.Install<SettingsApp>();

            await settings.Request("navigate", new SettingsNavigate("models", SubPage: "web-tools"));
            await settings.SendChildCommandAsync($"models/{SettingsControls.WebSearchProvider}", new DigitalBrain.UI.Commands.Select("Searxng"), Brain);
            await settings.SendChildCommandAsync($"models/{SettingsControls.SearxngUrl}", new Submit(new Dictionary<string, string> { ["url"] = "http://localhost:8888" }), Brain);

            // A URL the rule refuses is shown as the Settings banner and never stored.
            await settings.SendChildCommandAsync($"models/{SettingsControls.SearxngUrl}", new Submit(new Dictionary<string, string> { ["url"] = "not a url" }), Brain);
            Assert.NotNull(settings.App.LastRejection);
            Assert.Equal("set-searxng-url", settings.App.LastRejection!.Operation);

            using (os.Edge.Enter(os.Edge.Person("local", "local", Brain)))
            {
                var stored = await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
                Assert.Contains(stored.Variables ?? [], v => v.Key == "web.search.searxng-url" && v.Value == "http://localhost:8888");
            }

            await settings.Request("navigate", new SettingsNavigate("connections"));
            await settings.SendChildCommandAsync($"connections/{SettingsControls.McpAddForm}", new Submit(new Dictionary<string, string>
            {
                ["name"] = "learn",
                ["url"] = "https://learn.microsoft.com/api/mcp",
            }), Brain);

            Assert.True(RecordingMcpServerNeuron.LastConnectedConfig is not null, settings.App.State.Status);
            Assert.Equal(new IntoChat.OS.Modules.Mcp.McpConnectionConfig("https://learn.microsoft.com/api/mcp", "learn"), RecordingMcpServerNeuron.LastConnectedConfig);
            Assert.StartsWith("Connected MCP server 'learn'", settings.App.State.Status, StringComparison.Ordinal);
        }
        finally
        {
            RecordingMcpServerNeuron.Reset();
        }
    }

    [Fact]
    public void OldSettingsStateWithoutTheNewMembersLoads()
    {
        const string legacyJson = """
            {
              "title": "Settings",
              "status": "Settings",
              "displayName": "Ada",
              "theme": "dark",
              "defaultModel": "qwen3.5:4b",
              "section": "models"
            }
            """;

        var loaded = JsonSerializer.Deserialize<SettingsAppState>(legacyJson, JsonSerializerOptions.Web);
        Assert.NotNull(loaded);
        Assert.Equal("models", loaded.Section);
        Assert.Equal("Settings", loaded.Title);
    }

    [DigitalBrain.Neurons.Neuron("devices.device")]
    private sealed class FakeSettingsDevice : DigitalBrain.Neurons.Neuron, IDevice
    {
        private static DeviceView _view = new("m1", new Hardware(0, 0, [Accelerator.Cpu]), [], [], []);
        public static List<ModelId> Installs { get; } = [];
        public static void Reset(string machineId, DeviceView view) { _view = view with { MachineId = machineId }; Installs.Clear(); }
        public Task<DeviceView> Read() => Task.FromResult(_view);
        public Task Use(ModelRole role, ModelId model) => Task.CompletedTask;
        public Task Install(ModelId model) { Installs.Add(model); return Task.CompletedTask; }
        public Task Cancel(ModelId model) => Task.CompletedTask;
        public Task Remove(ModelId model) => Task.CompletedTask;
    }
}

[DigitalBrain.Neurons.Neuron("mcp"), DigitalBrain.Neurons.StatelessNeuron]
internal sealed class RecordingMcpServerNeuron : DigitalBrain.Neurons.Neuron, IntoChat.OS.Modules.Mcp.IMcpToolConnection
{
    public static IntoChat.OS.Modules.Mcp.McpConnectionConfig? LastConnectedConfig { get; private set; }
    public static string? LastConnectedKey { get; private set; }
    public static string? LastDisconnectedKey { get; private set; }
    public static void Reset() { LastConnectedConfig = null; LastConnectedKey = null; LastDisconnectedKey = null; }
    public async Task<IntoChat.OS.Modules.Mcp.McpServerState> ConnectServer(IntoChat.OS.Modules.Mcp.McpConnectionConfig config, CancellationToken ct = default)
    {
        LastConnectedConfig = config;
        LastConnectedKey = Id.Key;
        var name = Id.Key.Split('/').Last();
        var catalog = Context.Get<IConnectionCatalog>(IConnectionCatalog.Id(Id.Brain.Value));
        await catalog.Subscribed();
        await Publish(new ConnectionConnected("mcp", name, "bearer-token", config.Url, DateTimeOffset.UtcNow));
        await Publish(new ConnectionDescribed("mcp", name, config.Title ?? name, config.Url, 1));
        return new IntoChat.OS.Modules.Mcp.McpServerState(config.Title ?? "", config.Url, true, [new IntoChat.OS.Modules.Tools.ToolDescriptor("search", "Search", "Search docs", "{}", true)], null, DateTimeOffset.UtcNow);
    }
    public Task<IntoChat.OS.Modules.Mcp.McpServerState> Configure(IntoChat.OS.Modules.Mcp.McpConnectionConfig config, CancellationToken ct = default) => ConnectServer(config, ct);
    public Task DisconnectServer(CancellationToken ct = default) { LastDisconnectedKey = Id.Key; return Task.CompletedTask; }
    public Task<IntoChat.OS.Modules.Mcp.McpServerState> ReadState(CancellationToken ct = default) => Task.FromResult(LastConnectedConfig is { } c && LastDisconnectedKey != Id.Key ? new IntoChat.OS.Modules.Mcp.McpServerState(c.Title ?? "", c.Url, true, [new IntoChat.OS.Modules.Tools.ToolDescriptor("search", "Search", "Search docs", "{}", true)], null, DateTimeOffset.UtcNow) : new IntoChat.OS.Modules.Mcp.McpServerState("", "", false, [], null, null));
    public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>(["search"]);
    public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(JsonDocument.Parse("{}").RootElement.Clone());
    public Task<IReadOnlyList<IntoChat.OS.Modules.Tools.ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IntoChat.OS.Modules.Tools.ToolDescriptor>>([]);
    public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);
    public Task<IntoChat.OS.Modules.Tools.ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new IntoChat.OS.Modules.Tools.ToolSet("", []));
    public Task<IntoChat.OS.Modules.Tools.ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => Task.FromResult(new IntoChat.OS.Modules.Tools.ToolResult(false, "", []));
}

// A linked credential vault for the Settings vault page: it answers with one item and its own provider identity.
internal sealed class FakeCredentialVault(CredentialVaultProvider provider, IReadOnlyList<VaultItemSummary> items) : ICredentialVault
{
    public CredentialVaultProvider Provider => provider;

    public ValueTask<string?> ResolveAsync(VaultSecretRef reference, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<string?>(null);

    public ValueTask<IReadOnlyList<VaultItemSummary>> ListItemsAsync(string? vaultName = null, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(items);
}

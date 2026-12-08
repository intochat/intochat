using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Components;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.UI;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using DigitalBrain.Capabilities.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

[CollectionDefinition(nameof(SettingsDecompositionFacts), DisableParallelization = true)]
public sealed class SettingsDecompositionCollection;

[Collection(nameof(SettingsDecompositionFacts))]
public sealed class SettingsDecompositionFacts
{
    private static readonly Type[] AllSettingsScreens =
    [
        typeof(SettingsApp),
    ];

    [Fact]
    public void Wave1A_SettingsAppAndAllFiveBoundedSubScreensEnforceSlotBudgetZeroMutableFieldsAndRetiredGodTypes()
    {
        // 1. SettingsHostServices, SettingsApp.Snapshot, and separate child sub-screen grains are completely retired.
        var appsAssembly = typeof(SettingsApp).Assembly;
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.SettingsHostServices"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.GeneralAppearanceSettings"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.DevicesSettings"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.ConnectionsSettings"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.ModelsBillingSettings"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.WorkspacePrivacySettings"));
        Assert.Null(appsAssembly.GetType("IntoChat.OS.Apps.Settings.AppsSettings"));
        Assert.Null(typeof(SettingsApp).GetMethod("RefreshSectionProjectionAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));

        // 2. SettingsApp and each bounded sub-screen have zero mutable cached domain fields.
        foreach (var screenType in AllSettingsScreens)
        {
            var mutableFields = screenType
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => !f.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) && !f.IsInitOnly)
                .ToArray();
            Assert.True(mutableFields.Length == 0, $"{screenType.Name} has mutable instance fields: {string.Join(", ", mutableFields.Select(f => f.Name))}");
        }

        // 3. SettingsAppState is pure UI navigation state with ZERO denormalized domain shadow arrays.
        string[] retiredShadowProps =
        [
            "McpServers", "ActiveConnections", "AvailableConnectors", "EnrolledDevices",
            "Roles", "Providers", "Device", "TeamRoster", "PendingApprovals",
            "SecretStatuses", "ComputeSpendUsd", "ComputeBudgetUsd", "MonthlyBudgetMicros",
            "Variables", "DeployedUnits",
        ];
        foreach (var retired in retiredShadowProps)
        {
            Assert.Null(typeof(SettingsAppState).GetProperty(retired));
        }
    }

    [Fact]
    public async Task LazySectionProjection_DoesNotQueryInactiveDomainGrainsUntilNavigated()
    {
        CountingApprovalsNeuron.Reset();
        CountingBehaviorHostNeuron.Reset();
        CountingModelCatalogNeuron.Reset();
        CountingConnectionCatalogNeuron.Reset();
        CountingComputeNeuron.Reset();
        CountingDeviceLinkNeuron.Reset();

        var keys = new RecordingProviderKeyStatus();
        var services = new ServiceCollection()
            .AddSingleton<IBrainProviderKeyStatus>(keys)
            .BuildServiceProvider();

        try
        {
            var brain = new BrainId("local");
            using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", brain));
            await using var os = TestOS.Local(o => o.Services = services)
                .RegisterSettingsSubScreens()
                .Register<UserSettingsNeuron>()
                .Register<CountingApprovalsNeuron>()
                .Register<CountingBehaviorHostNeuron>()
                .Register<CountingModelCatalogNeuron>()
                .Register<CountingConnectionCatalogNeuron>()
                .Register<CountingComputeNeuron>()
                .Register<CountingDeviceLinkNeuron>();

            var settings = await os.Install<SettingsApp>();

            // 1. Opening on "general" only reads lightweight UserSettings shell state — ZERO inactive domain fan-out.
            await settings.Request("open", new SettingsOpen("general"));
            Assert.Equal("general", settings.App.State.Section);
            Assert.Equal(0, CountingApprovalsNeuron.PendingCalls);
            Assert.Equal(0, CountingBehaviorHostNeuron.ListCalls);
            Assert.Equal(0, CountingModelCatalogNeuron.ListCalls);
            Assert.Equal(0, CountingConnectionCatalogNeuron.ReadCalls);
            Assert.Equal(0, CountingComputeNeuron.ReadCalls);
            Assert.Equal(0, CountingDeviceLinkNeuron.StatusCalls);
            Assert.Equal(0, keys.Reads);

            // 2. Navigating to "notifications" queries ONLY Approvals.
            await settings.Request("navigate", new SettingsNavigate("notifications"));
            Assert.Equal(1, CountingApprovalsNeuron.PendingCalls);
            Assert.Equal(0, CountingBehaviorHostNeuron.ListCalls);
            Assert.Equal(0, CountingModelCatalogNeuron.ListCalls);
            Assert.Equal(0, CountingConnectionCatalogNeuron.ReadCalls);
            Assert.Equal(0, CountingComputeNeuron.ReadCalls);
            Assert.Equal(0, CountingDeviceLinkNeuron.StatusCalls);
            Assert.Equal(0, keys.Reads);

            // 3. Navigating to "apps" queries BehaviorHost.
            await settings.Request("navigate", new SettingsNavigate("apps"));
            Assert.Equal(1, CountingBehaviorHostNeuron.ListCalls);
            Assert.Equal(0, CountingModelCatalogNeuron.ListCalls);

            // 4. Navigating to "models" queries ModelCatalog.
            await settings.Request("navigate", new SettingsNavigate("models"));
            Assert.Equal(1, CountingModelCatalogNeuron.ListCalls);
            Assert.Equal(0, CountingConnectionCatalogNeuron.ReadCalls);

            // 5. Navigating to "connections" queries ConnectionCatalog.
            await settings.Request("navigate", new SettingsNavigate("connections"));
            Assert.Equal(1, CountingConnectionCatalogNeuron.ReadCalls);
            Assert.Equal(0, CountingComputeNeuron.ReadCalls);

            // 6. Navigating to "billing" queries Compute.
            await settings.Request("navigate", new SettingsNavigate("billing"));
            Assert.Equal(1, CountingComputeNeuron.ReadCalls);
            Assert.Equal(0, keys.Reads);

            // 7. Navigating to "keys" asks Identity for key status.
            await settings.Request("navigate", new SettingsNavigate("keys"));
            Assert.True(keys.Reads > 0);
            Assert.Equal(0, CountingDeviceLinkNeuron.StatusCalls);

            // 8. Navigating to "devices" (general/devices subpage) queries DeviceLink.
            await settings.Request("navigate", new SettingsNavigate("devices"));
            Assert.Equal("general", settings.App.State.Section);
            Assert.Equal("devices", settings.App.State.SubPage);
            Assert.Equal(1, CountingDeviceLinkNeuron.StatusCalls);
        }
        finally
        {
            CountingApprovalsNeuron.Reset();
            CountingBehaviorHostNeuron.Reset();
            CountingModelCatalogNeuron.Reset();
            CountingConnectionCatalogNeuron.Reset();
            CountingComputeNeuron.Reset();
            CountingDeviceLinkNeuron.Reset();
        }
    }

    [Fact]
    public void SettingsProviderProjection_MatchesBetweenCatalogAndFallbackWithSharedRuntimeFormatting()
    {
        var deviceView = new DeviceView(
            "machine-1",
            new Hardware(32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, [Accelerator.Cpu, Accelerator.Cuda]),
            [
                new RuntimeStatus(RuntimeId.Ollama, true, "0.9.1", new Uri("http://127.0.0.1:11434")),
                new RuntimeStatus(RuntimeId.FoundryLocal, false, null, null),
                new RuntimeStatus(RuntimeId.OpenAiCompat("lmstudio"), true, "0.3.5", new Uri("http://127.0.0.1:1234/v1")),
            ],
            [new DeviceModel(KnownModels.Qwen35, RuntimeId.Ollama, InstallState.Ready, Fit.Good)],
            []);

        var state = new ModelsBillingSettingsState
        {
            Device = deviceView,
            LocalOllamaEndpoint = "http://127.0.0.1:11434",
            Variables = [new UserVariableEntry("OPENAI_API_KEY", "vault://OPENAI_API_KEY")],
        };

        var fallbackRows = SettingsProviderProjection.DefaultProviders(state);
        var openAiCard = KnownModels.All.First(static c => c.Provider == AiProvider.OpenAI);
        var catalogRows = SettingsProviderProjection.BuildProviderRows(
            [openAiCard],
            new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase)
            {
                [openAiCard.Id.Value] = new ModelAvailability(openAiCard.Id, true, null),
            },
            deviceView,
            state.LocalOllamaEndpoint);

        Assert.Equal(fallbackRows.Length, catalogRows.Length);
        for (var i = 0; i < fallbackRows.Length; i++)
        {
            Assert.Equal(fallbackRows[i].Provider, catalogRows[i].Provider);
            Assert.Equal(fallbackRows[i].Label, catalogRows[i].Label);
            Assert.Equal(fallbackRows[i].Icon, catalogRows[i].Icon);
            Assert.Equal(fallbackRows[i].Status, catalogRows[i].Status);
        }

        Assert.Contains(fallbackRows, static r => r.Label == "Ollama" && r.Status.Contains("v0.9.1", StringComparison.Ordinal) && r.Status.Contains("1 installed", StringComparison.Ordinal));
        Assert.Contains(fallbackRows, static r => r.Label == "lmstudio" && r.Status.Contains("v0.3.5", StringComparison.Ordinal));
        Assert.Contains(fallbackRows, static r => r.Provider == AiProvider.OpenAI && r.Status == "Ready");
        Assert.Contains(fallbackRows, static r => r.Provider == AiProvider.Anthropic && r.Status == "Add a key in API keys");
        Assert.Equal("32 GB RAM · 16 GB VRAM · CUDA", SettingsProviderProjection.FormatHardwareLine(deviceView.Hardware));

        var defaultRoles = SettingsProviderProjection.DefaultRoles(state);
        Assert.Equal(Enum.GetValues<ModelRole>().Length, defaultRoles.Length);
        Assert.All(defaultRoles, static row => Assert.NotEmpty(row.Choices));
    }

    [Fact]
    public void BoundedSubScreens_RenderAllSectionsSubPagesAndModalSheetsCleanly()
    {
        // Shell mounts the right child sub-screen for every section and modal sheet.
        var shellState = new SettingsAppState().Navigate("danger", null, "confirm-delete");
        var shellWire = JsonSerializer.Serialize(AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(shellState), RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.Contains("\"key\":\"settings-shell\"", shellWire, StringComparison.Ordinal);
        Assert.Contains("Sheet \\u00B7 confirm-delete", shellWire, StringComparison.Ordinal);

        // Each bounded state slice renders its own sections cleanly inline inside SettingsApp.
        static Node PreviewSlice(SettingsAppState s) => AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(s);
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "profile", General = new GeneralAppearanceState(Section: "profile", DisplayName: "Ada Lovelace", Handle: "ada") }), "Account \\u0026 Profile");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "general", General = new GeneralAppearanceState(Section: "general") }), "Appearance \\u0026 Regional Preferences");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "desktop", General = new GeneralAppearanceState(Section: "desktop") }), "Desktop canvas tone");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "general", SubPage = "devices", Devices = new DevicesSettingsState() }), "Connect this PC to IntoChat Cloud");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "models", Models = new ModelsBillingSettingsState(Section: "models") }), "Connected Client Compute");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "models", SubPage = "local-server", Models = new ModelsBillingSettingsState(Section: "models", SubPage: "local-server") }), "Ollama Local Server");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "models", SubPage = "web-tools", Models = new ModelsBillingSettingsState(Section: "models", SubPage: "web-tools") }), "Web search");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "keys", Models = new ModelsBillingSettingsState(Section: "keys") }), "Vault \\u0026 API keys");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "billing", Models = new ModelsBillingSettingsState(Section: "billing") }), "billing-cap-50");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "connections", Connections = new ConnectionsSettingsState(Section: "connections") }), "Active Connections");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "connections", SubPage = "github", Connections = new ConnectionsSettingsState(Section: "connections", SubPage: "github") }), "ConnectionPage");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "files", Connections = new ConnectionsSettingsState(Section: "files") }), "Mounted file roots");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "variables", Workspace = new WorkspacePrivacySettingsState(Section: "variables") }), "Variables and secrets");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "apps", Apps = new AppsSettingsState(Apps: [new AppTile("muncly", "Muncly CRM", "muncly", "Business", null, AppLaunch.Maximized, "compiled")]) }), "apps:page-muncly");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "apps", SubPage = "memory", Apps = new AppsSettingsState(SubPage: "memory") }), "apps-memory");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "team", Workspace = new WorkspacePrivacySettingsState(Section: "team") }), "team:invite");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "team", SubPage = "owner", Workspace = new WorkspacePrivacySettingsState(Section: "team", SubPage: "owner") }), "PersonPage");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "notifications", Workspace = new WorkspacePrivacySettingsState(Section: "notifications") }), "No pending approvals");
        AssertContainsMarker(PreviewSlice(new SettingsAppState { Section = "keyboard", Workspace = new WorkspacePrivacySettingsState(Section: "keyboard") }), "Keyboard shortcuts");

        static void AssertContainsMarker(Node node, string marker)
        {
            var wire = JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)));
            Assert.Contains(marker, wire, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BoundedSubScreens_ResolveFocusedOptionalCollaboratorsFromDiAndSupportParameterlessCtor()
    {
        var vault = new ReferenceSecretVaultPort();
        var secretBinder = new StubConnectionSecretBinder();
        var tempPath = Path.Combine(Path.GetTempPath(), $"intochat-w1a-machine-{Guid.NewGuid():N}");
        var machine = new MachineId(Path.Combine(tempPath, "machine-id"));
        var sp = new ServiceCollection()
            .AddSingleton<ISecretVaultPort>(vault)
            .AddSingleton<IntoChat.OS.Modules.Identity.Contracts.Connections.IConnectionSecretBinder>(secretBinder)
            .AddSingleton(machine)
            .BuildServiceProvider();

        try
        {
            var settingsFromDi = ActivatorUtilities.CreateInstance<SettingsApp>(sp);
            Assert.NotNull(settingsFromDi);

            foreach (var screenType in AllSettingsScreens)
            {
                Assert.NotNull(Activator.CreateInstance(screenType));
            }
        }
        finally
        {
            if (Directory.Exists(tempPath)) { Directory.Delete(tempPath, recursive: true); }
        }
    }

    private sealed class StubConnectionSecretBinder : IntoChat.OS.Modules.Identity.Contracts.Connections.IConnectionSecretBinder
    {
        public Task<DigitalBrain.Capabilities.Connections.ConnectionView> BindAsync(
            BrainId brain, string connectorId, string connectionKey, string authMethodId, string secretRef,
            Func<string, string>? formatValue = null, bool probe = true, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<DigitalBrain.Capabilities.Connections.ConnectionView> BindGrantAsync(
            BrainId brain, string connectorId, string connectionKey, string authMethodId, string secretRef,
            string? target, string? scopes = null, Func<string, string>? formatValue = null, bool probe = true,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    [Neuron("approvals"), StatelessNeuron]
    private sealed class CountingApprovalsNeuron : Neuron, IApprovals
    {
        public static int PendingCalls { get; private set; }
        public static void Reset() => PendingCalls = 0;
        public Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default) { PendingCalls++; return Task.FromResult<IReadOnlyList<Approval>>([]); }
    }

    [Neuron("behavior.host"), StatelessNeuron]
    private sealed class CountingBehaviorHostNeuron : Neuron, IBehaviorHost
    {
        public static int ListCalls { get; private set; }
        public static void Reset() => ListCalls = 0;
        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, "", [], [], [], true, []));
        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> Unmount(string scriptId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default) { ListCalls++; return Task.FromResult<BehaviorScriptManifest[]>([]); }
    }

    [Neuron("ai.models"), StatelessNeuron]
    private sealed class CountingModelCatalogNeuron : Neuron, IModelCatalog
    {
        public static int ListCalls { get; private set; }
        public static void Reset() => ListCalls = 0;
        public Task<ModelCard[]> List(Abilities need = Abilities.None) { ListCalls++; return Task.FromResult(KnownModels.All.ToArray()); }
        public Task<ModelId> Pick(ModelRole role, ModelId? turn = null) => Task.FromResult(turn ?? KnownModels.Defaults.Device[ModelRole.Chat]);
        public Task SetRole(ModelRole role, ModelId model) => Task.CompletedTask;
        public Task<RoleMap> Roles() => Task.FromResult(KnownModels.Defaults);
        public Task<ModelAvailability[]> Availability() => Task.FromResult<ModelAvailability[]>([]);
        public Task SaveProviderCredential(string provider, string credentialValue) => Task.CompletedTask;
    }

    [Neuron(IConnectionCatalog.TypeName), StatelessNeuron]
    private sealed class CountingConnectionCatalogNeuron : Neuron, IConnectionCatalog
    {
        public static int ReadCalls { get; private set; }
        public static void Reset() => ReadCalls = 0;
        public Task Subscribed() => Task.CompletedTask;
        public Task<ConnectionCatalog> Read() { ReadCalls++; return Task.FromResult(new ConnectionCatalog { Rows = [], Revision = 1 }); }
    }

    [Neuron("ui.compute"), StatelessNeuron]
    private sealed class CountingComputeNeuron : Neuron, ICompute
    {
        public static int ReadCalls { get; private set; }
        public static void Reset() => ReadCalls = 0;
        public Task<ComputeState> Read() { ReadCalls++; return Task.FromResult(new ComputeState(0, DateTimeOffset.UtcNow, [], ComputeState.DefaultMonthlyBudgetMicros)); }
        public Task<ComputeState> Record(string key, long micros) => Task.FromResult(new ComputeState(micros, DateTimeOffset.UtcNow, [], ComputeState.DefaultMonthlyBudgetMicros));
        public Task<ComputeState> SetBudget(long monthlyBudgetMicros) => Task.FromResult(new ComputeState(0, DateTimeOffset.UtcNow, [], monthlyBudgetMicros));
    }

    [Neuron("devices.link"), StatelessNeuron]
    private sealed class CountingDeviceLinkNeuron : Neuron, IDeviceLink
    {
        public static int StatusCalls { get; private set; }
        public static void Reset() => StatusCalls = 0;
        public Task<LinkStatus> Join(Uri server, Code code) => Task.FromResult(new LinkStatus(LinkState.Connected, server, "pc", null, AllowClientCodeSandbox: true));
        public Task<LinkStatus> Status() { StatusCalls++; return Task.FromResult(new LinkStatus(LinkState.NotJoined, null, "", null, AllowClientCodeSandbox: true)); }
        public Task<LinkStatus> SetAllowClientCodeSandbox(bool allow) => Task.FromResult(new LinkStatus(LinkState.NotJoined, null, "", null, AllowClientCodeSandbox: allow));
        public Task Leave() => Task.CompletedTask;
    }
}

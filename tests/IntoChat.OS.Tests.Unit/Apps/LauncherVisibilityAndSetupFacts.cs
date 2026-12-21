using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.Aspire.Screens;
using IntoChat.Muncly.Screens;
using IntoChat.OS.Apps.Codebase;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Linear.Screens;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps;

public sealed class LauncherVisibilityAndSetupFacts
{
    private static readonly BrainId OwnerBrain = new("launcher-owner");

    [Fact]
    public void AppAvailability_EvaluatesNeuronTypesAndContracts_AndDetectsMissingDependencies()
    {
        Assert.IsType<AppAvailability.Ready>(AppAvailability.Evaluate(typeof(DependentProbeScreen), null, null));
        Assert.IsType<AppAvailability.Ready>(AppAvailability.Evaluate(
            typeof(DependentProbeScreen),
            isNeuronTypeHosted: static _ => true,
            isContractHosted: static _ => true));

        var missingSelf = Assert.IsType<AppAvailability.NeedsProvisioning>(AppAvailability.Evaluate(
            typeof(DependentProbeScreen),
            isNeuronTypeHosted: static n => !string.Equals(n, "app.dependent-probe", StringComparison.Ordinal),
            isContractHosted: static _ => true));
        Assert.Contains("app.dependent-probe", missingSelf.MissingNeuronTypes);

        var missingContract = Assert.IsType<AppAvailability.NeedsProvisioning>(AppAvailability.Evaluate(
            typeof(DependentProbeScreen),
            isNeuronTypeHosted: static n => string.Equals(n, "app.dependent-probe", StringComparison.Ordinal),
            isContractHosted: static c => c != typeof(IProbeDependency)));
        Assert.Contains("probe.dependency", missingContract.MissingNeuronTypes);

        // isNeuronTypeHosted=false for interface dependency (when isContractHosted is null)
        var missingInterfaceNeuron = Assert.IsType<AppAvailability.NeedsProvisioning>(AppAvailability.Evaluate(
            typeof(DependentProbeScreen),
            isNeuronTypeHosted: static n => !string.Equals(n, "probe.dependency", StringComparison.Ordinal),
            isContractHosted: null));
        Assert.Contains("probe.dependency", missingInterfaceNeuron.MissingNeuronTypes);

        // isNeuronTypeHosted=false for concrete Neuron dependency
        var missingConcreteNeuron = Assert.IsType<AppAvailability.NeedsProvisioning>(AppAvailability.Evaluate(
            typeof(ConcreteDependentProbeScreen),
            isNeuronTypeHosted: static n => !string.Equals(n, "probe.concrete-dep", StringComparison.Ordinal),
            isContractHosted: static _ => true));
        Assert.Contains("probe.concrete-dep", missingConcreteNeuron.MissingNeuronTypes);

        // isContractHosted=false for interface dependency without [DefaultNeuronType]
        var missingBareContract = Assert.IsType<AppAvailability.NeedsProvisioning>(AppAvailability.Evaluate(
            typeof(BareContractProbeScreen),
            isNeuronTypeHosted: static _ => true,
            isContractHosted: static c => c != typeof(IBareProbeContract)));
        Assert.Contains(typeof(IBareProbeContract).FullName!, missingBareContract.MissingNeuronTypes);
    }

    [Fact]
    public async Task InstalledAppsNeuron_ExcludesCompiledAppWhenDependencyNeuronOrContractIsNotHosted_AndEnforcesDevDashboardVisibility()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", OwnerBrain));
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.OS.Apps.Data.DataStudioApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.SystemLifecycle.Screens.OsInstallerApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(AppsModule).Assembly.ManifestModule.ModuleHandle);
        CompiledAppBundles.Register(typeof(DependentProbeScreen), static () => DependentProbeScreen.Bundle);
        CompiledAppBundles.Register(typeof(ConcreteDependentProbeScreen), static () => ConcreteDependentProbeScreen.Bundle);
        CompiledAppBundles.Register(typeof(BareContractProbeScreen), static () => BareContractProbeScreen.Bundle);

        // When a dependency contract is unhosted, dependent compiled apps (DependentProbeScreen, BareContractProbeScreen) are excluded.
        var unhostedDepCatalog = new FeatureCatalog(
            [typeof(AppsModule).Assembly, typeof(SettingsApp).Assembly, typeof(LauncherVisibilityAndSetupFacts).Assembly],
            isNeuronTypeHosted: static _ => true,
            isContractHosted: static c => c != typeof(IProbeDependency) && c != typeof(IBareProbeContract));
        var unhostedServices = new ServiceCollection()
            .AddSingleton(unhostedDepCatalog)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = unhostedServices))
        {
            os.Register<InstalledAppsNeuron>();
            var tiles = await os.Get<IInstalledApps>(new NeuronId(OwnerBrain, "apps.installed", IInstalledApps.DefaultKey)).List();

            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "dependent-probe", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "bare-contract-probe", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tiles, static t => string.Equals(t.Id, "concrete-dependent-probe", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tiles, static t => string.Equals(t.Id, "settings", StringComparison.OrdinalIgnoreCase));
        }

        // When a dependency neuron type is unhosted (and isContractHosted is null), dependent compiled apps are excluded.
        var unhostedNeuronCatalog = new FeatureCatalog(
            [typeof(AppsModule).Assembly, typeof(SettingsApp).Assembly, typeof(LauncherVisibilityAndSetupFacts).Assembly],
            isNeuronTypeHosted: static n => !string.Equals(n, "probe.dependency", StringComparison.Ordinal)
                && !string.Equals(n, "probe.concrete-dep", StringComparison.Ordinal),
            isContractHosted: null);
        var unhostedNeuronServices = new ServiceCollection()
            .AddSingleton(unhostedNeuronCatalog)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = unhostedNeuronServices))
        {
            os.Register<InstalledAppsNeuron>();
            var tiles = await os.Get<IInstalledApps>(new NeuronId(OwnerBrain, "apps.installed", IInstalledApps.DefaultKey)).List();

            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "dependent-probe", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "concrete-dependent-probe", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tiles, static t => string.Equals(t.Id, "bare-contract-probe", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tiles, static t => string.Equals(t.Id, "settings", StringComparison.OrdinalIgnoreCase));
        }

        // Local dashboard visibility gates orleans & devui when explicitly disabled in configuration.
        var disabledDashConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Topology"] = "local",
                ["OrleansDashboard:Enabled"] = "false",
                ["IntoChatOS:DevUI:Enabled"] = "false",
            })
            .Build();
        var localPolicy = new AppVisibilityPolicy(disabledDashConfig);
        Assert.False(localPolicy.Visible("orleans", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));
        Assert.False(localPolicy.Visible("devui", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));
        Assert.True(localPolicy.Visible("aspire", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));

        // Cloud topology with DeveloperMode=true hides unconfigured aspire/devui/orleans unless explicitly backed.
        var cloudPolicy = new AppVisibilityPolicy(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Topology"] = "cloud",
                [AppVisibilityPolicy.DeveloperModeKey] = "true",
            })
            .Build());
        Assert.False(cloudPolicy.Visible("aspire", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));
        Assert.False(cloudPolicy.Visible("devui", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));
        Assert.False(cloudPolicy.Visible("orleans", AppVisibilityPolicy.DeveloperCategory, null, OwnerBrain.Value));
    }

    [Fact]
    public async Task InstalledAppsNeuron_HidesInstallerOnDesktop_UnlessExplicitlyEnabled_AndDoesNotBypassAvailability()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", OwnerBrain));
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.OS.Apps.Data.DataStudioApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.SystemLifecycle.Screens.OsInstallerApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(AppsModule).Assembly.ManifestModule.ModuleHandle);

        // 1. Default desktop hides app.installer and excludes NeedsProvisioning apps via FeatureCatalog.Availability.
        var defaultCatalog = new FeatureCatalog(
            [
                typeof(AppsModule).Assembly,
                typeof(SettingsApp).Assembly,
                typeof(IntoChat.OS.Apps.Data.DataStudioApp).Assembly,
                typeof(IntoChat.SystemLifecycle.Screens.OsInstallerApp).Assembly,
            ],
            isNeuronTypeHosted: static n => !string.Equals(n, "app.data", StringComparison.Ordinal));
        var defaultServices = new ServiceCollection()
            .AddSingleton(defaultCatalog)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = defaultServices))
        {
            os.Register<InstalledAppsNeuron>();
            var tiles = await os.Get<IInstalledApps>(new NeuronId(OwnerBrain, "apps.installed", IInstalledApps.DefaultKey)).List();

            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "installer", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "data", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(tiles, static t => string.Equals(t.Id, "dependent-probe", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tiles, static t => string.Equals(t.Id, "settings", StringComparison.OrdinalIgnoreCase));
        }

        // 2. Explicit INTOCHAT_ENABLE_INSTALLER=1 surfaces app.installer in the launcher.
        var installerConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["INTOCHAT_ENABLE_INSTALLER"] = "1",
            })
            .Build();
        var installerServices = new ServiceCollection()
            .AddSingleton(new FeatureCatalog(
            [
                typeof(AppsModule).Assembly,
                typeof(SettingsApp).Assembly,
                typeof(IntoChat.OS.Apps.Data.DataStudioApp).Assembly,
                typeof(IntoChat.SystemLifecycle.Screens.OsInstallerApp).Assembly,
            ]))
            .AddSingleton<IConfiguration>(installerConfig)
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o => o.Services = installerServices))
        {
            os.Register<InstalledAppsNeuron>();
            var tiles = await os.Get<IInstalledApps>(new NeuronId(OwnerBrain, "apps.installed", IInstalledApps.DefaultKey)).List();

            Assert.Contains(tiles, static t => string.Equals(t.Id, "installer", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task AspireAndDevUiAndPlugins_RenderCleanSetupOrDisabledCardsWhenUnconfiguredOrDisabled()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", OwnerBrain));

        // 1. Unconfigured AspireApp renders Setup + Kernel Observatory card instead of an unconfigured WebBrowser iframe.
        await using (var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain))
        {
            os.Register<AspireApp>();
            var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.aspire", "default"));
            var view = await screen.Open();
            Assert.NotNull(view);
            var json = view!.View.GetRawText();
            Assert.Contains("Connect .NET Aspire Dashboard", json, StringComparison.Ordinal);
            Assert.Contains("Sovereign Kernel Observatory", json, StringComparison.Ordinal);
            Assert.Contains("aspire:url-input", json, StringComparison.Ordinal);
            Assert.Contains("aspire:connect-submit", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"webBrowser\"", json, StringComparison.Ordinal);
        }

        // 2. DevUiApp with IntoChatOS:DevUI:Enabled=false renders a clean self-contained disabled surface card for /devui/.
        var devUiDisabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Topology"] = "local",
                ["IntoChatOS:DevUI:Enabled"] = "false",
                ["OrleansDashboard:Enabled"] = "true",
            })
            .Build();
        var devUiServices = new ServiceCollection()
            .AddSingleton<IConfiguration>(devUiDisabledConfig)
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = devUiServices;
        }))
        {
            os.Register<DevUiApp>();
            var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.devui", "default"));
            var disabledView = await screen.Open();
            Assert.NotNull(disabledView);
            var disabledJson = disabledView!.View.GetRawText();
            Assert.Contains("is disabled", disabledJson, StringComparison.Ordinal);
            Assert.Contains("devui:switch-enabled-section", disabledJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"kind\":\"webBrowser\"", disabledJson, StringComparison.Ordinal);

            await screen.Click("devui:section:overview");
            await os.Idle();
            var orleansView = await screen.Open();
            Assert.Contains("\"kind\":\"webBrowser\"", orleansView!.View.GetRawText(), StringComparison.Ordinal);
        }

        // 3. LinearApp and MunclyApp render clean connect cards when unconfigured.
        await using (var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain))
        {
            os.Register(typeof(UiModule).Assembly);
            os.Register<FormNeuron>();
            os.Register<LinearApp>();
            os.Register<MunclyApp>();

            var linearView = await os.Get<IScreen>(new NeuronId(OwnerBrain, "app.linear", "default")).Open();
            Assert.Contains("Connect Linear", linearView!.View.GetRawText(), StringComparison.Ordinal);

            var munclyView = await os.Get<IScreen>(new NeuronId(OwnerBrain, "app.muncly", "default")).Open();
            Assert.Contains("Connect Muncly CRM", munclyView!.View.GetRawText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CodebaseSessionScreen_ExposesOneClickWorkspaceOpenWhenUnbound_AndOpensRepo()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", OwnerBrain));

        var tempDir = Directory.CreateTempSubdirectory("intochat-launcher-repo-");
        try
        {
            File.WriteAllText(Path.Combine(tempDir.FullName, "Program.cs"), "Console.WriteLine(\"ok\");");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IntoChatOS:Repositories:os"] = tempDir.FullName,
                })
                .Build();
            var services = new ServiceCollection()
                .AddSingleton<IConfiguration>(config)
                .BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = OwnerBrain;
                o.Services = services;
            });
            os.Register(typeof(UiModule).Assembly);
            os.Register<CodebaseSessionNeuron>();
            os.Register<CodebaseSessionViewNeuron>();
            os.Register<CodebaseSessionScreen>();
            os.Register<WorkNeuron>();
            os.Register<TreeNeuron>().Register<DiffNeuron>().Register<KanbanNeuron>().Register<SearchBoxNeuron>();

            var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.codebase", "default"));
            var unbound = await screen.Open();
            Assert.NotNull(unbound);

            var unboundJson = JsonSerializer.Serialize(unbound);
            Assert.Contains("Open Current Workspace", unboundJson, StringComparison.Ordinal);
            Assert.Contains("codebase:open-workspace", unboundJson, StringComparison.Ordinal);
            Assert.Contains("codebase:repo-input", unboundJson, StringComparison.Ordinal);

            await screen.Dispatch(new Command(
                ".",
                "codebase.open",
                RuntimeProtocol.SerializeToElement(new CodebaseOpen(), typeof(CodebaseOpen))));
            await os.Idle();

            var info = await os.Get<ICodebaseSession>(ICodebaseSession.Key(OwnerBrain)).State(TestContext.Current.CancellationToken);
            Assert.Equal(Path.GetFullPath(tempDir.FullName), info.Repository);

            var opened = await screen.Read();
            Assert.DoesNotContain("codebase:open-workspace", JsonSerializer.Serialize(opened), StringComparison.Ordinal);
        }
        finally
        {
            try { tempDir.Delete(recursive: true); }
            catch (IOException) { }
        }
    }

    [DefaultNeuronType("probe.dependency")]
    private interface IProbeDependency;

    private interface IBareProbeContract;

    private sealed record ProbeSignal : Signal;

    [Neuron("probe.concrete-dep")]
    private sealed class ProbeConcreteDependencyNeuron : Neuron;

    [Neuron("app.dependent-probe")]
    [Screen("app.dependent-probe", Title = "Dependent Probe", Category = "Workspace")]
    [Reacts(typeof(IProbeDependency), typeof(ProbeSignal))]
    private sealed class DependentProbeScreen : AggregateScreen<ProbeState>
    {
        public static AppBundle Bundle => new(
            "dependent-probe",
            "1.0.0",
            new AppManifest("Dependent Probe", "Probe", [], [], [], Category: "Workspace"),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));

        protected override Node Render(ProbeState state) => Kit.Text("probe").ToNode();
    }

    [Neuron("app.concrete-dependent-probe")]
    [Screen("app.concrete-dependent-probe", Title = "Concrete Dependent Probe", Category = "Workspace")]
    [Reacts(typeof(ProbeConcreteDependencyNeuron), typeof(ProbeSignal))]
    private sealed class ConcreteDependentProbeScreen : AggregateScreen<ProbeState>
    {
        public static AppBundle Bundle => new(
            "concrete-dependent-probe",
            "1.0.0",
            new AppManifest("Concrete Dependent Probe", "Probe", [], [], [], Category: "Workspace"),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));

        protected override Node Render(ProbeState state) => Kit.Text("probe").ToNode();
    }

    [Neuron("app.bare-contract-probe")]
    [Screen("app.bare-contract-probe", Title = "Bare Contract Probe", Category = "Workspace")]
    [Reacts(typeof(IBareProbeContract), typeof(ProbeSignal))]
    private sealed class BareContractProbeScreen : AggregateScreen<ProbeState>
    {
        public static AppBundle Bundle => new(
            "bare-contract-probe",
            "1.0.0",
            new AppManifest("Bare Contract Probe", "Probe", [], [], [], Category: "Workspace"),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));

        protected override Node Render(ProbeState state) => Kit.Text("probe").ToNode();
    }

    private sealed record ProbeState;
}

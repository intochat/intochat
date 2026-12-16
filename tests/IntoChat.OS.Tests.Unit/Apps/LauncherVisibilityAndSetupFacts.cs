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
    }

    [Fact]
    public async Task InstalledAppsNeuron_HidesInstallerOnDesktop_UnlessExplicitlyEnabled_AndDoesNotBypassAvailability()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", OwnerBrain));
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(AppsModule).Assembly.ManifestModule.ModuleHandle);

        // 1. Default desktop hides app.installer and excludes NeedsProvisioning apps via FeatureCatalog.Availability.
        var defaultCatalog = new FeatureCatalog(
            [typeof(AppsModule).Assembly],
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
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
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

    private sealed record ProbeSignal : Signal;

    [Neuron("app.dependent-probe")]
    [Screen("app.dependent-probe", Title = "Dependent Probe", Category = "Workspace")]
    [Reacts(typeof(IProbeDependency), typeof(ProbeSignal))]
    private sealed class DependentProbeScreen : AggregateScreen<ProbeState>
    {
        protected override Node Render(ProbeState state) => Kit.Text("probe").ToNode();
    }

    private sealed record ProbeState;
}

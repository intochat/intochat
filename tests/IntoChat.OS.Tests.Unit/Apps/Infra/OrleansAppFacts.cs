using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps;
using IntoChat.OS.Apps.DevUI;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.UI;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Infra;

// Unified DevUI Operator Console (app.devui) consolidating /devui/ Runtime Console and /orleans Grain Dashboard.
public sealed class OrleansAppFacts
{
    private static readonly BrainId TestBrain = new("infra-test");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IDisposable EnterPerson()
        => IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", TestBrain));

    [Fact]
    public void DevUiApp_HasZeroMutableInstanceFields_And_RegisteredInNativeCatalog()
    {
        var devUiFields = typeof(DevUiApp)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(static f => !f.IsDefined(typeof(CompilerGeneratedAttribute), false))
            .ToArray();
        Assert.Empty(devUiFields);

        var manifest = DigitalBrain.Components.ComponentManifests.All.Single(m => m.Id.Value == "app.devui");
        Assert.Equal("Developer", manifest.Face?.Category);
    }

    [Fact]
    public void DevUiAppState_AggregateExplorer_UnfoldsZeroViolations_FullBleedWebBrowser_AndRuleGuards()
    {
        var graph = AggregateExplorer<DevUiAppState>.ExploreScreen<DevUiApp>(maxStates: 64).EnsureHealthy();

        Assert.True(graph.IsHealthy, string.Join("\n", graph.Violations));
        Assert.Empty(graph.Violations);

        foreach (var section in DevUiAppState.SupportedSections)
        {
            Assert.Contains(graph.States, s => s.State.Section == section);
        }

        Assert.Contains(graph.States, s => s.State.Section == "grains" && s.State.GrainFilter == "AgentNeuron");
        Assert.Contains(graph.States, s => s.State.ReloadRevision == 1);
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_section", StringComparer.Ordinal));
        Assert.Contains(graph.RejectedTransitions, t => t.BrokenRules.Contains("invalid_grain_filter", StringComparer.Ordinal));

        var preview = AggregateExplorer<DevUiAppState>.PreviewNode<DevUiApp>(new DevUiAppState());
        var shell = Assert.IsType<AppShellNode>(preview);
        Assert.Equal("devui-shell", shell.Key);
        Assert.Null(shell.Sidebar);
        Assert.Null(shell.Inspector);

        var browser = Assert.IsType<WebBrowser>(shell.Body);
        Assert.Equal("devui-browser", browser.Key);
        Assert.Equal(920, browser.Height);
        Assert.Equal("/devui/", browser.Url);

        var wire = JsonSerializer.Serialize(preview, RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.DoesNotContain("\"mono\":true", wire, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DevUiApp_SupportsINavigatedToGrainDeepLinks_SectionSwitching_AndINavigatedFromGuards()
    {
        using var person = EnterPerson();
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestOS.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(DevUiApp).Assembly);

        var screen = os.Get<IScreen>(new NeuronId(TestBrain, "app.devui", "default"));
        var opened = await screen.Open();
        Assert.NotNull(opened);
        Assert.Contains("/devui/", opened!.View.GetRawText(), StringComparison.Ordinal);

        await screen.Click("devui:section:silos");
        await os.Idle();
        var silosView = await screen.Open();
        Assert.Contains("/orleans#/silos", silosView!.View.GetRawText(), StringComparison.Ordinal);

        var grainArgsJson = JsonSerializer.Serialize(
            new BrowserNavArgs(GrainFilter: "DigitalBrain.Neurons.AgentNeuron"),
            RuntimeProtocol.OptionsFor(typeof(BrowserNavArgs)));
        await screen.Request(new UiNavigateTo(
            ArgsJson: grainArgsJson,
            FromNeuron: "app.creator",
            Transition: ViewTransition.FadeThrough));
        await os.Idle();

        var grainView = await screen.Open();
        var grainWire = grainView!.View.GetRawText();
        Assert.Contains("/orleans#/grains/DigitalBrain.Neurons.AgentNeuron", grainWire, StringComparison.Ordinal);
        Assert.Contains("Grain: DigitalBrain.Neurons.AgentNeuron", grainWire, StringComparison.Ordinal);
        Assert.Contains("\"transition\":\"fade-through\"", grainWire, StringComparison.Ordinal);

        var badGrainJson = JsonSerializer.Serialize(
            new BrowserNavArgs(GrainFilter: "../bad?inject=1"),
            RuntimeProtocol.OptionsFor(typeof(BrowserNavArgs)));
        await screen.Request(new UiNavigateTo(ArgsJson: badGrainJson, FromNeuron: "app.creator"));
        await os.Idle();
        var badGrainWire = (await screen.Open())!.View.GetRawText();
        Assert.Contains("invalid_grain_filter", badGrainWire, StringComparison.Ordinal);
        Assert.Contains("/orleans#/grains/DigitalBrain.Neurons.AgentNeuron", badGrainWire, StringComparison.Ordinal);

        await screen.Click("devui:clear-filter");
        await os.Idle();
        var clearedWire = (await screen.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains", clearedWire, StringComparison.Ordinal);
        Assert.DoesNotContain("/orleans#/grains/DigitalBrain.Neurons.AgentNeuron", clearedWire, StringComparison.Ordinal);

        var installed = await os.Install<DevUiApp>();
        Assert.True(await installed.App.TryNavigateFromAsync(new NavigationDeparture("app.engineer"), Ct));
        await installed.App.NavigateToAsync(new BrowserNavArgs(Route: "/orleans#/reminders"), "app.engineer", ViewTransition.SharedAxisX, cancellationToken: Ct);
        Assert.Equal("reminders", installed.App.State.Section);
        Assert.Equal("/orleans#/reminders", installed.App.State.CurrentUrl);
    }

    [Fact]
    public async Task UiIntrospector_ExploresDevUiStateGraph_WithValidGraphvizDot()
    {
        using var person = EnterPerson();
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestOS.Local(o => o.Services = services);
        os.Register(typeof(UiModule).Assembly);
        os.Register<AgentContextNeuron>();
        os.Register<UiIntrospectorNeuron>();

        var introspector = os.Get<IUiIntrospector>(IUiIntrospector.NeuronIdOf(TestBrain));

        var graph = await introspector.ExploreStateGraph(typeof(DevUiAppState).FullName!, maxStates: 64);
        Assert.True(graph.IsHealthy);
        Assert.True(graph.States.Length >= 5);
        Assert.Contains(graph.Transitions, t => !t.Accepted && t.BrokenRules.Contains("invalid_section"));
        Assert.Contains(graph.Transitions, t => !t.Accepted && t.BrokenRules.Contains("invalid_grain_filter"));
        Assert.Contains("digraph DevUiAppState", graph.Dot, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CrossWindowOpenAppIntents_PlainInputsAndTypedQueryParameters_DeepLinkDevUi_AndEnforceDepartureRules()
    {
        using var person = EnterPerson();
        await using var services = TestUiStateGraphExplorer.Services();
        await using var os = TestOS.Local(o => o.Services = services);
        os.RegisterCatalog();
        os.Register(typeof(DevUiApp).Assembly);

        var devui = os.Get<IScreen>(new NeuronId(TestBrain, "app.devui", "default"));
        _ = await devui.Open();

        var plainIntent = AppSignals.OpenApp("orleans", "EngineerFlow");
        var plainQuery = ParseQuery(new Uri(plainIntent.Arg!).Query);
        await devui.Dispatch(new Command(
            ".",
            UiNavigateTo.SignalAlias,
            RuntimeProtocol.SerializeToElement(
                new UiNavigateTo(
                    FromNeuron: "infra-test/apps/engineer",
                    Transition: ViewTransition.FadeThrough,
                    Input: plainQuery["input"]),
                typeof(UiNavigateTo))));
        await os.Idle();
        var wire = (await devui.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains/EngineerFlow", wire, StringComparison.Ordinal);
        Assert.Contains("Grain: EngineerFlow", wire, StringComparison.Ordinal);

        var typedIntent = AppSignals.OpenApp(
            "devui",
            new BrowserNavArgs(GrainFilter: "AgentNeuron"),
            transition: ViewTransition.SharedAxisZ,
            fromNeuron: "app.creator");
        var typedQuery = ParseQuery(new Uri(typedIntent.Arg!).Query);
        await devui.Dispatch(new Command(
            ".",
            UiNavigateTo.SignalAlias,
            RuntimeProtocol.SerializeToElement(
                new UiNavigateTo(
                    ArgsJson: typedQuery["args"],
                    FromNeuron: typedQuery["from"],
                    Transition: typedQuery["transition"]),
                typeof(UiNavigateTo))));
        await os.Idle();
        var typedWire = (await devui.Open())!.View.GetRawText();
        Assert.Contains("/orleans#/grains/AgentNeuron", typedWire, StringComparison.Ordinal);
        Assert.Contains("\"transition\":\"shared-axis-z\"", typedWire, StringComparison.Ordinal);

        await devui.Request(new DevUiOpen(Input: "EngineerFlow"));
        await os.Idle();
        Assert.Contains("/orleans#/grains/EngineerFlow", (await devui.Open())!.View.GetRawText(), StringComparison.Ordinal);

        var pinned = new DevUiAppState().SetNavigationLock(true);
        Assert.True(pinned.CanDepartRule(new NavigationDeparture(ToNeuron: "infra-test/apps/engineer")).Broken);
        Assert.False(pinned.CanDepartRule(new NavigationDeparture(ToNeuron: "infra-test/apps/engineer", Force: true)).Broken);

        await devui.Dispatch(new Command(
            ".",
            UiNavigateFrom.SignalAlias,
            RuntimeProtocol.SerializeToElement(
                new UiNavigateFrom(ToNeuron: "infra-test/apps/engineer", Force: true),
                typeof(UiNavigateFrom))));
        await os.Idle();
        Assert.DoesNotContain("navigation_locked", (await devui.Open())!.View.GetRawText(), StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ParseQuery(string rawQuery)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in rawQuery.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                result[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
            }
        }

        return result;
    }
}

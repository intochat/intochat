using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Screens;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Apps.Friends;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Marketplace;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Apps.Usage;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Viewport;
using IntoChat.OS.Modules.Flutter.Workspace;
using Xunit;

namespace IntoChat.OS.Apps.Tests.Unit.Desktop;

public sealed class ShellAppsScreenBaselineFacts
{
    public static readonly IReadOnlyList<Type> AllShellApps =
    [
        typeof(IntoChat.Aspire.Screens.AspireApp),
        typeof(CreatorApp),
        typeof(CreativeStudioApp),
        typeof(DataStudioApp),
        typeof(IntoChat.OS.Apps.DevUI.DevUiApp),
        typeof(FriendsApp),
        typeof(GalleryApp),
        typeof(InoApp),
        typeof(MarkdrawApp),
        typeof(MarketplaceApp),
        typeof(IntoChat.OS.Apps.Orleans.OrleansApp),
        typeof(SettingsApp),
        typeof(TasksApp),
        typeof(UsageApp)
    ];

    private static IReadOnlyList<(string Alias, Type SignalType)> GetScreenSignals(Type screenType)
    {
        var list = new List<(string, Type)>();
        foreach (var method in screenType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (method.GetCustomAttribute<OnAttribute>(true) is null) { continue; }
            var parameters = method.GetParameters();
            if (parameters.Length == 1 && typeof(Signal).IsAssignableFrom(parameters[0].ParameterType))
            {
                var sigType = parameters[0].ParameterType;
                var alias = sigType.GetCustomAttribute<SignalAttribute>(false)?.Alias ?? sigType.Name;
                list.Add((alias, sigType));
            }
        }
        return list;
    }

    [Fact]
    public void All29ShellApps_DiscoveredAndMatchExpectedInventory()
    {
        // The shell apps assembly plus the components whose Screens left it (Aspire, Markdraw, CreativeStudio).
        var concreteScreens = typeof(SettingsApp).Assembly.GetTypes()
            .Concat(typeof(IntoChat.Aspire.Screens.AspireApp).Assembly.GetTypes())
            .Concat(typeof(MarkdrawApp).Assembly.GetTypes())
            .Concat(typeof(CreativeStudioApp).Assembly.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && IsScreenType(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(21, concreteScreens.Count);
        foreach (var expected in AllShellApps)
        {
            Assert.Contains(expected, concreteScreens);
        }
    }

    private static bool IsScreenType(Type type)
    {
        var curr = type.BaseType;
        while (curr != null)
        {
            if (curr.IsGenericType && curr.GetGenericTypeDefinition() == typeof(Screen<>))
            {
                return true;
            }
            curr = curr.BaseType;
        }
        return false;
    }

    [Fact]
    public void All29ShellApps_SignalRecords_CanDeserializeFromEmptyJsonWithoutThrowing()
    {
        var testedSignalsCount = 0;
        using var emptyDoc = JsonDocument.Parse("{}");
        var emptyBytes = "{}"u8.ToArray();

        foreach (var appType in AllShellApps)
        {
            var signals = GetScreenSignals(appType);
            Assert.NotEmpty(signals);

            foreach (var (alias, signalType) in signals)
            {
                testedSignalsCount++;
                var options = RuntimeProtocol.OptionsFor(signalType);

                // Deserialize from byte array
                var instance = JsonSerializer.Deserialize(emptyBytes, signalType, options);
                Assert.NotNull(instance);
                Assert.IsAssignableFrom<Signal>(instance);

                // Deserialize from empty JsonElement
                var fromElement = (Signal?)emptyDoc.RootElement.Deserialize(signalType, options);
                Assert.NotNull(fromElement);
            }
        }

        Assert.True(testedSignalsCount >= 50, $"Expected at least 50 signals tested across shell apps, but found {testedSignalsCount}.");
    }

    [Fact]
    public async Task All29ShellApps_TestOS_RequestEmptyJson_DoesNotThrowOrCrash()
    {
        using var person = Edge.AsPerson();
        using var emptyDoc = JsonDocument.Parse("{}");

        foreach (var appType in AllShellApps)
        {
            await using var os = TestOS.Local();
            os.Register<TestViewportNeuron>();
            os.Register<TestWorkspaceNeuron>();
            os.RegisterCatalog();
            os.Register(typeof(SettingsApp).Assembly);
            // The shell apps mount the control neurons of the UI module.
            os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
            os.Register(typeof(IntoChat.Aspire.Screens.AspireApp).Assembly);
            os.Register(typeof(MarkdrawApp).Assembly);
            os.Register(typeof(CreativeStudioApp).Assembly);

            var neuronType = appType.GetCustomAttribute<NeuronAttribute>()?.Type ?? appType.Name;
            var screenId = new NeuronId(new BrainId("local"), neuronType, "default");
            var screen = os.Get<IScreen>(screenId);

            var initialView = await screen.Read();
            Assert.NotNull(initialView);

            var signals = GetScreenSignals(appType);
            foreach (var (alias, _) in signals)
            {
                // Request operation with empty JSON {}
                var ex = await Record.ExceptionAsync(() => screen.Request(alias, emptyDoc.RootElement));
                Assert.Null(ex);

                await os.Idle();
                var postView = await screen.Read();
                Assert.NotNull(postView);
            }
        }
    }

    [Fact]
    public async Task ScreenBaseline_TasksApp_PassesAllCases()
    {
        using var person = Edge.AsPerson();
        var cases = ScreenBaseline.Cases(typeof(TasksApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(TasksApp).Assembly);
            // Tasks mounts the control neurons of the UI module.
            os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        });

        foreach (var testCase in cases)
        {
            await ScreenBaseline.RunAsync(testCase.Data);
        }
    }

    [Fact]
    public async Task ScreenBaseline_ArtCraftApps_PassesAllCases()
    {
        using var person = Edge.AsPerson();
        var cases = ScreenBaseline.Cases(typeof(CreativeStudioApp), os =>
        {
            os.RegisterCatalog();
            os.Register(typeof(CreativeStudioApp).Assembly);
        });

        foreach (var testCase in cases)
        {
            await ScreenBaseline.RunAsync(testCase.Data);
        }
    }
}

// In-process test doubles for shell baseline testing
[Neuron("viewport")]
public sealed class TestViewportNeuron : Neuron<TestViewportState>, IViewport
{
    public Task<ViewportState> Read() =>
        Task.FromResult(new ViewportState(Id.Key.ToString(), State.Revision, State.Target));

    public async Task Set(WorkspaceViewRef? target, long expectedRevision)
    {
        var next = State with { Revision = State.Revision + 1, Target = target };
        await Save(next, new ViewportChanged(Id.Key.ToString(), next.Revision));
    }
}

public sealed record TestViewportState(long Revision = 1, WorkspaceViewRef? Target = null)
{
    public TestViewportState() : this(1, null) { }
}

[Neuron("ui.workspace")]
public sealed class TestWorkspaceNeuron : Neuron<TestWorkspaceStorage>, IWorkspace
{
    public Task<WorkspaceState> Read() => Task.FromResult(new WorkspaceState(
        State.Revision,
        State.Path,
        State.Open)
    {
        OpenViews = State.OpenViews,
        FocusedViewId = State.FocusedViewId,
        Pins = State.Pins,
        Windows = State.Windows,
        Favourites = State.Favourites,
    });

    public async Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
    {
        var nextWindows = next.Windows ?? State.Windows;
        var nextViews = next.OpenViews ?? State.OpenViews;
        var nextPins = next.Pins ?? State.Pins;
        var nextFavs = next.Favourites ?? State.Favourites;
        var nextFocus = next.FocusedViewId ?? State.FocusedViewId;

        var nextState = State with
        {
            Revision = State.Revision + 1,
            Windows = nextWindows,
            OpenViews = nextViews,
            Pins = nextPins,
            Favourites = nextFavs,
            FocusedViewId = nextFocus
        };
        await Save(nextState, new IntoChat.OS.Modules.Flutter.Workspace.Signals.WorkspaceChanged(Id.Key.ToString(), nextState.Revision));
        return await Read();
    }

    public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision) => Read();
    public Task<WorkspaceState> Back(string operationId, long expectedRevision) => Read();
    public Task<WorkspaceState> Home(string operationId, long expectedRevision) => Read();
    public Task<WorkspaceState> Close(string app, string operationId, long expectedRevision) => Read();
}

public sealed record TestWorkspaceStorage(
    long Revision = 1,
    string[]? Path = null,
    string[]? Open = null,
    WorkspaceViewRef[]? Pins = null,
    WorkspaceViewRef[]? OpenViews = null,
    string? FocusedViewId = null,
    WorkspaceWindow[]? Windows = null,
    WorkspaceViewRef[]? Favourites = null)
{
    public TestWorkspaceStorage() : this(1, null, null, null, null, null, null, null) { }

    public string[] Path { get; init; } = Path ?? [];
    public string[] Open { get; init; } = Open ?? [];
    public WorkspaceViewRef[] Pins { get; init; } = Pins ?? [];
    public WorkspaceViewRef[] OpenViews { get; init; } = OpenViews ?? [];
    public WorkspaceWindow[] Windows { get; init; } = Windows ?? [];
    public WorkspaceViewRef[] Favourites { get; init; } = Favourites ?? [];
}

using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Viewport;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.AspNetCore.Http;
using Xunit;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Modules.Flutter;

public sealed class AppUiScreenEndpointsFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PublishedView CreateTestView(string alias, long generation, string key, string emitSignal)
    {
        var view = new View(
            "TestApp",
            new Column([
                new Button(key, "ClickMe", new Command(".", emitSignal, null)),
                new Conversation("btn-alien-thread", [], new ComposerNode("btn-alien", new Command("alien", "test.alien", null)))
            ]));
        var json = JsonSerializer.SerializeToElement(view, DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(View)));
        return new PublishedView(alias, generation, json);
    }

    private sealed class FakeScreen : IScreen
    {
        private readonly PublishedView _published;

        public FakeScreen(PublishedView published)
        {
            _published = published;
        }

        public Task<PublishedView?> Open() => Read();

        public Task<PublishedView?> Read(string? alias = null)
            => Task.FromResult<PublishedView?>(_published);

        public Task Request(string signal, JsonElement? args = null) => Task.CompletedTask;
        public Task<PublishedView?> ReadChild(string path) => Task.FromException<PublishedView?>(new ActivationRefusedException(ActivationRefusedException.UnknownChild));
        public Task Dispatch(DigitalBrain.UI.Command command) => Task.CompletedTask;
    }

    private sealed class ScreenBrain : INeuronProxies
    {
        private readonly Dictionary<string, IScreen> _screens = new();

        public void RegisterScreen(string type, IScreen screen)
        {
            _screens[type] = screen;
        }

        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IScreen))
            {
                if (_screens.TryGetValue(id.Type, out var screen))
                {
                    return (T)screen;
                }
                throw new InvalidOperationException($"No screen registered for {id.Type}");
            }
            if (typeof(T) == typeof(IViewport))
            {
                return (T)(object)new FakeViewport();
            }
            if (typeof(T) == typeof(IWorkspace) && _workspace is not null)
            {
                return (T)(object)_workspace;
            }
            if (typeof(T) == typeof(IInstalledApps) && _installedApps is not null)
            {
                return (T)(object)_installedApps;
            }
            if (typeof(T) == typeof(IUserSettings) && _userSettings is not null)
            {
                return (T)(object)_userSettings;
            }
            throw new InvalidOperationException($"No {typeof(T).Name} in this mock brain.");
        }

        private IWorkspace? _workspace;
        private IInstalledApps? _installedApps;
        private IUserSettings? _userSettings;

        public void RegisterShellProjectionSources(IWorkspace workspace, IInstalledApps installedApps, IUserSettings userSettings)
        {
            _workspace = workspace;
            _installedApps = installedApps;
            _userSettings = userSettings;
        }
    }

    private sealed class FakeWorkspace(WorkspaceState state) : IWorkspace
    {
        public Task<WorkspaceState> Read() => Task.FromResult(state);
        public Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision) => throw new NotSupportedException();
        public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision) => throw new NotSupportedException();
        public Task<WorkspaceState> Back(string operationId, long expectedRevision) => throw new NotSupportedException();
        public Task<WorkspaceState> Home(string operationId, long expectedRevision) => throw new NotSupportedException();
        public Task<WorkspaceState> Close(string app, string operationId, long expectedRevision) => throw new NotSupportedException();
    }

    private sealed class FakeInstalledApps(AppTile[] tiles) : IInstalledApps
    {
        public Task<AppTile[]> List() => Task.FromResult(tiles);
    }

    private sealed class FakeUserSettings(UserSettingsState state) : IUserSettings
    {
        public Task<UserSettingsState> Read() => Task.FromResult(state);
        public Task<UserSettingsState> Open(string section, string? item = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetInference(string? model = null, float? temperature = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel) => throw new NotSupportedException();
        public Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout) => throw new NotSupportedException();
        public Task<UserSettingsState> SetBarLayout(string barLayout) => throw new NotSupportedException();
        public Task<UserSettingsState> SetPreferences(string? themeMode = null, string? desktopTone = null, string? language = null, string? timeZone = null, string? dateFormat = null, string? artCraftDefaultMode = null) => throw new NotSupportedException();
        public Task<UserSettingsState> SetVariable(string key, string value) => throw new NotSupportedException();
        public Task<UserSettingsState> SetRole(IntoChat.OS.Modules.AI.Models.ModelRole role, IntoChat.OS.Modules.AI.Models.ModelId model) => throw new NotSupportedException();
        public Task<UserSettingsState> Patch(PreferencesPatch patch) => throw new NotSupportedException();
    }

    private sealed class FakeViewport : IViewport
    {
        public Task<ViewportState> Read()
            => Task.FromResult(new ViewportState("owner/apps/calculator", 1L, new WorkspaceViewRef("v1", "owner/apps/calculator", "main", "default")));
        public Task Set(WorkspaceViewRef? target, long expectedRevision)
        {
            _ = target;
            _ = expectedRevision;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Viewport_Reading_For_Screen_Returns_Direct_ViewRef()
    {
        var brain = new ScreenBrain();
        var published = CreateTestView("app.calculator", 1L, "btn-0", "calc.press");
        var fakeScreen = new FakeScreen(published);
        brain.RegisterScreen("app.calculator", fakeScreen);

        var result = await AppUiEndpoints.ReadNode("viewport", "owner/apps/calculator", brain, Scope, Ct);
        Assert.NotNull(result);

        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var json = JsonSerializer.Serialize(valueResult.Value, JsonSerializerOptions.Web);
        Assert.Contains("\"root\":{\"kind\":\"view\",\"name\":\"owner/apps/calculator/view\"}", json);
    }

    [Fact]
    public async Task View_Reading_For_Screen_Returns_PublishedView()
    {
        var brain = new ScreenBrain();
        var published = CreateTestView("app.calculator", 1L, "btn-0", "calc.press");
        var fakeScreen = new FakeScreen(published);
        brain.RegisterScreen("app.calculator", fakeScreen);

        var result = await AppUiEndpoints.ReadNode("view", "owner/apps/calculator/view", brain, Scope, Ct);
        Assert.NotNull(result);

        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var json = JsonSerializer.Serialize(valueResult.Value, JsonSerializerOptions.Web);
        Assert.Contains("\"alias\":\"app.calculator\"", json);
        Assert.Contains("\"generation\":1", json);
    }

    [Fact]
    public async Task View_Reading_For_Foreign_Brain_Throws_UnauthorizedAccessException()
    {
        var brain = new ScreenBrain();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AppUiEndpoints.ReadNode("view", "foreign/apps/calculator/view", brain, Scope, Ct));
    }

    [Fact]
    public async Task Desktop_Projection_Returns_Typed_Json_For_Signed_In_Owner()
    {
        var brain = new ScreenBrain();
        var tab = new WorkspaceViewRef("tab-1", "owner/apps/calculator", "main", "default");
        brain.RegisterShellProjectionSources(
            new FakeWorkspace(new WorkspaceState(1L, [], ["owner/apps/calculator"])
            {
                OpenViews = [tab],
                FocusedViewId = "tab-1",
                Pins = [new WorkspaceViewRef("calculator", "owner/apps/calculator", "main", "default")],
                Windows = [new WorkspaceWindow("w-1", [tab], "tab-1")],
            }),
            new FakeInstalledApps([new AppTile("calculator", "Calculator", "calculator", Category: "Tools", Dock: null, Launch: AppLaunch.Windowed, Kind: "app")]),
            new FakeUserSettings(new UserSettingsState() with { StylePreset = "warm-paper", BarLayout = "floating-dock" }));

        var caller = IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId(Scope));
        var result = await AppUiEndpoints.ReadDesktopProjection(brain, Scope, Ct, caller);
        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var json = JsonSerializer.Serialize(valueResult.Value, AppUiEndpoints.ViewJson);

        Assert.Contains("\"focusedViewId\":\"tab-1\"", json);
        Assert.Contains("\"stylePreset\":\"warm-paper\"", json);
        Assert.Contains("\"viewportUri\":\"owner/apps/calculator\"", json);
        Assert.Contains("\"isPinned\":true", json);
    }

    [Fact]
    public async Task Desktop_Projection_Rejects_Anonymous_And_Foreign_Brain_Callers()
    {
        var brain = new ScreenBrain();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AppUiEndpoints.ReadDesktopProjection(brain, Scope, Ct, caller: null));

        var foreignCaller = IntoChat.OS.Tests.TestEdge.Authority.Person("foreign", "foreign", new BrainId("foreign"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            AppUiEndpoints.ReadDesktopProjection(brain, Scope, Ct, foreignCaller));
    }
}


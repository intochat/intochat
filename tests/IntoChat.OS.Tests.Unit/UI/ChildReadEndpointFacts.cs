using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Flutter;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace IntoChat.OS.UI;

public sealed record ChildReadState
{
    public int Count { get; init; }
}

// The app "childread": its screen shows child "panel", whose screen shows child "leaf".
[Neuron("app.childread")]
public sealed class ChildReadAppScreen : Screen<ChildReadState>
{
    protected override View Render(ChildReadState state) => new("Child read", new Column([new Heading("Top"), Child<ChildReadPanelScreen>("panel")]));
}

[Neuron("test.childread-panel")]
public sealed class ChildReadPanelScreen : Screen<ChildReadState>
{
    protected override View Render(ChildReadState state) => new("Panel", new Column([new Heading("Panel text"), Child<ChildReadLeafScreen>("leaf")]));
}

[Neuron("test.childread-leaf")]
public sealed class ChildReadLeafScreen : Screen<ChildReadState>
{
    protected override View Render(ChildReadState state) => new("Leaf", new Heading("Leaf text"));
}

// GET /brains/{id}/apps/{name}/children/{path}: a child is read through its app's top-level screen and child table, by key path.
public sealed class ChildReadEndpointFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static Caller? Alice => IntoChat.OS.Tests.TestEdge.Authority.Current;

    private static IDisposable AsPerson()
        => IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("alice", "alice", new BrainId(Scope)));

    private sealed class Proxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    }

    private static async Task<(TestOS Os, INeuronProxies Brain)> Start()
    {
        var os = TestOS.Local().Register<ChildReadAppScreen>().Register<ChildReadPanelScreen>().Register<ChildReadLeafScreen>();
        var top = os.Get<IScreen>(new NeuronId(new BrainId(Scope), "app.childread", "default"));
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId(Scope)))) { await top.Open(); }
        await os.Idle();
        return (os, new Proxies(os));
    }

    private static async Task<(int Status, string Body)> Read(INeuronProxies brain, string name, string path, string scope = Scope)
    {
        var result = await AppUiEndpoints.ReadChild(name, path, brain, scope, Ct, Alice);
        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode ?? 200;
        var value = Assert.IsAssignableFrom<IValueHttpResult>(result).Value;
        return (status, JsonSerializer.Serialize(value, AppUiEndpoints.ViewJson));
    }

    [Fact]
    public async Task ChildReadEndpoint_ReadsKeyPathsHidesRawIdsAndEnforcesPathHostAndBrainBoundaries()
    {
        using (AsPerson())
        {
            var (os, brain) = await Start();
            await using var __ = os;

            var panel = await Read(brain, "childread", "panel");
            var leaf = await Read(brain, "childread", "panel/leaf");
            Assert.Equal((200, 200), (panel.Status, leaf.Status));
            Assert.Contains("Panel text", panel.Body, StringComparison.Ordinal);
            Assert.Contains("\"neuronUri\":\"leaf\"", panel.Body, StringComparison.Ordinal);
            Assert.Contains("Leaf text", leaf.Body, StringComparison.Ordinal);

            foreach (var body in new[] { panel.Body, leaf.Body })
            {
                Assert.DoesNotContain("app.childread/default", body, StringComparison.Ordinal);
                Assert.DoesNotContain("owner/", body, StringComparison.Ordinal);
            }
            Assert.DoesNotContain("owner/", JsonSerializer.Serialize(ChildKeys.Hide(await brain.Get<IScreen>(new NeuronId(new BrainId(Scope), "app.childread", "default")).Read())), StringComparison.Ordinal);

            var ghost = await Read(brain, "childread", "panel/ghost");
            Assert.Equal(StatusCodes.Status404NotFound, ghost.Status);
            Assert.Contains(ActivationRefusedException.UnknownChild, ghost.Body, StringComparison.Ordinal);

            (string Path, int Expected)[] badPaths =
            [
                ("panel/../panel", StatusCodes.Status400BadRequest),
                ("panel//leaf", StatusCodes.Status400BadRequest),
                ("./panel", StatusCodes.Status400BadRequest),
                ("owner:test.childread-panel", StatusCodes.Status400BadRequest),
                ("owner/test.childread-panel/owner/app.childread/default/panel", StatusCodes.Status404NotFound),
            ];
            foreach (var (path, expected) in badPaths)
            {
                var (status, body) = await Read(brain, "childread", path);
                Assert.Equal(expected, status);
                Assert.DoesNotContain("Panel text", body, StringComparison.Ordinal);
            }

            var unloadedRes = await AppUiEndpoints.ReadChild("childread", "panel", brain, Scope, Ct, Alice, new Unloaded());
            Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(unloadedRes).StatusCode);
            Assert.Contains("NotLoaded", JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(unloadedRes).Value), StringComparison.Ordinal);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AppUiEndpoints.ReadChild("childread", "panel", brain, "other", Ct, Alice));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AppUiEndpoints.ReadChild("childread/view", "panel", brain, Scope, Ct, Alice));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => AppUiEndpoints.ReadChild("childread", "panel", brain, Scope, Ct, caller: null));
        }

        var (os2, brain2) = await Start();
        await using var ___ = os2;
        using var bob = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("bob", "bob", new BrainId("other")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => AppUiEndpoints.ReadChild("childread", "panel", brain2, Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current));
    }

    private sealed class Unloaded : IntoChat.OS.Host.Kernel.IHostedAppTypes
    {
        public bool IsHostLoaded(string appKey) => false;
    }
}

public sealed class ChildKeysFacts
{
    [Fact]
    public void A_child_is_named_by_its_key_or_dropped()
    {
        (string Uri, string Expected)[] cases =
        [
            ("owner/control.listBox/owner/app.gallery/default/nav", "nav"),
            ("owner/units/bank", "owner/units/bank"),
            ("owner/control.listBox/main", ""),
            ("not an id", ""),
        ];
        foreach (var (uri, expected) in cases)
        {
            var view = JsonSerializer.SerializeToElement(new { root = new { kind = "neuronRef", refKind = "child", neuronUri = uri } });
            Assert.Equal(expected, ChildKeys.Hide(view).GetProperty("root").GetProperty("neuronUri").GetString());
        }
    }
}

public sealed class ScreenViewMarkFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static IDisposable AsPerson() => IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("alice", "alice", new BrainId(Scope)));

    private sealed class Proxies(TestOS os) : INeuronProxies { public T Get<T>(NeuronId id) where T : class => os.Get<T>(id); }
    private sealed class KitView(JsonElement? raw = null) : IntoChat.OS.Modules.Flutter.Views.IView
    {
        public Task Publish(long generation, View view) => Task.CompletedTask;
        public Task<PublishedView?> Read() => Task.FromResult<PublishedView?>(new("kit", 1, raw ?? JsonSerializer.SerializeToElement(new View("Kit", new Heading("Kit text")), JsonSerializerOptions.Web)));
    }
    private sealed class KitBrain(JsonElement? raw = null) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => typeof(T) == typeof(IntoChat.OS.Modules.Flutter.Views.IView) ? (T)(object)new KitView(raw) : throw new InvalidOperationException($"No neuron {id}.");
    }
    private sealed class FailingScreen(Exception error) : IScreen
    {
        public Task<PublishedView?> Open() => Task.FromResult<PublishedView?>(null);
        public Task<PublishedView?> Read(string? alias = null) => Task.FromResult<PublishedView?>(null);
        public Task Request(string signal, JsonElement? args = null) => Task.CompletedTask;
        public Task Dispatch(Command command) => Task.FromException(error);
        public Task<PublishedView?> ReadChild(string path) => Task.FromException<PublishedView?>(error);
    }
    private sealed class ScreenBrain(IScreen screen) : INeuronProxies { public T Get<T>(NeuronId id) where T : class => (T)screen; }
    private static string Body(IResult result) => JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(result).Value, AppUiEndpoints.ViewJson);

    [Fact]
    public async Task ScreenAndKitViewMarksAndChildErrorStatusMappingsHold()
    {
        using var _ = AsPerson();
        await using var os = TestOS.Local().Register<ChildReadAppScreen>().Register<ChildReadPanelScreen>().Register<ChildReadLeafScreen>();
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId(Scope))))
        {
            await os.Get<IScreen>(new NeuronId(new BrainId(Scope), "app.childread", "default")).Open();
        }
        await os.Idle();

        Assert.Contains("\"acts\":\"act\"", Body(await AppUiEndpoints.ReadNode("view", "owner/apps/childread/view", new Proxies(os), Scope, Ct)), StringComparison.Ordinal);
        Assert.Contains("\"acts\":\"act\"", Body(await AppUiEndpoints.ReadChild("childread", "panel", new Proxies(os), Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current)), StringComparison.Ordinal);

        Assert.DoesNotContain("\"acts\"", Body(await AppUiEndpoints.ReadNode("view", "owner/apps/creator/view", new KitBrain(), Scope, Ct)), StringComparison.Ordinal);
        var forged = JsonSerializer.SerializeToElement(new { title = "Kit", root = new { kind = "heading", text = "Kit text" }, acts = View.ActRoute });
        Assert.DoesNotContain("\"acts\"", Body(await AppUiEndpoints.ReadNode("view", "owner/apps/creator/view", new KitBrain(forged), Scope, Ct)), StringComparison.Ordinal);

        var stale = await AppUiEndpoints.ReadChild("childread", "panel", new ScreenBrain(new FailingScreen(new ActivationRefusedException(ActivationRefusedException.Stale))), Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
        Assert.Contains(ActivationRefusedException.Stale, Body(stale), StringComparison.Ordinal);

        foreach (Exception ex in new Exception[] { new InvalidOperationException("broke"), new ArgumentException("bad arg") })
        {
            var failed = await AppUiEndpoints.ReadChild("childread", "panel", new ScreenBrain(new FailingScreen(ex)), Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, Assert.IsAssignableFrom<IStatusCodeHttpResult>(failed).StatusCode);
            Assert.Contains("HandlerFailed", Body(failed), StringComparison.Ordinal);
        }

        var actFailed = await AppUiEndpoints.Act(new AppUiEndpoints.ActRequest("owner/apps/childread", ".", "press"), new ScreenBrain(new FailingScreen(new ArgumentException("broke"))), Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, Assert.IsAssignableFrom<IStatusCodeHttpResult>(actFailed).StatusCode);

        var badChild = await AppUiEndpoints.ReadChild("childread", "a/../b", new ScreenBrain(new FailingScreen(new ArgumentException("unused"))), Scope, Ct, IntoChat.OS.Tests.TestEdge.Authority.Current);
        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(badChild).StatusCode);
    }
}

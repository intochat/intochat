using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Backends;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins.ArtCraft;

public sealed class StudioLiveExecutionFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void WindowOpenUri_EmitsDeterministicAppAndDocQuery()
    {
        var uri = OperationTool.BuildWindowOpenUri("app.gridcraft", "/work/sales.csv");
        Assert.Equal("os://window/open?app=gridcraft&doc=%2Fwork%2Fsales.csv", uri);
    }

    [Fact]
    public async Task StudioMountHandshake_WakesImmediatelyOnBridgeReady_AndTimesOutDeterministically()
    {
        var fakeTime = new FakeTimeProvider();
        var handshake = new StudioMountHandshake();

        var timedOutTask = handshake.WaitForBridgeReadyAsync("owner", "gridcraft", TimeSpan.FromMilliseconds(150), fakeTime, Ct);
        fakeTime.Advance(TimeSpan.FromMilliseconds(151));
        Assert.False(await timedOutTask);

        var waitTask = handshake.WaitForBridgeReadyAsync("owner", "gridcraft", TimeSpan.FromSeconds(5), fakeTime, Ct);
        Assert.False(waitTask.IsCompleted);
        _ = handshake.MarkBridgeReady("owner", "gridcraft", "win-1", "/work/sales.csv", fakeTime.GetUtcNow());
        Assert.True(await waitTask);
    }

    [Fact]
    public void StudioBridgeAuth_RejectsUnauthenticatedAndCrossBrainCallers_AndAllowsMatchingBrain()
    {
        var unauthCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        Assert.NotNull(ArtCraftWebEndpoints.AuthorizeStudioCaller(unauthCtx, "owner", out var unauthStatus));
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status401Unauthorized, unauthStatus);

        var crossCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<DigitalBrain.Access.ICallerAmbient>(new StubCallerAmbient(TestEdge.Authority.Person("bob", "bob", new BrainId("bob"))))
                .BuildServiceProvider(),
        };
        Assert.NotNull(ArtCraftWebEndpoints.AuthorizeStudioCaller(crossCtx, "owner", out var crossStatus));
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden, crossStatus);

        var ownerCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<DigitalBrain.Access.ICallerAmbient>(new StubCallerAmbient(TestEdge.Authority.Person("owner", "owner", OwnerBrain)))
                .BuildServiceProvider(),
        };
        Assert.Null(ArtCraftWebEndpoints.AuthorizeStudioCaller(ownerCtx, "owner", out var okStatus));
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status200OK, okStatus);
    }

    private sealed class StubCallerAmbient(DigitalBrain.Access.Caller? current) : DigitalBrain.Access.ICallerAmbient
    {
        public DigitalBrain.Access.Caller? Current => current;
    }

    [Fact]
    public async Task ArtCraftStudioNeuron_EditDocument_ResolvesNativeCliAndPublishesDocumentUpdate()
    {
        var tempDir = Directory.CreateTempSubdirectory("native-studio-cli-");
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, OperatingSystem.IsWindows() ? "gridcraft-cli.exe" : "gridcraft-cli"), "stub", Ct);
            Environment.SetEnvironmentVariable("PATH", tempDir.FullName + Path.PathSeparator + previousPath);
            await AssertNativeCliEditPublishesSinkAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            Directory.Delete(tempDir.FullName, recursive: true);
        }
    }

    private async Task AssertNativeCliEditPublishesSinkAsync()
    {
        var sink = new RecordingSink();
        var services = new ServiceCollection()
            .AddSingleton<IStudio3dDocumentSink>(sink)
            .AddSingleton<IProcess3dCommandRunner>(new FakeCliRunner())
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => { o.DefaultBrain = OwnerBrain; o.Services = services; });
        os.Register<ArtCraftStudioNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var studio = os.Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);
        var result = await studio.EditDocument("gridcraft", "/work/sales.csv", "formula.add", "{\"col\":\"Profit\"}", "/work/sales.out.csv", ct: Ct);

        Assert.Equal("gridcraft", result.App);
        Assert.Equal("/work/sales.out.csv", result.OutputDocument);
        Assert.Equal(("owner", "gridcraft", "/work/sales.out.csv"), Assert.Single(sink.Events));
    }

    [Fact]
    public async Task PageToolsNeuron_RoutesFirstPartyLoopbackWebViewRpcWithoutPlaywrightContainer()
    {
        var ws = new StubLoopbackWebSocket();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var pumpTask = StudioLoopbackWebViewRpc.RegisterWebSocketSessionAsync("owner", "gridcraft", "win-1", ws, cts.Token);
        try
        {
            await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
            os.Register<PageToolsNeuron>();
            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

            var pageTools = os.Brain.Get<IPageTools>("gridcraft");
            _ = await pageTools.Configure(new PageToolsSpec("GridCraft", "loopback", "gridcraft"), Ct);
            var res = await pageTools.Run("execute", "{\"command\":\"cell.set\",\"params\":{\"cell\":\"B2\"}}", Ct);

            Assert.False(res.IsError);
            Assert.Contains("cell-updated", res.Text, StringComparison.Ordinal);
        }
        finally
        {
            cts.Cancel();
            await pumpTask;
        }
    }

    private sealed class RecordingSink : IStudio3dDocumentSink
    {
        public List<(string Brain, string Studio, string Path)> Events { get; } = [];
        public void OnDocumentExported(string brain, string studioId, string documentPath, string? revision = null)
            => Events.Add((brain, studioId, documentPath));
    }

    private sealed class FakeCliRunner : IProcess3dCommandRunner
    {
        public Task<Process3dOutput> RunAsync(Process3dInvocation invocation, CancellationToken ct = default)
            => Task.FromResult(new Process3dOutput(0, "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}],\"isError\":false}}\n", string.Empty));
    }

    private sealed class StubLoopbackWebSocket : WebSocket
    {
        private readonly Queue<byte[]> _responses = new();
        private readonly SemaphoreSlim _signal = new(0);
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken ct) { _state = WebSocketState.Closed; return Task.CompletedTask; }
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken ct) => CloseAsync(closeStatus, statusDescription, ct);
        public override void Dispose() => _signal.Dispose();

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(buffer));
            var id = doc.RootElement.GetProperty("requestId").GetString()!;
            var reply = JsonSerializer.SerializeToUtf8Bytes(new LoopbackRpcResponse(id, true, "{\"ok\":true,\"status\":\"cell-updated\"}"), StudioLoopbackRpcJsonContext.Default.LoopbackRpcResponse);
            lock (_responses) { _responses.Enqueue(reply); }
            _signal.Release();
            return Task.CompletedTask;
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            try { await _signal.WaitAsync(ct); }
            catch (OperationCanceledException) { return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true); }
            byte[] next;
            lock (_responses) { next = _responses.Dequeue(); }
            next.AsSpan().CopyTo(buffer.AsSpan());
            return new WebSocketReceiveResult(next.Length, WebSocketMessageType.Text, true);
        }
    }
}

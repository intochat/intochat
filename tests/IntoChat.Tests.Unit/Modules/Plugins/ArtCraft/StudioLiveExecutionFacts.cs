using IntoChat.Testing;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.Apps;
using IntoChat.Modules.ArtCraft;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Modules.Plugins.ArtCraft;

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
                .AddSingleton<IntoChat.Access.ICallerAmbient>(new StubCallerAmbient(TestEdge.Authority.Person("bob", "bob", new BrainId("bob"))))
                .BuildServiceProvider(),
        };
        Assert.NotNull(ArtCraftWebEndpoints.AuthorizeStudioCaller(crossCtx, "owner", out var crossStatus));
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status403Forbidden, crossStatus);

        var ownerCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<IntoChat.Access.ICallerAmbient>(new StubCallerAmbient(TestEdge.Authority.Person("owner", "owner", OwnerBrain)))
                .BuildServiceProvider(),
        };
        Assert.Null(ArtCraftWebEndpoints.AuthorizeStudioCaller(ownerCtx, "owner", out var okStatus));
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status200OK, okStatus);
    }

    private sealed class StubCallerAmbient(IntoChat.Access.Caller? current) : IntoChat.Access.ICallerAmbient
    {
        public IntoChat.Access.Caller? Current => current;
    }
}

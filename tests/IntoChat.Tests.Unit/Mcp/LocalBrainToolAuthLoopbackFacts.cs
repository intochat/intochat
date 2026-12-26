using System.Net;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Testing;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Identity.Accounts;
using IntoChat.Identity.Edge;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Mcp;

public sealed class LocalBrainToolAuthLoopbackFacts
{
    private static readonly BrainId OwnerBrain = new("owner");

    [Fact]
    public async Task AuthorizeBrain_LoopbackOwner_WithoutProxyHeaders_Succeeds()
    {
        await using var os = RingZeroTestHarness.Create(defaultBrain: OwnerBrain);
        var (caller, accessor) = CreateLoopbackCaller(os, os.Edge.Person("owner", "owner", OwnerBrain), IPAddress.Loopback);

        Assert.True(LocalBrainToolAuth.IsValidLocalPresenceSession(accessor.HttpContext));
        var brain = LocalBrainToolAuth.AuthorizeBrain(caller, accessor, "devcontainer_status");
        Assert.Equal(OwnerBrain, brain);
    }

    [Fact]
    public async Task AuthorizeBrain_LoopbackOwner_WithForwardedHeader_IsRejected()
    {
        await using var os = RingZeroTestHarness.Create(defaultBrain: OwnerBrain);
        var (caller, accessor) = CreateLoopbackCaller(
            os,
            os.Edge.Person("owner", "owner", OwnerBrain),
            IPAddress.Loopback,
            forwardedFor: "127.0.0.1");

        Assert.False(LocalBrainToolAuth.IsValidLocalPresenceSession(accessor.HttpContext));
        Assert.Throws<UnauthorizedAccessException>(() =>
            LocalBrainToolAuth.AuthorizeBrain(caller, accessor, "devcontainer_status"));
    }

    [Fact]
    public async Task AuthorizeBrain_LoopbackOwner_WithNonLoopbackIp_IsRejected()
    {
        await using var os = RingZeroTestHarness.Create(defaultBrain: OwnerBrain);
        var (caller, accessor) = CreateLoopbackCaller(
            os,
            os.Edge.Person("owner", "owner", OwnerBrain),
            IPAddress.Parse("10.0.0.5"));

        Assert.False(LocalBrainToolAuth.IsValidLocalPresenceSession(accessor.HttpContext));
        Assert.Throws<UnauthorizedAccessException>(() =>
            LocalBrainToolAuth.AuthorizeBrain(caller, accessor, "gym_status"));
    }

    [Fact]
    public async Task AuthorizeBrain_LoopbackNonOwnerPrincipal_IsRejected()
    {
        await using var os = RingZeroTestHarness.Create(defaultBrain: OwnerBrain);
        var nonOwner = os.Edge.Person("guest-1", "guest-1", new BrainId("guest-1"));
        var (caller, accessor) = CreateLoopbackCaller(os, nonOwner, IPAddress.Loopback);

        Assert.Throws<UnauthorizedAccessException>(() =>
            LocalBrainToolAuth.AuthorizeBrain(caller, accessor, "codebase_open"));
    }

    [Fact]
    public async Task AuthorizeBrain_LoopbackTryGuest_IsRejected()
    {
        await using var os = RingZeroTestHarness.Create(defaultBrain: OwnerBrain);
        var guest = os.Edge.Guest("try-guest1", "try-guest1", new BrainId("try-guest1"));
        var (caller, accessor) = CreateLoopbackCaller(os, guest, IPAddress.Loopback);

        Assert.Throws<UnauthorizedAccessException>(() =>
            LocalBrainToolAuth.AuthorizeBrain(caller, accessor, "codebase_open"));
    }

    private static (McpCaller Caller, IHttpContextAccessor Http) CreateLoopbackCaller(
        RingZeroTestHarness os,
        Caller sessionCaller,
        IPAddress remoteIp,
        string? forwardedFor = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(os.Edge)
            .BuildServiceProvider();

        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Connection.RemoteIpAddress = remoteIp;
        if (forwardedFor is not null)
        {
            ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        CallerSession.Set(ctx, new CallerSession(sessionCaller, CallerProofKinds.Loopback));
        var accessor = new HttpContextAccessor { HttpContext = ctx };
        var caller = new McpCaller(accessor, Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), EmptyBrainObserver.Instance, os.Edge);
        return (caller, accessor);
    }
}

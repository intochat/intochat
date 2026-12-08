using DigitalBrain;
using System.Net;
using System.Net.Http.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Kernel.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.Identity.Rules;

namespace IntoChat.OS.Tests.Unit.Authority;

// A /try guest is marked by its principal alone: the try- prefix is reserved, a session for it is never a person, and
// GuestSurface is the whole list of what it may use.
public sealed class GuestSurfaceFacts
{
    private const string Guest = "try-0a1b2c3d4e5f";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // What the host registers for the session edge: the authority it stamps through and the ambient it reads back.
    private static readonly IServiceProvider EdgeServices = new ServiceCollection()
        .AddSingleton(IntoChat.OS.Tests.TestEdge.Authority).AddSingleton(IntoChat.OS.Tests.TestEdge.Callers).BuildServiceProvider();

    [Fact]
    public void AGuest_IsKnownByItsPrincipal_WhateverAppItIsStampedAs()
    {
        var guest = IntoChat.OS.Tests.TestEdge.Authority.Person(Guest, Guest, new BrainId(Guest));

        Assert.True(GuestSurface.Is(guest));
        Assert.True(GuestSurface.Is(IntoChat.OS.Tests.TestEdge.Authority.Guest(Guest, Guest, new BrainId(Guest))));
        Assert.True(GuestSurface.Is(McpCaller.AsAgent(IntoChat.OS.Tests.TestEdge.Authority, guest)));
    }

    [Fact]
    public void GuestSurfaceValidatesPrincipalsToolsAndAllowedScreenIds()
    {
        foreach (var principalId in new[] { "alice", "owner", "Try-0a1b2c3d4e5f", "retry-0a1b2c3d4e5f", "try", "u-try-0a1b2c3d4e5f" })
        {
            Assert.False(GuestSurface.Is(IntoChat.OS.Tests.TestEdge.Authority.Person(principalId, principalId, new BrainId(Guest))));
        }

        var stamped = IntoChat.OS.Tests.TestEdge.Authority.Guest(Guest, Guest, new BrainId(Guest));
        Assert.Equal(GuestSurface.AppId, Assert.IsType<Actor.App>(stamped.Actor).Key);
        Assert.NotEqual(CallerApps.Assistant, GuestSurface.AppId);
        Assert.DoesNotContain('/', GuestSurface.AppId);

        string[] allowedTools = ["screen_list", "screen_read", "screen_act"];
        Assert.All(allowedTools, tool => Assert.True(GuestSurface.MayUseTool(tool)));
        string?[] deniedTools = ["screen_answer", NeuronSurfaceTools.CallName, NeuronSurfaceTools.ListName, NeuronSurfaceTools.SearchName, NeuronSurfaceTools.GetName, NeuronSurfaceTools.ContextName, "Screen_List", " screen_list", "screen_list ", "screen_list\0", "", null];
        Assert.All(deniedTools, tool => Assert.False(GuestSurface.MayUseTool(tool)));

        string[] allowedApps = ["photocraft", "helloworld", "btcalert", "creator", "ino", "gallery", "settings"];
        Assert.All(allowedApps, appId => Assert.True(GuestSurface.MayOpen(appId)));
        string?[] deniedApps = ["PhotoCraft", " photocraft", "photocraft ", "photocraft/../creator", "photocraft/creator", "apps/photocraft", "app.photocraft", "try-0a1b2c3d4e5f/apps/photocraft", "", null];
        Assert.All(deniedApps, appId => Assert.False(GuestSurface.MayOpen(appId)));
    }

    [Fact]
    public async Task ReservedAndTryPrincipals_AreNeverAvailableToRegister()
    {
        var passwords = new PrincipalPasswords(null!, null!, null!);
        foreach (var principalId in new[] { Guest, "try-alice", "owner", "integrations" })
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(
                () => passwords.Register(principalId, "correct-horse-battery-staple", "Alice"));
            Assert.Equal("That username is unavailable.", refused.Message);
        }
    }

    [Fact]
    public void ASessionForATryPrincipal_ResolvesAsANonPerson()
    {
        var http = new DefaultHttpContext { RequestServices = EdgeServices, User = AccountSession.SessionUser(IntoChat.OS.Tests.TestEdge.Authority.Person(Guest, Guest, new BrainId(Guest))) };

        var caller = AccountSession.ResolveCaller(http, new AuthOptions { Posture = IdentityPosture.Secured });

        Assert.NotNull(caller);
        Assert.Equal(Guest, caller.For?.Principal);
        Assert.Equal(GuestSurface.AppId, Assert.IsType<Actor.App>(caller.Actor).Key);
    }

    [Fact]
    public void ASessionForAnyOtherPrincipal_StillResolvesAsThePerson()
    {
        var http = new DefaultHttpContext { RequestServices = EdgeServices, User = AccountSession.SessionUser(IntoChat.OS.Tests.TestEdge.Authority.Person("alice", "alice", new BrainId("owner"))) };

        var caller = AccountSession.ResolveCaller(http, new AuthOptions { Posture = IdentityPosture.Secured });

        Assert.NotNull(caller);
        Assert.IsType<Actor.Person>(caller.Actor);
    }

    [Fact]
    public async Task AGuestSession_PassesOnlyAnEndpointMarkedAsADoor_AndIsTheGuestAppThere()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(GuestSurfaceFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [AuthKeys.Posture] = IdentityPosture.Secured.ToString() });
        builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthKeys.SectionName);
        builder.Services.AddSingleton(IntoChat.OS.Tests.TestEdge.Authority);
        builder.Services.AddSingleton(IntoChat.OS.Tests.TestEdge.Callers);

        await using var app = builder.Build();
        // A guest identity made some other way than by the try middleware, on every route.
        app.Use((context, next) =>
        {
            context.User = AccountSession.SessionUser(IntoChat.OS.Tests.TestEdge.Authority.Person(Guest, Guest, new BrainId(Guest)));
            return next(context);
        });
        app.UseAccountSession();
        app.MapGet("/brains/{brainId}/door", Probe).WithMetadata(GuestSurface.Door.Instance);
        app.MapGet("/brains/{brainId}/brain-door", Probe).WithMetadata(DigitalBrain.Runtime.Http.BrainRouteGroups.GuestBrainDoor.Instance);
        app.MapGet("/brains/{brainId}/brain-closed", Probe)
            .WithMetadata(DigitalBrain.Runtime.Http.BrainRouteGroups.GuestBrainDoor.Instance)
            .WithMetadata(DigitalBrain.Runtime.Http.BrainRouteGroups.GuestClosed.Instance);
        app.MapGet("/brains/{brainId}/shut", Probe);
        await app.StartAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var shut = await client.GetAsync($"/brains/{Guest}/shut", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, shut.StatusCode);

        using var brainClosed = await client.GetAsync($"/brains/{Guest}/brain-closed", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, brainClosed.StatusCode);

        using var unmatched = await client.GetAsync("/no-such-route-at-all", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unmatched.StatusCode);

        var admitted = await client.GetFromJsonAsync<CallerProbe>($"/brains/{Guest}/door", Ct);
        Assert.NotNull(admitted);
        Assert.Equal(Guest, admitted.PrincipalId);
        Assert.Equal(Guest, admitted.BrainId);
        Assert.Equal(nameof(Actor.App), admitted.Kind);
        Assert.Equal(GuestSurface.AppId, admitted.AppId);
        Assert.False(admitted.IsActorPerson);

        var brainAdmitted = await client.GetFromJsonAsync<CallerProbe>($"/brains/{Guest}/brain-door", Ct);
        Assert.NotNull(brainAdmitted);
        Assert.Equal(Guest, brainAdmitted.PrincipalId);

        await app.StopAsync(Ct);
    }

    [Fact]
    public async Task Mcp_StampsGuestToolsAndRefusesAllOthers()
    {
        await using var os = DigitalBrain.Testing.TestOS.Local();
        var mcp = GuestMcp(os);

        foreach (var tool in new[] { "screen_list", "screen_read", "screen_act" })
        {
            var stamped = mcp.Stamp(tool);
            Assert.IsType<Actor.Agent>(stamped.Actor);
            Assert.Equal("mcp", stamped.Conversation);
            Assert.Equal(Guest, stamped.For?.Principal);
            Assert.True(GuestSurface.Is(stamped));
        }

        string[] denied =
        [
            "screen_answer",
            NeuronSurfaceTools.CallName,
            NeuronSurfaceTools.ListName,
            NeuronSurfaceTools.SearchName,
            NeuronSurfaceTools.GetName,
            NeuronSurfaceTools.ContextName,
            "Screen_List",
            "",
        ];
        foreach (var tool in denied)
        {
            var refused = Assert.Throws<UnauthorizedAccessException>(() => mcp.Stamp(tool));
            Assert.StartsWith("A guest session cannot use", refused.Message, StringComparison.Ordinal);
        }
    }

    private static McpCaller GuestMcp(DigitalBrain.Kernel.IBrainObserver kernel)
    {
        var http = new DefaultHttpContext { RequestServices = EdgeServices, User = AccountSession.SessionUser(IntoChat.OS.Tests.TestEdge.Authority.Person(Guest, Guest, new BrainId(Guest))) };
        return new McpCaller(new HttpContextAccessor { HttpContext = http }, Options.Create(new AuthOptions { Posture = IdentityPosture.Secured }), kernel, IntoChat.OS.Tests.TestEdge.Authority);
    }

    private static IResult Probe(HttpContext http)
    {
        var caller = HttpCaller.Current(http) ?? throw new UnauthorizedAccessException("The edge stamped no caller.");
        return Results.Ok(new CallerProbe(caller.For?.Principal ?? "", caller.Brain.Value, caller.Actor.GetType().Name, (caller.Actor as Actor.App)?.Key, caller.Actor is Actor.Person));
    }

    private sealed record CallerProbe(string PrincipalId, string BrainId, string Kind, string? AppId, bool IsActorPerson);
}

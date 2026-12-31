using System.Reflection;
using ArtCraft.Software.Suite.Internal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class ArtCraftWebEndpointsAuthFacts
{
    [Fact]
    public void SensitiveArtCraftRoutes_RequireAuthorizationAndNeverAllowAnonymous()
    {
        var builder = WebApplication.CreateBuilder();
        using var app = builder.Build();
        ArtCraftWebEndpoints.Map(app);

        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        AssertProtected(endpoints, "/artcraft/{studioId}/bridge");
        AssertProtected(endpoints, "/api/artcraft/{studioId}/status");
        AssertProtected(endpoints, "/api/artcraft/{studioId}/install");
        AssertProtected(endpoints, "/api/artcraft/leased-file");
        AssertProtected(endpoints, "/api/artcraft/lease-folder");
        AssertProtected(endpoints, "/api/artcraft/lfs-pull");
        AssertProtected(endpoints, "/brains/{brainId}/workspace-files/{**relPath}");
    }

    [Fact]
    public void EmbeddedHostHtml_ExchangesPresenceCookieBeforeBridgeConnectUnderWebView2()
    {
        var asm = typeof(ArtCraftWebEndpoints).Assembly;
        var resourceName = asm.GetManifestResourceNames()
            .Single(static n => n.EndsWith("host.html", StringComparison.OrdinalIgnoreCase));
        using var stream = asm.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        var html = reader.ReadToEnd();

        Assert.Contains("/identity/presence/exchange", html, StringComparison.Ordinal);
        Assert.Contains("establishPresenceCookieAndConnectBridge", html, StringComparison.Ordinal);
    }

    private static void AssertProtected(RouteEndpoint[] endpoints, string rawPattern)
    {
        var matched = endpoints.Where(e => string.Equals(e.RoutePattern.RawText, rawPattern, StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(matched);
        foreach (var ep in matched)
        {
            Assert.Null(ep.Metadata.GetMetadata<IAllowAnonymous>());
            var hasAuth = ep.Metadata.GetMetadata<IAuthorizeData>() is not null
                || ep.Metadata.GetMetadata<IntoChat.Sdk.Identity.Http.BrainRouteGroups.GuestBrainDoor>() is not null;
            Assert.True(hasAuth, $"Route '{rawPattern}' must require authorization or BrainRouteGroups.Brain.");
        }
    }
}

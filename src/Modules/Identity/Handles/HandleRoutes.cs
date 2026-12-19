using System.Collections.Frozen;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Handles;

internal sealed record HandlePayload(string Handle);

public static class HandleRoutes
{
    private static readonly FrozenSet<string> Reserved = new[]
    {
        "settings", "apps", "files", "chat", "people", "friends", "tasks", "market", "marketplace",
        "brain", "runs", "devui", "mcp", "health", "ready", "alive", "identity", "auth", "oauth",
        "ai", "hooks", "integrations", "join", "brains", "api", "home", "today", "desktop", "open",
        "share", "stage", "work", "crew", "creator", "gallery", "data", "studio", "sandbox", "shell",
        "artcraft", "ui", "www", "public", "config", "favicon", "manifest", "robots", "assets",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string? Rewrite(string handle, string collection, string key, string brainId)
    {
        _ = handle;
        return collection switch
        {
            "apps" => $"/brains/{brainId}/apps/{key}",
            "files" => $"/brains/{brainId}/storage/{key}",
            _ => null,
        };
    }

    public static IEndpointConventionBuilder Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/@{handle}", (string handle, HttpContext http, CancellationToken ct) =>
            RenderProfileAsync(handle, http, ct)).AllowAnonymous();

        endpoints.MapGet("/{handle}", (string handle, HttpContext http, CancellationToken ct) =>
            Reserved.Contains(IHandleDirectory.Normalize(handle ?? string.Empty))
                ? Task.FromResult(Results.NotFound())
                : RenderProfileAsync(handle, http, ct)).AllowAnonymous();

        return endpoints.MapGet("/{handle}/{collection}/{key}", (string handle, string collection, string key, HttpContext http) =>
            RewriteCollectionAsync(handle, collection, key, http));
    }

    private static async Task<IResult> RewriteCollectionAsync(string handle, string collection, string key, HttpContext http)
    {
        if (!IHandleDirectory.IsValid(handle))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var normalizedHandle = IHandleDirectory.Normalize(handle);
        var brainId = await ResolveBrainIdAsync(http.RequestServices, normalizedHandle).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var rewritten = Rewrite(normalizedHandle, collection, key, brainId);
        return rewritten is null
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : Results.Redirect(rewritten + http.Request.QueryString.Value, permanent: false, preserveMethod: true);
    }

    private static async Task<IResult> RenderProfileAsync(string? handle, HttpContext http, CancellationToken ct)
    {
        var normalizedInput = IHandleDirectory.Normalize(handle ?? string.Empty);
        if (!IHandleDirectory.IsValid(normalizedInput)) { return Results.NotFound(); }

        var brainId = await ResolveBrainIdAsync(http.RequestServices, normalizedInput).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(brainId)) { return Results.NotFound(); }

        var wantsJson = string.Equals(http.Request.Query["format"].FirstOrDefault(), "json", StringComparison.OrdinalIgnoreCase)
            || http.Request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));

        if (http.RequestServices.GetService<IHandleLandingRenderer>() is { } renderer && BrainId.IsValid(brainId))
        {
            return await RenderLandingAsync(renderer, normalizedInput, new BrainId(brainId), wantsJson, http, ct).ConfigureAwait(false);
        }

        return wantsJson
            ? Results.Json(new HandlePayload(normalizedInput), IdentityJsonContext.Default.HandlePayload)
            : Results.NotFound();
    }

    private static async Task<IResult> RenderLandingAsync(
        IHandleLandingRenderer renderer, string normalizedHandle, BrainId brain, bool wantsJson, HttpContext http, CancellationToken ct)
    {
        var rendered = await renderer.RenderAsync(normalizedHandle, brain, wantsJson, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(rendered.ContentSecurityPolicy))
        {
            http.Response.Headers.ContentSecurityPolicy = rendered.ContentSecurityPolicy;
            http.Response.Headers.XContentTypeOptions = "nosniff";
        }

        return Results.Text(rendered.Body, rendered.ContentType);
    }

    private static async Task<string?> ResolveBrainIdAsync(IServiceProvider services, string normalizedHandle)
    {
        var handleDirectory = ResolveDirectory(services, normalizedHandle);
        var edge = services.GetService<EdgeAuthority>();
        using (edge?.Enter(edge.Module("identity.handles", new BrainId(IHandleDirectory.BrainOf(normalizedHandle)))))
        {
            return await handleDirectory.Resolve().ConfigureAwait(false);
        }
    }

    private static IHandleDirectory ResolveDirectory(IServiceProvider services, string normalizedHandle)
    {
        if (services.GetService(typeof(Func<string, IHandleDirectory>)) is Func<string, IHandleDirectory> factory)
        {
            return factory(normalizedHandle);
        }

        return services.GetService(typeof(IHandleDirectory)) is IHandleDirectory directory
            ? directory
            : SiloNeurons.Get<IHandleDirectory>(services, IHandleDirectory.Key(normalizedHandle));
    }
}

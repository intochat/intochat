using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Handles;

public static class HandleRoutes
{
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

        endpoints.MapGet("/@{handle}", async (string handle, HttpContext http, CancellationToken ct) =>
        {
            var normalizedInput = IHandleDirectory.Normalize(handle ?? string.Empty);
            if (!IHandleDirectory.IsValid(normalizedInput))
            {
                return Results.NotFound();
            }

            var brainId = await ResolveBrainIdAsync(http.RequestServices, normalizedInput).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(brainId))
            {
                return Results.NotFound();
            }

            var wantsJson = string.Equals(http.Request.Query["format"].FirstOrDefault(), "json", StringComparison.OrdinalIgnoreCase)
                || http.Request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));

            if (http.RequestServices.GetService<IHandleLandingRenderer>() is { } renderer && BrainId.IsValid(brainId))
            {
                var rendered = await renderer.RenderAsync(normalizedInput, new BrainId(brainId), wantsJson, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(rendered.ContentSecurityPolicy))
                {
                    http.Response.Headers.ContentSecurityPolicy = rendered.ContentSecurityPolicy;
                    http.Response.Headers.XContentTypeOptions = "nosniff";
                }

                return Results.Text(rendered.Body, rendered.ContentType);
            }

            return wantsJson
                ? Results.Text("{\"handle\":\"" + normalizedInput + "\"}", "application/json; charset=utf-8")
                : Results.NotFound();
        }).AllowAnonymous();

        return endpoints.MapGet("/{handle}/{collection}/{key}", async (string handle, string collection, string key, HttpContext http) =>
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
        });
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

        if (services.GetService(typeof(IHandleDirectory)) is IHandleDirectory directory)
        {
            return directory;
        }

        return SiloNeurons.Get<IHandleDirectory>(services, IHandleDirectory.Key(normalizedHandle));
    }
}

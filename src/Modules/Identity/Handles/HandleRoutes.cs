using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.Handles;

public sealed record PublicHandleExperienceCard(
    string ExperienceId,
    string Publisher,
    string Version,
    string Title,
    string Summary,
    string Icon,
    string Category,
    string Sha256,
    int ScriptCount,
    int FeatureCount,
    string[] RequiredContracts);

public sealed record PublicHandleProfileView(
    string Handle,
    string DisplayName,
    string Bio,
    string AvatarUrl,
    PublicHandleExperienceCard[] Experiences);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PublicHandleExperienceCard))]
[JsonSerializable(typeof(PublicHandleExperienceCard[]))]
[JsonSerializable(typeof(PublicHandleProfileView))]
internal sealed partial class HandleRoutesJsonContext : JsonSerializerContext;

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

            var handleDirectory = ResolveDirectory(http.RequestServices, normalizedInput);
            var edge = http.RequestServices.GetService<EdgeAuthority>();

            string? brainId;
            using (edge?.Enter(edge.Module("identity.handles", new BrainId(IHandleDirectory.BrainOf(normalizedInput)))))
            {
                brainId = await handleDirectory.Resolve().ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(brainId))
            {
                return Results.NotFound();
            }

            var profile = await ResolvePublicProfileAsync(http.RequestServices, normalizedInput, edge, ct).ConfigureAwait(false)
                ?? new PublicHandleProfileView(
                    Handle: normalizedInput,
                    DisplayName: normalizedInput,
                    Bio: string.Empty,
                    AvatarUrl: string.Empty,
                    Experiences: []);

            var wantsJson = string.Equals(http.Request.Query["format"].FirstOrDefault(), "json", StringComparison.OrdinalIgnoreCase)
                || http.Request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));

            if (wantsJson)
            {
                return Results.Json(profile, HandleRoutesJsonContext.Default.PublicHandleProfileView);
            }

            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src https: data:";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Text(RenderShareLandingHtml(profile), "text/html; charset=utf-8");
        }).AllowAnonymous();

        return endpoints.MapGet("/{handle}/{collection}/{key}", async (string handle, string collection, string key, HttpContext http) =>
        {
            if (!IHandleDirectory.IsValid(handle))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var normalizedHandle = IHandleDirectory.Normalize(handle);
            var handleDirectory = ResolveDirectory(http.RequestServices, normalizedHandle);
            var edge = http.RequestServices.GetService<EdgeAuthority>();

            string? brainId;
            using (edge?.Enter(edge.Module("identity.handles", new BrainId(IHandleDirectory.BrainOf(normalizedHandle)))))
            {
                brainId = await handleDirectory.Resolve();
            }

            if (string.IsNullOrWhiteSpace(brainId))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var rewritten = Rewrite(normalizedHandle, collection, key, brainId);
            if (rewritten is null)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            http.Request.Path = rewritten;
            http.Request.RouteValues["brainId"] = brainId;
            if (collection == "apps")
            {
                http.Request.RouteValues["appKey"] = key;
                http.Request.RouteValues["name"] = key;
            }

            // Find the endpoint matching the rewritten path and execute its RequestDelegate
            var targetEndpoint = endpoints.DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .FirstOrDefault(ep =>
                {
                    var pattern = ep.RoutePattern.RawText ?? "";
                    var method = ep.Metadata.GetMetadata<HttpMethodMetadata>();
                    if (method is not null && !method.HttpMethods.Contains("GET"))
                    {
                        return false;
                    }

                    if (collection == "apps" && pattern.StartsWith("/brains/{brainId}/apps/", StringComparison.OrdinalIgnoreCase)
                        && ep.RoutePattern.PathSegments.Count == 4)
                    {
                        return true;
                    }

                    if (collection == "files" && pattern.StartsWith("/brains/{brainId}/storage/", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    return false;
                })
                ?? endpoints.DataSources
                .SelectMany(ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .FirstOrDefault(ep =>
                {
                    var pattern = ep.RoutePattern.RawText ?? "";
                    if (collection == "apps" && pattern.StartsWith("/brains/{brainId}/apps/", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (collection == "files" && pattern.StartsWith("/brains/{brainId}/storage/", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    return false;
                });

            if (targetEndpoint?.RequestDelegate is not null)
            {
                http.SetEndpoint(targetEndpoint);
                await targetEndpoint.RequestDelegate(http);
                return Results.Empty;
            }

            return Results.StatusCode(StatusCodes.Status403Forbidden);
        });
    }

    private static async Task<PublicHandleProfileView?> ResolvePublicProfileAsync(
        IServiceProvider services,
        string normalizedHandle,
        EdgeAuthority? edge,
        CancellationToken ct)
    {
        if (services.GetService(typeof(Func<string, CancellationToken, Task<PublicHandleProfileView?>>))
            is Func<string, CancellationToken, Task<PublicHandleProfileView?>> customResolver)
        {
            return await customResolver(normalizedHandle, ct).ConfigureAwait(false);
        }

        if (services.GetService(typeof(IInvocationSink)) is not IInvocationSink sink)
        {
            return null;
        }

        try
        {
            var marketplaceId = new NeuronId(BrainId.System("system"), "apps.marketplace", "main");
            var call = new RuntimeInvocation(
                Behavior: string.Empty,
                Contract: "apps.marketplace",
                Key: marketplaceId.ToString(),
                Method: "ReadPublicProfile",
                Arguments: [RuntimeProtocol.SerializeToElement(normalizedHandle, typeof(string))]);

            JsonElement? response;
            using (edge?.Enter(edge.Module("apps.marketplace", marketplaceId.Brain)))
            {
                response = await sink.Invoke(marketplaceId, call, ct).ConfigureAwait(false);
            }

            if (response is not { ValueKind: JsonValueKind.Object } root)
            {
                return null;
            }

            var displayName = ReadString(root, "displayName") ?? normalizedHandle;
            var handle = ReadString(root, "handle") ?? normalizedHandle;
            var bio = ReadString(root, "bio") ?? string.Empty;
            var avatarUrl = ReadString(root, "avatarUrl") ?? string.Empty;

            var experiences = new List<PublicHandleExperienceCard>();
            if (TryGetPropertyIgnoreCase(root, "publishedExperiences", out var expArray) && expArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in expArray.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var expId = ReadString(item, "experienceId");
                    var title = ReadString(item, "title");
                    if (string.IsNullOrWhiteSpace(expId) || string.IsNullOrWhiteSpace(title))
                    {
                        continue;
                    }

                    var contracts = new List<string>();
                    if (TryGetPropertyIgnoreCase(item, "requiredContracts", out var contractsProp) && contractsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var c in contractsProp.EnumerateArray())
                        {
                            if (c.ValueKind == JsonValueKind.String && c.GetString() is { Length: > 0 } s)
                            {
                                contracts.Add(s);
                            }
                        }
                    }

                    experiences.Add(new PublicHandleExperienceCard(
                        ExperienceId: expId,
                        Publisher: ReadString(item, "publisher") ?? handle,
                        Version: ReadString(item, "version") ?? "1.0.0",
                        Title: title,
                        Summary: ReadString(item, "summary") ?? string.Empty,
                        Icon: ReadString(item, "icon") ?? "sparkles",
                        Category: ReadString(item, "category") ?? "Experience",
                        Sha256: ReadString(item, "sha256") ?? string.Empty,
                        ScriptCount: ReadInt(item, "scriptCount"),
                        FeatureCount: ReadInt(item, "featureCount"),
                        RequiredContracts: [.. contracts]));
                }
            }

            return new PublicHandleProfileView(handle, displayName, bio, avatarUrl, [.. experiences]);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger(typeof(HandleRoutes)).LogDebug(error, "Public handle profile lookup failed.");
            return null;
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement prop)
    {
        if (obj.TryGetProperty(name, out prop))
        {
            return true;
        }

        foreach (var candidate in obj.EnumerateObject())
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                prop = candidate.Value;
                return true;
            }
        }

        prop = default;
        return false;
    }

    private static string? ReadString(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static int ReadInt(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) ? val : 0;

    private static string RenderShareLandingHtml(PublicHandleProfileView profile)
    {
        Func<string?, string?> enc = WebUtility.HtmlEncode;
        var sb = new StringBuilder(1024);
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append("<title>").Append(enc(profile.DisplayName)).Append(" (@").Append(enc(profile.Handle)).Append(") · IntoChat</title>");
        sb.Append("<style>body{font-family:system-ui,-apple-system,sans-serif;max-width:760px;margin:40px auto;padding:0 20px;background:#0f1115;color:#f3f4f6}header{display:flex;gap:16px;align-items:center;margin-bottom:24px}.avatar{width:64px;height:64px;border-radius:999px;object-fit:cover;background:#1f2430}.handle{color:#9ca3af;font-size:14px}.bio{color:#d1d5db;margin:8px 0 24px}.card{background:#171a21;border:1px solid #262b36;border-radius:12px;padding:16px;margin-bottom:12px}.meta{color:#9ca3af;font-size:12px;margin-top:8px}.pill{display:inline-block;background:#232938;color:#93c5fd;border-radius:999px;padding:2px 8px;font-size:12px;margin-right:6px}</style></head><body>");
        sb.Append("<header>");
        if (Uri.TryCreate(profile.AvatarUrl, UriKind.Absolute, out var avatarUri) && avatarUri.Scheme is "https" or "http")
        {
            sb.Append("<img class=\"avatar\" src=\"").Append(enc(avatarUri.AbsoluteUri)).Append("\" alt=\"").Append(enc(profile.DisplayName)).Append("\">");
        }
        sb.Append("<div><h1 style=\"margin:0\">").Append(enc(profile.DisplayName)).Append("</h1><div class=\"handle\">@").Append(enc(profile.Handle)).Append("</div></div></header>");
        if (!string.IsNullOrWhiteSpace(profile.Bio))
        {
            sb.Append("<p class=\"bio\">").Append(enc(profile.Bio)).Append("</p>");
        }
        sb.Append("<h2>Published Experiences</h2>");
        if (profile.Experiences.Length == 0)
        {
            sb.Append("<p class=\"handle\">No public experiences published yet.</p>");
        }
        else
        {
            foreach (var exp in profile.Experiences)
            {
                sb.Append("<div class=\"card\"><strong>").Append(enc(exp.Title)).Append("</strong> <span class=\"pill\">v").Append(enc(exp.Version)).Append("</span><span class=\"pill\">").Append(enc(exp.Category)).Append("</span>");
                if (!string.IsNullOrWhiteSpace(exp.Summary))
                {
                    sb.Append("<p style=\"margin:8px 0\">").Append(enc(exp.Summary)).Append("</p>");
                }
                sb.Append("<div class=\"meta\">").Append(enc(exp.ExperienceId)).Append(" · Scripts: ").Append(exp.ScriptCount).Append(" · Specs: ").Append(exp.FeatureCount);
                if (!string.IsNullOrWhiteSpace(exp.Sha256))
                {
                    var shortSha = exp.Sha256.Length > 12 ? exp.Sha256[..12] : exp.Sha256;
                    sb.Append(" · SHA-256: ").Append(enc(shortSha));
                }
                sb.Append("</div></div>");
            }
        }
        sb.Append("</body></html>");
        return sb.ToString();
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

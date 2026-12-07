using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

internal sealed record PublicHandleExperienceCard(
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

internal sealed record PublicHandleProfileView(
    string Handle,
    string DisplayName,
    string Bio,
    string AvatarUrl,
    PublicHandleExperienceCard[] Experiences);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PublicHandleExperienceCard))]
[JsonSerializable(typeof(PublicHandleExperienceCard[]))]
[JsonSerializable(typeof(PublicHandleProfileView))]
internal sealed partial class HandleLandingJsonContext : JsonSerializerContext;

internal sealed class MarketplaceHandleLandingRenderer(
    IGrainFactory grains,
    EdgeAuthority? edge = null,
    ILogger<MarketplaceHandleLandingRenderer>? logger = null) : IHandleLandingRenderer
{
    public const string DefaultCsp = "default-src 'none'; style-src 'unsafe-inline'; img-src https: data:";

    public async Task<HandleLandingResponse> RenderAsync(string normalizedHandle, BrainId brain, bool wantsJson, CancellationToken cancellationToken)
    {
        _ = brain;
        var profile = await ReadProfileAsync(normalizedHandle, cancellationToken).ConfigureAwait(false)
            ?? new PublicHandleProfileView(
                Handle: normalizedHandle,
                DisplayName: normalizedHandle,
                Bio: string.Empty,
                AvatarUrl: string.Empty,
                Experiences: []);

        if (wantsJson)
        {
            return new HandleLandingResponse(
                "application/json; charset=utf-8",
                JsonSerializer.Serialize(profile, HandleLandingJsonContext.Default.PublicHandleProfileView));
        }

        return new HandleLandingResponse("text/html; charset=utf-8", RenderShareLandingHtml(profile), DefaultCsp);
    }

    private async Task<PublicHandleProfileView?> ReadProfileAsync(string normalizedHandle, CancellationToken ct)
    {
        try
        {
            PublicProfileMetadata? meta;
            using (edge?.Enter(edge.Module("apps.marketplace", BrainId.System("system"))))
            {
                meta = await grains.GetGrain<IMarketplace>(IMarketplace.Key)
                    .ReadPublicProfile(normalizedHandle)
                    .WaitAsync(ct)
                    .ConfigureAwait(false);
            }

            if (meta is null)
            {
                return null;
            }

            var cards = (meta.PublishedExperiences ?? [])
                .Where(static exp => !string.IsNullOrWhiteSpace(exp.ExperienceId) && !string.IsNullOrWhiteSpace(exp.Title))
                .Select(exp => new PublicHandleExperienceCard(
                    ExperienceId: exp.ExperienceId,
                    Publisher: string.IsNullOrWhiteSpace(exp.Publisher) ? meta.Handle : exp.Publisher,
                    Version: string.IsNullOrWhiteSpace(exp.Version) ? "1.0.0" : exp.Version,
                    Title: exp.Title,
                    Summary: exp.Summary ?? string.Empty,
                    Icon: string.IsNullOrWhiteSpace(exp.Icon) ? "sparkles" : exp.Icon,
                    Category: string.IsNullOrWhiteSpace(exp.Category) ? "Experience" : exp.Category,
                    Sha256: exp.Sha256 ?? string.Empty,
                    ScriptCount: exp.ScriptCount,
                    FeatureCount: exp.FeatureCount,
                    RequiredContracts: exp.RequiredContracts ?? []))
                .ToArray();

            return new PublicHandleProfileView(
                Handle: string.IsNullOrWhiteSpace(meta.Handle) ? normalizedHandle : meta.Handle,
                DisplayName: string.IsNullOrWhiteSpace(meta.DisplayName) ? normalizedHandle : meta.DisplayName,
                Bio: meta.Bio ?? string.Empty,
                AvatarUrl: meta.AvatarUrl ?? string.Empty,
                Experiences: cards);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Public handle profile lookup failed for {Handle}.", normalizedHandle);
            return null;
        }
    }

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
}

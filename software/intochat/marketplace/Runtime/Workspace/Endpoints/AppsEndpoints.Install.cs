using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Apps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;

internal static partial class AppsEndpoints
{
    private static void MapMarketplace(IEndpointRouteBuilder apps)
    {
        apps.MapPost("/{name}/publish", (string name, INeuronProxies brain) => Respond(async ()
            => EndpointErrorResults.Json(View(await App(brain, name).Publish()), WorkspaceJsonContext.Default.AppViewResponse)));
        apps.MapPost("/install", (AppInstallRequest request, [FromServices] AppInstaller installer, CancellationToken ct) => Install(request, installer, ct));
        apps.MapPost("/{name}/update", (string name, UpdateBody? body, INeuronProxies brain, [FromServices] AppInstaller installer, CancellationToken ct)
            => Update(name, body, brain, installer, ct));
    }

    internal static Task<IResult> Import(SoftwareAppPackage bundle, string? consent, INeuronProxies brain, AppInstaller installer, CancellationToken ct) => Respond(async () =>
    {
        var outcome = await installer.Import(bundle, consent, ct);
        return outcome.Status switch
        {
            AppInstallStatus.Ok => EndpointErrorResults.Json(View(await App(brain, outcome.InstalledName!).Read().WaitAsync(ct)), WorkspaceJsonContext.Default.AppViewResponse),
            AppInstallStatus.NeedsConsent => EndpointErrorResults.Json(
                new AppImportConsentResponse("needsConsent", outcome.Requires, AppConsent.Of(outcome.Requires), outcome.Message),
                WorkspaceJsonContext.Default.AppImportConsentResponse,
                StatusCodes.Status409Conflict),
            _ => Refused(outcome),
        };
    });

    internal static Task<IResult> Install(AppInstallRequest request, AppInstaller installer, CancellationToken ct) => Respond(async () =>
    {
        if (!IsPerson(installer.Caller)) { return EndpointErrorResults.Error(StatusCodes.Status403Forbidden, "Only you can install apps."); }
        ArgumentNullException.ThrowIfNull(request?.Ref);
        var outcome = await installer.Install(request, ct);
        return outcome.Status switch
        {
            AppInstallStatus.Ok => EndpointErrorResults.Json(new AppInstallOkResponse("ok", outcome.InstalledName), WorkspaceJsonContext.Default.AppInstallOkResponse),
            AppInstallStatus.NeedsConsent => EndpointErrorResults.Json(
                new AppInstallConsentResponse("needsConsent", outcome.Requires, outcome.Message),
                WorkspaceJsonContext.Default.AppInstallConsentResponse,
                StatusCodes.Status409Conflict),
            _ => Refused(outcome),
        };
    });

    internal static Task<IResult> Update(string name, UpdateBody? body, INeuronProxies brain, AppInstaller installer, CancellationToken ct) => Respond(async () =>
    {
        if (!IsPerson(installer.Caller)) { return EndpointErrorResults.Error(StatusCodes.Status403Forbidden, "Only you can update apps."); }
        var outcome = await installer.Update(new(name, body?.Consent), ct);
        return outcome.Status switch
        {
            AppInstallStatus.Ok => EndpointErrorResults.Json(View(await App(brain, outcome.InstalledName!).Read().WaitAsync(ct)), WorkspaceJsonContext.Default.AppViewResponse),
            AppInstallStatus.NeedsConsent => EndpointErrorResults.Json(
                new AppUpdateConsentResponse("needsConsent", outcome.Requires, outcome.Latest, outcome.Message),
                WorkspaceJsonContext.Default.AppUpdateConsentResponse,
                StatusCodes.Status409Conflict),
            _ => Refused(outcome),
        };
    });

    internal static IResult Refused(AppInstallOutcome outcome) => outcome.Message == AppInstaller.OwnerOnly
        ? EndpointErrorResults.Json(new AppInstallRefusedResponse("refused", outcome.Message), WorkspaceJsonContext.Default.AppInstallRefusedResponse, StatusCodes.Status403Forbidden)
        : EndpointErrorResults.Json(new AppInstallRefusedResponse("refused", outcome.Message), WorkspaceJsonContext.Default.AppInstallRefusedResponse, StatusCodes.Status409Conflict);

    internal static IResult Icon(string? path, IReadOnlyDictionary<string, string> files, string app)
    {
        if (path is null || !files.TryGetValue(path, out var content))
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, $"{app} has no icon.");
        }
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "text/plain",
        };
        return new InertTextResult(content, type);
    }

    internal static AppViewResponse View(AppSnapshot snapshot, IntoChat.Sdk.UI.View? presentedView = null, IntoChat.Sdk.UI.View? presentedSide = null, long viewRevision = 0L) => new(
        Name: snapshot.Name,
        Manifest: snapshot.Manifest,
        Spec: snapshot.Spec,
        Files: snapshot.Files,
        Settings: snapshot.Settings,
        Connections: snapshot.Connections,
        Version: snapshot.Version,
        Status: snapshot.Status.ToString(),
        Activity: snapshot.Activity,
        Versions: snapshot.Versions,
        PublishedVersion: snapshot.PublishedVersion,
        Origin: snapshot.Origin,
        Edited: snapshot.Edited,
        View: presentedView,
        Side: presentedSide,
        ViewRevision: viewRevision);

    private sealed class InertTextResult(string content, string contentType) : IResult
    {
        public Task ExecuteAsync(HttpContext http)
        {
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Text(content, contentType).ExecuteAsync(http);
        }
    }
}

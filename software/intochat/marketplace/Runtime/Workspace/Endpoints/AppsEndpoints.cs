using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;

internal static partial class AppsEndpoints
{
    internal sealed partial record TextRequest(string? Text);
    internal sealed partial record SettingsRequest(Dictionary<string, string>? Settings, Dictionary<string, string>? Connections);
    internal sealed partial record RollbackRequest(string Version);
    internal sealed partial record RequestBody(string? Operation, string? Input);
    internal sealed partial record UpdateBody(string? Consent);
    internal sealed partial record SignalDispatchRequest(string Signal, string? PayloadJson);
    internal sealed record AppManifestEntryResponse(string Id, string Title, string Kind, string Category, string[] Capabilities, bool Hidden);
    internal sealed record AppManifestResponse(int SchemaVersion, string BrainId, IReadOnlyList<AppManifestEntryResponse> Apps);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var apps = BrainRouteGroups.Brain(endpoints, "/apps").AddEndpointFilter(ModuleRouteGuard.Guard);
        MapPackages(apps);
        MapRuns(apps);
        MapCatalog(apps);
        MapScreens(apps);
        MapMarketplace(apps);
    }

    private static void MapPackages(IEndpointRouteBuilder apps)
    {
        apps.MapPost("/packages/compile", async (AppPackage package, [FromServices] IBehaviorScriptCompiler compiler, CancellationToken ct) =>
        {
            ArgumentNullException.ThrowIfNull(package);
            var compiled = await compiler.CompilePackageAsync(package, ct).ConfigureAwait(false);
            return compiled.Succeeded && compiled.EnrichedPackage is not null
                ? EndpointErrorResults.Json(new PackageCompileResponse(true, [], compiled.EnrichedPackage), WorkspaceJsonContext.Default.PackageCompileResponse)
                : EndpointErrorResults.Json(new PackageCompileResponse(false, compiled.Errors, null), WorkspaceJsonContext.Default.PackageCompileResponse, StatusCodes.Status422UnprocessableEntity);
        });
    }

    private static void MapRuns(IEndpointRouteBuilder apps)
    {
        apps.MapPost("/{name}/signal", (string name, SignalDispatchRequest request, [FromServices] ISandboxRuntimeBridge bridge, CancellationToken ct) => Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Signal);
            var payload = string.IsNullOrWhiteSpace(request.PayloadJson) ? "{}" : request.PayloadJson;
            var result = await bridge.DispatchSignalAsync(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), name, request.Signal, payload, ct).ConfigureAwait(false);
            return result.Error is { Length: > 0 } ? TypedResults.Conflict(result) : TypedResults.Ok(result);
        }));
    }

    private static void MapCatalog(IEndpointRouteBuilder apps)
    {
        apps.MapGet("", (INeuronProxies brain, IBrainObserver kernel, [FromServices] MarketplaceView marketplace, CancellationToken ct) => Respond(() => ListCatalogAsync(brain, kernel, marketplace, ct)));
        apps.MapGet("/manifest", (INeuronProxies brain, IBrainObserver kernel, CancellationToken ct) => Respond(async () => TypedResults.Ok(await BuildManifestAsync(brain, kernel, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct).ConfigureAwait(false))));
        apps.MapGet("/{name}", (string name, INeuronProxies brain, CancellationToken ct) => Respond(() => ReadAppViewAsync(name, brain, ct)));
        apps.MapPut("/{name}/settings", (string name, SettingsRequest request, INeuronProxies brain) => Respond(async () => EndpointErrorResults.Json(View(await App(brain, name).Configure(request?.Settings ?? [], request?.Connections ?? [])), WorkspaceJsonContext.Default.AppViewResponse)));
        apps.MapPost("/{name}/rollback", (string name, RollbackRequest request, INeuronProxies brain) => Respond(async () => { ArgumentException.ThrowIfNullOrWhiteSpace(request?.Version); return EndpointErrorResults.Json(View(await App(brain, name).Rollback(request.Version)), WorkspaceJsonContext.Default.AppViewResponse); }));
        apps.MapGet("/{name}/icon", (string name, INeuronProxies brain, CancellationToken ct) => Respond(async () => { var s = await App(brain, name).Read().WaitAsync(ct); return Icon(s.Manifest.Icon, s.Files, name); }));
        apps.MapGet("/{name}/export", (string name, INeuronProxies brain, CancellationToken ct) => Respond(async () => TypedResults.Ok(await App(brain, name).Export().WaitAsync(ct))));
        apps.MapPost("/import", (SoftwareAppPackage bundle, string? consent, INeuronProxies brain, [FromServices] AppInstaller installer, CancellationToken ct) => Import(bundle, consent, brain, installer, ct));
        apps.MapDelete("/{name}", (string name, [FromServices] AppInstaller installer, CancellationToken ct) => Respond(async () => { _ = await installer.Remove(name, ct); return EndpointErrorResults.Json(new AppDeletedResponse(name), WorkspaceJsonContext.Default.AppDeletedResponse); }));
    }

    private static async Task<IResult> ListCatalogAsync(INeuronProxies brain, IBrainObserver kernel, MarketplaceView marketplace, CancellationToken ct)
    {
        var listings = await marketplace.List(ct).ConfigureAwait(false);
        var items = new List<AppCatalogItemResponse>();
        foreach (var (name, snapshot) in await InstalledApps.Read(brain, kernel, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct).ConfigureAwait(false))
        {
            items.Add(ToCatalogItem(name, snapshot, listings));
        }
        return EndpointErrorResults.Json(items, WorkspaceJsonContext.Default.ListAppCatalogItemResponse);
    }

    private static AppCatalogItemResponse ToCatalogItem(string name, AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings) => new(
        Name: name,
        Title: snapshot.Manifest.Title,
        Description: snapshot.Manifest.Description,
        Status: snapshot.Status.ToString(),
        Version: snapshot.Version,
        Operations: snapshot.Manifest.Operations.Select(static op => op.Name).ToArray(),
        Icon: snapshot.Manifest.Icon,
        PublishedVersion: snapshot.PublishedVersion,
        Origin: snapshot.Origin is { } origin ? new AppCatalogOriginResponse(origin.Publisher, origin.Name, origin.Version) : null,
        Edited: snapshot.Edited,
        UpdateAvailable: InstalledApps.UpdateAvailable(snapshot, listings),
        ShippedUpdate: false);

    private static async Task<IResult> ReadAppViewAsync(string name, INeuronProxies brain, CancellationToken ct)
    {
        var snapshot = await App(brain, name).Read().WaitAsync(ct).ConfigureAwait(false);
        return snapshot.Manifest.Title.Length == 0
            ? throw new KeyNotFoundException($"No app named {name} exists in this brain.")
            : EndpointErrorResults.Json(View(snapshot), WorkspaceJsonContext.Default.AppViewResponse);
    }

    internal static async Task<AppManifestResponse> BuildManifestAsync(INeuronProxies brain, IBrainObserver kernel, string scope, CancellationToken ct)
        => BuildManifestResponse(scope, await InstalledApps.Read(brain, kernel, scope, ct).ConfigureAwait(false));

    internal static AppManifestResponse BuildManifestResponse(string scope, IEnumerable<(string Name, AppSnapshot Snapshot)> snapshots)
    {
        var entries = new List<AppManifestEntryResponse>();
        foreach (var (name, snapshot) in snapshots)
        {
            entries.Add(ToManifestEntry(name, snapshot));
        }
        return new AppManifestResponse(SchemaVersion: 1, BrainId: scope, Apps: entries);
    }

    private static AppManifestEntryResponse ToManifestEntry(string name, AppSnapshot snapshot)
    {
        var isDynamic = string.Equals(snapshot.Manifest.Description, "Dynamic VibeOS app", StringComparison.Ordinal);
        var capabilities = snapshot.Manifest.Operations
            .Select(static op => op.Name)
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        if (isDynamic) { capabilities.Add("dynamic-screen"); }
        if (snapshot.Manifest.Launch == AppLaunch.Windowed) { capabilities.Add("windowed"); }
        return new AppManifestEntryResponse(
            Id: name,
            Title: string.IsNullOrWhiteSpace(snapshot.Manifest.Title) ? name : snapshot.Manifest.Title,
            Kind: isDynamic ? "dynamic" : "installed",
            Category: string.IsNullOrWhiteSpace(snapshot.Manifest.Category) ? "Workspace" : snapshot.Manifest.Category,
            Capabilities: [.. capabilities],
            Hidden: false);
    }

    internal static Task<IResult> Respond(Func<Task<IResult>> handler) => EndpointErrorResults.RespondAsync(handler);

    internal static bool IsPerson(IntoChat.Sdk.Identity.Access.Caller? caller) => caller?.Actor is IntoChat.Sdk.Identity.Access.Actor.Person;

    private static string AppKey(string name) => HostAppRef.Of(new BrainId(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()), name).Key;

    private static IApp App(INeuronProxies brain, string name) => brain.Get<IApp>(AppKey(name));
}

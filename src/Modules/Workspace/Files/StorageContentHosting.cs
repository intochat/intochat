using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Storage;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Apps;

internal sealed record OverwriteAnswer(bool Approve);

internal sealed record WorkspaceLocateResponse(
    string Path,
    string Name,
    string Folder,
    string? Id,
    string? Content,
    string Ticket,
    string Overwrites);

internal sealed record OverwriteDecisionResponse(bool Approved);

internal sealed class StorageContentSurface : IModuleHttpSurface
{
    public void Map(IEndpointRouteBuilder brainGroup) => StorageContentHosting.Map(brainGroup);
}

internal static class StorageContentHosting
{
    public static void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddModuleHttpSurface<StorageContentSurface>();
        services.AddDataProtection();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<UploadPlanBook>();
        services.TryAddSingleton<ContentUploadLog>();
        services.TryAddSingleton(sp => new StorageContentGateway(
            (brain, key, ct) => Storage(sp, brain, key, ct),
            sp.GetRequiredService<UploadPlanBook>(),
            sp.GetRequiredService<ContentUploadLog>(),
            sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<TimeProvider>(),
            new PersonContentAuthorizer(sp)));
    }

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var hosted = endpoints.MapGroup("").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        hosted.AddEndpointFilter(ActInTheRoutesBrain);
        StorageContentEndpoints.Map(hosted);
        BrainRoutes.Group(hosted, "/storage").MapPost("/{storage}/overwrites/{planId}", Answer);
        BrainRoutes.Group(hosted, "/workspace").MapGet("/item", Locate);
    }

    private static async Task<IResult> Locate(HttpContext http, string brainId, string? path)
    {
        if (HttpCaller.Current(http) is not { Actor: Actor.Person }) { return TypedResults.StatusCode(StatusCodes.Status403Forbidden); }
        (string Mount, string Relative) parsed;
        try { parsed = BrainWorkspaceFiles.ParsePath(path ?? ""); }
        catch (ArgumentException) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "That path is not a valid VFS path."); }
        if (parsed.Relative.Length == 0) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "The path names no file."); }

        var brain = new BrainId(brainId);
        var files = new BrainWorkspaceFiles(http.RequestServices.GetRequiredService<ICapabilityBroker>(), brain);
        var slash = parsed.Relative.LastIndexOf('/');
        var (folderPath, name) = slash < 0 ? ("", parsed.Relative) : (parsed.Relative[..slash], parsed.Relative[(slash + 1)..]);
        try
        {
            var (key, resolvedStorage) = await files.ResolveConnection(parsed.Mount, http.RequestAborted).ConfigureAwait(false);
            var folder = await BrainWorkspaceFiles.Walk(resolvedStorage, parsed.Mount, folderPath, http.RequestAborted).ConfigureAwait(false);
            if (folder is not { Kind: ItemKind.Folder }) { return EndpointErrorResults.Error(StatusCodes.Status404NotFound, "The folder of that path does not exist."); }
            var file = await BrainWorkspaceFiles.Child(resolvedStorage, folder.Id, name, http.RequestAborted).ConfigureAwait(false);
            if (file is { Kind: ItemKind.Folder }) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "That path is a folder."); }

            var storage = "/brains/" + Uri.EscapeDataString(brainId) + "/storage/" + StorageContentEndpoints.Segment(key);
            return TypedResults.Json(
                new WorkspaceLocateResponse(
                    BrainWorkspaceFiles.Stored(parsed.Mount, parsed.Relative), name, folder.Id.Value, file?.Id.Value,
                    file is null ? null : StorageContentEndpoints.ContentPath(brainId, key, file.Id.Value),
                    storage + "/items/" + StorageContentEndpoints.Escape(folder.Id.Value) + "/upload-ticket?name=" + Uri.EscapeDataString(name),
                    storage + "/overwrites/"),
                WorkspaceJsonContext.Default.WorkspaceLocateResponse);
        }
        catch (InvalidOperationException)
        {
            return TypedResults.Text($"This brain's {parsed.Mount} storage is not available.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static IResult Answer(HttpContext http, string brainId, string storage, string planId, OverwriteAnswer answer)
    {
        var caller = HttpCaller.Current(http);
        if (caller is null || !string.Equals(caller.Brain.Value, brainId, StringComparison.Ordinal) || !caller.IsPersonInPerson(caller.Brain)
            || !StorageContentEndpoints.TryKey(storage, out var key))
        {
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        }

        var book = http.RequestServices.GetRequiredService<UploadPlanBook>();
        if (book.Find(planId) is not { } parked || parked.Brain != brainId || parked.Storage != key || parked.Outcome is not null)
        {
            return EndpointErrorResults.Error(StatusCodes.Status404NotFound, "No overwrite of that file is waiting.");
        }

        book.MarkStarted(planId);
        if (!answer.Approve)
        {
            book.Deny(planId);
            return TypedResults.Json(new OverwriteDecisionResponse(false), WorkspaceJsonContext.Default.OverwriteDecisionResponse);
        }
        return book.Approve(planId, caller)
            ? TypedResults.Json(new OverwriteDecisionResponse(true), WorkspaceJsonContext.Default.OverwriteDecisionResponse)
            : TypedResults.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static async ValueTask<object?> ActInTheRoutesBrain(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.Request.RouteValues["brainId"] is not string brainId || !BrainId.IsValid(brainId)
            || HttpCaller.Current(http) is not { Actor: Actor.Person } current
            || http.RequestServices.GetService<EdgeAuthority>() is not { } edge)
        {
            return await next(context).ConfigureAwait(false);
        }
        using var entered = edge.Enter(edge.ActingIn(current, new BrainId(brainId)));
        var result = await next(context).ConfigureAwait(false);
        if (result is not IResult response) { return result; }
        await response.ExecuteAsync(http).ConfigureAwait(false);
        return Results.Empty;
    }

    private static async Task<IStorage> Storage(IServiceProvider services, BrainId brain, string key, CancellationToken ct)
    {
        var connections = await services.GetRequiredService<ICapabilityBroker>().ResolveAll<IStorage>(brain, ct).ConfigureAwait(false);
        return connections.FirstOrDefault(connection => string.Equals(connection.ConnectionKey, key, StringComparison.Ordinal))?.Capability
            ?? throw new NotFound(new ItemId(key));
    }

    private sealed class PersonContentAuthorizer(IServiceProvider services) : IStorageContentAuthorizer
    {
        public Task Authorise(BrainId brain, string storageKey, ItemId item, CancellationToken ct)
        {
            var caller = services.GetService<ICallerAmbient>()?.Current;
            if (caller is not { Actor: Actor.Person } || caller.Brain != brain || !storageKey.StartsWith(brain.Value + "/", StringComparison.Ordinal))
            {
                throw new Denied(item);
            }
            return Task.CompletedTask;
        }
    }
}

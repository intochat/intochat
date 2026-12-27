using IntoChat.Software.UI.Internal.Shell.Screens;
using IntoChat.Software.UI.Internal;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using HostSafeRelativePath = IntoChat.Sdk.Storage.SafeRelativePath;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal static partial class AppUiEndpoints
{
    internal static JsonSerializerOptions ViewJson => UiShellJsonContext.Default.Options;

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var apps = BrainRouteGroups.Brain(endpoints, "/apps").AddEndpointFilter(ModuleRouteGuard.Guard);
        apps.MapPost("/connect", async ([FromServices] IEnumerable<IUiRootProvider> providers, CancellationToken ct) =>
        {
            var provider = providers.SingleOrDefault();
            return OkJson(
                new ConnectResponse(provider is null ? null : await provider.Connect(ct), provider?.ActivationApp, provider?.ShellMode),
                UiShellJsonContext.Default.ConnectResponse);
        });
        apps.MapGet("/node", (HttpContext http, string kind, string name, INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<IResourceGrantStore> grantStores,
            [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => ReadNode(kind, name, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, loggerFactory.CreateLogger(typeof(AppUiEndpoints)),
                hosted.FirstOrDefault(), HttpCaller.Current(http), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), grantStores.FirstOrDefault()));
        apps.MapGet("/{name}/children/{**path}", (HttpContext http, string name, string path, INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<IResourceGrantStore> grantStores,
            [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => ReadChild(name, path, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http), hosted.FirstOrDefault(),
                loggerFactory.CreateLogger(typeof(AppUiEndpoints)), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), grantStores.FirstOrDefault()));

        MapScreens(apps);
        MapBrainRoutes(endpoints);
    }

    internal static string? ScreenAlias(string scope, string name) => ScreenViewResolver.ScreenAlias(scope, name);
    internal static string? UnitAlias(string scope, string name) => ScreenViewResolver.UnitAlias(scope, name);
    internal static bool OwnsUi(string scope, string name) => ScreenViewResolver.OwnsUi(scope, name);

    internal static bool TryParseForeignScreenAddress(
        string scope, string address, out BrainId targetBrain, out string screenType, out string screenKey)
    {
        targetBrain = default;
        screenType = string.Empty;
        screenKey = "default";
        if (string.IsNullOrWhiteSpace(address)) { return false; }

        var parts = address.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts.Length > 5 || !string.Equals(parts[1], "apps", StringComparison.Ordinal)) { return false; }

        var rawBrain = parts[0];
        if (!BrainId.IsValid(rawBrain) || string.Equals(rawBrain, scope, StringComparison.Ordinal) || !HostSafeRelativePath.TryParse(parts[2], out _))
        {
            return false;
        }

        var rawKey = ParseForeignScreenKey(parts);
        if (rawKey is null || !HostSafeRelativePath.TryParse(rawKey, out _)) { return false; }

        targetBrain = new BrainId(rawBrain);
        screenType = parts[2];
        screenKey = rawKey;
        return true;
    }

    internal static async Task<NeuronId> ResolveGuestShareableScreenAsync(
        Caller? caller, BrainId targetBrain, string screenType, string screenKey,
        bool requireEditor, IHostedNeuronTypes? hostedNeurons, CancellationToken ct,
        IResourceGrantStore? grants = null)
    {
        if (caller?.For?.Principal is not { Length: > 0 } || caller.For.Account is not { Length: > 0 } account)
        {
            throw new UnauthorizedAccessException("Only a signed-in person may access a shared mini-app.");
        }
        if (hostedNeurons is null)
        {
            throw new UnauthorizedAccessException("Hosted neuron type catalog is required to verify [Shareable] cross-brain mini-app access.");
        }

        var (resolvedType, screenClass) = ResolveForeignScreenClass(screenType.Trim(), hostedNeurons);
        SharedRoomAgentPolicy.ValidateShareableScreenClass(screenType.Trim(), screenClass, "cross-brain guest access");

        var screenId = new NeuronId(targetBrain, resolvedType, screenKey.Trim());
        var grantRole = grants is null
            ? null
            : await grants.GetRoleAsync(screenId, new IntoChat.Sdk.Identity.AccountId(account), ct).WaitAsync(ct);
        if (grantRole is null) { throw new UnauthorizedAccessException($"Caller '{account}' has no active grant for shared mini-app '{screenId}'."); }
        if (requireEditor && grantRole != AccessRole.Editor) { throw new UnauthorizedAccessException($"Caller '{account}' does not have editor permission on shared mini-app '{screenId}'."); }
        return screenId;
    }

    internal static string? UnitError(PublishedView? view, TraceEntry? failing)
    {
        if (view is null) { return "This unit has not published a view."; }
        if (failing is null) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(failing.Payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return "The last reaction failed."; }
            var function = doc.RootElement.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() ?? "" : "";
            var dot = function.LastIndexOf('.');
            var method = dot >= 0 ? function[(dot + 1)..] : function;
            var message = doc.RootElement.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String ? msg.GetString() ?? "" : "";
            return method.Length == 0 ? "The last reaction failed." : $"{method} failed: {message}";
        }
        catch (JsonException) { return "The last reaction failed."; }
    }

    private static void MapBrainRoutes(IEndpointRouteBuilder endpoints)
    {
        var brainRoutes = BrainRouteGroups.Brain(endpoints).AddEndpointFilter(ModuleRouteGuard.Guard);
        brainRoutes.MapGet("/apps/desktop/projection", (HttpContext http, INeuronProxies brain,
            [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => ReadDesktopProjection(brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http), loggerFactory.CreateLogger(typeof(AppUiEndpoints))))
            .WithMetadata(GuestSurface.Door.Instance);
        brainRoutes.MapPost("/workspace/command", (HttpContext http, WorkspaceCommandRequest input, INeuronProxies brain, CancellationToken ct)
            => ExecuteWorkspaceCommand(input, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapPost("/companion/mascot", (HttpContext http, CompanionMascotRequest input, INeuronProxies brain, CancellationToken ct)
            => SelectCompanionMascot(input, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapPost("/companion/enabled", (HttpContext http, CompanionEnabledRequest input, INeuronProxies brain, CancellationToken ct)
            => SetCompanionEnabled(input, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapGet("/compute", (HttpContext http, INeuronProxies brain, CancellationToken ct)
            => ReadComputeSummary(brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http)));
        brainRoutes.MapPost("/act", (HttpContext http, ActRequest input, INeuronProxies brain,
            [FromServices] IEnumerable<IHostedAppTypes> hosted, [FromServices] IEnumerable<IScreenTargetResolver> resolvers,
            [FromServices] IEnumerable<IHostedNeuronTypes> hostedNeurons, [FromServices] IEnumerable<IResourceGrantStore> grantStores,
            [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
            => Act(input, brain, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), ct, HttpCaller.Current(http), hosted.FirstOrDefault(),
                loggerFactory.CreateLogger(typeof(AppUiEndpoints)), resolvers.FirstOrDefault(), hostedNeurons.FirstOrDefault(), grantStores.FirstOrDefault()));
    }

    private static IResult OkJson<T>(T? value, JsonTypeInfo<T> typeInfo)
        => TypedResults.Json(value, typeInfo, statusCode: StatusCodes.Status200OK);

    private static IResult ErrorJson(int statusCode, string error, string? reason = null)
        => TypedResults.Json(new UiErrorResponse(error, reason), UiShellJsonContext.Default.UiErrorResponse, statusCode: statusCode);

    private static async Task<IResult> RespondUiAsync(Func<Task<IResult>> handler)
    {
        try { return await handler(); }
        catch (InvalidOperationException error) { return ErrorJson(StatusCodes.Status409Conflict, error.Message); }
        catch (UnauthorizedAccessException error) { return ErrorJson(StatusCodes.Status403Forbidden, error.Message); }
        catch (KeyNotFoundException error) { return ErrorJson(StatusCodes.Status404NotFound, error.Message); }
        catch (Exception error) when (error is ArgumentException or InvalidDataException) { return ErrorJson(StatusCodes.Status422UnprocessableEntity, error.Message); }
    }

    private static string? ParseForeignScreenKey(string[] parts)
    {
        if (parts.Length == 3) { return "default"; }
        if (parts.Length == 4) { return string.Equals(parts[3], "view", StringComparison.Ordinal) ? "default" : parts[3]; }
        return string.Equals(parts[4], "view", StringComparison.Ordinal) ? parts[3] : null;
    }

    private static (string ResolvedType, Type? ScreenClass) ResolveForeignScreenClass(string normalizedType, IHostedNeuronTypes hostedNeurons)
    {
        var appPrefixedType = normalizedType.Contains('.', StringComparison.Ordinal) ? normalizedType : "app." + normalizedType;
        if (hostedNeurons.TryGetNeuronClass(normalizedType, out var directClass) && directClass is not null) { return (normalizedType, directClass); }
        if (hostedNeurons.TryGetNeuronClass(appPrefixedType, out var prefixedClass) && prefixedClass is not null) { return (appPrefixedType, prefixedClass); }
        return (normalizedType, null);
    }

    private static string SanitizeLogValue(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
}

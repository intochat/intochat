using IntoChat.OS.Brains;
using IntoChat.OS.Capabilities.Connections;
using IntoChat.OS.Capabilities.Connections.Catalog;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Host.Orleans;
using IntoChat.OS.Modules.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static partial class GmailWebhook
{
    public static void Map(IEndpointRouteBuilder endpoints)
        => endpoints.MapPost(GmailHosting.WatchPath + "/{brainId}", HandleAsync).WithTags("IntoChat.OS.Kernel").AllowAnonymous();

    private static async Task<IResult> HandleAsync(
        string brainId, HttpRequest request, IGmailPushAuthenticator authenticator,
        IBrainOwnerDispatch dispatch, IServiceProvider plain, ILogger<IntoChat.OS.Modules.Plugins.PluginsModule> logger, CancellationToken ct)
    {
        if (!await authenticator.AuthenticateAsync(request, ct)) { return Results.Unauthorized(); }
        if (!BrainScope.IsValidId(brainId)) { return Results.NotFound(); }
        var (envelope, failure) = await HttpProblems.ReadValidatedAsync(request, new GmailPubSubValidator(), PluginsWebJsonContext.Default.GmailPubSubPush, GmailPubSub.MaxEnvelopeBytes, ct);
        if (failure is not null) { return failure; }
        if (!GmailPubSub.TryUnwrap(envelope!, out var push)) { return Results.BadRequest(); }
        return await DispatchPushAsync(brainId, push, dispatch, plain, logger, ct);
    }

    private static async Task<IResult> DispatchPushAsync(
        string brainId, GmailWatchPush push, IBrainOwnerDispatch dispatch, IServiceProvider plain, ILogger logger, CancellationToken ct)
    {
        var accepted = false;
        var duplicate = false;
        var retryable = false;
        var found = await dispatch.RunAsync(brainId, brainId + "/gmail-push", async () =>
        {
            var catalog = await SiloNeurons.Get<IConnectionCatalog>(plain, IConnectionCatalog.Key(brainId)).Read();
            foreach (var row in catalog.Rows)
            {
                if (ConnectionKeys.Parse(row.Key).ConnectorId != GmailHosting.Gmail.Id) { continue; }
                var outcome = await TryDeliverToConnectionAsync(brainId, row.Key, push, dispatch, plain, logger, ct);
                accepted |= outcome == GmailPushAcceptance.Accepted;
                duplicate |= outcome == GmailPushAcceptance.Duplicate;
                retryable |= outcome == GmailPushAcceptance.Retryable;
            }
        }, cancellationToken: ct);
        if (!found) { return Results.NotFound(); }
        return retryable ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : accepted ? Results.Accepted() : duplicate ? Results.Ok() : Results.NoContent();
    }

    private static async Task<GmailPushAcceptance> TryDeliverToConnectionAsync(
        string brainId, string key, GmailWatchPush push, IBrainOwnerDispatch dispatch, IServiceProvider plain, ILogger logger, CancellationToken ct)
    {
        try
        {
            var result = GmailPushAcceptance.Ignored;
            await dispatch.RunAsync(brainId, key, async () => result = await SiloNeurons.Get<IGmailInbound>(plain, key).AcceptWatchPush(push), cancellationToken: ct);
            return result;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnPushDeliveryFailed(logger, error.GetType().Name);
            return GmailPushAcceptance.Retryable;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gmail push delivery could not be completed ({FailureType}).")]
    private static partial void WarnPushDeliveryFailed(ILogger logger, string failureType);
}

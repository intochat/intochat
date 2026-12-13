using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Google.Gmail;

internal static class GmailWebhook
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(GmailModule.WatchPath + "/{brainId}", HandleAsync)
            .WithTags("IntoChat.OS.Kernel")
            .AllowAnonymous();
    }

    private static async Task<IResult> HandleAsync(
        string brainId,
        HttpRequest request,
        IGmailPushAuthenticator authenticator,
        IBrainOwnerDispatch dispatch,
        IServiceProvider plain,
        ILogger<GmailModule> logger,
        CancellationToken ct)
    {
        if (!await authenticator.AuthenticateAsync(request, ct)) { return Results.Unauthorized(); }
        if (!BrainScope.IsValidId(brainId)) { return Results.NotFound(); }
        var (envelope, failure) = await HttpProblems.ReadValidatedAsync(request, new GmailPubSubValidator(), IntoChat.OS.Modules.Plugins.PluginsWebJsonContext.Default.GmailPubSubPush, GmailPubSub.MaxEnvelopeBytes, ct);
        if (failure is not null) { return failure; }
        if (!GmailPubSub.TryUnwrap(envelope!, out var push)) { return Results.BadRequest(); }
        var accepted = false;
        var duplicate = false;
        var retryable = false;
        var found = await dispatch.RunAsync(brainId, brainId + "/gmail-push", async () =>
        {
            var catalog = await SiloNeurons.Get<DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog>(plain, DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog.Key(brainId)).Read();
            foreach (var row in catalog.Rows)
            {
                var key = row.Key;
                if (ConnectionKeys.Parse(key).ConnectorId != GmailModule.Gmail.Id) { continue; }
                try
                {
                    await dispatch.RunAsync(brainId, key, async () =>
                    {
                        var result = await SiloNeurons.Get<IGmailInbound>(plain, key).AcceptWatchPush(push);
                        accepted |= result == GmailPushAcceptance.Accepted;
                        duplicate |= result == GmailPushAcceptance.Duplicate;
                        retryable |= result == GmailPushAcceptance.Retryable;
                    }, cancellationToken: ct);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogWarning("Gmail push delivery could not be completed ({FailureType}).", error.GetType().Name);
                    retryable = true;
                }
            }
        }, cancellationToken: ct);
        if (!found) { return Results.NotFound(); }
        return retryable ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : accepted ? Results.Accepted() : duplicate ? Results.Ok() : Results.NoContent();
    }
}

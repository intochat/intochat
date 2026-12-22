using System.Text;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal static partial class SandboxEdgeEndpoints
{
    internal sealed partial record EdgeSignalAck(bool Forwarded, string Signal);
    internal sealed partial record EdgeLogAck(bool Logged);
    internal sealed partial record EdgeStreamError(string Error);
    internal sealed partial record EdgeInvokeOutcome(int StatusCode, SandboxInvokeResponse Response);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/edge/sandbox").AllowAnonymous();
        group.MapPost("/invoke", HandleInvokeAsync);
        group.MapPost("/signals", HandleSignalAsync);
        group.MapPost("/logs", HandleLog);
    }

    private static async Task<IResult> HandleInvokeAsync(
        HttpContext httpContext,
        SandboxInvokeRequest request,
        [FromServices] AppTokenService tokens,
        [FromServices] IServiceProvider services,
        [FromServices] ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (!TryAuthenticate(httpContext.Request, tokens, out var identity))
        {
            return Results.Unauthorized();
        }

        if (AcceptsNdjson(httpContext.Request))
        {
            var logger = loggers.CreateLogger("IntoChat.OS.Sandbox.Invoke");
            var streamed = await TryStreamInvokeEdgeAsync(httpContext, identity, request, services, logger, ct).ConfigureAwait(false);
            if (streamed is not null)
            {
                return streamed;
            }
        }

        var outcome = await InvokeEdgeAsync(identity, request, services, ct).ConfigureAwait(false);
        return Results.Json(outcome.Response, SandboxWireJsonContext.Default.SandboxInvokeResponse, statusCode: outcome.StatusCode);
    }

    private static async Task<IResult> HandleSignalAsync(
        HttpRequest httpRequest,
        SandboxSignalRequest request,
        [FromServices] AppTokenService tokens,
        [FromServices] ISandboxRuntimeBridge bridge,
        [FromServices] IServiceProvider services,
        [FromServices] ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity))
        {
            return Results.Unauthorized();
        }

        await bridge.ForwardSignalAsync(identity.BrainId, request.SignalName, request.PayloadJson, ct).ConfigureAwait(false);
        return Results.Json(new EdgeSignalAck(true, request.SignalName), SandboxEdgeJsonContext.Default.EdgeSignalAck);
    }

    private static IResult HandleLog(
        HttpRequest httpRequest,
        SandboxLogRequest request,
        [FromServices] AppTokenService tokens,
        [FromServices] ILoggerFactory loggers)
    {
        if (!TryAuthenticate(httpRequest, tokens, out var identity))
        {
            return Results.Unauthorized();
        }

        loggers.CreateLogger("IntoChat.OS.Sandbox.AppLog").LogInformation(
            "[{BrainId}/{AppKey}] ({TimestampUtc}) {Message}",
            identity.BrainId, identity.AppKey, request.TimestampUtc, request.Message);
        return Results.Json(new EdgeLogAck(true), SandboxEdgeJsonContext.Default.EdgeLogAck);
    }
}

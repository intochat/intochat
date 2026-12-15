using DigitalBrain.Brains;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Accounts;

/// <summary>
/// Produces a structured HTTP 428 Precondition Required response when an ephemeral brain attempts an operation
/// that requires claiming the workspace into durable persistent storage.
/// </summary>
public static class ClaimPromptResult
{
    public const string ClaimEndpoint = "/identity/claim";

    public static IResult FromDecision(CapabilityDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return Results.Json(
            new ClaimPromptPayload(
                decision.Code,
                true,
                decision.Capability.ToString(),
                decision.Resource,
                decision.Message,
                decision.RemainingTurns,
                ClaimEndpoint),
            IdentityJsonContext.Default.ClaimPromptPayload,
            statusCode: StatusCodes.Status428PreconditionRequired);
    }
}

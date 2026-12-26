using System.Text.Json.Serialization.Metadata;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Endpoints;

internal sealed record WorkspaceErrorResponse(string Error, string? Reason = null);

internal sealed record RuleViolationResponse(
    string Operation,
    string[] Rules,
    string[] Messages);

internal static class EndpointErrorResults
{
    public static IResult Json<T>(T value, JsonTypeInfo<T> typeInfo, int statusCode = StatusCodes.Status200OK)
        => TypedResults.Json(value, typeInfo, statusCode: statusCode);

    public static IResult Error(int statusCode, string error, string? reason = null)
        => TypedResults.Json(
            new WorkspaceErrorResponse(error, reason),
            WorkspaceJsonContext.Default.WorkspaceErrorResponse,
            statusCode: statusCode);

    public static async Task<IResult> RespondAsync(Func<Task<IResult>> handler)
    {
        try
        {
            return await handler().ConfigureAwait(false);
        }
        catch (RuleViolationException error)
        {
            return TypedResults.Json(
                new RuleViolationResponse(error.Rejected.Operation, error.Rejected.Rules, error.Rejected.Messages),
                WorkspaceJsonContext.Default.RuleViolationResponse,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidOperationException error)
        {
            return Error(StatusCodes.Status409Conflict, error.Message);
        }
        catch (UnauthorizedAccessException error)
        {
            return Error(StatusCodes.Status403Forbidden, error.Message);
        }
        catch (KeyNotFoundException error)
        {
            return Error(StatusCodes.Status404NotFound, error.Message);
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException)
        {
            return Error(StatusCodes.Status422UnprocessableEntity, error.Message);
        }
    }
}

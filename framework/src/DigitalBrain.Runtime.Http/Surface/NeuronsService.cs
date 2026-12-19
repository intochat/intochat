using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Http.Surface;

public static class NeuronsService
{
    public sealed record NeuronCallRequest(string Contract, string Key, string Method, JsonElement[]? Arguments);

    public const int MaximumCallBodyBytes = 1024 * 1024;

    private static readonly Action<ILogger, Exception?> LogCallFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, nameof(Call)), "Neuron call failed");

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = BrainRoutes.Group(endpoints, "/neurons");
        group.MapPost("/call", Call);
    }

    private static async Task<IResult> Call(HttpContext http, string brainId, NeuronSurface surface, ILogger<NeuronSurface> logger)
    {
        var (request, failure) = await HttpProblems.ReadAsync(http.Request, ProblemJson.Default.NeuronCallRequest, maxBodyBytes: MaximumCallBodyBytes).ConfigureAwait(false);
        if (failure is not null) { return failure; }
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var args = request.Arguments is null ? "[]" : JsonSerializer.Serialize(request.Arguments, ProblemJson.Default.JsonElementArray);
            var result = await surface.Call(brainId, request.Contract, request.Key, request.Method, args, http.RequestAborted);
            return result is { } json ? Results.Json(json, ProblemJson.Default.JsonElement) : Results.NoContent();
        }
        catch (ArgumentException error) { return Results.Json(new ErrorBody(error.Message), ProblemJson.Default.ErrorBody, statusCode: StatusCodes.Status400BadRequest); }
        catch (UnauthorizedAccessException) { return Results.Forbid(); }
        catch (KeyNotFoundException error) { return Results.Json(new ErrorBody(error.Message), ProblemJson.Default.ErrorBody, statusCode: StatusCodes.Status404NotFound); }
        catch (Exception error)
        {
            LogCallFailed(logger, error);
            return Results.Problem("The neuron call failed.", statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}

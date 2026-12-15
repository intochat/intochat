using DigitalBrain.Neurons;
using System.Text.Json;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Http.Surface;

/// <summary>
/// Exposes HTTP endpoint surface for dispatching neuron calls.
/// </summary>
public static class NeuronsService
{
    public sealed record NeuronCallRequest(string Contract, string Key, string Method, JsonElement[]? Arguments);

    /// <summary>The largest neuron call body the HTTP edge accepts, in bytes. Transport limits belong to the ingress, not to the binder.</summary>
    public const int MaximumCallBodyBytes = 1024 * 1024;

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
        catch (ArgumentException error)
        {
            return Results.Json(new ErrorBody(error.Message), ProblemJson.Default.ErrorBody, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }
        catch (KeyNotFoundException error)
        {
            return Results.Json(new ErrorBody(error.Message), ProblemJson.Default.ErrorBody, statusCode: StatusCodes.Status404NotFound);
        }
        catch (Exception error)
        {
            LogCallFailed(logger, error);
            return Results.Problem("The neuron call failed.", statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static readonly Action<ILogger, Exception?> LogCallFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, nameof(Call)), "Neuron call failed");
}

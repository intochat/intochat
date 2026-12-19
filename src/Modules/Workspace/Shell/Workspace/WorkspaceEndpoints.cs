using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.Flutter.Workspace;

internal sealed record WorkspaceConflictResponse(string Error, long CurrentRevision);

internal static class WorkspaceEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var brain = BrainRouteGroups.Brain(endpoints);
        brain.MapGet("", (INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => EndpointErrorResults.Json(await Workspace(intoChatOS).Read().WaitAsync(ct), WorkspaceJsonContext.Default.WorkspaceState)));
        brain.MapPost("/show", (NeuronCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => EndpointErrorResults.Json(await Workspace(intoChatOS).Show(input.App, input.OperationId, input.ExpectedRevision).WaitAsync(ct), WorkspaceJsonContext.Default.WorkspaceState)));
        brain.MapPost("/back", (NavigationCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => EndpointErrorResults.Json(await Workspace(intoChatOS).Back(input.OperationId, input.ExpectedRevision).WaitAsync(ct), WorkspaceJsonContext.Default.WorkspaceState)));
        brain.MapPost("/home", (NavigationCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => EndpointErrorResults.Json(await Workspace(intoChatOS).Home(input.OperationId, input.ExpectedRevision).WaitAsync(ct), WorkspaceJsonContext.Default.WorkspaceState)));
        brain.MapPost("/close", (NeuronCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => EndpointErrorResults.Json(await Workspace(intoChatOS).Close(input.App, input.OperationId, input.ExpectedRevision).WaitAsync(ct), WorkspaceJsonContext.Default.WorkspaceState)));
        brain.MapPost("/reports", (ProblemReportInput input, INeuronProxies intoChatOS, CancellationToken ct) => ProblemReportEndpoint.File(input, intoChatOS, ct));
    }

    private static IWorkspace Workspace(INeuronProxies intoChatOS) => intoChatOS.Get<IWorkspace>(IWorkspace.Key(BrainScope.CurrentId()));

    private static async Task<IResult> Respond(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (RevisionConflictException error)
        {
            return TypedResults.Json(
                new WorkspaceConflictResponse(error.Message, error.CurrentRevision),
                WorkspaceJsonContext.Default.WorkspaceConflictResponse,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidOperationException error) { return EndpointErrorResults.Error(StatusCodes.Status409Conflict, error.Message); }
        catch (KeyNotFoundException) { return EndpointErrorResults.Error(StatusCodes.Status404NotFound, "The requested workspace item was not found."); }
        catch (ArgumentException error) { return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, error.Message); }
        catch (TimeoutException) { return TypedResults.Problem("The workspace operation timed out. Refresh before retrying.", statusCode: StatusCodes.Status503ServiceUnavailable); }
    }

    internal sealed record NeuronCommand(string App, string OperationId, long ExpectedRevision);
    internal sealed record NavigationCommand(string OperationId, long ExpectedRevision);
}

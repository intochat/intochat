using IntoChat.Software.UI.Internal.Shell.Shared;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.UI.Internal.Shell.Workspace;

internal sealed record WorkspaceConflictResponse(string Error, long CurrentRevision);

internal static class WorkspaceEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var brain = BrainRouteGroups.Brain(endpoints);
        brain.MapGet("", (INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => TypedResults.Json(await Workspace(intoChatOS).Read().WaitAsync(ct), UiShellJsonContext.Default.WorkspaceState)));
        brain.MapPost("/show", (NeuronCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => TypedResults.Json(await Workspace(intoChatOS).Show(input.App, input.OperationId, input.ExpectedRevision).WaitAsync(ct), UiShellJsonContext.Default.WorkspaceState)));
        brain.MapPost("/back", (NavigationCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => TypedResults.Json(await Workspace(intoChatOS).Back(input.OperationId, input.ExpectedRevision).WaitAsync(ct), UiShellJsonContext.Default.WorkspaceState)));
        brain.MapPost("/home", (NavigationCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => TypedResults.Json(await Workspace(intoChatOS).Home(input.OperationId, input.ExpectedRevision).WaitAsync(ct), UiShellJsonContext.Default.WorkspaceState)));
        brain.MapPost("/close", (NeuronCommand input, INeuronProxies intoChatOS, CancellationToken ct)
            => Respond(async () => TypedResults.Json(await Workspace(intoChatOS).Close(input.App, input.OperationId, input.ExpectedRevision).WaitAsync(ct), UiShellJsonContext.Default.WorkspaceState)));
    }

    private static IWorkspace Workspace(INeuronProxies intoChatOS) => intoChatOS.Get<IWorkspace>(IWorkspace.Key(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()));

    private static async Task<IResult> Respond(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (RevisionConflictException error)
        {
            return TypedResults.Json(
                new WorkspaceConflictResponse(error.Message, error.CurrentRevision),
                UiShellJsonContext.Default.WorkspaceConflictResponse,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidOperationException error) { return ErrorJson(StatusCodes.Status409Conflict, error.Message); }
        catch (KeyNotFoundException) { return ErrorJson(StatusCodes.Status404NotFound, "The requested workspace item was not found."); }
        catch (ArgumentException error) { return ErrorJson(StatusCodes.Status400BadRequest, error.Message); }
        catch (TimeoutException) { return TypedResults.Problem("The workspace operation timed out. Refresh before retrying.", statusCode: StatusCodes.Status503ServiceUnavailable); }
    }

    private static IResult ErrorJson(int statusCode, string error)
        => TypedResults.Json(new UiErrorResponse(error), UiShellJsonContext.Default.UiErrorResponse, statusCode: statusCode);

    internal sealed record NeuronCommand(string App, string OperationId, long ExpectedRevision);
    internal sealed record NavigationCommand(string OperationId, long ExpectedRevision);
}

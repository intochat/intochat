using IntoChat.Modules.Apps;
using IntoChat.Runtime;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Modules.Flutter.Workspace;

internal static class ProblemReportEndpoint
{
    public static async Task<IResult> File(ProblemReportInput input, INeuronProxies brain, CancellationToken ct)
    {
        if (!BrainId.IsValid(input.IntentId) || string.IsNullOrWhiteSpace(input.Message))
        {
            return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "A report needs the intent id it came from and a message.");
        }
        try
        {
            var scope = IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId();
            var report = await brain.Get<IProblemReports>(scope + "/main").Add(scope, input.IntentId!, input.Message!.Trim()).WaitAsync(ct);
            return TypedResults.Json(report, WorkspaceJsonContext.Default.ProblemReport, statusCode: StatusCodes.Status201Created);
        }
        catch (ArgumentException error)
        {
            return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, error.Message);
        }
    }
}

using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Flutter.Workspace;

internal static class ProblemReportEndpoint
{
    public static async Task<IResult> File(ProblemReportInput input, INeuronProxies brain, CancellationToken ct)
    {
        if (!BrainScope.IsValidId(input.IntentId) || string.IsNullOrWhiteSpace(input.Message))
        {
            return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, "A report needs the intent id it came from and a message.");
        }
        try
        {
            var scope = BrainScope.CurrentId();
            var report = await brain.Get<IProblemReports>(scope + "/main").Add(scope, input.IntentId!, input.Message!.Trim()).WaitAsync(ct);
            return TypedResults.Json(report, WorkspaceJsonContext.Default.ProblemReport, statusCode: StatusCodes.Status201Created);
        }
        catch (ArgumentException error)
        {
            return EndpointErrorResults.Error(StatusCodes.Status400BadRequest, error.Message);
        }
    }
}

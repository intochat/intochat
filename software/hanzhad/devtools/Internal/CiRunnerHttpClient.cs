using System.Text;
using System.Text.Json.Nodes;

namespace Hanzhad.Software.DevTools.Internal;

internal sealed class CiRunnerHttpClient(HttpClient http)
{
    public async Task<string> TriggerWorkflowAsync(string workflow, string branch, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["workflow"] = workflow,
            ["branch"] = branch,
        }.ToJsonString();
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("api/v1/runs", content, ct);
        response.EnsureSuccessStatusCode();
        return $"run-{workflow}-{branch}";
    }
}

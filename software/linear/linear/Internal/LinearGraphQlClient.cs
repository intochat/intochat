using Linear.Software.Linear.Contracts;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Linear.Software.Linear.Internal;

internal sealed class LinearGraphQlClient(HttpClient http)
{
    public async Task<LinearIssueDto[]> ListTeamIssuesAsync(string teamKey, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["query"] = $"query {{ issues(filter: {{ team: {{ key: {{ eq: \"{teamKey}\" }} }} }}) {{ nodes {{ identifier title state {{ name }} }} }} }}",
        }.ToJsonString();
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("graphql", content, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var nodes = doc.RootElement.GetProperty("data").GetProperty("issues").GetProperty("nodes");
        var list = new List<LinearIssueDto>();
        foreach (var node in nodes.EnumerateArray())
        {
            var id = node.GetProperty("identifier").GetString() ?? string.Empty;
            var title = node.GetProperty("title").GetString() ?? string.Empty;
            var state = node.GetProperty("state").GetProperty("name").GetString() ?? string.Empty;
            list.Add(new LinearIssueDto(id, title, state));
        }

        return [.. list];
    }

    public async Task<LinearIssueDto> TransitionIssueAsync(string identifier, string stateName, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["query"] = $"mutation {{ issueUpdate(id: \"{identifier}\", input: {{ stateName: \"{stateName}\" }}) {{ success }} }}",
        }.ToJsonString();
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("graphql", content, ct);
        response.EnsureSuccessStatusCode();
        return new LinearIssueDto(identifier, identifier, stateName);
    }
}

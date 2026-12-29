using System.Text.Json;
using Salesforce.Software.Crm.Contracts;

namespace Salesforce.Software.Crm.Internal;

internal sealed class SalesforceApiClient(HttpClient http)
{
    public async Task<SalesforceQueryResult> QueryAsync(string soql, CancellationToken ct)
    {
        using var response = await http.GetAsync($"services/data/v61.0/query?q={Uri.EscapeDataString(soql)}", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var total = doc.RootElement.TryGetProperty("totalSize", out var t) ? t.GetInt32() : 0;
        var ids = new List<string>();
        if (doc.RootElement.TryGetProperty("records", out var records))
        {
            foreach (var rec in records.EnumerateArray())
            {
                if (rec.TryGetProperty("Id", out var idProp) && idProp.GetString() is { } id)
                {
                    ids.Add(id);
                }
            }
        }

        return new SalesforceQueryResult(total, [.. ids]);
    }
}

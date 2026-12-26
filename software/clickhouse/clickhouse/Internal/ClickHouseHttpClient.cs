using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Data;

namespace ClickHouse.Software.ClickHouse.Internal;

internal sealed class ClickHouseHttpClient(HttpClient http)
{
    public async Task<SqlQueryResult> QueryJsonCompactAsync(string database, string sql, int maxRows, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var query = $"{sql.Trim().TrimEnd(';')} FORMAT JSONCompact";
        using var content = new StringContent(query, Encoding.UTF8, "text/plain");
        using var response = await http.PostAsync($"?database={Uri.EscapeDataString(database)}", content, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        sw.Stop();

        var columns = new List<string>();
        if (doc.RootElement.TryGetProperty("meta", out var meta))
        {
            foreach (var col in meta.EnumerateArray())
            {
                columns.Add(col.GetProperty("name").GetString() ?? string.Empty);
            }
        }

        var rows = new List<string[]>();
        var truncated = false;
        if (doc.RootElement.TryGetProperty("data", out var data))
        {
            foreach (var row in data.EnumerateArray())
            {
                if (rows.Count >= maxRows)
                {
                    truncated = true;
                    break;
                }

                var cells = new List<string>();
                foreach (var cell in row.EnumerateArray())
                {
                    cells.Add(cell.ToString());
                }

                rows.Add([.. cells]);
            }
        }

        return new SqlQueryResult([.. columns], [.. rows], rows.Count, truncated, sw.Elapsed.TotalMilliseconds);
    }
}

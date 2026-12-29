using System.Text.Json;
using Google.Software.Gmail.Contracts;

namespace Google.Software.Gmail.Internal;

internal sealed class GmailApiClient(HttpClient http)
{
    public async Task<EmailThreadDto[]> ListInboxThreadsAsync(string mailbox, CancellationToken ct)
    {
        using var response = await http.GetAsync($"gmail/v1/users/{Uri.EscapeDataString(mailbox)}/threads", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<EmailThreadDto>();
        if (doc.RootElement.TryGetProperty("threads", out var threads))
        {
            foreach (var item in threads.EnumerateArray())
            {
                var id = item.GetProperty("id").GetString() ?? string.Empty;
                var subject = item.TryGetProperty("subject", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                var sender = item.TryGetProperty("sender", out var f) ? f.GetString() ?? string.Empty : string.Empty;
                list.Add(new EmailThreadDto(id, subject, sender));
            }
        }

        return [.. list];
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

// GitHub's webhook administration as a connection uses it: the repository webhook a direct-token connection creates for its own
// hook URL and secret, the App's single webhook URL (a BYO App on a kernel behind a tunnel), and one-shot redelivery of the
// deliveries that failed while the brain was away.
internal interface IGitHubHookApi
{
    // GitHub's id of the new hook, or null when the token may not manage the repository's webhooks.
    Task<long?> CreateRepositoryHookAsync(string token, GitHubRepository repository, Uri url, string secret, CancellationToken ct);

    // False when the hook is gone (deleted on GitHub); the caller creates a new one.
    Task<bool> UpdateRepositoryHookAsync(string token, GitHubRepository repository, long hookId, Uri url, string secret, CancellationToken ct);

    Task DeleteRepositoryHookAsync(string token, GitHubRepository repository, long hookId, CancellationToken ct);

    // Redelivers the hook's failed deliveries since then; answers how many.
    Task<int> RedeliverRepositoryHookAsync(string token, GitHubRepository repository, long hookId, DateTimeOffset since, CancellationToken ct);

    Task SetAppHookAsync(string appJwt, Uri url, CancellationToken ct);

    Task<int> RedeliverAppHookAsync(string appJwt, DateTimeOffset since, CancellationToken ct);
}

internal sealed class GitHubHookApi(IEgress egress) : IGitHubHookApi
{
    // GitHub's API host only (EgressPolicy.FixedHosts).
    public const string HttpClientName = "IntoChat.OS.GitHub.Hooks";

    private static readonly Uri Api = new("https://api.github.com/");
    private const int MaxRedeliveries = 100;

    // What a connection follows: the events GitHubWebhookHandler classifies.
    internal static readonly string[] Events =
    [
        "issues", "issue_comment", "pull_request", "pull_request_review", "pull_request_review_comment",
        "check_run", "check_suite", "status", "workflow_run", "repository",
    ];

    public async Task<long?> CreateRepositoryHookAsync(string token, GitHubRepository repository, Uri url, string secret, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{repository.RepositoryPath}/hooks", token, HookBody(url, secret, withEvents: true), ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Unauthorized) { return null; }
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return json.RootElement.GetProperty("id").GetInt64();
    }

    public async Task<bool> UpdateRepositoryHookAsync(string token, GitHubRepository repository, long hookId, Uri url, string secret, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Patch, $"{repository.RepositoryPath}/hooks/{Id(hookId)}/config", token, ConfigBody(url, secret), ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) { return false; }
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task DeleteRepositoryHookAsync(string token, GitHubRepository repository, long hookId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"{repository.RepositoryPath}/hooks/{Id(hookId)}", token, null, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NotFound) { response.EnsureSuccessStatusCode(); }
    }

    public Task<int> RedeliverRepositoryHookAsync(string token, GitHubRepository repository, long hookId, DateTimeOffset since, CancellationToken ct)
        => RedeliverAsync($"{repository.RepositoryPath}/hooks/{Id(hookId)}/deliveries", token, since, ct);

    public async Task SetAppHookAsync(string appJwt, Uri url, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Patch, "app/hook/config", appJwt, AppConfigBody(url), ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public Task<int> RedeliverAppHookAsync(string appJwt, DateTimeOffset since, CancellationToken ct)
        => RedeliverAsync("app/hook/deliveries", appJwt, since, ct);

    // The newest deliveries first; every failed one since then whose GUID never succeeded is redelivered once.
    private async Task<int> RedeliverAsync(string deliveries, string token, DateTimeOffset since, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, deliveries + "?per_page=100", token, null, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) { return 0; }
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var attempts = json.RootElement.EnumerateArray()
            .Select(static item => (
                Id: item.GetProperty("id").GetInt64(),
                Guid: item.TryGetProperty("guid", out var guid) ? guid.GetString() ?? "" : "",
                At: item.TryGetProperty("delivered_at", out var at) && at.TryGetDateTimeOffset(out var when) ? when : DateTimeOffset.MinValue,
                Ok: item.TryGetProperty("status_code", out var status) && status.ValueKind == JsonValueKind.Number && status.GetInt32() is >= 200 and < 300))
            .Where(item => item.At >= since)
            .ToArray();
        var succeeded = attempts.Where(static a => a.Ok).Select(static a => a.Guid).ToHashSet(StringComparer.Ordinal);
        var redelivered = 0;
        foreach (var failed in attempts.Where(a => !a.Ok && !succeeded.Contains(a.Guid)).DistinctBy(static a => a.Guid).Take(MaxRedeliveries))
        {
            using var attempt = await SendAsync(HttpMethod.Post, $"{deliveries}/{Id(failed.Id)}/attempts", token, null, ct).ConfigureAwait(false);
            if (attempt.IsSuccessStatusCode) { redelivered++; }
        }

        return redelivered;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, byte[]? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(Api, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        GitHubInstallationTokens.AddHeaders(request);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = Encoding.UTF8.WebName };
        }

        return await egress.Client(HttpClientName).SendAsync(request, ct).ConfigureAwait(false);
    }

    private static byte[] HookBody(Uri url, string secret, bool withEvents)
        => Json(writer =>
        {
            writer.WriteString("name", "web");
            writer.WriteBoolean("active", true);
            if (withEvents)
            {
                writer.WriteStartArray("events");
                foreach (var name in Events) { writer.WriteStringValue(name); }
                writer.WriteEndArray();
            }

            writer.WriteStartObject("config");
            WriteConfig(writer, url, secret);
            writer.WriteEndObject();
        });

    private static byte[] ConfigBody(Uri url, string secret) => Json(writer => WriteConfig(writer, url, secret));

    // The App's secret stays where the App is operated; only its URL moves with the tunnel.
    private static byte[] AppConfigBody(Uri url) => Json(writer =>
    {
        writer.WriteString("url", url.AbsoluteUri);
        writer.WriteString("content_type", "json");
        writer.WriteString("insecure_ssl", "0");
    });

    private static void WriteConfig(Utf8JsonWriter writer, Uri url, string secret)
    {
        writer.WriteString("url", url.AbsoluteUri);
        writer.WriteString("content_type", "json");
        writer.WriteString("secret", secret);
        writer.WriteString("insecure_ssl", "0");
    }

    private static byte[] Json(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}

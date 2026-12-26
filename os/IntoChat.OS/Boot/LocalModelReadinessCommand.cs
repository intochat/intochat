using System.Text.Json;

namespace IntoChat.LocalSetup;

public static class LocalModelReadinessCommand
{
    private static readonly (string Name, string ProbeUrl)[] RuntimeEndpoints =
    [
        ("Ollama", "http://127.0.0.1:11434/api/tags"),
        ("LM Studio", "http://127.0.0.1:1234/v1/models"),
    ];

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        var jsonMode = args.Any(static a => string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase));
        var strictMode = args.Any(static a => string.Equals(a, "--strict", StringComparison.OrdinalIgnoreCase));

        using var http = IntoChat.Sdk.Connectors.Http.Egress.OwnedClient(
            IntoChat.Sdk.Connectors.Http.EgressPolicy.LoopbackAllowed,
            IntoChat.Sdk.Connectors.Http.EgressHost.OwnMachine);
        http.Timeout = TimeSpan.FromMilliseconds(1500);
        var results = new List<(string Name, string Url, bool Ready)>(RuntimeEndpoints.Length);
        foreach (var (name, url) in RuntimeEndpoints)
        {
            var ready = await ProbeAsync(http, url, ct).ConfigureAwait(false);
            results.Add((name, url, ready));
        }

        if (jsonMode)
        {
            await WriteJsonAsync(output, results).ConfigureAwait(false);
        }
        else
        {
            await WriteTextAsync(output, results).ConfigureAwait(false);
        }

        var anyReady = results.Any(static r => r.Ready);
        return strictMode && !anyReady ? 1 : 0;
    }

    private static async Task<bool> ProbeAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(new Uri(url), ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task WriteTextAsync(TextWriter output, List<(string Name, string Url, bool Ready)> results)
    {
        await output.WriteLineAsync("=== IntoChat Local Model Readiness ===").ConfigureAwait(false);
        foreach (var (name, url, ready) in results)
        {
            var status = ready ? "READY" : "NOT_RUNNING";
            await output.WriteLineAsync($"  {name,-12} {status,-12} ({url})").ConfigureAwait(false);
        }
    }

    private static async Task WriteJsonAsync(TextWriter output, List<(string Name, string Url, bool Ready)> results)
    {
        using var stream = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("anyReady", results.Any(static r => r.Ready));
            writer.WriteStartArray("runtimes");
            foreach (var (name, url, ready) in results)
            {
                writer.WriteStartObject();
                writer.WriteString("name", name);
                writer.WriteString("url", url);
                writer.WriteBoolean("ready", ready);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        await output.WriteLineAsync(System.Text.Encoding.UTF8.GetString(stream.ToArray())).ConfigureAwait(false);
    }
}

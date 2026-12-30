using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.Support;

public static class KernelMcpHelpers
{
    public static Task<McpClient> CreateMcpClientAsync(
        this KernelProcessHarness kernel,
        string? path = null,
        bool withPresence = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var httpClient = withPresence ? kernel.Client : kernel.CreateClient(withPresence: false);
        var ownsHttpClient = !withPresence;
        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, path ?? $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, httpClient, ownsHttpClient: ownsHttpClient),
            cancellationToken: ct);
    }

    public static string ExtractText(CallToolResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
    }

    public static async Task<string> CallToolTextAsync(
        this McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct).ConfigureAwait(false);
        var text = ExtractText(result);
        if (result.IsError == true)
        {
            throw new InvalidOperationException($"MCP tool '{name}' returned error: {text}");
        }

        return text;
    }

    public static Task CallToolVoidAsync(
        this McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct = default)
        => CallToolTextAsync(client, name, arguments, ct);

    public static async Task<JsonDocument> CallToolJsonAsync(
        this McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct = default)
    {
        var text = await CallToolTextAsync(client, name, arguments, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"MCP tool '{name}' returned empty content.");
        }

        return JsonDocument.Parse(text);
    }

    public static async Task<JsonDocument?> TryCallToolJsonAsync(
        this McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct).ConfigureAwait(false);
        if (result.IsError == true)
        {
            return null;
        }

        var text = ExtractText(result);
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    public static async Task PostScreenActAsync(
        this KernelProcessHarness kernel,
        string appId,
        string target,
        string signal,
        string argsJson,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var payload = $$"""{"neuron":"{{kernel.Scope}}/apps/{{appId}}","target":"{{target}}","signal":"{{signal}}","args":{{argsJson}}}""";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel.Scope}/act")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        using var resp = await kernel.Client.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Screen act '{signal}' on '{appId}' failed with HTTP {(int)resp.StatusCode}: {body}");
        }
    }
}

using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Support;

/// <summary>
/// Reads and acts on a kernel's screens through its MCP door (<c>screen_read</c>, <c>screen_act</c>), the product's way to the
/// brain's screen directory from outside the process.
/// </summary>
public sealed class KernelScreens : IAsyncDisposable
{
    private readonly McpClient _mcp;

    private KernelScreens(McpClient mcp) => _mcp = mcp;

    public McpClient Mcp => _mcp;

    public static async Task<KernelScreens> ConnectAsync(HttpClient client, Uri baseAddress, string scope, CancellationToken ct)
        => new(await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(baseAddress, $"/brains/{scope}/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                client,
                ownsHttpClient: false),
            cancellationToken: ct).ConfigureAwait(false));

    public static Task<KernelScreens> ConnectAsync(KernelProcessHarness host, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(host);
        return ConnectAsync(host.Client, host.BaseAddress, host.Scope, ct);
    }

    /// <summary>The screen snapshot's JSON, or null when the screen is not there yet.</summary>
    public async Task<string?> TryReadAsync(string appId, CancellationToken ct)
    {
        var result = await _mcp.CallToolAsync("screen_read", new Dictionary<string, object?> { ["appId"] = appId }, cancellationToken: ct).ConfigureAwait(false);
        return result.IsError == true ? null : Text(result);
    }

    public async Task<string> ReadAsync(string appId, CancellationToken ct)
        => await TryReadAsync(appId, ct).ConfigureAwait(false)
           ?? throw new InvalidOperationException($"screen_read found no '{appId}' screen.");

    /// <summary>Sends a control's command; returns whether the screen accepted it and its message.</summary>
    public async Task<(bool Accepted, string Message)> ActAsync(string appId, string key, string? value, long? generation, CancellationToken ct)
    {
        var result = await _mcp.CallToolAsync(
            "screen_act",
            new Dictionary<string, object?> { ["appId"] = appId, ["key"] = key, ["value"] = value, ["generation"] = generation },
            cancellationToken: ct).ConfigureAwait(false);
        var text = Text(result);
        if (result.IsError == true) { return (false, text); }
        using var doc = JsonDocument.Parse(text);
        var accepted = doc.RootElement.TryGetProperty("accepted", out var flag) && flag.GetBoolean();
        var message = doc.RootElement.TryGetProperty("message", out var said) ? said.GetString() ?? "" : "";
        return (accepted, accepted ? message : text);
    }

    public static string Text(CallToolResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }

    public ValueTask DisposeAsync() => _mcp.DisposeAsync();
}

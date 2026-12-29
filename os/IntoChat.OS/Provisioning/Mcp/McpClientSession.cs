using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Tools;
using IntoChat.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Mcp;

internal sealed partial class McpClientSession(IEgress? egress = null, ILogger? logger = null, IHttpClientFactory? clients = null) : IAsyncDisposable
{
    internal const string HttpClientName = "IntoChat.Modules.Mcp";
    internal static readonly EgressPolicy Reach = EgressPolicy.LoopbackAllowed;
    internal const int MaxText = 128 * 1024;
    private static readonly TimeSpan CallBudget = TimeSpan.FromMinutes(5);
    private static readonly JsonTypeInfo<CallToolResult> CallResultJson =
        (JsonTypeInfo<CallToolResult>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(CallToolResult));

    private readonly ILogger _logger = logger ?? NullLogger<McpClientSession>.Instance;
    private McpClient? _client;
    private Uri? _endpoint;

    public static Uri ValidateEndpoint(string url, string? command = null)
    {
        if (!string.IsNullOrWhiteSpace(command))
        {
            return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var stdioUri)
                && string.Equals(stdioUri.Scheme, "stdio", StringComparison.OrdinalIgnoreCase)
                    ? stdioUri
                    : new Uri($"stdio://{command.Trim()}");
        }
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var endpoint)
            || !IsAllowedEndpoint(endpoint))
        {
            throw new ArgumentException("An MCP server URL is an absolute http(s) URL without credentials.", nameof(url));
        }
        return endpoint;
    }

    public static bool IsAllowedEndpoint(Uri endpoint) => HttpsEndpoint.IsValid(endpoint, requireHttps: false);

    public static Dictionary<string, string>? BuildHeaders(string? headerName, string? headerPrefix, string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) { return null; }
        var trimmedName = string.IsNullOrWhiteSpace(headerName) ? "Authorization" : headerName.Trim();
        if (trimmedName.Any(static c => char.IsWhiteSpace(c) || c == ':' || c == '\r' || c == '\n'))
        {
            throw new ArgumentException($"Header name '{headerName}' is not a valid HTTP header name.", nameof(headerName));
        }
        var prefix = headerPrefix ?? (string.Equals(trimmedName, "Authorization", StringComparison.OrdinalIgnoreCase) ? "Bearer " : string.Empty);
        var trimmedToken = token.Trim();
        var value = !string.IsNullOrEmpty(prefix) && !trimmedToken.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? prefix + trimmedToken : trimmedToken;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [trimmedName] = value };
    }

    public static ToolDescriptor[] FilterAllowedTools(ToolDescriptor[] tools, string[]? allowedTools)
    {
        if (allowedTools is null) { return [.. tools]; }
        var set = new HashSet<string>(allowedTools, StringComparer.Ordinal);
        return [.. tools.Where(t => set.Contains(t.Name))];
    }

    public static bool IsToolAllowed(string tool, string[]? allowedTools)
        => allowedTools is null || allowedTools.Any(a => string.Equals(a, tool.Trim(), StringComparison.Ordinal));

    public async Task<McpClient> CreateClientAsync(Uri endpoint, Dictionary<string, string>? headers, CancellationToken ct)
    {
        if (!IsAllowedEndpoint(endpoint))
        {
            throw new ArgumentException("An MCP server URL is an absolute http(s) URL without credentials.", nameof(endpoint));
        }
        var http = egress is not null
            ? egress.Client(HttpClientName)
            : clients?.CreateClient(HttpClientName) ?? Egress.PublicOnly.Client(HttpClientName);
        var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = endpoint, AdditionalHeaders = headers }, http, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<McpClient> CreateOAuthClientAsync(
        Uri endpoint,
        ModelContextProtocol.Authentication.ClientOAuthOptions oauthOptions,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(oauthOptions);
        if (!IsAllowedEndpoint(endpoint))
        {
            throw new ArgumentException("An MCP server URL is an absolute http(s) URL without credentials.", nameof(endpoint));
        }

        var http = egress is not null
            ? egress.Client(HttpClientName)
            : clients?.CreateClient(HttpClientName) ?? Egress.PublicOnly.Client(HttpClientName);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = endpoint, OAuth = oauthOptions },
            http,
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<McpClient> CreateStdioClientAsync(string name, string command, string[]? arguments, string? workingDirectory, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = string.IsNullOrWhiteSpace(name) ? command : name,
            Command = command,
            Arguments = arguments ?? [],
            WorkingDirectory = workingDirectory,
        });
        return await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
    }

    public Task<ToolDescriptor[]> ListToolsAsync(Uri endpoint, Func<Uri, CancellationToken, Task<McpClient>> createClient, CancellationToken ct)
        => RunWithSessionAsync(endpoint, createClient, async (client, token) => Describe(await client.ListToolsAsync(cancellationToken: token).ConfigureAwait(false)), ct);

    public Task<ToolResult> CallToolAsync(Uri endpoint, Func<Uri, CancellationToken, Task<McpClient>> createClient, string tool, string arguments, CancellationToken ct)
    {
        var input = Arguments(arguments);
        return RunWithSessionAsync(endpoint, createClient, async (client, token) => Result(await client.CallToolAsync(tool, input, cancellationToken: token).ConfigureAwait(false)), ct);
    }

    public async Task<ToolDescriptor[]> ProbeAsync(Uri endpoint, Dictionary<string, string>? headers, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CallBudget);
        await using var client = await CreateClientAsync(endpoint, headers, budget.Token).ConfigureAwait(false);
        return Describe(await client.ListToolsAsync(cancellationToken: budget.Token).ConfigureAwait(false));
    }

    public async Task<T> RunEphemeralAsync<T>(Uri endpoint, Dictionary<string, string>? headers, Func<McpClient, CancellationToken, Task<T>> operation, CancellationToken ct, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(operation);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        await using var client = await CreateClientAsync(endpoint, headers, budget.Token).ConfigureAwait(false);
        return await operation(client, budget.Token).ConfigureAwait(false);
    }

    public Task<IList<McpClientTool>> ReadCatalogAsync(Uri endpoint, Dictionary<string, string>? headers, CancellationToken ct, TimeSpan? timeout = null)
        => RunEphemeralAsync(endpoint, headers, static (client, token) => client.ListToolsAsync(cancellationToken: token).AsTask(), ct, timeout);

    internal static JsonElement SerializeCallResult(CallToolResult result) => JsonSerializer.SerializeToElement(result, CallResultJson);

    public async Task DropAsync()
    {
        var client = _client;
        (_client, _endpoint) = (null, null);
        if (client is not null) { await client.DisposeAsync().ConfigureAwait(false); }
    }

    public async ValueTask DisposeAsync() => await DropAsync().ConfigureAwait(false);

    private async Task<T> RunWithSessionAsync<T>(Uri endpoint, Func<Uri, CancellationToken, Task<McpClient>> createClient, Func<McpClient, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CallBudget);
        var reused = _client is not null && _endpoint == endpoint;
        try { return await operation(await GetOrCreateClientAsync(endpoint, createClient, budget.Token).ConfigureAwait(false), budget.Token).ConfigureAwait(false); }
        catch (Exception error) when (reused && error is not OperationCanceledException && error is not McpException)
        {
            WarnRetryingSession(_logger, error);
            await DropAsync().ConfigureAwait(false);
            return await operation(await GetOrCreateClientAsync(endpoint, createClient, budget.Token).ConfigureAwait(false), budget.Token).ConfigureAwait(false);
        }
        catch (McpException) { await DropAsync().ConfigureAwait(false); throw; }
    }

    private async Task<McpClient> GetOrCreateClientAsync(Uri endpoint, Func<Uri, CancellationToken, Task<McpClient>> createClient, CancellationToken ct)
    {
        if (!string.Equals(endpoint.Scheme, "stdio", StringComparison.OrdinalIgnoreCase) && !IsAllowedEndpoint(endpoint))
        {
            throw new ArgumentException("An MCP server URL is an absolute http(s) URL without credentials.", nameof(endpoint));
        }
        if (_client is not null && _endpoint == endpoint) { return _client; }
        await DropAsync().ConfigureAwait(false);
        _client = await createClient(endpoint, ct).ConfigureAwait(false);
        _endpoint = endpoint;
        return _client;
    }

    internal static Dictionary<string, object?> Arguments(string arguments)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
            }
        }
        catch (JsonException error) { throw new ArgumentException("arguments must be a JSON object.", nameof(arguments), error); }
        throw new ArgumentException("arguments must be a JSON object.", nameof(arguments));
    }

    internal static ToolDescriptor[] Describe(IList<McpClientTool> tools)
        => [.. tools.Select(static item => DescribeTool(item.ProtocolTool))];

    private static ToolDescriptor DescribeTool(Tool wire)
    {
        var title = wire.Title ?? wire.Annotations?.Title ?? wire.Name;
        var schema = wire.InputSchema.ValueKind != JsonValueKind.Undefined ? wire.InputSchema.GetRawText() : "{\"type\":\"object\"}";
        return new ToolDescriptor(wire.Name, title, wire.Description ?? string.Empty, schema, wire.Annotations?.ReadOnlyHint == true);
    }

    internal static ToolResult Result(CallToolResult wire)
    {
        var text = new StringBuilder();
        var blobs = new List<ToolBlob>();
        foreach (var block in wire.Content) { AppendContentBlock(block, text, blobs); }
        if (text.Length == 0 && wire.StructuredContent is { ValueKind: not JsonValueKind.Undefined } structured)
        {
            text.Append(structured.GetRawText());
        }
        var body = text.Length <= MaxText ? text.ToString() : text.ToString(0, MaxText) + "\n[truncated]";
        return new ToolResult(wire.IsError == true, body, [.. blobs]);
    }

    private static void AppendContentBlock(ContentBlock block, StringBuilder text, List<ToolBlob> blobs)
    {
        switch (block)
        {
            case TextContentBlock txt:
                if (text.Length > 0) { text.Append('\n'); }
                text.Append(txt.Text);
                break;
            case ImageContentBlock img:
                blobs.Add(new ToolBlob(img.MimeType ?? "application/octet-stream", Convert.ToBase64String(img.Data.Span)));
                break;
            case AudioContentBlock aud:
                blobs.Add(new ToolBlob(aud.MimeType ?? "application/octet-stream", Convert.ToBase64String(aud.Data.Span)));
                break;
            default:
                if (text.Length > 0) { text.Append('\n'); }
                text.Append(block.Type);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retrying reused MCP client session.")]
    private static partial void WarnRetryingSession(ILogger logger, Exception exception);
}

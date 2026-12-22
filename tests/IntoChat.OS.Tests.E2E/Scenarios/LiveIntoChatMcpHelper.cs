using System.Text.Json;
using DigitalBrain.Brains;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Client;
using IntoChat.OS.Kernel.Tests.E2E.Aspire;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios;

[CollectionDefinition(Name)]
public sealed class LiveMcpScenariosCollection : ICollectionFixture<LiveOsMcpFixture>
{
    public const string Name = "LiveMcpScenarios";
}

public sealed class LiveOsMcpFixture : IAsyncLifetime
{
    private OsAppHostFixture? _appHost;
    private HttpClient? _liveHttp;

    public static JsonSerializerOptions Json { get; } = JsonSerializerOptions.Web;

    public Uri BaseAddress { get; private set; } = null!;

    public string Scope { get; private set; } = BrainScope.Create(AccountSession.DefaultLogin, AccountSession.DefaultLogin).Id;

    public bool IsLiveExternal { get; private set; }

    public string? PresenceToken => _appHost?.PresenceToken;

    public async ValueTask InitializeAsync()
    {
        var liveUrl = Environment.GetEnvironmentVariable("INTOCHAT_LIVE_OS_URL");
        if (!string.IsNullOrWhiteSpace(liveUrl))
        {
            IsLiveExternal = true;
            BaseAddress = new Uri(liveUrl.Trim().TrimEnd('/') + "/");
            _liveHttp = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(120) };
            await WaitForLiveHealthAsync(_liveHttp, CancellationToken.None);
            await TryResolveLiveScopeAsync(CancellationToken.None);
            return;
        }

        _appHost = new OsAppHostFixture();
        await _appHost.InitializeAsync();
        BaseAddress = _appHost.Os.BaseAddress!;
        Scope = _appHost.Scope;
    }

    public async ValueTask DisposeAsync()
    {
        _liveHttp?.Dispose();
        if (_appHost is not null)
        {
            await _appHost.DisposeAsync();
        }
    }

    public Task<McpClient> CreateOwnerMcpClientAsync(CancellationToken ct = default)
    {
        var http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(120) };
        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(BaseAddress, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: ct);
    }

    public Task<McpClient> CreateBrainMcpClientAsync(string? scope = null, CancellationToken ct = default)
    {
        var targetScope = string.IsNullOrWhiteSpace(scope) ? Scope : scope.Trim();
        var http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(120) };
        if (!string.IsNullOrWhiteSpace(PresenceToken))
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation(PresenceProof.HeaderName, PresenceToken);
        }

        return McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(BaseAddress, $"/brains/{targetScope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, http, ownsHttpClient: true),
            cancellationToken: ct);
    }

    public Brain CreateClientBrain(string scriptName, string? scope = null)
    {
        var targetScope = string.IsNullOrWhiteSpace(scope) ? Scope : scope.Trim();
        var proof = !string.IsNullOrWhiteSpace(PresenceToken) ? new CliProof(CliProofKind.Presence, PresenceToken) : null;
        return new Brain(scriptName, BaseAddress, targetScope, proof);
    }

    public static async Task<JsonDocument> CallToolJsonAsync(
        McpClient client, string name, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken ct = default)
    {
        var result = await client.CallToolAsync(name, arguments ?? new Dictionary<string, object?>(), cancellationToken: ct);
        var text = ExtractText(result);
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }

    public static async Task<JsonDocument?> TryCallToolJsonAsync(
        McpClient client, string name, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken ct = default)
    {
        var result = await client.CallToolAsync(name, arguments ?? new Dictionary<string, object?>(), cancellationToken: ct);
        if (result.IsError == true)
        {
            return null;
        }

        var text = ExtractText(result);
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    public static async Task<CallToolResult> CallToolRawAsync(
        McpClient client, string name, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken ct = default)
        => await client.CallToolAsync(name, arguments ?? new Dictionary<string, object?>(), cancellationToken: ct);

    public static Task<JsonDocument> CallNeuronJsonAsync(
        McpClient client, string contract, string key, string method, object? arguments = null, CancellationToken ct = default)
        => CallToolJsonAsync(client, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = contract,
            ["key"] = key,
            ["method"] = method,
            ["arguments"] = arguments is string raw ? raw : JsonSerializer.Serialize(arguments ?? new { }, Json),
        }, ct);

    public static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static async Task WaitForLiveHealthAsync(HttpClient http, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            try
            {
                using var resp = await http.GetAsync("/health", deadline.Token);
                if (resp.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(250, deadline.Token);
        }
    }

    private async Task TryResolveLiveScopeAsync(CancellationToken ct)
    {
        try
        {
            await using var client = await CreateOwnerMcpClientAsync(ct);
            using var ctx = await TryCallToolJsonAsync(client, "context", null, ct);
            if (ctx is not null
                && ctx.RootElement.TryGetProperty("brain", out var brainProp)
                && brainProp.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(brainProp.GetString()))
            {
                Scope = brainProp.GetString()!;
            }
        }
        catch
        {
        }
    }
}
